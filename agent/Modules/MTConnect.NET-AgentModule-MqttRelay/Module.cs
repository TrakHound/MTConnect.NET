// Copyright (c) 2024 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using MQTTnet;
using MQTTnet.Client;
using MTConnect.Agents;
using MTConnect.Assets;
using MTConnect.Clients;
using MTConnect.Configurations;
using MTConnect.Devices;
using MTConnect.Formatters;
using MTConnect.Logging;
using MTConnect.Observations;
using MTConnect.Observations.Events;
using MTConnect.Observations.Output;
using MTConnect.Streams.Output;
using MTConnect.Mqtt;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace MTConnect
{
    /// <summary>
    /// Agent module that relays observations + assets to a downstream
    /// MQTT broker. Unlike the in-process broker module, the relay
    /// connects out to an existing broker (configured via
    /// <see cref="MqttRelayModuleConfiguration"/>) and publishes to
    /// either document-shaped topics or entity-shaped topics.
    /// Supports durable last-sent-sequence persistence so a relay can
    /// resume from where it left off after a restart.
    /// </summary>
    public class Module : MTConnectAgentModule
    {
        /// <summary>
        /// Token used in <c>agent.config.yaml</c> to bind this module
        /// (<c>type: mqtt-relay</c>).
        /// </summary>
        public const string ConfigurationTypeId = "mqtt-relay";

        /// <summary>
        /// The class this module's <c>agent.config.yaml</c> settings are read into.
        /// Lets tools such as the Web UI describe the module's options.
        /// </summary>
        public static readonly System.Type ConfigurationType = typeof(MqttRelayModuleConfiguration);
        private const string ModuleId = "MQTT Relay";

        private readonly MqttRelayModuleConfiguration _configuration;
        private readonly MTConnectMqttDocumentServer _documentServer;
        private readonly MTConnectMqttEntityServer _entityServer;
        private readonly MqttFactory _mqttFactory;
        private readonly IMqttClient _mqttClient;
        private CancellationTokenSource _stop;
        private static readonly object _lastSentSequenceLock = new object();
        private long _totalIncomingObservations = 0;
        // In-memory persister: tracks the last-sent sequence under
        // DurableRelay and flushes to disk on a timer, on shutdown,
        // and at each buffered-relay batch boundary, so the observation
        // hot path stays decoupled from disk IO.
        private readonly LastSentSequencePersister _lastSentSequencePersister = new LastSentSequencePersister();
        private System.Threading.Timer _lastSentFlushTimer;
        private static readonly TimeSpan LastSentFlushInterval = TimeSpan.FromSeconds(1);
        // Count of in-flight AsyncVoidGuard.Run invocations on the
        // ThreadPool. OnStop polls this against zero so the final
        // last-sent-sequence flush captures every RecordLastSentSequence
        // call that was already underway when the cancel token fired.
        private int _handlerActiveCount = 0;
        private static readonly TimeSpan HandlerDrainTimeout = TimeSpan.FromMilliseconds(500);
        private static readonly TimeSpan HandlerDrainPollInterval = TimeSpan.FromMilliseconds(10);
        private const string DirectoryBuffer = "buffer";

        // Entity-mode publishing: observation events only enqueue; a single consumer publishes
        // with a bounded number of publishes in flight and records the last-sent sequence in order
        private const int PublishQueueCapacity = 100000;
        private const int PublishBatchSize = 1000;
        private const int CatchUpPageSize = 1000;
        private readonly MqttPublishQueue<RelayItem> _publishQueue;
        // Everything published on the connection goes through this, so the rate limit covers all of it
        private readonly MqttPublisher _publisher;
        // Durable delivery state (open gap / sequences already delivered by catch-up)
        private readonly RelaySequenceTracker _sequenceTracker = new RelaySequenceTracker();
        private int _overflowLogged = 0;

        // Paces attempts to resend after a failure while the broker stays connected
        private static readonly TimeSpan RetryInitialDelay = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan RetryMaximumDelay = TimeSpan.FromSeconds(30);
        private const int RetriesBeforeReconnect = 3;
        private readonly RelayRetrySchedule _retry = new RelayRetrySchedule(RetryInitialDelay, RetryMaximumDelay);
        private int _publishTimedOut = 0;

        // Set when the current value of each DataItem still has to be published
        private int _currentPending = 0;
        // Highest sequence retained by the broker for each DataItem during this connection
        private readonly ConcurrentDictionary<string, ulong> _retainedSequences = new ConcurrentDictionary<string, ulong>();

        private static readonly TimeSpan PublishErrorLogInterval = TimeSpan.FromSeconds(10);
        private readonly ThrottledLog _publishErrorLog;
        private readonly ConcurrentDictionary<string, bool> _unformattable = new ConcurrentDictionary<string, bool>();

        private enum RelayItemSource { Live, Buffered, Current }

        private sealed class RelayItem
        {
            public RelayItemSource Source;
            public IObservation Observation;
            public List<IObservation> Conditions;
            public ulong Sequence;
            public bool Retain = true;
            public bool Skipped;
            public string Key;
        }
        private const string LastSentSequenceFileName = "mqttrelay_last_sent.seq";

        /// <summary>
        /// Initialises the module, binds the supplied configuration
        /// payload to <see cref="MqttRelayModuleConfiguration"/>, and
        /// wires the document- or entity-shaped MQTT topic server to
        /// the upstream agent's event stream.
        /// </summary>
        /// <param name="mtconnectAgent">Upstream agent broker the relay
        /// reads observations + assets from.</param>
        /// <param name="configuration">Raw configuration payload bound
        /// to <see cref="MqttRelayModuleConfiguration"/>.</param>
        public Module(IMTConnectAgentBroker mtconnectAgent, object configuration) : base(mtconnectAgent)
        {
            Id = ModuleId;

            _configuration = AgentApplicationConfiguration.GetConfiguration<MqttRelayModuleConfiguration>(configuration);

            _publisher = new MqttPublisher(TimeSpan.FromMilliseconds(_configuration.Timeout), _configuration.MaxMessagesPerSecond);
            _publishQueue = new MqttPublishQueue<RelayItem>(PublishQueueCapacity, _configuration.MaxInFlight);
            _publishErrorLog = new ThrottledLog(message => Log(MTConnectLogLevel.Warning, message), PublishErrorLogInterval);

            switch (_configuration.TopicStructure)
            {
                case MqttTopicStructure.Document:

                    _documentServer = new MTConnectMqttDocumentServer(mtconnectAgent, _configuration);
                    _documentServer.ProbeReceived += ProbeReceived;
                    _documentServer.CurrentReceived += CurrentReceived;
                    _documentServer.SampleReceived += SampleReceived;
                    _documentServer.AssetReceived += AssetReceived;
                    break;


                case MqttTopicStructure.Entity:

                    _entityServer = new MTConnectMqttEntityServer(_configuration.TopicPrefix, _configuration.DocumentFormat, _configuration.Qos);
                    _entityServer.Publisher = _publisher;
                    _entityServer.ClientError += EntityClientError;
                    _entityServer.SendError += EntitySendError;
                    Agent.DeviceAdded += AgentDeviceAdded;
                    Agent.ObservationAdded += AgentObservationAdded;
                    Agent.AssetAdded += AgentAssetAdded;
                    break;
            }

            _mqttFactory = new MqttFactory();
            _mqttClient = _mqttFactory.CreateMqttClient();
        }


        /// <summary>
        /// Module lifecycle hook: starts the MQTT relay worker on a
        /// background task. When <see cref="MqttRelayModuleConfiguration.DurableRelay"/>
        /// is on, seeds the in-memory persister from disk so the first
        /// post-restart batch resumes from the last successfully-relayed
        /// sequence.
        /// </summary>
        /// <param name="initializeDataItems">Inherited flag; unused.</param>
        protected override void OnStartAfterLoad(bool initializeDataItems)
        {
            _stop = new CancellationTokenSource();

            // Seed the in-memory persister from disk so the first
            // RelayBufferedObservations diagnostic uses the durable
            // value rather than zero.
            if (_configuration.DurableRelay)
            {
                _lastSentSequencePersister.Initialize(ReadLastSentSequenceFromDisk());

                // Start a background flush timer. The timer only emits
                // a write when the persister is dirty so an idle relay
                // does not burn IOPS.
                _lastSentFlushTimer = new System.Threading.Timer(
                    _ => FlushLastSentSequence(),
                    null,
                    LastSentFlushInterval,
                    LastSentFlushInterval);
            }

            if (_entityServer != null)
            {
                var stopToken = _stop.Token;
                _ = Task.Run(() => _publishQueue.RunAsync(PublishRelayItem, OnRelayItemPublished, OnPublishQueueIdle, PublishBatchSize, stopToken), stopToken);
            }

            _ = Task.Run(Worker, _stop.Token);
        }

        /// <summary>
        /// Module lifecycle hook: stops the document- / entity-shaped
        /// MQTT servers, cancels the relay worker, drains in-flight
        /// observation handlers (up to
        /// <see cref="HandlerDrainTimeout"/>), and flushes any pending
        /// last-sent-sequence to disk so a restart resumes from the
        /// correct point.
        /// </summary>
        protected override void OnStop()
        {
            // Entity-mode constructs only _entityServer, so a bare
            // _documentServer.Stop() here would raise an NRE during
            // shutdown. Route through the lifecycle helper so each
            // server stop is independently null-safe and exception-safe.
            MqttRelayLifecycle.StopServers(
                documentStop: _documentServer != null ? (Action)(() => _documentServer.Stop()) : null,
                entityStop: null);

            // Cancel first so observation event handlers see the
            // cancellation signal and the Worker exits its
            // reconnect-delay branch promptly. The flush ordering below
            // depends on cancelling BEFORE the final flush so a
            // RecordLastSentSequence call that is mid-await cannot land
            // an update after the flush has already drained the dirty
            // bit.
            if (_stop != null) _stop.Cancel();

            // Wait briefly for in-flight AsyncVoidGuard.Run handlers to
            // drain. The counter is incremented at the top of each
            // handler body (AgentObservationAdded is the relevant one:
            // it calls RecordLastSentSequence) and decremented after the
            // body completes. A bounded poll keeps shutdown forward-
            // progress: a handler hung on a broker call cannot block
            // the agent from terminating.
            var drainDeadline = DateTime.UtcNow + HandlerDrainTimeout;
            while ((Interlocked.CompareExchange(ref _handlerActiveCount, 0, 0) > 0 || (_mqttClient.IsConnected && _publishQueue.Count > 0))
                && DateTime.UtcNow < drainDeadline)
            {
                System.Threading.Thread.Sleep(HandlerDrainPollInterval);
            }

            // Dispose the flush timer AFTER the handlers have drained so
            // any final timer tick that fires concurrently with the
            // drain still serialises on _lastSentSequenceLock.
            if (_lastSentFlushTimer != null)
            {
                try { _lastSentFlushTimer.Dispose(); } catch { }
                _lastSentFlushTimer = null;
            }

            // Final flush captures every RecordLastSentSequence call
            // that landed before the drain window elapsed; a clean
            // shutdown therefore does not lose progress against the
            // buffered-observation relay.
            FlushLastSentSequence();

            // Bounded await on the disconnect. The MqttRelayLifecycle
            // helper surfaces faults to the log and a hung broker
            // cannot block shutdown indefinitely.
            MqttRelayLifecycle.DisconnectWithTimeout(
                disconnect: Disconnect,
                timeout: TimeSpan.FromSeconds(5),
                onFault: ex => Log(MTConnectLogLevel.Warning, $"MQTT Relay Disconnect Error : {ex.Message}"));
        }

        private async Task Disconnect()
        {
            if (_mqttClient != null)
            {
                await PublishAgentAvailability(false);
                await _mqttClient.DisconnectAsync(MqttClientDisconnectOptionsReason.NormalDisconnection);
            }
        }

        private async Task Worker()
        {
            do
            {
                try
                {
                    try
                    {
                        // Declare new MQTT Client Options with Tcp Server
                        var clientOptionsBuilder = new MqttClientOptionsBuilder();

                        // Add TCP Server
                        clientOptionsBuilder.WithTcpServer(_configuration.Server, _configuration.Port);

                        // Publish Only so use Clean Session = true
                        clientOptionsBuilder.WithCleanSession();

                        // Sets the Timeout
                        clientOptionsBuilder.WithTimeout(TimeSpan.FromMilliseconds(_configuration.Timeout));

                        // Set LWT (Agent Available). AvailabilityTopic.Build
                        // returns null when TopicPrefix or Agent.Uuid is
                        // missing or contains an MQTT-reserved character;
                        // passing null into WithWillTopic raises in MQTTnet's
                        // ClientOptionsBuilder.Build(), so a misconfigured
                        // topic must skip the will-topic registration and
                        // surface a fatal-config warning instead.
                        var willTopic = GetAgentAvailableTopic();
                        if (!string.IsNullOrEmpty(willTopic))
                        {
                            clientOptionsBuilder.WithWillTopic(willTopic);
                            clientOptionsBuilder.WithWillPayload(System.Text.Encoding.UTF8.GetBytes(Availability.UNAVAILABLE.ToString()));
                            clientOptionsBuilder.WithWillQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce);
                            clientOptionsBuilder.WithWillRetain(true);
                        }
                        else
                        {
                            Log(MTConnectLogLevel.Fatal, $"MQTT Relay Configuration Error : Agent Available topic could not be built from TopicPrefix='{_configuration?.TopicPrefix}' and AgentUuid='{Agent?.Uuid}'; the broker will not receive a Last Will and Testament for this agent.");
                        }

                        // Set Client ID
                        if (!string.IsNullOrEmpty(_configuration.ClientId))
                        {
                            clientOptionsBuilder.WithClientId(_configuration.ClientId);
                        }

                        // Set TLS Certificate
                        var tlsConfigured = false;
                        if (_configuration.Tls != null)
                        {
                            var certificateResults = _configuration.Tls.GetCertificate();
                            if (certificateResults.Success && certificateResults.Certificate != null)
                            {
                                var certificateAuthorityResults = _configuration.Tls.GetCertificateAuthority();

                                var certificates = new List<X509Certificate2>();
                                if (certificateAuthorityResults.Certificate != null && _configuration.Tls.OmitCAValidation == false)
                                {
                                    certificates.Add(certificateAuthorityResults.Certificate);
                                }
                                certificates.Add(certificateResults.Certificate);

                                var tlsOptionsBuilder = new MqttClientTlsOptionsBuilder();

                                // Set Client Certificate
                                tlsOptionsBuilder.WithClientCertificates(certificates);

                                // Set VerifyClientCertificate option
                                tlsOptionsBuilder.WithAllowUntrustedCertificates(!_configuration.Tls.VerifyClientCertificate);

#if NET5_0_OR_GREATER
                                // Setup CA Certificate
                                if (certificateAuthorityResults.Certificate != null)
                                {
                                    tlsOptionsBuilder.WithCertificateValidationHandler((certContext) =>
                                    {
                                        var chain = new X509Chain();
                                        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                                        chain.ChainPolicy.RevocationFlag = X509RevocationFlag.ExcludeRoot;
                                        chain.ChainPolicy.VerificationFlags = X509VerificationFlags.NoFlag;
                                        chain.ChainPolicy.VerificationTime = DateTime.Now;
                                        chain.ChainPolicy.UrlRetrievalTimeout = new TimeSpan(0, 0, 0);
                                        chain.ChainPolicy.CustomTrustStore.Add(certificateAuthorityResults.Certificate);
                                        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;

                                        // convert provided X509Certificate to X509Certificate2
                                        var x5092 = new X509Certificate2(certContext.Certificate);

                                        return chain.Build(x5092);
                                    });
                                }
#endif

                                clientOptionsBuilder.WithTlsOptions(tlsOptionsBuilder.Build());
                                tlsConfigured = true;
                            }
                        }

                        // Add Credentials
                        if (!string.IsNullOrEmpty(_configuration.Username) && !string.IsNullOrEmpty(_configuration.Password))
                        {
                            clientOptionsBuilder.WithCredentials(_configuration.Username, _configuration.Password);
                        }

                        // Use TLS without a Client Certificate
                        if (_configuration.UseTls && !tlsConfigured)
                        {
                            var tlsOptionsBuilder = new MqttClientTlsOptionsBuilder();
                            tlsOptionsBuilder.WithSslProtocols(System.Security.Authentication.SslProtocols.Tls12);
                            clientOptionsBuilder.WithTlsOptions(tlsOptionsBuilder.Build());
                        }

                        // Build MQTT Client Options
                        var clientOptions = clientOptionsBuilder.Build();

                        await _mqttClient.ConnectAsync(clientOptions, CancellationToken.None);

                        Log(MTConnectLogLevel.Information, $"MQTT Relay Connected to External Broker ({_configuration.Server}:{_configuration.Port})");

                        // Start Document Server (if configured)
                        if (_documentServer != null) _documentServer.Start();

                        // Initialize Entity Server (if configured)
                        if (_entityServer != null)
                        {
                            // Pause live publishing while the backlog is relayed
                            await _publishQueue.Gate.WaitAsync(_stop.Token);
                            try
                            {
                                // What the broker retained before this connection is not known
                                _retainedSequences.Clear();
                                _retry.Reset();
                                Interlocked.Exchange(ref _publishTimedOut, 0);

                                if (_configuration.DurableRelay) await RelayBufferedObservations();
                            }
                            finally
                            {
                                _publishQueue.Gate.Release();
                            }

                            await PublishDevices();

                            // The publish worker sends these, once any backlog has been relayed
                            Interlocked.Exchange(ref _currentPending, 1);
                            _publishQueue.Wake();

                            await PublishAssets();
                        }

                        await WaitForDisconnect(_mqttClient, _stop.Token);
                    }
                    catch (Exception exception)
                    {
                        Log(MTConnectLogLevel.Warning, $"MQTT Relay Connection Error : {exception.Message}");

                        var innerException = exception.InnerException;

                        while (innerException != null)
                        {
                            Log(MTConnectLogLevel.Warning, $"MQTT Relay Connection Error (InnerException) : {innerException.Message}");
                            innerException = innerException.InnerException;
                        }

                        Log(MTConnectLogLevel.Warning, $"MQTT Relay Connection Error (BaseException) : {exception.GetBaseException().ToString()}");
                    }
                    finally
                    {
                        if (_documentServer != null) _documentServer.Stop();
                    }

                    Log(MTConnectLogLevel.Information, $"MQTT Relay Disconnected from External Broker ({_configuration.Server}:{_configuration.Port})");

                    await Task.Delay(_configuration.ReconnectInterval, _stop.Token);
                }
                catch (TaskCanceledException) { }
                catch (Exception ex)
                {
                    // Route through WorkerLoopExceptionLogger so the
                    // operator sees an unexpected defect at the outer
                    // scope instead of having it silently swallowed.
                    WorkerLoopExceptionLogger.Log(
                        exception: ex,
                        onLog: msg => Log(MTConnectLogLevel.Warning, msg));
                }

            } while (!_stop.Token.IsCancellationRequested);
        }

        // Completes when the client disconnects or the token is cancelled (no polling)
        private static async Task WaitForDisconnect(IMqttClient client, CancellationToken cancellationToken)
        {
            var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            Func<MqttClientDisconnectedEventArgs, Task> onDisconnected = args =>
            {
                done.TrySetResult(true);
                return Task.CompletedTask;
            };

            client.DisconnectedAsync += onDisconnected;
            try
            {
                using (cancellationToken.Register(() => done.TrySetResult(false)))
                {
                    // Subscribed before checking, so a disconnect in between is not missed
                    if (client.IsConnected && !cancellationToken.IsCancellationRequested) await done.Task.ConfigureAwait(false);
                }
            }
            finally
            {
                client.DisconnectedAsync -= onDisconnected;
            }
        }

        private static IEnumerable<IObservationOutput> GetAllObservations(IStreamsResponseOutputDocument doc)
        {
            if (doc == null || doc.Streams == null) yield break;

            foreach (var deviceStream in doc.Streams)
            {
                if (deviceStream.ComponentStreams == null) continue;
                foreach (var componentStream in deviceStream.ComponentStreams)
                {
                    if (componentStream.Observations == null) continue;
                    foreach (var obs in componentStream.Observations)
                    {
                        yield return obs;
                    }
                }
            }
        }

        // Sends everything after the last-sent sequence. Returns false (and schedules a retry) when it
        // could not all be sent. The caller must hold the publish gate.
        private async Task<bool> RelayBufferedObservations()
        {
            var lastSentBefore = _lastSentSequencePersister.Read();
            var success = false;

            // Everything after the last-sent sequence is resent below, so a previous gap is covered.
            // Cleared before the range is read so that a gap opened from here on is kept.
            _sequenceTracker.ClearGap();

            try
            {
                success = await RelayBufferedObservationsCore();
            }
            catch (Exception ex)
            {
                Log(MTConnectLogLevel.Warning, $"[MQTT Relay] Buffered observation relay error : {ex.Message}");
            }

            // Batch boundary: flush so a crash before the next timer tick does not lose this progress
            FlushLastSentSequence();

            var lastSent = _lastSentSequencePersister.Read();
            if (lastSent > lastSentBefore) _retry.Progress();

            if (!success)
            {
                _sequenceTracker.MarkGap();

                if (!_stop.IsCancellationRequested)
                {
                    Log(MTConnectLogLevel.Warning, $"[MQTT Relay] Buffered observation relay stopped after Sequence {lastSent}; it will resume from there.");
                    await ScheduleRetry();
                }
            }

            return success;
        }

        private async Task<bool> RelayBufferedObservationsCore()
        {
            if (Agent is IMTConnectAgentBroker broker)
            {
                // Read in-memory: the persister was seeded from disk at
                // OnStartAfterLoad. Avoid a synchronous file read on
                // every relay attempt.
                ulong lastSent = _lastSentSequencePersister.Read();
                ulong from = Math.Max(lastSent + 1, broker.FirstSequence);
                ulong to = broker.LastSequence;

                Log(MTConnectLogLevel.Information, $"[MQTT Relay] RelayBufferedObservations: lastSent={lastSent}, broker.FirstSequence={broker.FirstSequence}, broker.LastSequence={broker.LastSequence}");

                long missed = RelayBufferDiagnostics.ComputeMissed(to, lastSent);

                if (lastSent + 1 < broker.FirstSequence)
                {
                    Log(MTConnectLogLevel.Warning, $"[MQTT Relay] Some observations could not be relayed because they were overwritten in the buffer (lastSent={lastSent}, firstAvailable={broker.FirstSequence}).");
                }
                if (missed > 0 && from <= to)
                {
                    Log(MTConnectLogLevel.Warning, $"[MQTT Relay] Network reconnected. {to - from + 1} observations will now be sent (from Sequence {from} to {to}).");
                }

                if (from <= to)
                {
                    Log(MTConnectLogLevel.Information, $"[MQTT Relay] Relaying buffered observations from Sequence {from} to {to}");

                    // Page through the backlog instead of loading it all at once, publishing each
                    // page with a bounded number of publishes in flight
                    var sentCount = 0;
                    var pageFrom = from;
                    while (pageFrom <= to)
                    {
                        if (_stop.IsCancellationRequested) return false;

                        var pageTo = Math.Min(to, pageFrom + CatchUpPageSize - 1);

                        var doc = broker.GetDeviceStreamsResponseDocument(pageFrom, pageTo);
                        var items = new List<RelayItem>();
                        foreach (var obs in GetAllObservations(doc).OrderBy(o => o.Sequence))
                        {
                            items.Add(new RelayItem
                            {
                                Source = RelayItemSource.Buffered,
                                Observation = CloneAsObservation(obs),
                                Sequence = obs.Sequence,
                                Retain = _configuration.DurableRelayRetain
                            });
                        }

                        var success = await _publishQueue.PublishInOrderAsync(items, PublishRelayItem, OnRelayItemPublished, true);
                        if (!success) return false;

                        sentCount += items.Count;
                        _sequenceTracker.SetCatchUpThrough(pageTo);

                        // Advance past the page even when it held no observations
                        RecordLastSentSequence(pageTo);

                        pageFrom = pageTo + 1;
                    }

                    Log(MTConnectLogLevel.Information, $"[MQTT Relay] Buffered observation relay complete. {sentCount} missed observations sent.");
                    var lastSentSnapshot = _lastSentSequencePersister.Read();
                    var unsent = broker.LastSequence > lastSentSnapshot ? broker.LastSequence - lastSentSnapshot : 0;
                    if (unsent > 0)
                        Log(MTConnectLogLevel.Information, $"[MQTT Relay] {unsent} new observations arrived during relay and will be sent next.");
                }
                else
                {
                    Log(MTConnectLogLevel.Information, "[MQTT Relay] No buffered observations to relay.");
                }
            }

            return true;
        }

        // Wakes the publish worker for another attempt. Reconnects instead when the broker has repeatedly
        // acknowledged nothing: it may be counting the unacknowledged messages against the connection, and
        // MQTT only resends those on a new one
        private async Task ScheduleRetry()
        {
            if (!_mqttClient.IsConnected) return; // Everything is sent again after reconnecting

            var delay = _retry.Fail();
            if (delay == null) return;

            if (_retry.Failures >= RetriesBeforeReconnect && Interlocked.CompareExchange(ref _publishTimedOut, 0, 0) == 1)
            {
                Log(MTConnectLogLevel.Warning, "[MQTT Relay] The broker is not acknowledging messages; reconnecting.");
                try
                {
                    await _mqttClient.DisconnectAsync(MqttClientDisconnectOptionsReason.NormalDisconnection);
                }
                catch (Exception ex)
                {
                    Log(MTConnectLogLevel.Warning, $"MQTT Relay Disconnect Error : {ex.Message}");
                }
                return;
            }

            Log(MTConnectLogLevel.Information, $"[MQTT Relay] Retrying in {delay.Value.TotalSeconds:0.#} seconds.");

            // The margin allows for a timer that fires slightly early
            var stopToken = _stop.Token;
            _ = Task.Delay(delay.Value + TimeSpan.FromMilliseconds(50), stopToken)
                .ContinueWith(_ => _publishQueue.Wake(), stopToken, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
        }

        private void EntityClientError(object sender, Exception exception)
        {
            // Raised for each publish still waiting on the rate limit when the module stops
            if (exception is OperationCanceledException) return;

            if (exception is TimeoutException) Interlocked.Exchange(ref _publishTimedOut, 1);
            _publishErrorLog.Write($"[MQTT Relay] Publish failed : {exception.Message}");
        }

        private void EntitySendError(object sender, string topic)
        {
            _publishErrorLog.Write($"[MQTT Relay] Publish failed : the broker rejected the message to Topic ({topic})");
        }

        private static string GetLastSentSequenceFilePath(IAgentApplicationConfiguration agentConfig = null)
        {
            string baseDir = !string.IsNullOrEmpty(agentConfig?.DurableBufferPath)
                ? agentConfig.DurableBufferPath
                : DirectoryBuffer;

            if (!Path.IsPathRooted(baseDir))
            {
                baseDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, baseDir);
            }
            Directory.CreateDirectory(baseDir);
            return Path.Combine(baseDir, LastSentSequenceFileName);
        }

        // Disk read used at startup (Initialize) only. Hot-path reads
        // go through _lastSentSequencePersister.Read(); this method
        // is the single point of entry for the actual file IO.
        private ulong ReadLastSentSequenceFromDisk()
        {
            if (!_configuration.DurableRelay) return 0;
            var agentConfig = Agent?.Configuration as IAgentApplicationConfiguration;
            var path = GetLastSentSequenceFilePath(agentConfig);
            lock (_lastSentSequenceLock)
            {
                if (File.Exists(path))
                {
                    var text = File.ReadAllText(path);
                    if (ulong.TryParse(text, out var seq)) return seq;
                }
            }
            return 0;
        }

        // Records a new in-memory last-sent sequence. The actual disk
        // write happens out-of-band on the flush timer / shutdown /
        // batch boundary via FlushLastSentSequence.
        private void RecordLastSentSequence(ulong seq)
        {
            if (!_configuration.DurableRelay) return; // Default
            _lastSentSequencePersister.Update(seq);
        }

        // Writes the in-memory persister value to disk if dirty. Safe
        // to call from any thread; the inner File.WriteAllText runs
        // under _lastSentSequenceLock so a timer tick cannot race a
        // shutdown flush.
        private void FlushLastSentSequence()
        {
            if (!_configuration.DurableRelay) return;

            try
            {
                var agentConfig = Agent?.Configuration as IAgentApplicationConfiguration;
                var path = GetLastSentSequenceFilePath(agentConfig);

                _lastSentSequencePersister.TryFlush(seq =>
                {
                    lock (_lastSentSequenceLock)
                    {
                        File.WriteAllText(path, seq.ToString());
                    }
                });
            }
            catch (Exception ex)
            {
                Log(MTConnectLogLevel.Warning, $"MQTT Relay last-sent-sequence flush error : {ex.Message}");
            }
        }

        private async void ProbeReceived(IDevice device, IDevicesResponseDocument responseDocument)
        {
            // async void handler: route any unhandled fault (formatter
            // throw, message-builder failure) to the log instead of the
            // synchronization context.
            await AsyncVoidGuard.Run(
                async () => await ProbeReceivedCore(device, responseDocument),
                ex => Log(MTConnectLogLevel.Warning, $"ProbeReceived handler error : {ex.Message}"));
        }

        private async Task ProbeReceivedCore(IDevice device, IDevicesResponseDocument responseDocument)
        {
            if (_mqttClient != null && _mqttClient.IsConnected)
            {
                var x = new List<KeyValuePair<string, string>>();
                x.Add(new KeyValuePair<string, string>("indentOutput", _configuration.IndentOutput.ToString()));

                var formatResult = ResponseDocumentFormatter.Format(_configuration.DocumentFormat, responseDocument, x);
                if (formatResult.Success)
                {
                    var topic = $"{_configuration.TopicPrefix}/{MTConnectMqttDocumentServer.ProbeTopic}/{device.Uuid}";
                    if (formatResult.Content != null && formatResult.Content.Position > 0) formatResult.Content.Seek(0, SeekOrigin.Begin);

                    try
                    {
                        var messageBuilder = new MqttApplicationMessageBuilder();
                        messageBuilder.WithRetainFlag(true);
                        messageBuilder.WithTopic(topic);
                        messageBuilder.WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce);
                        messageBuilder.WithPayload(formatResult.Content);
                        var message = messageBuilder.Build();

                        var publishResult = await _publisher.PublishAsync(_mqttClient, message, _stop.Token);
                        if (publishResult.IsSuccess)
                        {
                            Log(MTConnectLogLevel.Debug, $"Probe : Published to Topic ({topic})");
                        }
                        else
                        {
                            Log(MTConnectLogLevel.Warning, $"Probe : Error Publishing to Topic ({topic}) : {publishResult.ReasonCode} : {publishResult.ReasonString}");
                        }
                    }
                    catch (Exception ex)
                    {
                        Log(MTConnectLogLevel.Warning, $"Probe : Error Publishing to Topic ({topic}) : {ex.Message}");
                    }


                    // Write Available (for Agent Device)
                    if (device.Type == Devices.Agent.TypeId)
                    {
                        await PublishAgentAvailability(true);
                    }
                }
            }
        }

        private async Task PublishAgentAvailability(bool available)
        {
            var availableTopic = GetAgentAvailableTopic();
            if (string.IsNullOrEmpty(availableTopic))
            {
                // AvailabilityTopic.Build rejected the input
                // (null / empty / wildcard-segment TopicPrefix
                // or AgentUuid). Skip the availability publish
                // because passing null into WithTopic raises in
                // MQTTnet's MessageBuilder.Build(), and a
                // partially-correct topic risks publishing under
                // the {TopicPrefix}/Probe/# wildcard the fix
                // exists to keep JSON-pure.
                Log(MTConnectLogLevel.Warning, $"Agent Available : Skipped because availability topic could not be built from TopicPrefix='{_configuration?.TopicPrefix}' and AgentUuid='{Agent?.Uuid}'.");
            }
            else
            {
                byte[] availablePayload;
                if (available) availablePayload = System.Text.Encoding.UTF8.GetBytes(Availability.AVAILABLE.ToString());
                else availablePayload = System.Text.Encoding.UTF8.GetBytes(Availability.UNAVAILABLE.ToString());

                try
                {
                    var messageBuilder = new MqttApplicationMessageBuilder();
                    messageBuilder.WithRetainFlag(true);
                    messageBuilder.WithTopic(availableTopic);
                    messageBuilder.WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce);
#if NET5_0_OR_GREATER
                    messageBuilder.WithPayloadSegment(availablePayload);
#else
                                messageBuilder.WithPayload(availablePayload);
#endif
                    var message = messageBuilder.Build();

                    var publishResult = await _publisher.PublishAsync(_mqttClient, message);
                    if (publishResult.IsSuccess)
                    {
                        Log(MTConnectLogLevel.Debug, $"Agent Available : Published to Topic ({availableTopic})");
                    }
                    else
                    {
                        Log(MTConnectLogLevel.Warning, $"Agent Available : Error Publishing to Topic ({availableTopic}) : {publishResult.ReasonCode} : {publishResult.ReasonString}");
                    }
                }
                catch (Exception ex)
                {
                    Log(MTConnectLogLevel.Warning, $"Agent Available : Error Publishing to Topic ({availableTopic}) : {ex.Message}");
                }
            }
        }

        private async void CurrentReceived(IDevice device, IStreamsResponseOutputDocument responseDocument)
        {
            // async void handler: route any unhandled fault to the log
            // instead of the synchronization context.
            await AsyncVoidGuard.Run(
                async () => await CurrentReceivedCore(device, responseDocument),
                ex => Log(MTConnectLogLevel.Warning, $"CurrentReceived handler error : {ex.Message}"));
        }

        private async Task CurrentReceivedCore(IDevice device, IStreamsResponseOutputDocument responseDocument)
        {
            if (_mqttClient != null && _mqttClient.IsConnected)
            {
                var x = new List<KeyValuePair<string, string>>();
                x.Add(new KeyValuePair<string, string>("indentOutput", _configuration.IndentOutput.ToString()));

                var formatResult = ResponseDocumentFormatter.Format(_configuration.DocumentFormat, ref responseDocument, x);
                if (formatResult.Success)
                {
                    var topic = $"{_configuration.TopicPrefix}/{MTConnectMqttDocumentServer.CurrentTopic}/{device.Uuid}";
                    if (formatResult.Content != null && formatResult.Content.Position > 0) formatResult.Content.Seek(0, SeekOrigin.Begin);

                    var messageBuilder = new MqttApplicationMessageBuilder();
                    //messageBuilder.WithRetainFlag(true);
                    messageBuilder.WithTopic(topic);
                    messageBuilder.WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce);
                    messageBuilder.WithPayload(formatResult.Content);
                    var message = messageBuilder.Build();

                    try
                    {
                        var publishResult = await _publisher.PublishAsync(_mqttClient, message, _stop.Token);
                        if (publishResult.IsSuccess)
                        {
                            Log(MTConnectLogLevel.Debug, $"Current : Published to Topic ({topic})");
                        }
                        else
                        {
                            Log(MTConnectLogLevel.Warning, $"Current : Error Publishing to Topic ({topic}) : {publishResult.ReasonCode} : {publishResult.ReasonString}");
                        }
                    }
                    catch (Exception ex)
                    {
                        Log(MTConnectLogLevel.Warning, $"Current : Error Publishing to Topic ({topic}) : {ex.Message}");
                    }
                }
            }
        }

        private async void SampleReceived(IDevice device, IStreamsResponseOutputDocument responseDocument)
        {
            // async void handler: route any unhandled fault to the log
            // instead of the synchronization context.
            await AsyncVoidGuard.Run(
                async () => await SampleReceivedCore(device, responseDocument),
                ex => Log(MTConnectLogLevel.Warning, $"SampleReceived handler error : {ex.Message}"));
        }

        private async Task SampleReceivedCore(IDevice device, IStreamsResponseOutputDocument responseDocument)
        {
            if (_mqttClient != null && _mqttClient.IsConnected)
            {
                var x = new List<KeyValuePair<string, string>>();
                x.Add(new KeyValuePair<string, string>("indentOutput", _configuration.IndentOutput.ToString()));

                var formatResult = ResponseDocumentFormatter.Format(_configuration.DocumentFormat, ref responseDocument, x);
                if (formatResult.Success)
                {
                    var topic = $"{_configuration.TopicPrefix}/{MTConnectMqttDocumentServer.SampleTopic}/{device.Uuid}";
                    if (formatResult.Content != null && formatResult.Content.Position > 0) formatResult.Content.Seek(0, SeekOrigin.Begin);

                    var messageBuilder = new MqttApplicationMessageBuilder();
                    //messageBuilder.WithRetainFlag(true);
                    messageBuilder.WithTopic(topic);
                    messageBuilder.WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce);
                    messageBuilder.WithPayload(formatResult.Content);
                    var message = messageBuilder.Build();

                    try
                    {
                        var publishResult = await _publisher.PublishAsync(_mqttClient, message, _stop.Token);
                        if (publishResult.IsSuccess)
                        {
                            Log(MTConnectLogLevel.Debug, $"Sample : Published to Topic ({topic})");
                        }
                        else
                        {
                            Log(MTConnectLogLevel.Warning, $"Sample : Error Publishing to Topic ({topic}) : {publishResult.ReasonCode} : {publishResult.ReasonString}");
                        }
                    }
                    catch (Exception ex)
                    {
                        Log(MTConnectLogLevel.Warning, $"Sample : Error Publishing to Topic ({topic}) : {ex.Message}");
                    }
                }
            }
        }

        private async void AssetReceived(IDevice device, IAssetsResponseDocument responseDocument)
        {
            // async void handler: route any unhandled fault to the log
            // instead of the synchronization context.
            await AsyncVoidGuard.Run(
                async () => await AssetReceivedCore(device, responseDocument),
                ex => Log(MTConnectLogLevel.Warning, $"AssetReceived handler error : {ex.Message}"));
        }

        private async Task AssetReceivedCore(IDevice device, IAssetsResponseDocument responseDocument)
        {
            if (_mqttClient != null && _mqttClient.IsConnected && responseDocument != null && !responseDocument.Assets.IsNullOrEmpty())
            {
                var x = new List<KeyValuePair<string, string>>();
                x.Add(new KeyValuePair<string, string>("indentOutput", _configuration.IndentOutput.ToString()));

                foreach (var asset in responseDocument.Assets)
                {
                    var formatResult = EntityFormatter.Format(_configuration.DocumentFormat, asset, x);
                    if (formatResult.Success)
                    {
                        var topic = $"{_configuration.TopicPrefix}/{MTConnectMqttDocumentServer.AssetTopic}/{device.Uuid}/{asset.AssetId}";
                        if (formatResult.Content != null && formatResult.Content.Position > 0) formatResult.Content.Seek(0, SeekOrigin.Begin);

                        var messageBuilder = new MqttApplicationMessageBuilder();
                        messageBuilder.WithRetainFlag(true);
                        messageBuilder.WithTopic(topic);
                        messageBuilder.WithQualityOfServiceLevel(MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce);
                        messageBuilder.WithPayload(formatResult.Content);
                        var message = messageBuilder.Build();

                        try
                        {
                            var publishResult = await _publisher.PublishAsync(_mqttClient, message, _stop.Token);
                            if (publishResult.IsSuccess)
                            {
                                Log(MTConnectLogLevel.Debug, $"Asset : Published to Topic ({topic})");
                            }
                            else
                            {
                                Log(MTConnectLogLevel.Warning, $"Asset : Error Publishing to Topic ({topic}) : {publishResult.ReasonCode} : {publishResult.ReasonString}");
                            }
                        }
                        catch (Exception ex)
                        {
                            Log(MTConnectLogLevel.Warning, $"Asset : Error Publishing to Topic ({topic}) : {ex.Message}");
                        }
                    }
                }
            }
        }


        private async Task PublishDevices()
        {
            if (_entityServer != null)
            {
                var devices = Agent.GetDevices();
                if (!devices.IsNullOrEmpty())
                {
                    foreach (var device in devices)
                    {
                        await _entityServer.PublishDevice(_mqttClient, device);
                    }
                }
            }
        }

        // Queued behind the live observations, so these are sent in order with them and one that a newer
        // observation has already replaced is skipped
        private void EnqueueCurrentObservations()
        {
            var observations = Agent.GetCurrentObservations();
            if (observations.IsNullOrEmpty()) return;

            // DataItem IDs are only unique within a Device
            foreach (var deviceObservations in observations.GroupBy(o => o.DeviceUuid))
            {
                foreach (var group in ObservationGrouper.GroupByDataItem(deviceObservations))
                {
                    var groupObservations = group.Select(o => (IObservation)CloneAsObservation(o)).ToList();
                    if (groupObservations.Count == 0) continue;

                    var item = new RelayItem { Source = RelayItemSource.Current };

                    if (groupObservations[0].Category == DataItemCategory.CONDITION)
                    {
                        // Conditions have multiple observations
                        item.Conditions = groupObservations;
                        item.Sequence = groupObservations.Max(o => o.Sequence);
                    }
                    else
                    {
                        item.Observation = groupObservations[0];
                        item.Sequence = item.Observation.Sequence;
                    }

                    if (!_publishQueue.TryEnqueue(item))
                    {
                        // Sent once the queue has been drained
                        Interlocked.Exchange(ref _currentPending, 1);
                        return;
                    }
                }
            }
        }

        private static Observation CloneAsObservation(IObservationOutput source)
        {
            var x = new Observation();
            x.DeviceUuid = source.DeviceUuid;
            x.DataItemId = source.DataItemId;
            x.DataItem = source.DataItem;
            x.Name = source.Name;
            x.Category = source.Category;
            x.Type = source.Type;
            x.SubType = source.SubType;
            x.Representation = source.Representation;
            x.CompositionId = source.CompositionId;
            x.InstanceId = source.InstanceId;
            x.Sequence = source.Sequence;
            x.Timestamp = source.Timestamp;
            x.AddValues(source.Values);
            return x;
        }

        private async Task PublishAssets()
        {
            if (_entityServer != null)
            {
                var assets = Agent.GetAssets();
                if (!assets.IsNullOrEmpty())
                {
                    foreach (var asset in assets)
                    {
                        if (!_mqttClient.IsConnected || _stop.IsCancellationRequested) return;
                        await _entityServer.PublishAsset(_mqttClient, asset);
                    }
                }
            }
        }


        private async void AgentDeviceAdded(object sender, IDevice device)
        {
            // async void handlers must not throw; route any fault to
            // the log instead of the synchronization context.
            await AsyncVoidGuard.Run(
                async () =>
                {
                    if (_entityServer != null) await _entityServer.PublishDevice(_mqttClient, device);
                },
                ex => Log(MTConnectLogLevel.Warning, $"AgentDeviceAdded handler error : {ex.Message}"));
        }

        private void AgentObservationAdded(object sender, IObservation observation)
        {
            // Event handlers only enqueue: formatting and publishing happen on the publish worker so
            // the agent's AddObservation path is never blocked by MQTT and publishes stay ordered
            try
            {
                if (_entityServer == null || observation == null) return;
                if (_stop != null && _stop.IsCancellationRequested) return;

                if (_configuration.DurableRelay) Interlocked.Increment(ref _totalIncomingObservations);

                var item = new RelayItem { Sequence = observation.Sequence };

                if (observation.Category == DataItemCategory.CONDITION)
                {
                    // Snapshot the active condition set now (it reflects this observation)
                    var conditionObservations = Agent.GetCurrentObservations(observation.DeviceUuid, observation.DataItemId);
                    if (conditionObservations.IsNullOrEmpty()) return;

                    item.Conditions = new List<IObservation>();
                    foreach (var conditionObservation in conditionObservations)
                    {
                        item.Conditions.Add(CloneAsObservation(conditionObservation));
                        if (conditionObservation.Sequence > item.Sequence) item.Sequence = conditionObservation.Sequence;
                    }
                }
                else
                {
                    item.Observation = observation;
                }

                if (_publishQueue.TryEnqueue(item))
                {
                    Interlocked.Exchange(ref _overflowLogged, 0);
                }
                else
                {
                    // Under DurableRelay the gap is resent from the agent buffer by the next catch-up
                    if (_configuration.DurableRelay) _sequenceTracker.MarkGap();

                    if (Interlocked.Exchange(ref _overflowLogged, 1) == 0)
                    {
                        Log(MTConnectLogLevel.Warning, $"[MQTT Relay] Publish queue is full ({PublishQueueCapacity}); observations are being dropped" + (_configuration.DurableRelay ? " and will be resent from the buffer." : "."));
                    }
                }
            }
            catch (Exception ex)
            {
                Log(MTConnectLogLevel.Warning, $"AgentObservationAdded handler error : {ex.Message}");
            }
        }

        private async Task<bool> PublishRelayItem(RelayItem item)
        {
            Interlocked.Increment(ref _handlerActiveCount);

            var observation = item.Conditions != null ? item.Conditions[0] : item.Observation;
            item.Key = $"{observation.DataItem?.Device?.Uuid ?? observation.DeviceUuid}:{observation.DataItemId}";

            if (IsNotNeeded(item))
            {
                item.Skipped = true;
                return true;
            }

            var message = CreateMessage(item, out var unformattable);
            if (message == null)
            {
                // Retrying would fail the same way and hold up everything behind it
                if (unformattable) return true;
                return false;
            }

            // Recorded before sending, so an older value is never sent after this one
            if (item.Retain)
            {
                // A buffered Condition replaces the retained set of active Conditions with a single one,
                // so the current set has to be sent again
                if (item.Source == RelayItemSource.Buffered && observation.Category == DataItemCategory.CONDITION) _retainedSequences.TryRemove(item.Key, out _);
                else _retainedSequences[item.Key] = item.Sequence;
            }

            var result = await _entityServer.PublishMessage(_mqttClient, message, _stop.Token);
            return result != null && result.IsSuccess;
        }

        private bool IsNotNeeded(RelayItem item)
        {
            switch (item.Source)
            {
                // Already replaced by, or the same as, what was sent during this connection
                case RelayItemSource.Current:
                    return _retainedSequences.TryGetValue(item.Key, out var retained) && retained >= item.Sequence;

                // Already delivered by this session's catch-up, or will be sent by the next one
                case RelayItemSource.Live:
                    return _configuration.DurableRelay && (_sequenceTracker.IsDelivered(item.Sequence) || _sequenceTracker.HasGap);

                default: return false;
            }
        }

        private MqttApplicationMessage CreateMessage(RelayItem item, out bool unformattable)
        {
            MqttApplicationMessage message = null;
            var reason = $"it could not be formatted as \"{_configuration.DocumentFormat}\"";

            try
            {
                message = item.Conditions != null
                    ? _entityServer.CreateMessage(item.Conditions, item.Retain)
                    : _entityServer.CreateMessage(item.Observation, item.Retain);
            }
            catch (Exception ex)
            {
                reason = ex.Message;
            }

            unformattable = false;
            if (message == null)
            {
                if (EntityFormatter.IsSupported(_configuration.DocumentFormat))
                {
                    unformattable = true;
                    if (_unformattable.TryAdd(item.Key, true))
                    {
                        Log(MTConnectLogLevel.Warning, $"[MQTT Relay] Observation skipped for DataItem ({item.Key}) at Sequence {item.Sequence} : {reason}. Later ones for this DataItem are not logged.");
                    }
                }
                else
                {
                    // Nothing can be sent until the configuration is corrected, so nothing is skipped
                    _publishErrorLog.Write($"[MQTT Relay] Configuration Error : documentFormat \"{_configuration.DocumentFormat}\" is not supported");
                }
            }

            return message;
        }

        // Called in enqueue order for every published item
        private void OnRelayItemPublished(RelayItem item, bool success)
        {
            Interlocked.Decrement(ref _handlerActiveCount);

            if (success)
            {
                if (!item.Skipped) Interlocked.Exchange(ref _publishTimedOut, 0);
            }
            else if (item.Retain)
            {
                // Forget the sequence, unless a newer observation has been sent since
                ((ICollection<KeyValuePair<string, ulong>>)_retainedSequences).Remove(new KeyValuePair<string, ulong>(item.Key, item.Sequence));
            }

            if (item.Source == RelayItemSource.Current)
            {
                if (!success)
                {
                    Interlocked.Exchange(ref _currentPending, 1);
                    _ = ScheduleRetry();
                }
                else if (!item.Skipped)
                {
                    _retry.Progress();
                }
                return;
            }

            if (!_configuration.DurableRelay) return;

            if (_sequenceTracker.Completed(success, item.Skipped))
            {
                RecordLastSentSequence(item.Sequence);
            }
        }

        // Runs (holding the publish gate) whenever the publish queue is drained
        private async Task OnPublishQueueIdle()
        {
            if (!_mqttClient.IsConnected || _stop.IsCancellationRequested || !_retry.IsDue) return;

            if (_configuration.DurableRelay && _sequenceTracker.HasGap)
            {
                if (!await RelayBufferedObservations()) return;

                // Restores what those observations did not retain. Values that are already retained are skipped
                Interlocked.Exchange(ref _currentPending, 1);
            }

            if (Interlocked.Exchange(ref _currentPending, 0) == 1)
            {
                try
                {
                    EnqueueCurrentObservations();
                }
                catch (Exception ex)
                {
                    Log(MTConnectLogLevel.Warning, $"[MQTT Relay] Current observation relay error : {ex.Message}");
                }
            }
        }

        private async void AgentAssetAdded(object sender, IAsset asset)
        {
            // async void handlers must not throw; route any fault to
            // the log instead of the synchronization context.
            await AsyncVoidGuard.Run(
                async () =>
                {
                    if (_entityServer != null) await _entityServer.PublishAsset(_mqttClient, asset);
                },
                ex => Log(MTConnectLogLevel.Warning, $"AgentAssetAdded handler error : {ex.Message}"));
        }


        private string GetAgentAvailableTopic()
        {
            if (Agent == null || _configuration == null) return null;

            return AvailabilityTopic.Build(_configuration.TopicPrefix, Agent.Uuid);
        }
    }
}
