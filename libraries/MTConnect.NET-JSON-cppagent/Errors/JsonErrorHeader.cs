// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using MTConnect.Headers;
using System;
using System.Text.Json.Serialization;

namespace MTConnect.Errors.Json
{
    /// <summary>
    /// JSON serialization surrogate for the <c>Header</c> of an
    /// MTConnectError document in the cppagent-compatible shape.
    /// </summary>
    public class JsonErrorHeader
    {
        /// <summary>
        /// The instance identifier of the agent.
        /// </summary>
        [JsonPropertyName("instanceId")]
        public ulong InstanceId { get; set; }

        /// <summary>
        /// The agent's version.
        /// </summary>
        [JsonPropertyName("version")]
        public string Version { get; set; }

        /// <summary>
        /// The major and minor number of the MTConnect Standard schema the Response Document conforms to.
        /// </summary>
        [JsonPropertyName("schemaVersion")]
        public string SchemaVersion { get; set; }

        /// <summary>
        /// The identifier of the agent that produced the document.
        /// </summary>
        [JsonPropertyName("sender")]
        public string Sender { get; set; }

        /// <summary>
        /// The maximum number of observations the agent can store.
        /// </summary>
        [JsonPropertyName("bufferSize")]
        public ulong BufferSize { get; set; }

        /// <summary>
        /// The maximum number of assets the agent can store.
        /// </summary>
        [JsonPropertyName("assetBufferSize")]
        public ulong AssetBufferSize { get; set; }

        /// <summary>
        /// The number of assets currently stored by the agent.
        /// </summary>
        [JsonPropertyName("assetCount")]
        public ulong AssetCount { get; set; }

        /// <summary>
        /// The timestamp of the most recent change to the device model.
        /// </summary>
        [JsonPropertyName("deviceModelChangeTime")]
        public string DeviceModelChangeTime { get; set; }

        /// <summary>
        /// Whether the document was produced for testing rather than production use.
        /// </summary>
        [JsonPropertyName("testIndicator")]
        public bool TestIndicator { get; set; }

        /// <summary>
        /// The time the document was created.
        /// </summary>
        [JsonPropertyName("creationTime")]
        public DateTime CreationTime { get; set; }


        /// <summary>
        /// Initializes an empty instance for JSON deserialization.
        /// </summary>
        public JsonErrorHeader() { }

        /// <summary>
        /// Initializes the surrogate from an <see cref="IMTConnectErrorHeader"/>.
        /// </summary>
        public JsonErrorHeader(IMTConnectErrorHeader header, string schemaVersion)
        {
            SchemaVersion = schemaVersion;

            if (header != null)
            {
                InstanceId = header.InstanceId;
                Version = header.Version;
                Sender = header.Sender;
                BufferSize = header.BufferSize;
                AssetBufferSize = header.AssetBufferSize;
                AssetCount = header.AssetCount;
                DeviceModelChangeTime = header.DeviceModelChangeTime;
                TestIndicator = header.TestIndicator;
                CreationTime = header.CreationTime;
            }
        }


        /// <summary>
        /// Converts this surrogate to an <see cref="IMTConnectErrorHeader"/>.
        /// </summary>
        public IMTConnectErrorHeader ToErrorHeader()
        {
            return new MTConnectErrorHeader
            {
                InstanceId = InstanceId,
                Version = Version,
                Sender = Sender,
                BufferSize = BufferSize,
                AssetBufferSize = AssetBufferSize,
                AssetCount = AssetCount,
                DeviceModelChangeTime = DeviceModelChangeTime,
                TestIndicator = TestIndicator,
                CreationTime = CreationTime
            };
        }
    }
}
