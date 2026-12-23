// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using MTConnect.Agents;
using MTConnect.Configurations;
using MTConnect.Devices;
using MTConnect.Devices.DataItems;
using MTConnect.Formatters;
using MTConnect.Input;
using MTConnect.Observations;
using NUnit.Framework;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace MTConnect.Tests.AgentModule.MqttRelay
{
    /// <summary>
    /// Runs the relay module against a broker that throttles publishes
    /// (https://github.com/TrakHound/MTConnect.NET/issues/279). Whatever the broker does with the
    /// excess, every observation has to be delivered and the last-sent sequence has to keep moving.
    /// </summary>
    [TestFixture]
    public class RelayThrottlingTests
    {
        private const string DeviceUuid = "relay-throttling";
        private const int DataItemCount = 60;

        private string _bufferPath;
        private MTConnectAgentBroker _agent;
        private Module _module;
        private ConcurrentQueue<string> _log;

        /// <summary>Creates an agent holding a backlog larger than any of the brokers accept at once.</summary>
        [SetUp]
        public void SetUp()
        {
            _bufferPath = Path.Combine(Path.GetTempPath(), "mtconnect-relay-" + Guid.NewGuid().ToString("N"));
            _log = new ConcurrentQueue<string>();

            _agent = new MTConnectAgentBroker(new AgentApplicationConfiguration
            {
                DefaultVersion = MTConnectVersions.Version25,
                DurableBufferPath = _bufferPath
            });
            _agent.Start();

            var device = new Device { Id = "d1", Uuid = DeviceUuid, Name = "device" };
            for (var i = 0; i < DataItemCount; i++)
            {
                device.AddDataItem(new PositionDataItem { Id = "p" + i, Category = DataItemCategory.SAMPLE, Type = PositionDataItem.TypeId, Units = "MILLIMETER" });
            }
            device.AddDataItem(new SystemDataItem { Id = "sys", Category = DataItemCategory.CONDITION, Type = SystemDataItem.TypeId });
            _agent.AddDevice(device);

            AddObservations(1);
            AddObservations(2);
        }

        /// <summary>Stops the module and agent.</summary>
        [TearDown]
        public void TearDown()
        {
            _module?.Stop();
            _module = null;
            _agent.Stop();
            _agent.Dispose();
            try { Directory.Delete(_bufferPath, true); } catch (IOException) { }
        }

        /// <summary>Pins the behaviour expressed by the test name: a broker that discards the excess does not stall the relay.</summary>
        [Test]
        public void Dropped_acknowledgements_do_not_stall_the_relay()
        {
            using (var broker = new ThrottlingBroker { Mode = ThrottleMode.DropPuback, MaxPerSecond = 50 })
            {
                Start(broker);

                WaitUntilRelayed();
                AddObservations(3);
                WaitUntilRelayed();

                Assert.That(broker.Throttled, Is.GreaterThan(0), "The broker was expected to throttle.");
                AssertEveryValueReceived(broker, 1, 2, 3);
                Assert.That(_log, Has.Some.Contains("was not acknowledged"));
            }
        }

        /// <summary>Pins the behaviour expressed by the test name: a connection that stops acknowledging for good is replaced.</summary>
        [Test]
        public void Reconnects_when_the_connection_stops_acknowledging()
        {
            using (var broker = new ThrottlingBroker { Mode = ThrottleMode.DropPuback, MaxPerConnection = 100 })
            {
                Start(broker);

                WaitUntilRelayed();

                Assert.That(broker.Connections, Is.GreaterThan(1));
                AssertEveryValueReceived(broker, 1, 2);
            }
        }

        /// <summary>Pins the behaviour expressed by the test name: the rate limit keeps the relay under the broker's limit.</summary>
        [Test]
        public void Rate_limit_avoids_the_throttle()
        {
            using (var broker = new ThrottlingBroker { Mode = ThrottleMode.Disconnect, MaxPerSecond = 50 })
            {
                Start(broker, c => c.MaxMessagesPerSecond = 40);

                WaitUntilRelayed();
                AddObservations(3);
                WaitUntilRelayed();

                Assert.That(broker.Throttled, Is.EqualTo(0));
                Assert.That(broker.Connections, Is.EqualTo(1));
                AssertEveryValueReceived(broker, 1, 2, 3);
            }
        }

        /// <summary>Pins the behaviour expressed by the test name: an acknowledgement after the timeout does not close the connection.</summary>
        [Test]
        public void Late_acknowledgements_do_not_close_the_connection()
        {
            // The first acknowledgement arrives after its publish has timed out
            using (var broker = new ThrottlingBroker { PubackDelay = TimeSpan.FromMilliseconds(600) })
            {
                Start(broker, c => c.MaxInFlight = 1);

                WaitUntil(() => _log.Any(o => o.Contains("was not acknowledged")), "a timeout");
                broker.PubackDelay = TimeSpan.Zero;
                WaitUntilRelayed();

                Assert.That(broker.Connections, Is.EqualTo(1));
            }
        }

        /// <summary>Pins the behaviour expressed by the test name: replayed observations are not retained and current values are, once each.</summary>
        [Test]
        public void Replay_without_retain_retains_only_current_values()
        {
            using (var broker = new ThrottlingBroker())
            {
                Start(broker, c => c.DurableRelayRetain = false);

                WaitUntilRelayed();
                WaitUntil(() => Values(broker, "p59").Any(o => o.Retain), "the current values");

                AssertEveryValueReceived(broker, 1, 2);
                for (var i = 0; i < DataItemCount; i++)
                {
                    var retained = Values(broker, "p" + i).Where(o => o.Retain).ToList();
                    Assert.That(retained, Has.Count.EqualTo(1), "p" + i);
                    Assert.That(retained[0].Payload, Does.Contain(Value(2, i)));
                }
            }
        }

        /// <summary>Pins the behaviour expressed by the test name: current values that the replay already retained are not sent twice.</summary>
        [Test]
        public void Current_values_already_retained_are_not_sent_again()
        {
            using (var broker = new ThrottlingBroker())
            {
                Start(broker);

                // Buffered Conditions are sent one at a time, so the current set is always sent afterwards
                WaitUntilRelayed();
                WaitUntil(() => Values(broker, "sys").Count > ConditionCount(), "the current conditions");

                for (var i = 0; i < DataItemCount; i++)
                {
                    Assert.That(Values(broker, "p" + i).Count(o => o.Payload.Contains(Value(2, i))), Is.EqualTo(1), "p" + i);
                }
                Assert.That(Values(broker, "sys").Last().Payload, Does.Contain("first").And.Contain("second"));
            }
        }

        /// <summary>Pins the behaviour expressed by the test name: without durable relay the current values are sent, paced.</summary>
        [Test]
        public void Current_values_are_sent_without_durable_relay()
        {
            using (var broker = new ThrottlingBroker { Mode = ThrottleMode.Disconnect, MaxPerSecond = 50 })
            {
                Start(broker, c =>
                {
                    c.DurableRelay = false;
                    c.MaxMessagesPerSecond = 40;
                });

                WaitUntil(() => Enumerable.Range(0, DataItemCount).All(i => Values(broker, "p" + i).Any(o => o.Payload.Contains(Value(2, i)))), "the current values");
                Assert.That(broker.Throttled, Is.EqualTo(0));
            }
        }

        /// <summary>Pins the behaviour expressed by the test name: an observation that cannot be formatted is skipped and logged.</summary>
        [Test]
        public void Unformattable_observation_does_not_block_the_relay()
        {
            using (var broker = new ThrottlingBroker())
            {
                Start(broker, c => c.DocumentFormat = PartialFormatter.FormatId);

                WaitUntilRelayed();

                Assert.That(Values(broker, "p7"), Is.Empty);
                Assert.That(Values(broker, "p8"), Is.Not.Empty);
                Assert.That(_log.Count(o => o.Contains("Observation skipped") && o.Contains(":p7)")), Is.EqualTo(1));
            }
        }

        /// <summary>Pins the behaviour expressed by the test name: an unknown document format does not discard the backlog.</summary>
        [Test]
        public void Unsupported_format_keeps_the_backlog()
        {
            using (var broker = new ThrottlingBroker())
            {
                Start(broker, c => c.DocumentFormat = "not-a-format");

                WaitUntil(() => _log.Any(o => o.Contains("not-a-format\" is not supported")), "the configuration error");
                Thread.Sleep(1500);
                Assert.That(LastSent(), Is.EqualTo(0));
            }
        }


        private void Start(ThrottlingBroker broker, Action<MqttRelayModuleConfiguration> configure = null)
        {
            var configuration = new MqttRelayModuleConfiguration
            {
                Server = "127.0.0.1",
                Port = broker.Port,
                Qos = 1,
                Timeout = 300,
                ReconnectInterval = 200,
                TopicStructure = MqttTopicStructure.Entity,
                DocumentFormat = "JSON",
                DurableRelay = true
            };
            configure?.Invoke(configuration);

            _module = new Module(_agent, configuration);
            _module.LogReceived += (sender, level, message, id) => _log.Enqueue(message);
            _module.StartAfterLoad(true);
        }

        private static string Value(int round, int i) => (7000000 + round * 1000 + i).ToString();

        private void AddObservations(int round)
        {
            for (var i = 0; i < DataItemCount; i++) _agent.AddObservation(DeviceUuid, "p" + i, ValueKeys.Result, Value(round, i));

            if (round < 3)
            {
                var condition = new ConditionFaultStateObservationInput("sys", ConditionLevel.FAULT) { DeviceKey = DeviceUuid, ConditionId = "c" + round, Message = round == 1 ? "first" : "second" };
                _agent.AddObservation(condition);
            }
        }

        private int ConditionCount() => (int)_agent.GetDeviceStreamsResponseDocument(1, _agent.LastSequence).Streams
            .SelectMany(o => o.ComponentStreams).SelectMany(o => o.Observations).Count(o => o.DataItemId == "sys");

        private static List<ReceivedPublish> Values(ThrottlingBroker broker, string dataItemId) =>
            broker.Received.Where(o => o.Topic.EndsWith($"{DeviceUuid}/Observations/{dataItemId}")).ToList();

        private static void AssertEveryValueReceived(ThrottlingBroker broker, params int[] rounds)
        {
            for (var i = 0; i < DataItemCount; i++)
            {
                var values = Values(broker, "p" + i);
                foreach (var round in rounds) Assert.That(values.Any(o => o.Payload.Contains(Value(round, i))), Is.True, $"p{i} = {Value(round, i)} was not received.");
                Assert.That(values.Last().Payload, Does.Contain(Value(rounds.Last(), i)), "The last value sent has to be the newest.");
            }
        }

        private ulong LastSent()
        {
            var path = Path.Combine(_bufferPath, "mqttrelay_last_sent.seq");
            try
            {
                return File.Exists(path) && ulong.TryParse(File.ReadAllText(path), out var sequence) ? sequence : 0;
            }
            catch (IOException) { return 0; } // Being written
        }

        private void WaitUntilRelayed() => WaitUntil(() => LastSent() == _agent.LastSequence, "every observation to be relayed");

        private void WaitUntil(Func<bool> condition, string what)
        {
            var stopwatch = Stopwatch.StartNew();
            while (!condition())
            {
                if (stopwatch.Elapsed > TimeSpan.FromSeconds(45))
                {
                    Assert.Fail($"Timed out waiting for {what}. LastSent={LastSent()}, LastSequence={_agent.LastSequence}{Environment.NewLine}{string.Join(Environment.NewLine, _log)}");
                }
                Thread.Sleep(20);
            }
        }
    }

    /// <summary>An entity formatter that cannot format the observations of one DataItem.</summary>
    public sealed class PartialFormatter : JsonEntityFormatter, IEntityFormatter
    {
        /// <summary>The identifier of the format.</summary>
        public const string FormatId = "relay-test-partial";

        /// <inheritdoc />
        public new string Id => FormatId;

        /// <inheritdoc />
        public new FormatWriteResult Format(IObservation observation, IEnumerable<KeyValuePair<string, string>> options = null) =>
            observation.DataItemId == "p7" ? FormatWriteResult.Error() : base.Format(observation, options);
    }
}
