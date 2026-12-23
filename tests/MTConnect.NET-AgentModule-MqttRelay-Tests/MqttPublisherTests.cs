// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Protocol;
using MTConnect.Mqtt;
using NUnit.Framework;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MTConnect.Tests.AgentModule.MqttRelay
{
    /// <summary>Pins the timeout, rate limit and ordering of <see cref="MqttPublisher"/>.</summary>
    [TestFixture]
    public class MqttPublisherTests
    {
        private ThrottlingBroker _broker;
        private IMqttClient _client;

        /// <summary>Connects a client to a broker.</summary>
        [SetUp]
        public async Task SetUp()
        {
            _broker = new ThrottlingBroker();
            _client = new MqttFactory().CreateMqttClient();
            await _client.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", _broker.Port).Build());
        }

        /// <summary>Closes the client and broker.</summary>
        [TearDown]
        public void TearDown()
        {
            _client.Dispose();
            _broker.Dispose();
        }

        private static MqttApplicationMessage Message(string payload) => new MqttApplicationMessageBuilder()
            .WithTopic("t").WithPayload(payload).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build();

        /// <summary>Pins the behaviour expressed by the test name: an unacknowledged publish times out and the connection stays open.</summary>
        [Test]
        public async Task Times_out_and_stays_connected_when_the_acknowledgement_is_late()
        {
            _broker.PubackDelay = TimeSpan.FromMilliseconds(500);
            var publisher = new MqttPublisher(TimeSpan.FromMilliseconds(100));

            Assert.ThrowsAsync<TimeoutException>(() => publisher.PublishAsync(_client, Message("1")));

            await Task.Delay(800);
            _broker.PubackDelay = TimeSpan.Zero;
            var result = await publisher.PublishAsync(_client, Message("2"));

            Assert.That(result.IsSuccess, Is.True);
            Assert.That(_client.IsConnected, Is.True);
        }

        /// <summary>Pins the behaviour expressed by the test name: concurrent publishes are paced and sent in call order.</summary>
        [TestCase(50, 50)]
        [TestCase(500, 500)]
        public async Task Paces_concurrent_publishes_in_order(int rate, int count)
        {
            var publisher = new MqttPublisher(TimeSpan.FromSeconds(5), rate);
            var stopwatch = Stopwatch.StartNew();

            await Task.WhenAll(Enumerable.Range(0, count).Select(i => publisher.PublishAsync(_client, Message(i.ToString()))));

            // Allows for the 20 ms of lag that may be caught up
            Assert.That(stopwatch.Elapsed.TotalSeconds, Is.GreaterThan((double)(count - 1) / rate - 0.05));
            Assert.That(stopwatch.Elapsed.TotalSeconds, Is.LessThan(5));
            Assert.That(_broker.Received.Select(o => o.Payload), Is.EqualTo(Enumerable.Range(0, count).Select(i => i.ToString())));
        }

        /// <summary>Pins the behaviour expressed by the test name: cancelling releases a publish that is waiting for its turn.</summary>
        [Test]
        public async Task Cancelling_stops_waiting_for_the_rate_limit()
        {
            var publisher = new MqttPublisher(TimeSpan.FromSeconds(5), 1);
            using (var cancellation = new CancellationTokenSource())
            {
                await publisher.PublishAsync(_client, Message("1"));
                var waiting = publisher.PublishAsync(_client, Message("2"), cancellation.Token);
                cancellation.Cancel();

                Assert.That(async () => await waiting, Throws.InstanceOf<OperationCanceledException>());
            }

            Assert.That(_broker.Received, Has.Count.EqualTo(1));
        }
    }
}
