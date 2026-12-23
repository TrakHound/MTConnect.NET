// Copyright (c) 2024 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using MTConnect.Tls;

namespace MTConnect.Configurations
{
    /// <summary>
    /// Configuration shape for the MQTT-relay agent module. Bound from
    /// the <c>mqtt-relay</c> module section of <c>agent.config.yaml</c>.
    /// </summary>
    public class MqttRelayModuleConfiguration : IMTConnectMqttDocumentServerConfiguration
    {
        /// <summary>
        /// The MQTT broker hostname
        /// </summary>
        public string Server { get; set; }

        /// <summary>
        /// The MQTT broker port number
        /// </summary>
        public int Port { get; set; }

        /// <summary>
        /// The timeout (in milliseconds) to use for connection and read/write, and for the broker to acknowledge each message
        /// </summary>
        public int Timeout { get; set; }

        /// <summary>
        /// The interval (in milliseconds) to delay between disconnections
        /// </summary>
        public int ReconnectInterval { get; set; }


        /// <summary>
        /// Sets the Username to use for authentication
        /// </summary>
        public string Username { get; set; }

        /// <summary>
        /// Sets the Password to use for authentication
        /// </summary>
        public string Password { get; set; }

        /// <summary>
        /// Sets whether to use TLS or not (true or false)
        /// </summary>
        public bool UseTls { get; set; }

        /// <summary>
        /// Sets the Client ID to use for the connection
        /// </summary>
        public string ClientId { get; set; }

        /// <summary>
        /// Sets the CleanSession flag (true or false)
        /// </summary>
        public bool CleanSession { get; set; }

        /// <summary>
        /// Sets the Quality Of Service (Qos) to use. 0 = At Most Once, 1 = At least Once, 2 = Exactly Once
        /// </summary>
        public int Qos { get; set; }

        /// <summary>
        /// Gets or Sets the TLS settings
        /// </summary>
        public TlsConfiguration Tls { get; set; }


        /// <summary>
        /// The prefix to add to the MQTT topics that are published
        /// </summary>
        public string TopicPrefix { get; set; }

        /// <summary>
        /// Sets whether to structure topics and messages around Documents or Entities
        /// </summary>
        public MqttTopicStructure TopicStructure { get; set; }

        /// <summary>
        /// The Document Format ID to use to format the payload
        /// </summary>
        public string DocumentFormat { get; set; }

        /// <summary>
        /// Sets whether to indent the output in each payload
        /// </summary>
        public bool IndentOutput { get; set; }


        /// <summary>
        /// Sets the Interval (in milliseconds) to send Current messages at
        /// </summary>
        public int CurrentInterval { get; set; }

        /// <summary>
        /// Sets the Interval (in milliseconds) to send Sample messages at
        /// </summary>
        public int SampleInterval { get; set; }

        /// <summary>
        /// Sets whether to send buffered observation on successful reconnect
        /// </summary>
        public bool DurableRelay { get; set; } = false;

        /// <summary>
        /// Sets whether buffered observations are sent with the MQTT retain flag. When false, only the
        /// current value of each DataItem is retained, and it is sent after the buffered observations.
        /// Only applies when DurableRelay is true
        /// </summary>
        public bool DurableRelayRetain { get; set; }

        /// <summary>
        /// The maximum number of messages to publish per second. 0 = Unlimited
        /// </summary>
        public int MaxMessagesPerSecond { get; set; }

        /// <summary>
        /// The maximum number of observations that can be waiting for the broker to acknowledge them.
        /// Only applies when TopicStructure is Entity
        /// </summary>
        public int MaxInFlight { get; set; }


        /// <summary>
        /// Initialises a new instance with the bundled defaults
        /// (<c>Server = "localhost"</c>, <c>Port = 1883</c>,
        /// <c>Timeout = 5000 ms</c>,
        /// <c>ReconnectInterval = 10000 ms</c>,
        /// <c>TopicPrefix = "MTConnect"</c>,
        /// <c>TopicStructure = Document</c>,
        /// <c>DocumentFormat = "json-cppAgent"</c>,
        /// <c>CurrentInterval = 5000 ms</c>,
        /// <c>SampleInterval = 500 ms</c>,
        /// <c>DurableRelayRetain = true</c>,
        /// <c>MaxMessagesPerSecond = 0</c> (unlimited),
        /// <c>MaxInFlight = 64</c>). YAML / JSON values override
        /// the defaults.
        /// </summary>
        public MqttRelayModuleConfiguration()
        {
            Server = "localhost";
            Port = 1883;
            Timeout = 5000;
            ReconnectInterval = 10000;

            TopicPrefix = "MTConnect";
            TopicStructure = MqttTopicStructure.Document;
            DocumentFormat = "json-cppAgent";

            CurrentInterval = 5000;
            SampleInterval = 500;

            DurableRelayRetain = true;
            MaxMessagesPerSecond = 0;
            MaxInFlight = 64;
        }
    }
}