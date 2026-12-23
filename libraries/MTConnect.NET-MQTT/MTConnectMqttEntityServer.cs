// Copyright (c) 2025 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using MQTTnet;
using MQTTnet.Client;
using MQTTnet.Server;
using MTConnect.Assets;
using MTConnect.Configurations;
using MTConnect.Devices;
using MTConnect.Formatters;
using MTConnect.Mqtt;
using MTConnect.Observations;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MTConnect.Clients
{
    /// <summary>
    /// Publishes individual MTConnect entities (devices, observations, assets) over MQTT under
    /// their dedicated topics rather than as packaged response documents. Each <c>Publish*</c>
    /// method comes in two flavours: an <see cref="IMqttClient"/> overload for outbound publishes
    /// to an external broker, and an <see cref="MqttServer"/> overload that injects the message
    /// directly into an embedded broker via <see cref="InjectedMqttApplicationMessage"/>.
    /// </summary>
    public class MTConnectMqttEntityServer
    {
        private readonly IMTConnectMqttEntityServerConfiguration _configuration;

        private static readonly KeyValuePair<string, string>[] _observationFormatOptions = new[]
        {
            new KeyValuePair<string, string>("categoryOutput", "true"),
            new KeyValuePair<string, string>("instanceIdOutput", "true")
        };

        private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, string>> _observationTopics = new ConcurrentDictionary<string, ConcurrentDictionary<string, string>>();

        /// <summary>The MQTT topic prefix used for every publish (sourced from the configuration).</summary>
        public string TopicPrefix => _configuration.TopicPrefix;

        /// <summary>
        /// Sends every <see cref="IMqttClient"/> publish when set, which applies its timeout and rate limit.
        /// When null, messages are published directly and wait for the broker indefinitely.
        /// </summary>
        public MqttPublisher Publisher { get; set; }

        /// <summary>Raised after each successful publish with the topic of the message that was sent.</summary>
        public event EventHandler<string> MessageSent;

        /// <summary>Raised when a publish completes but the broker reports a non-success result; the argument is the topic that failed.</summary>
        public event EventHandler<string> SendError;

        /// <summary>Raised when an <see cref="IMqttClient"/> publish throws (transport failure, timeout) or the entity could not be formatted.</summary>
        public event EventHandler<Exception> ClientError;

        /// <summary>Raised when an <see cref="MqttServer"/> inject throws (the embedded broker rejected the message).</summary>
        public event EventHandler<Exception> ServerError;


        /// <summary>Constructs an entity server with a fresh configuration populated from the supplied loose arguments.</summary>
        /// <param name="topicPrefix">Topic prefix to use; null or empty keeps the default.</param>
        /// <param name="documentFormat">Entity serialisation format; defaults to JSON.</param>
        /// <param name="qos">MQTT Quality of Service level applied to every publish.</param>
        public MTConnectMqttEntityServer(string topicPrefix = null, string documentFormat = DocumentFormat.JSON, int qos = 0)
        {
            var configuration = new MTConnectMqttEntityServerConfiguration();
            configuration.TopicPrefix = topicPrefix;
            configuration.DocumentFormat = documentFormat;
            configuration.Qos = qos;
            _configuration = configuration;
        }

        /// <summary>Constructs an entity server from an existing configuration object; a null argument falls back to a freshly-initialised default configuration.</summary>
        /// <param name="configuration">The configuration providing topic prefix, document format, and QoS.</param>
        public MTConnectMqttEntityServer(IMTConnectMqttEntityServerConfiguration configuration)
        {
            _configuration = configuration;
            if (_configuration == null) _configuration = new MTConnectMqttEntityServerConfiguration();
        }


        /// <summary>
        /// Publishes a message created by one of the <c>CreateMessage</c> overloads. Returns the broker's
        /// result, or null when the publish failed. Raises <see cref="MessageSent"/>,
        /// <see cref="SendError"/>, or <see cref="ClientError"/> depending on the outcome.
        /// </summary>
        /// <param name="mqttClient">The client to publish with.</param>
        /// <param name="message">The message to publish.</param>
        /// <param name="cancellationToken">Cancels waiting for the rate limit of <see cref="Publisher"/>.</param>
        public async Task<MqttClientPublishResult> PublishMessage(IMqttClient mqttClient, MqttApplicationMessage message, CancellationToken cancellationToken = default)
        {
            if (mqttClient != null && mqttClient.IsConnected && message != null)
            {
                try
                {
                    var publisher = Publisher;
                    var result = publisher != null
                        ? await publisher.PublishAsync(mqttClient, message, cancellationToken)
                        : await mqttClient.PublishAsync(message);

                    if (result.IsSuccess)
                    {
                        if (MessageSent != null) MessageSent.Invoke(this, message.Topic);
                    }
                    else
                    {
                        if (SendError != null) SendError.Invoke(this, message.Topic);
                    }
                    return result;
                }
                catch (Exception ex)
                {
                    if (ClientError != null) ClientError.Invoke(this, ex);
                }
            }
            return null;
        }


        /// <summary>
        /// Publishes a single device document to <c>{TopicPrefix}/Devices/{uuid}/Device</c> via
        /// the supplied <paramref name="mqttClient"/>. The message is retained so newly
        /// connecting clients see the latest device model. Raises <see cref="MessageSent"/>,
        /// <see cref="SendError"/>, or <see cref="ClientError"/> depending on the outcome.
        /// </summary>
        public async Task PublishDevice(IMqttClient mqttClient, IDevice device)
        {
            if (mqttClient != null && mqttClient.IsConnected && device != null)
            {
                MqttApplicationMessage message = null;
                try
                {
                    message = CreateMessage(device);
                    if (message == null) throw new FormatException($"Device ({device.Uuid}) could not be formatted as \"{_configuration.DocumentFormat}\"");
                }
                catch (Exception ex)
                {
                    if (ClientError != null) ClientError.Invoke(this, ex);
                }

                if (message != null) await PublishMessage(mqttClient, message);
            }
        }

        /// <summary>
        /// Injects a single device document into an embedded <see cref="MqttServer"/> using
        /// <see cref="InjectedMqttApplicationMessage"/>, avoiding the network round-trip when the
        /// publisher hosts the broker itself. Raises <see cref="ServerError"/> on failure.
        /// </summary>
        public async Task PublishDevice(MqttServer mqttServer, IDevice device)
        {
            if (mqttServer != null && device != null)
            {
                try
                {
                    var message = CreateMessage(device);
                    var injectedMessage = new InjectedMqttApplicationMessage(message);

                    await mqttServer.InjectApplicationMessage(injectedMessage);
                }
                catch (Exception ex)
                {
                    if (ServerError != null) ServerError.Invoke(this, ex);
                }
            }
        }

        private MqttApplicationMessage CreateMessage(IDevice device)
        {
            if (device != null)
            {
                var topic = $"{_configuration.TopicPrefix}/Devices/{device.Uuid}/Device";

                var formatResult = EntityFormatter.Format(_configuration.DocumentFormat, device);
                if (formatResult.Success && formatResult.Content != null)
                {
                    if (formatResult.Content.Position > 0) formatResult.Content.Seek(0, SeekOrigin.Begin);

                    var messageBuilder = new MqttApplicationMessageBuilder();
                    messageBuilder.WithTopic(topic);
                    messageBuilder.WithPayload(formatResult.Content);
                    messageBuilder.WithRetainFlag(true);
                    messageBuilder.WithQualityOfServiceLevel(GetQualityOfService(_configuration.Qos));
                    return messageBuilder.Build();
                }
            }

            return null;
        }


        /// <summary>
        /// Publishes a single observation to
        /// <c>{TopicPrefix}/Devices/{deviceUuid}/Observations/{dataItemId}</c> via the supplied
        /// <paramref name="mqttClient"/>. Returns the broker's publish result so callers can
        /// inspect acknowledgement state when QoS &gt; 0 is in effect.
        /// </summary>
        public async Task<MqttClientPublishResult> PublishObservation(IMqttClient mqttClient, IObservation observation)
        {
            if (mqttClient != null && mqttClient.IsConnected && observation != null)
            {
                MqttApplicationMessage message = null;
                try
                {
                    message = CreateMessage(observation);
                    if (message == null) throw new FormatException($"Observation could not be formatted as \"{_configuration.DocumentFormat}\"");
                }
                catch (Exception ex)
                {
                    if (ClientError != null) ClientError.Invoke(this, ex);
                }

                if (message != null) return await PublishMessage(mqttClient, message);
            }
            return null;
        }

        /// <summary>
        /// Publishes a batch of observations that share the same DataItem (and therefore the same
        /// topic) via the supplied <paramref name="mqttClient"/>. The topic is derived from the
        /// first observation; remaining observations contribute to the serialised payload only.
        /// </summary>
        public async Task<MqttClientPublishResult> PublishObservations(IMqttClient mqttClient, IEnumerable<IObservation> observations)
        {
            if (mqttClient != null && mqttClient.IsConnected && !observations.IsNullOrEmpty())
            {
                MqttApplicationMessage message = null;
                try
                {
                    message = CreateMessage(observations);
                    if (message == null) throw new FormatException($"Observation could not be formatted as \"{_configuration.DocumentFormat}\"");
                }
                catch (Exception ex)
                {
                    if (ClientError != null) ClientError.Invoke(this, ex);
                }

                if (message != null) return await PublishMessage(mqttClient, message);
            }
            return null;
        }

        /// <summary>Injects a single observation into an embedded <see cref="MqttServer"/> without a network round-trip. Raises <see cref="ServerError"/> on failure.</summary>
        public async Task PublishObservation(MqttServer mqttServer, IObservation observation)
        {
            if (mqttServer != null && observation != null)
            {
                try
                {
                    var message = CreateMessage(observation);
                    var injectedMessage = new InjectedMqttApplicationMessage(message);

                    await mqttServer.InjectApplicationMessage(injectedMessage);
                }
                catch (Exception ex)
                {
                    if (ServerError != null) ServerError.Invoke(this, ex);
                }
            }
        }

        /// <summary>Injects a batch of observations (sharing the same DataItem topic) into an embedded <see cref="MqttServer"/>. Raises <see cref="ServerError"/> on failure.</summary>
        public async Task PublishObservations(MqttServer mqttServer, IEnumerable<IObservation> observations)
        {
            if (mqttServer != null && !observations.IsNullOrEmpty())
            {
                try
                {
                    var message = CreateMessage(observations);
                    var injectedMessage = new InjectedMqttApplicationMessage(message);

                    await mqttServer.InjectApplicationMessage(injectedMessage);
                }
                catch (Exception ex)
                {
                    if (ServerError != null) ServerError.Invoke(this, ex);
                }
            }
        }

        // Observation topics are cached per Device / DataItem instead of being rebuilt for every message
        private string GetObservationTopic(string deviceUuid, string dataItemId)
        {
            var deviceTopics = _observationTopics.GetOrAdd(deviceUuid ?? string.Empty, _ => new ConcurrentDictionary<string, string>());

            var key = dataItemId ?? string.Empty;
            if (!deviceTopics.TryGetValue(key, out var topic))
            {
                topic = $"{_configuration.TopicPrefix}/Devices/{deviceUuid}/Observations/{dataItemId}";
                deviceTopics.TryAdd(key, topic);
            }

            return topic;
        }

        // Uses the formatter's MemoryStream buffer directly when possible to avoid copying the payload
        private static void SetPayload(MqttApplicationMessageBuilder messageBuilder, Stream content)
        {
            if (content is MemoryStream memoryStream && memoryStream.TryGetBuffer(out var buffer))
            {
                messageBuilder.WithPayloadSegment(buffer);
            }
            else
            {
                if (content.Position > 0) content.Seek(0, SeekOrigin.Begin);
                messageBuilder.WithPayload(content);
            }
        }

        /// <summary>
        /// Creates the message that publishes a single observation, or returns null when it cannot be formatted.
        /// </summary>
        /// <param name="observation">The content of the message.</param>
        /// <param name="retain">Whether the broker keeps the message for clients that subscribe later.</param>
        public MqttApplicationMessage CreateMessage(IObservation observation, bool retain = true)
        {
            if (observation != null)
            {
                var device = observation.DataItem?.Device;
                if (device != null)
                {
                    var topic = GetObservationTopic(device.Uuid, observation.DataItemId);

                    var formatResult = EntityFormatter.Format(_configuration.DocumentFormat, observation, _observationFormatOptions);
                    if (formatResult.Success)
                    {
                        var messageBuilder = new MqttApplicationMessageBuilder();
                        messageBuilder.WithTopic(topic);
                        SetPayload(messageBuilder, formatResult.Content);
                        messageBuilder.WithRetainFlag(retain);
                        messageBuilder.WithQualityOfServiceLevel(GetQualityOfService(_configuration.Qos));
                        return messageBuilder.Build();
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Creates the message that publishes observations that share the same DataItem, or returns null when it cannot be formatted.
        /// </summary>
        /// <param name="observations">The content of the message.</param>
        /// <param name="retain">Whether the broker keeps the message for clients that subscribe later.</param>
        public MqttApplicationMessage CreateMessage(IEnumerable<IObservation> observations, bool retain = true)
        {
            if (!observations.IsNullOrEmpty())
            {
                var observation = observations.FirstOrDefault();
                var device = observation.DataItem?.Device;
                if (device != null)
                {
                    var topic = GetObservationTopic(device.Uuid, observation.DataItemId);

                    var formatResult = EntityFormatter.Format(_configuration.DocumentFormat, observations, _observationFormatOptions);
                    if (formatResult.Success)
                    {
                        var messageBuilder = new MqttApplicationMessageBuilder();
                        messageBuilder.WithTopic(topic);
                        SetPayload(messageBuilder, formatResult.Content);
                        messageBuilder.WithRetainFlag(retain);
                        messageBuilder.WithQualityOfServiceLevel(GetQualityOfService(_configuration.Qos));
                        return messageBuilder.Build();
                    }
                }
            }

            return null;
        }


        /// <summary>
        /// Publishes a single asset to <c>{TopicPrefix}/Devices/{deviceUuid}/Assets/{assetId}</c>
        /// via the supplied <paramref name="mqttClient"/>. The message is retained so consumers
        /// joining after the publish still see the asset.
        /// </summary>
        public async Task PublishAsset(IMqttClient mqttClient, IAsset asset)
        {
            if (mqttClient != null && mqttClient.IsConnected && asset != null)
            {
                MqttApplicationMessage message = null;
                try
                {
                    message = CreateMessage(asset);
                    if (message == null) throw new FormatException($"Asset ({asset.AssetId}) could not be formatted as \"{_configuration.DocumentFormat}\"");
                }
                catch (Exception ex)
                {
                    if (ClientError != null) ClientError.Invoke(this, ex);
                }

                if (message != null) await PublishMessage(mqttClient, message);
            }
        }

        /// <summary>Injects a single asset into an embedded <see cref="MqttServer"/> without a network round-trip. Raises <see cref="ServerError"/> on failure.</summary>
        public async Task PublishAsset(MqttServer mqttServer, IAsset asset)
        {
            if (mqttServer != null && asset != null)
            {
                try
                {
                    var message = CreateMessage(asset);
                    var injectedMessage = new InjectedMqttApplicationMessage(message);

                    await mqttServer.InjectApplicationMessage(injectedMessage);
                }
                catch (Exception ex)
                {
                    if (ServerError != null) ServerError.Invoke(this, ex);
                }
            }
        }

        private MqttApplicationMessage CreateMessage(IAsset asset)
        {
            if (asset != null)
            {
                var topic = $"{_configuration.TopicPrefix}/Devices/{asset.DeviceUuid}/Assets/{asset.AssetId}";

                var formatResult = EntityFormatter.Format(_configuration.DocumentFormat, asset);
                if (formatResult.Success)
                {
                    if (formatResult.Content.Position > 0) formatResult.Content.Seek(0, SeekOrigin.Begin);

                    var messageBuilder = new MqttApplicationMessageBuilder();
                    messageBuilder.WithTopic(topic);
                    messageBuilder.WithPayload(formatResult.Content);
                    messageBuilder.WithRetainFlag(true);
                    messageBuilder.WithQualityOfServiceLevel(GetQualityOfService(_configuration.Qos));
                    return messageBuilder.Build();
                }
            }

            return null;
        }

        private static MQTTnet.Protocol.MqttQualityOfServiceLevel GetQualityOfService(int qos)
        {
            if (qos == 1) return MQTTnet.Protocol.MqttQualityOfServiceLevel.AtLeastOnce;
            else if (qos == 2) return MQTTnet.Protocol.MqttQualityOfServiceLevel.ExactlyOnce;
            else return MQTTnet.Protocol.MqttQualityOfServiceLevel.AtMostOnce;
        }
    }
}