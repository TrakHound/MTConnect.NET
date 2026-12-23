// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using MQTTnet;
using MQTTnet.Client;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace MTConnect.Mqtt
{
    /// <summary>
    /// Publishes messages through an <see cref="IMqttClient"/> with a bounded wait for the broker's
    /// acknowledgement and an optional limit on the number of messages sent per second. Share one
    /// instance between everything that publishes on a connection so the limit covers all of it.
    /// </summary>
    public sealed class MqttPublisher
    {
        // Timers fire up to a clock tick (about 16 ms on Windows) late. A sender that is behind by no
        // more than this may catch up, otherwise rates above roughly 60 per second are not reachable
        private static readonly long MaxLag = Stopwatch.Frequency / 50;

        private readonly TimeSpan _timeout;
        private readonly long _interval;
        private readonly SemaphoreSlim _turn = new SemaphoreSlim(1, 1);
        private long _nextSend;


        /// <summary>Creates a publisher.</summary>
        /// <param name="timeout">How long to wait for a publish to complete. Zero or less waits indefinitely.</param>
        /// <param name="maxMessagesPerSecond">The most messages to send per second. Zero or less is unlimited.</param>
        public MqttPublisher(TimeSpan timeout, int maxMessagesPerSecond = 0)
        {
            _timeout = timeout;
            _interval = maxMessagesPerSecond > 0 ? Math.Max(1, Stopwatch.Frequency / maxMessagesPerSecond) : 0;
        }


        /// <summary>
        /// Publishes <paramref name="message"/>. Messages are sent in the order this method is called.
        /// </summary>
        /// <param name="client">The connected client to publish with.</param>
        /// <param name="message">The message to publish.</param>
        /// <param name="cancellationToken">
        /// Cancels waiting for the rate limit. A message that was already sent is still waited on (up to
        /// the timeout), so its acknowledgement is not lost.
        /// </param>
        /// <exception cref="TimeoutException">The publish did not complete within the timeout.</exception>
        public async Task<MqttClientPublishResult> PublishAsync(IMqttClient client, MqttApplicationMessage message, CancellationToken cancellationToken = default)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));
            if (message == null) throw new ArgumentNullException(nameof(message));

            Task<MqttClientPublishResult> publish;

            if (_interval > 0)
            {
                // The turn is held until the publish has started, which keeps messages in order
                await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    // Nothing is sent when disconnected, so the publish can fail without waiting
                    if (client.IsConnected) await WaitForNextSend(cancellationToken).ConfigureAwait(false);

                    publish = client.PublishAsync(message, CancellationToken.None);
                }
                finally
                {
                    _turn.Release();
                }
            }
            else
            {
                publish = client.PublishAsync(message, CancellationToken.None);
            }

            return await WaitForResult(publish, message.Topic).ConfigureAwait(false);
        }

        private async Task WaitForNextSend(CancellationToken cancellationToken)
        {
            var now = Stopwatch.GetTimestamp();
            var send = Math.Max(_nextSend, now - MaxLag);
            _nextSend = send + _interval;

            if (send > now)
            {
                var delay = (int)Math.Ceiling((send - now) * 1000.0 / Stopwatch.Frequency);
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }

        // The publish is abandoned on a timeout, not cancelled: MQTTnet treats an acknowledgement that
        // arrives for a cancelled publish as a protocol violation and closes the connection
        private async Task<MqttClientPublishResult> WaitForResult(Task<MqttClientPublishResult> publish, string topic)
        {
            if (_timeout > TimeSpan.Zero && !publish.IsCompleted)
            {
                using (var delayCancellation = new CancellationTokenSource())
                {
                    var first = await Task.WhenAny(publish, Task.Delay(_timeout, delayCancellation.Token)).ConfigureAwait(false);
                    if (first != publish)
                    {
                        // Observe the exception raised if the connection closes later
                        _ = publish.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

                        throw new TimeoutException($"Publish to Topic ({topic}) was not acknowledged within {_timeout.TotalMilliseconds} ms");
                    }

                    delayCancellation.Cancel();
                }
            }

            return await publish.ConfigureAwait(false);
        }
    }
}
