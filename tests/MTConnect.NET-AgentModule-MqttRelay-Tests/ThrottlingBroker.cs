// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace MTConnect.Tests.AgentModule.MqttRelay
{
    /// <summary>What <see cref="ThrottlingBroker"/> does with a publish over its limit.</summary>
    internal enum ThrottleMode
    {
        /// <summary>Discards it without acknowledging it.</summary>
        DropPuback,

        /// <summary>Closes the connection.</summary>
        Disconnect
    }

    /// <summary>A publish that <see cref="ThrottlingBroker"/> accepted.</summary>
    internal sealed class ReceivedPublish
    {
        /// <summary>The topic it was published to.</summary>
        public string Topic;

        /// <summary>The payload as text.</summary>
        public string Payload;

        /// <summary>Whether the retain flag was set.</summary>
        public bool Retain;
    }

    /// <summary>
    /// A minimal MQTT 3.1.1 broker that limits inbound publishes the way AWS IoT Core does. It
    /// implements only what a publish-only client uses.
    /// </summary>
    internal sealed class ThrottlingBroker : IDisposable
    {
        private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
        private readonly object _lock = new object();
        private readonly List<ReceivedPublish> _received = new List<ReceivedPublish>();
        private readonly List<TcpClient> _clients = new List<TcpClient>();
        private bool _disposed;

        /// <summary>What happens to a publish over a limit.</summary>
        public ThrottleMode Mode { get; set; }

        /// <summary>Publishes accepted in each one second window. 0 = Unlimited.</summary>
        public int MaxPerSecond { get; set; }

        /// <summary>Publishes accepted during each connection. 0 = Unlimited.</summary>
        public int MaxPerConnection { get; set; }

        /// <summary>How long to wait before acknowledging a publish.</summary>
        public TimeSpan PubackDelay { get; set; }

        /// <summary>The port the broker listens on.</summary>
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        /// <summary>Number of connections accepted so far.</summary>
        public int Connections { get { lock (_lock) return _clients.Count; } }

        /// <summary>Number of publishes that were over a limit.</summary>
        public int Throttled { get; private set; }

        /// <summary>The publishes accepted so far, in order.</summary>
        public List<ReceivedPublish> Received { get { lock (_lock) return _received.ToList(); } }

        /// <summary>Starts listening on a free port.</summary>
        public ThrottlingBroker()
        {
            _listener.Start();
            _ = Task.Run(Accept);
        }

        /// <summary>Stops listening and closes every connection.</summary>
        public void Dispose()
        {
            _disposed = true;
            _listener.Stop();
            lock (_lock) foreach (var client in _clients) client.Close();
        }

        private async Task Accept()
        {
            while (!_disposed)
            {
                try
                {
                    var client = await _listener.AcceptTcpClientAsync();
                    lock (_lock) _clients.Add(client);
                    _ = Task.Run(() => Serve(client));
                }
                catch (Exception) when (_disposed) { }
            }
        }

        private async Task Serve(TcpClient client)
        {
            var stream = client.GetStream();
            var window = Stopwatch.StartNew();
            var inWindow = 0;
            var inConnection = 0;

            try
            {
                while (true)
                {
                    var header = await Read(stream, 1);
                    var length = 0;
                    for (var shift = 0; ; shift += 7)
                    {
                        var digit = (await Read(stream, 1))[0];
                        length |= (digit & 127) << shift;
                        if ((digit & 128) == 0) break;
                    }
                    var body = await Read(stream, length);

                    switch (header[0] >> 4)
                    {
                        case 1: await Write(stream, 0x20, 2, 0, 0); break; // CONNECT
                        case 12: await Write(stream, 0xD0, 0); break; // PINGREQ
                        case 14: client.Close(); return; // DISCONNECT

                        case 3: // PUBLISH
                            if (window.ElapsedMilliseconds >= 1000)
                            {
                                window.Restart();
                                inWindow = 0;
                            }
                            inWindow++;
                            inConnection++;

                            if ((MaxPerSecond > 0 && inWindow > MaxPerSecond) || (MaxPerConnection > 0 && inConnection > MaxPerConnection))
                            {
                                Throttled++;
                                if (Mode == ThrottleMode.DropPuback) break;
                                client.Close();
                                return;
                            }

                            var qos = (header[0] >> 1) & 3;
                            var topicLength = (body[0] << 8) + body[1];
                            var payloadStart = 2 + topicLength + (qos > 0 ? 2 : 0);
                            lock (_lock)
                            {
                                _received.Add(new ReceivedPublish
                                {
                                    Topic = Encoding.UTF8.GetString(body, 2, topicLength),
                                    Payload = Encoding.UTF8.GetString(body, payloadStart, body.Length - payloadStart),
                                    Retain = (header[0] & 1) == 1
                                });
                            }

                            if (qos > 0)
                            {
                                if (PubackDelay > TimeSpan.Zero) await Task.Delay(PubackDelay);
                                await Write(stream, 0x40, 2, body[2 + topicLength], body[3 + topicLength]);
                            }
                            break;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException || ex is InvalidOperationException) { }
        }

        private static async Task<byte[]> Read(NetworkStream stream, int count)
        {
            var buffer = new byte[count];
            await stream.ReadExactlyAsync(buffer);
            return buffer;
        }

        private static async Task Write(NetworkStream stream, params byte[] packet) => await stream.WriteAsync(packet);
    }
}
