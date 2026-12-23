// Copyright (c) 2025 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using MTConnect.Assets;
using MTConnect.Buffers;
using MTConnect.Configurations;
using MTConnect.Devices;
using MTConnect.Devices.DataItems;
using MTConnect.Errors;
using MTConnect.Headers;
using MTConnect.Input;
using MTConnect.Observations;
using MTConnect.Observations.Output;
using MTConnect.Streams.Output;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace MTConnect.Agents
{
    /// <summary>
    /// Retrieve MTConnect information in the form of MTConnect Response Documents.
    /// </summary>
    public class MTConnectAgentBroker : MTConnectAgent, IMTConnectAgentBroker, IDisposable
    {
        // Buffer keys pack (deviceIndex * BufferKeyDeviceMultiplier) + dataItemIndex into an int
        // (see BufferObservation.GetDeviceIndexFromBufferKey), so DataItem indexes are allocated
        // per Device and must stay below the multiplier to avoid colliding with the next Device.
        private const int BufferKeyDeviceMultiplier = 10000;
        private const int MaxDataItemIndex = BufferKeyDeviceMultiplier - 1;

        private readonly object _lock = new object();
        private readonly IMTConnectObservationBuffer _observationBuffer;
        private readonly IMTConnectAssetBuffer _assetBuffer;
        private readonly List<AssetCount> _deviceAssetCounts = new List<AssetCount>();
        private readonly Dictionary<int, int> _lastDeviceDataItemIndexes = new Dictionary<int, int>(); // Device index -> last DataItem index allocated for it
        private readonly Dictionary<int, string> _bufferKeyDataItemIds = new Dictionary<int, string>(); // Buffer key -> DataItem Id

        /// <summary>
        /// Backing store mapping Device UUID to its assigned buffer index; accessed under the broker lock.
        /// </summary>
        protected Dictionary<string, int> _deviceIndexes = new Dictionary<string, int>();

        /// <summary>
        /// Backing store mapping DataItem key to its assigned buffer index; accessed under the broker lock.
        /// </summary>
        protected Dictionary<string, int> _dataItemIndexes = new Dictionary<string, int>();


        #region "Properties"

        /// <summary>
        /// Get the configured size of the Buffer in the number of maximum number of Observations the buffer can hold at one time.
        /// </summary>
        public ulong BufferSize => _observationBuffer != null ? _observationBuffer.BufferSize : 0;

        /// <summary>
        /// Get the configured size of the Asset Buffer in the number of maximum number of Assets the buffer can hold at one time.
        /// </summary>
        public ulong AssetBufferSize => _assetBuffer != null ? _assetBuffer.BufferSize : 0;

        /// <summary>
        /// A number representing the current number of Asset Documents that are currently stored in the Agent.
        /// </summary>
        public ulong AssetCount => _assetBuffer != null ? _assetBuffer.AssetCount : 0;

        /// <summary>
        /// A number representing the sequence number assigned to the oldest Observation stored in the buffer
        /// </summary>
        public ulong FirstSequence => _observationBuffer != null ? _observationBuffer.FirstSequence : 0;

        /// <summary>
        /// A number representing the sequence number assigned to the last Observation that was added to the buffer
        /// </summary>
        public ulong LastSequence => _observationBuffer != null ? _observationBuffer.LastSequence : 0;

        /// <summary>
        /// A number representing the sequence number of the next Observation that will be added to the buffer
        /// </summary>
        public ulong NextSequence => _observationBuffer != null ? _observationBuffer.NextSequence : 0;


        /// <inheritdoc />
        /// <remarks>Returns a snapshot copy; setting it replaces the Device index assignments.</remarks>
        public Dictionary<string, int> DeviceIndexes
        {
            get
            {
                lock (_lock) return new Dictionary<string, int>(_deviceIndexes);
            }
            set
            {
                if (value != null)
                {
                    lock (_lock)
                    {
                        _deviceIndexes = new Dictionary<string, int>(value);
                        _deviceUuids.Clear();
                        _lastDeviceIndex = 0;
                        foreach (var index in _deviceIndexes)
                        {
                            _deviceUuids[index.Value] = index.Key;
                            if (index.Value > _lastDeviceIndex) _lastDeviceIndex = index.Value;
                        }

                        RebuildDataItemLookups();
                    }
                }
            }
        }

        /// <inheritdoc />
        /// <remarks>Returns a snapshot copy; setting it replaces the DataItem index assignments.</remarks>
        public Dictionary<string, int> DataItemIndexes
        {
            get
            {
                lock (_lock) return new Dictionary<string, int>(_dataItemIndexes);
            }
            set
            {
                if (value != null)
                {
                    lock (_lock)
                    {
                        _dataItemIndexes = new Dictionary<string, int>(value);
                        RebuildDataItemLookups();
                    }
                }
            }
        }

        #endregion

        #region "Events"

        /// <summary>
        /// Raised when an MTConnectDevices response Document is requested from the Agent
        /// </summary>
        public event MTConnectDevicesRequestedHandler DevicesRequestReceived;

        /// <summary>
        /// Raised when an MTConnectDevices response Document is sent successfully from the Agent
        /// </summary>
        public event MTConnectDevicesHandler DevicesResponseSent;

        /// <summary>
        /// Raised when an MTConnectStreams response Document is requested from the Agent
        /// </summary>
        public event MTConnectStreamsRequestedHandler StreamsRequestReceived;

        /// <summary>
        /// Raised when an MTConnectStreams response Document is sent successfully from the Agent
        /// </summary>
        public event EventHandler StreamsResponseSent;

        /// <summary>
        /// Raised when an MTConnectAssets response Document is requested from the Agent
        /// </summary>
        public event MTConnectAssetsRequestedHandler AssetsRequestReceived;

        /// <summary>
        /// Raised when an MTConnectAssets response Document is requested from the Agent for a specific Device
        /// </summary>
        public event MTConnectDeviceAssetsRequestedHandler DeviceAssetsRequestReceived;

        /// <summary>
        /// Raised when an MTConnectAssets response Document is sent successfully from the Agent
        /// </summary>
        public event MTConnectAssetsHandler AssetsResponseSent;

        /// <summary>
        /// Raised when an MTConnectError response Document is sent successfully from the Agent
        /// </summary>
        public event MTConnectErrorHandler ErrorResponseSent;

        #endregion

        #region "Constructors"

        /// <summary>
        /// Initializes a new broker with default in-memory observation and Asset buffers and a default configuration.
        /// </summary>
        /// <param name="uuid">An optional UUID for the Agent; when omitted, one is generated.</param>
        /// <param name="instanceId">The InstanceId identifying the lifetime of the Agent buffer.</param>
        /// <param name="deviceModelChangeTime">The timestamp, in Unix ticks, of the most recent Device model change.</param>
        /// <param name="initializeAgentDevice">When <c>true</c>, the built-in Agent Device is added during construction.</param>
        public MTConnectAgentBroker(
            string uuid = null,
            ulong instanceId = 0,
            long deviceModelChangeTime = 0,
            bool initializeAgentDevice = true
            ) : base(uuid, instanceId, deviceModelChangeTime, false)
        {
            _observationBuffer = new MTConnectObservationBuffer();
            _assetBuffer = new MTConnectAssetBuffer();
            _assetBuffer.AssetRemoved += AssetRemovedFromBuffer;
            InitializeAgentDevice(initializeAgentDevice);
        }

        /// <summary>
        /// Initializes a new broker that derives its buffer sizing from the supplied configuration.
        /// </summary>
        /// <param name="configuration">The Agent configuration; when <c>null</c>, a default configuration is used.</param>
        /// <param name="uuid">An optional UUID for the Agent; when omitted, one is generated.</param>
        /// <param name="instanceId">The InstanceId identifying the lifetime of the Agent buffer.</param>
        /// <param name="deviceModelChangeTime">The timestamp, in Unix ticks, of the most recent Device model change.</param>
        /// <param name="initializeAgentDevice">When <c>true</c>, the built-in Agent Device is added during construction.</param>
        public MTConnectAgentBroker(
            IAgentConfiguration configuration,
            string uuid = null,
            ulong instanceId = 0,
            long deviceModelChangeTime = 0,
            bool initializeAgentDevice = true
            ) : base(configuration, uuid, instanceId, deviceModelChangeTime, false)
        {
            var config = configuration != null ? configuration : new AgentConfiguration();
            _observationBuffer = new MTConnectObservationBuffer(config);
            _assetBuffer = new MTConnectAssetBuffer(config);
            _assetBuffer.AssetRemoved += AssetRemovedFromBuffer;
            InitializeAgentDevice(initializeAgentDevice);
        }

        /// <summary>
        /// Initializes a new broker backed by the supplied observation and Asset buffers.
        /// </summary>
        /// <param name="observationBuffer">The observation buffer to use; when <c>null</c>, a default in-memory buffer is created.</param>
        /// <param name="assetBuffer">The Asset buffer to use; when <c>null</c>, a default in-memory buffer is created.</param>
        /// <param name="uuid">An optional UUID for the Agent; when omitted, one is generated.</param>
        /// <param name="instanceId">The InstanceId identifying the lifetime of the Agent buffer.</param>
        /// <param name="deviceModelChangeTime">The timestamp, in Unix ticks, of the most recent Device model change.</param>
        /// <param name="initializeAgentDevice">When <c>true</c>, the built-in Agent Device is added during construction.</param>
        public MTConnectAgentBroker(
            IMTConnectObservationBuffer observationBuffer,
            IMTConnectAssetBuffer assetBuffer,
            string uuid = null,
            ulong instanceId = 0,
            long deviceModelChangeTime = 0,
            bool initializeAgentDevice = true
            ) : base(uuid, instanceId, deviceModelChangeTime, false)
        {
            var config = new AgentConfiguration();
            _observationBuffer = observationBuffer != null ? observationBuffer : new MTConnectObservationBuffer(config);
            _assetBuffer = assetBuffer != null ? assetBuffer : new MTConnectAssetBuffer(config);
            _assetBuffer.AssetRemoved += AssetRemovedFromBuffer;
            InitializeAgentDevice(initializeAgentDevice);
        }

        /// <summary>
        /// Initializes a new broker with an explicit configuration and explicit observation and Asset buffers.
        /// </summary>
        /// <param name="configuration">The Agent configuration; when <c>null</c>, a default configuration is used.</param>
        /// <param name="observationBuffer">The observation buffer to use; when <c>null</c>, a default buffer is created from the configuration.</param>
        /// <param name="assetBuffer">The Asset buffer to use; when <c>null</c>, a default buffer is created from the configuration.</param>
        /// <param name="uuid">An optional UUID for the Agent; when omitted, one is generated.</param>
        /// <param name="instanceId">The InstanceId identifying the lifetime of the Agent buffer.</param>
        /// <param name="deviceModelChangeTime">The timestamp, in Unix ticks, of the most recent Device model change.</param>
        /// <param name="initializeAgentDevice">When <c>true</c>, the built-in Agent Device is added during construction.</param>
        public MTConnectAgentBroker(
            IAgentConfiguration configuration,
            IMTConnectObservationBuffer observationBuffer,
            IMTConnectAssetBuffer assetBuffer,
            string uuid = null,
            ulong instanceId = 0,
            long deviceModelChangeTime = 0,
            bool initializeAgentDevice = true
            ) : base(configuration, uuid, instanceId, deviceModelChangeTime, false)
        {
            var config = configuration != null ? configuration : new AgentConfiguration();
            _observationBuffer = observationBuffer != null ? observationBuffer : new MTConnectObservationBuffer(config);
            _assetBuffer = assetBuffer != null ? assetBuffer : new MTConnectAssetBuffer(config);
            _assetBuffer.AssetRemoved += AssetRemovedFromBuffer;
            InitializeAgentDevice(initializeAgentDevice);
        }

        #endregion

        #region "Initialization"

        /// <summary>
        /// Restore the current observation and condition state from a set of persisted buffer observations, typically used when recovering a buffer on startup.
        /// </summary>
        /// <param name="bufferObservations">The persisted buffer observations to replay into the current-state caches.</param>
        public void InitializeCurrentObservations(IEnumerable<BufferObservation> bufferObservations)
        {
            if (!bufferObservations.IsNullOrEmpty())
            {
                var lBufferObservations = bufferObservations.ToList();
                foreach (var bufferObservation in lBufferObservations)
                {
                    var deviceUuid = GetDeviceUuid(bufferObservation.DeviceIndex);
                    var dataItemId = GetDataItemIdFromBufferKey(bufferObservation.Key);

                    var dataItem = GetDataItem(deviceUuid, dataItemId);
                    if (dataItem != null)
                    {
                        var observation = Observation.Create(dataItem);
                        observation.DeviceUuid = deviceUuid;
                        observation.DataItem = dataItem;
                        observation.Sequence = bufferObservation.Sequence;
                        observation.InstanceId = InstanceId;
                        observation.Timestamp = bufferObservation.Timestamp.ToDateTime();
                        observation.AddValues(bufferObservation.Values);

                        if (dataItem.Category == DataItemCategory.CONDITION)
                        {
                            UpdateCurrentCondition(deviceUuid, dataItem, observation);
                        }
                        else
                        {
                            UpdateCurrentObservation(deviceUuid, dataItem, observation);
                        }
                    }
                }
            }
        }


        /// <summary>
        /// Seed the Device buffer-index lookup from previously persisted assignments so Devices retain their buffer slots across restarts.
        /// </summary>
        /// <param name="indexes">A mapping of Device UUID to its buffer index.</param>
        public void InitializeDeviceIndex(IDictionary<string, int> indexes)
        {
            if (!indexes.IsNullOrEmpty())
            {
                lock (_lock)
                {
                    foreach (var index in indexes)
                    {
                        _deviceUuids.Remove(index.Value);
                        _deviceUuids.Add(index.Value, index.Key);

                        _deviceIndexes.Remove(index.Key);
                        _deviceIndexes.Add(index.Key, index.Value);

                        if (index.Value > _lastDeviceIndex) _lastDeviceIndex = index.Value;
                    }

                    // Buffer keys depend on the Device index, so refresh any DataItem lookups already loaded
                    RebuildDataItemLookups();
                }
            }
        }

        /// <summary>
        /// Seed the DataItem buffer-index lookup from previously persisted assignments so DataItems retain their buffer slots across restarts.
        /// </summary>
        /// <remarks>
        /// Call <see cref="InitializeDeviceIndex"/> first so each DataItem resolves to its persisted Device index.
        /// Indexes above 9,999 (written by versions that shared one counter across all Devices) cannot be encoded
        /// in a buffer key without colliding with another Device, so they are dropped and reassigned on next use.
        /// </remarks>
        /// <param name="indexes">A mapping of DataItem key to its buffer index.</param>
        public void InitializeDataItemIndex(IDictionary<string, int> indexes)
        {
            if (!indexes.IsNullOrEmpty())
            {
                lock (_lock)
                {
                    foreach (var index in indexes)
                    {
                        _dataItemIndexes[index.Key] = index.Value;
                    }

                    RebuildDataItemLookups();
                }
            }
        }

        // Rebuilds the buffer key and per-Device counter lookups from _dataItemIndexes / _deviceIndexes.
        // Caller must hold _lock.
        private void RebuildDataItemLookups()
        {
            // Invalidate buffer keys cached on DataItems
            Interlocked.Increment(ref _indexVersion);

            _bufferKeyDataItemIds.Clear();
            _lastDeviceDataItemIndexes.Clear();
            _dataItemIds.Clear();

            List<string> invalidKeys = null;

            foreach (var entry in _dataItemIndexes)
            {
                // DataItem keys are "{deviceUuid}:{dataItemId}"
                var separator = entry.Key.LastIndexOf(':');
                if (separator < 0 || entry.Value < 1 || entry.Value > MaxDataItemIndex)
                {
                    if (invalidKeys == null) invalidKeys = new List<string>();
                    invalidKeys.Add(entry.Key);
                    continue;
                }

                var deviceUuid = entry.Key.Substring(0, separator);
                var dataItemId = entry.Key.Substring(separator + 1);
                var deviceIndex = deviceUuid.Length > 0 ? GetDeviceIndex(deviceUuid) : 0;

                _bufferKeyDataItemIds[GenerateBufferKey(deviceIndex, entry.Value)] = dataItemId;
                _dataItemIds[entry.Value] = dataItemId;

                if (!_lastDeviceDataItemIndexes.TryGetValue(deviceIndex, out var last) || entry.Value > last)
                {
                    _lastDeviceDataItemIndexes[deviceIndex] = entry.Value;
                }

                if (entry.Value > _lastDataItemIndex) _lastDataItemIndex = entry.Value;
            }

            if (invalidKeys != null)
            {
                foreach (var key in invalidKeys) _dataItemIndexes.Remove(key);
            }
        }

        #endregion

        #region "Cache Lookup"

        // Read paths only look up existing keys: a DataItem without an index has no observations, and
        // assigning indexes here would let request parameters grow the (persisted) index tables.
        private IEnumerable<int> GenerateBufferKeys(IEnumerable<IDevice> devices)
        {
            if (!devices.IsNullOrEmpty())
            {
                var bufferKeys = new List<int>();
                foreach (var device in devices)
                {
                    bufferKeys.AddRange(GenerateBufferKeys(device));
                }
                return bufferKeys;
            }

            return Enumerable.Empty<int>();
        }

        private IEnumerable<int> GenerateBufferKeys(IDevice device)
        {
            if (device != null)
            {
                // Read Cached DataItemIds for the Device
                _deviceDataItemIds.TryGetValue(device.Uuid, out var dataItemIds);

                return GenerateBufferKeys(device.Uuid, dataItemIds);
            }

            return Enumerable.Empty<int>();
        }

        private IEnumerable<int> GenerateBufferKeys(string deviceUuid, IEnumerable<string> dataItemIds)
        {
            if (!string.IsNullOrEmpty(deviceUuid) && !dataItemIds.IsNullOrEmpty())
            {
                var keys = new List<int>();

                lock (_lock)
                {
                    if (_deviceIndexes.TryGetValue(deviceUuid, out var deviceIndex) && deviceIndex > 0)
                    {
                        foreach (var dataItemId in dataItemIds)
                        {
                            if (dataItemId != null &&
                                _dataItemIndexes.TryGetValue(string.Concat(deviceUuid, ":", dataItemId), out var dataItemIndex) &&
                                dataItemIndex > 0)
                            {
                                keys.Add(GenerateBufferKey(deviceIndex, dataItemIndex));
                            }
                        }
                    }
                }

                return keys;
            }

            return Enumerable.Empty<int>();
        }

        // Buffer keys cached per DataItem instance so the write path doesn't take the broker lock and build
        // lookup strings for every observation. Entries are invalidated when the index tables are rebuilt.
        private sealed class BufferKeyEntry
        {
            public string DeviceUuid;
            public string DataItemId;
            public int Version;
            public int Key;
        }

        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IDataItem, BufferKeyEntry> _bufferKeys = new System.Runtime.CompilerServices.ConditionalWeakTable<IDataItem, BufferKeyEntry>();
        private int _indexVersion;

        private int GetBufferKey(string deviceUuid, IDataItem dataItem)
        {
            var version = Volatile.Read(ref _indexVersion);
            if (_bufferKeys.TryGetValue(dataItem, out var entry) && entry.Version == version && entry.DeviceUuid == deviceUuid && entry.DataItemId == dataItem.Id)
            {
                return entry.Key;
            }

            var key = GenerateBufferKey(deviceUuid, dataItem.Id);

            _bufferKeys.Remove(dataItem);
            try
            {
                _bufferKeys.Add(dataItem, new BufferKeyEntry { DeviceUuid = deviceUuid, DataItemId = dataItem.Id, Version = version, Key = key });
            }
            catch (ArgumentException) { } // Added concurrently

            return key;
        }

        // Write path: assigns Device / DataItem indexes when they do not exist yet
        private int GenerateBufferKey(string deviceUuid, string dataItemId)
        {
            var deviceIndex = GetDeviceIndex(deviceUuid);
            var dataItemIndex = GetDataItemIndex(deviceUuid, dataItemId);

            return GenerateBufferKey(deviceIndex, dataItemIndex);
        }

        private static int GenerateBufferKey(int deviceIndex, int dataItemIndex)
        {
            return (deviceIndex * BufferKeyDeviceMultiplier) + dataItemIndex;
        }


        /// <summary>
        /// Resolve a Device buffer index back to its Device UUID.
        /// </summary>
        /// <param name="deviceIndex">The buffer index assigned to the Device.</param>
        /// <returns>The Device UUID, or <c>null</c> if the index is not assigned.</returns>
        public string GetDeviceUuid(int deviceIndex)
        {
            lock (_lock)
            {
                if (_deviceUuids.TryGetValue(deviceIndex, out var deviceUuid))
                {
                    return deviceUuid;
                }
            }

            return null;
        }

        /// <summary>
        /// Resolve a Device UUID to its buffer index, assigning and caching a new index if one does not yet exist.
        /// </summary>
        /// <param name="deviceUuid">The UUID of the Device.</param>
        /// <returns>The buffer index for the Device, or <c>0</c> if the UUID is <c>null</c>.</returns>
        public int GetDeviceIndex(string deviceUuid)
        {
            var index = 0;

            if (deviceUuid != null)
            {
                lock (_lock)
                {
                    _deviceIndexes.TryGetValue(deviceUuid, out index);
                    if (index < 1)
                    {
                        _lastDeviceIndex++;
                        _deviceUuids[_lastDeviceIndex] = deviceUuid;
                        _deviceIndexes[deviceUuid] = _lastDeviceIndex;
                        index = _lastDeviceIndex;
                    }
                }
            }

            return index;
        }

        /// <summary>
        /// Resolve a set of Device UUIDs to their buffer indexes, assigning new indexes as needed.
        /// </summary>
        /// <param name="deviceUuids">The UUIDs of the Devices to resolve.</param>
        /// <returns>The buffer indexes, in the same order as the supplied UUIDs.</returns>
        public IEnumerable<int> GetDeviceIndexes(IEnumerable<string> deviceUuids)
        {
            var indexes = new List<int>();

            if (!deviceUuids.IsNullOrEmpty())
            {
                foreach (var deviceUuid in deviceUuids)
                {
                    indexes.Add(GetDeviceIndex(deviceUuid));
                }
            }

            return indexes;
        }


        /// <summary>
        /// Resolve a DataItem buffer index back to its DataItem Id.
        /// </summary>
        /// <remarks>
        /// DataItem indexes are allocated per Device, so the same index can belong to DataItems on different Devices.
        /// Use <see cref="GetDataItemIdFromBufferKey"/>, which also encodes the Device.
        /// </remarks>
        /// <param name="dataItemIndex">The buffer index assigned to the DataItem.</param>
        /// <returns>The DataItem Id, or <c>null</c> if the index is not assigned.</returns>
        [Obsolete("DataItem indexes are allocated per Device and are not unique on their own. Use GetDataItemIdFromBufferKey instead.")]
        public string GetDataItemId(int dataItemIndex)
        {
            lock (_lock)
            {
                if (_dataItemIds.TryGetValue(dataItemIndex, out var dataItemId))
                {
                    return dataItemId;
                }
            }

            return null;
        }

        /// <summary>
        /// Resolve a composite buffer key (which encodes both the Device and DataItem indexes) to its DataItem Id.
        /// </summary>
        /// <param name="bufferKey">The composite buffer key that encodes both the Device and DataItem indexes.</param>
        /// <returns>The DataItem Id, or <c>null</c> if the key is not assigned.</returns>
        public string GetDataItemIdFromBufferKey(int bufferKey)
        {
            lock (_lock)
            {
                if (_bufferKeyDataItemIds.TryGetValue(bufferKey, out var dataItemId))
                {
                    return dataItemId;
                }
            }

            return null;
        }

        /// <summary>
        /// Resolve a Device-scoped DataItem to its buffer index, assigning and caching a new index if one does not yet exist.
        /// </summary>
        /// <remarks>Indexes are allocated per Device, from 1 up to 9,999.</remarks>
        /// <param name="deviceUuid">The UUID of the Device that owns the DataItem.</param>
        /// <param name="dataItemId">The Id of the DataItem.</param>
        /// <returns>The buffer index for the DataItem, or <c>0</c> if the DataItem Id is <c>null</c>.</returns>
        /// <exception cref="InvalidOperationException">The Device already has 9,999 DataItems indexed.</exception>
        public int GetDataItemIndex(string deviceUuid, string dataItemId)
        {
            var index = 0;

            if (dataItemId != null)
            {
                var key = string.Concat(deviceUuid, ":", dataItemId);
                lock (_lock)
                {
                    _dataItemIndexes.TryGetValue(key, out index);
                    if (index < 1)
                    {
                        var deviceIndex = GetDeviceIndex(deviceUuid);

                        _lastDeviceDataItemIndexes.TryGetValue(deviceIndex, out var lastIndex);
                        if (lastIndex >= MaxDataItemIndex)
                        {
                            throw new InvalidOperationException(string.Format("Device '{0}' cannot index more than {1} DataItems in the observation buffer", deviceUuid, MaxDataItemIndex));
                        }

                        index = lastIndex + 1;
                        _lastDeviceDataItemIndexes[deviceIndex] = index;
                        _dataItemIndexes[key] = index;
                        _dataItemIds[index] = dataItemId;
                        _bufferKeyDataItemIds[GenerateBufferKey(deviceIndex, index)] = dataItemId;
                        if (index > _lastDataItemIndex) _lastDataItemIndex = index;
                    }
                }
            }

            return index;
        }

        #endregion

        #region "Headers"

        private MTConnectDevicesHeader GetDevicesHeader(Version mtconnectVersion = null)
        {
            var version = mtconnectVersion != null ? mtconnectVersion : MTConnectVersion;

            var header = new MTConnectDevicesHeader
            {
                BufferSize = _observationBuffer.BufferSize,
                AssetBufferSize = _assetBuffer.BufferSize,
                AssetCount = _assetBuffer.AssetCount,
                CreationTime = DateTime.UtcNow,
                DeviceModelChangeTime = DeviceModelChangeTime.ToString("o"),
                InstanceId = InstanceId,
                Sender = Sender,
                Version = FormatHeaderVersion(version),
                TestIndicator = false,
                Validation = Configuration.EnableValidation
            };

            if (version < MTConnectVersions.Version25) header.Validation = false;
            if (version < MTConnectVersions.Version17) header.DeviceModelChangeTime = null;
            if (version < MTConnectVersions.Version12) header.AssetBufferSize = 0;
            if (version < MTConnectVersions.Version12) header.AssetCount = 0;

            return header;
        }

        private MTConnectStreamsHeader GetStreamsHeader(IObservationBufferResults results, Version mtconnectVersion = null)
        {
            var version = mtconnectVersion != null ? mtconnectVersion : MTConnectVersion;

            var header = new MTConnectStreamsHeader
            {
                BufferSize = _observationBuffer.BufferSize,
                CreationTime = DateTime.UtcNow,
                DeviceModelChangeTime = DeviceModelChangeTime.ToString("o"),
                InstanceId = InstanceId,
                Sender = Sender,
                Version = FormatHeaderVersion(version),
                FirstSequence = results.FirstSequence,
                LastSequence = results.LastSequence,
                NextSequence = results.NextSequence,
                TestIndicator = false,
                Validation = Configuration.EnableValidation
            };

            if (version < MTConnectVersions.Version25) header.Validation = false;
            if (version < MTConnectVersions.Version17) header.DeviceModelChangeTime = null;

            return header;
        }

        private MTConnectAssetsHeader GetAssetsHeader(Version mtconnectVersion = null)
        {
            var version = mtconnectVersion != null ? mtconnectVersion : MTConnectVersion;

            var header = new MTConnectAssetsHeader
            {
                AssetBufferSize = _assetBuffer.BufferSize,
                AssetCount = _assetBuffer.AssetCount,
                CreationTime = DateTime.UtcNow,
                DeviceModelChangeTime = DeviceModelChangeTime.ToString("o"),
                InstanceId = InstanceId,
                Sender = Sender,
                Version = FormatHeaderVersion(version),
                TestIndicator = false,
                Validation = Configuration.EnableValidation
            };

            if (version < MTConnectVersions.Version25) header.Validation = false;
            if (version < MTConnectVersions.Version17) header.DeviceModelChangeTime = null;

            return header;
        }

        private MTConnectErrorHeader GetErrorHeader(Version mtconnectVersion = null)
        {
            var version = mtconnectVersion != null ? mtconnectVersion : MTConnectVersion;

            var header = new MTConnectErrorHeader
            {
                BufferSize = _observationBuffer.BufferSize,
                AssetBufferSize = _assetBuffer.BufferSize,
                AssetCount = _assetBuffer.AssetCount,
                CreationTime = DateTime.UtcNow,
                DeviceModelChangeTime = DeviceModelChangeTime.ToString("o"),
                InstanceId = InstanceId,
                Sender = Sender,
                Version = FormatHeaderVersion(version),
                TestIndicator = false
            };

            if (version < MTConnectVersions.Version17) header.DeviceModelChangeTime = null;
            if (version < MTConnectVersions.Version12) header.AssetBufferSize = 0;
            if (version < MTConnectVersions.Version12) header.AssetCount = 0;

            return header;
        }

        // Memoizes the formatted Header.version string per configured
        // MTConnect release so the formatter does not re-allocate a
        // Version + ToString() on every Devices/Streams/Assets/Error
        // response. Keyed on Version equality (not reference identity)
        // because callers commonly construct fresh Version instances
        // per request.
        private static readonly ConcurrentDictionary<Version, string> _formattedVersionCache = new ConcurrentDictionary<Version, string>();

        // Formats the configured MTConnect Standard release for the
        // `version` attribute on every response document Header.
        // Per <https://github.com/TrakHound/MTConnect.NET/issues/127>,
        // this attribute is the MTConnect release the agent serves
        // (Part 1.0 section 3 Header), not the library assembly version.
        // Pads build + revision with zero so the emitted shape matches
        // the cppagent reference (e.g. "2.5.0.0") regardless of how
        // many segments the source `Version` carried.
        private static string FormatHeaderVersion(Version mtconnectVersion)
        {
            return _formattedVersionCache.GetOrAdd(
                mtconnectVersion,
                v => new Version(v.Major, v.Minor, 0, 0).ToString());
        }

        #endregion

        #region "Devices"

        /// <summary>
        /// Get an MTConnectDevices Response Document containing all devices.
        /// </summary>
        /// <returns>MTConnectDevices Response Document</returns>
        public IDevicesResponseDocument GetDevicesResponseDocument(Version mtconnectVersion = null, string deviceType = null)
        {
            MulticastIsolation.Raise(DevicesRequestReceived, h => h(null));

            var version = mtconnectVersion != null ? mtconnectVersion : MTConnectVersion;

            var devices = GetDevices(deviceType, version);
            if (devices != null && devices.Count() > 0)
            {
                var doc = new DevicesResponseDocument();
                doc.Version = version;

                doc.Header = GetDevicesHeader(version);
                doc.Devices = ProcessDevices(devices, version);

                MulticastIsolation.Raise(DevicesResponseSent, h => h(doc));

                return doc;
            }

            return null;
        }

        /// <summary>
        /// Get an MTConnectDevices Response Document containing the specified device.
        /// </summary>
        /// <param name="deviceKey">The (name or uuid) of the requested Device</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <returns>MTConnectDevices Response Document</returns>
        public IDevicesResponseDocument GetDevicesResponseDocument(string deviceKey, Version mtconnectVersion = null)
        {
            MulticastIsolation.Raise(DevicesRequestReceived, h => h(deviceKey));

            if (!string.IsNullOrEmpty(deviceKey))
            {
                var version = mtconnectVersion != null ? mtconnectVersion : MTConnectVersion;

                var device = GetDevice(deviceKey, version);
                if (device != null)
                {
                    var doc = new DevicesResponseDocument();
                    doc.Version = version;

                    doc.Header = GetDevicesHeader(version);
                    doc.Devices = ProcessDevices(new List<IDevice> { device }, version);

                    MulticastIsolation.Raise(DevicesResponseSent, h => h(doc));

                    return doc;
                }
            }

            return null;
        }

        #endregion

        #region "Streams"

        #region "Internal"

        private IObservationBufferResults GetObservations(IEnumerable<int> bufferKeys, ulong from = 0, ulong to = 0, ulong? at = null, uint count = 0)
        {
            IObservationBufferResults results;
            if (from > 0 || to > 0)
            {
                results = _observationBuffer.GetObservations(bufferKeys, from, to, count);
            }
            else if (count > 0)
            {
                results = _observationBuffer.GetObservations(bufferKeys, count: count);
            }
            else if (at.HasValue)
            {
                results = _observationBuffer.GetCurrentObservations(bufferKeys, at.Value);
            }
            else
            {
                results = _observationBuffer.GetCurrentObservations(bufferKeys);
            }

            return results;
        }

        // Shared implementation behind every GetDeviceStreamsResponseDocument overload.
        // When dataItemIds is null every DataItem of each Device is queried; otherwise only the listed DataItems.
        private IStreamsResponseOutputDocument GetStreamsResponseDocument(IEnumerable<IDevice> devices, IEnumerable<string> dataItemIds, ulong from, ulong to, ulong? at, uint count, Version mtconnectVersion)
        {
            if (_observationBuffer != null && !devices.IsNullOrEmpty())
            {
                // Create list of BufferKeys
                IEnumerable<int> bufferKeys;
                if (dataItemIds != null)
                {
                    var keys = new List<int>();
                    foreach (var device in devices)
                    {
                        keys.AddRange(GenerateBufferKeys(device.Uuid, dataItemIds));
                    }
                    bufferKeys = keys;
                }
                else
                {
                    bufferKeys = GenerateBufferKeys(devices);
                }

                // Query the Observation Buffer
                var results = GetObservations(bufferKeys, from, to, at, count);

                // Create Response Document
                var document = CreateDeviceStreamsDocument(devices, ref results, mtconnectVersion);
                if (document != null)
                {
                    StreamsResponseSent.Raise(this, EventArgs.Empty, null);
                    return document;
                }
            }

            return null;
        }

        private IStreamsResponseOutputDocument GetStreamsResponseDocument(string deviceKey, IEnumerable<string> dataItemIds, ulong from, ulong to, ulong? at, uint count, Version mtconnectVersion)
        {
            if (_observationBuffer != null)
            {
                var device = GetDevice(deviceKey);
                if (device != null)
                {
                    return GetStreamsResponseDocument(new[] { device }, dataItemIds, from, to, at, count, mtconnectVersion);
                }
            }

            return null;
        }

        #endregion


        /// <summary>
        /// Get a MTConnectStreams Document containing all devices.
        /// </summary>
        /// <param name="count">The Maximum Number of DataItems to return</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <param name="deviceType">The Device type to filter by (for example, <c>Device</c> or <c>Agent</c>).</param>
        /// <returns>MTConnectStreams Response Document</returns>
        public IStreamsResponseOutputDocument GetDeviceStreamsResponseDocument(uint count = 0, Version mtconnectVersion = null, string deviceType = null)
        {
            MulticastIsolation.Raise(StreamsRequestReceived, h => h(null));

            return GetStreamsResponseDocument(GetDevices(deviceType), null, 0, 0, null, count, mtconnectVersion);
        }

        /// <summary>
        /// Get a MTConnectStreams Document containing all devices.
        /// </summary>
        /// <param name="at">The sequence number to include in the response</param>
        /// <param name="count">The maximum number of observations to include in the response</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <param name="deviceType">The Device type to filter by (for example, <c>Device</c> or <c>Agent</c>).</param>
        /// <returns>MTConnectStreams Response Document</returns>
        public IStreamsResponseOutputDocument GetDeviceStreamsResponseDocument(ulong at, uint count = 0, Version mtconnectVersion = null, string deviceType = null)
        {
            MulticastIsolation.Raise(StreamsRequestReceived, h => h(null));

            return GetStreamsResponseDocument(GetDevices(deviceType), null, 0, 0, at, count, mtconnectVersion);
        }

        /// <summary>
        /// Get a MTConnectStreams Document containing all devices.
        /// </summary>
        /// <param name="dataItemIds">A list of DataItemId's to specify what observations to include in the response</param>
        /// <param name="count">The maximum number of observations to include in the response</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <param name="deviceType">The Device type to filter by (for example, <c>Device</c> or <c>Agent</c>).</param>
        /// <returns>MTConnectStreams Response Document</returns>
        public IStreamsResponseOutputDocument GetDeviceStreamsResponseDocument(IEnumerable<string> dataItemIds, uint count = 0, Version mtconnectVersion = null, string deviceType = null)
        {
            MulticastIsolation.Raise(StreamsRequestReceived, h => h(null));

            return GetStreamsResponseDocument(GetDevices(deviceType), dataItemIds ?? Enumerable.Empty<string>(), 0, 0, null, count, mtconnectVersion);
        }

        /// <summary>
        /// Get a MTConnectStreams Document containing all devices.
        /// </summary>
        /// <param name="dataItemIds">A list of DataItemId's to specify what observations to include in the response</param>
        /// <param name="at">The sequence number to include in the response</param>
        /// <param name="count">The maximum number of observations to include in the response</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <param name="deviceType">The Device type to filter by (for example, <c>Device</c> or <c>Agent</c>).</param>
        /// <returns>MTConnectStreams Response Document</returns>
        public IStreamsResponseOutputDocument GetDeviceStreamsResponseDocument(IEnumerable<string> dataItemIds, ulong at, uint count = 0, Version mtconnectVersion = null, string deviceType = null)
        {
            MulticastIsolation.Raise(StreamsRequestReceived, h => h(null));

            return GetStreamsResponseDocument(GetDevices(deviceType), dataItemIds ?? Enumerable.Empty<string>(), 0, 0, at, count, mtconnectVersion);
        }

        /// <summary>
        /// Get a MTConnectStreams Document containing all devices.
        /// </summary>
        /// <param name="from">The sequence number of the first observation to include in the response</param>
        /// <param name="to">The sequence number of the last observation to include in the response</param>
        /// <param name="count">The maximum number of observations to include in the response</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <param name="deviceType">The Device type to filter by (for example, <c>Device</c> or <c>Agent</c>).</param>
        /// <returns>MTConnectStreams Response Document</returns>
        public IStreamsResponseOutputDocument GetDeviceStreamsResponseDocument(ulong from, ulong to, uint count = 0, Version mtconnectVersion = null, string deviceType = null)
        {
            MulticastIsolation.Raise(StreamsRequestReceived, h => h(null));

            return GetStreamsResponseDocument(GetDevices(deviceType), null, from, to, null, count, mtconnectVersion);
        }

        /// <summary>
        /// Get a MTConnectStreams Document containing all devices.
        /// </summary>
        /// <param name="dataItemIds">A list of DataItemId's to specify what observations to include in the response</param>
        /// <param name="from">The sequence number of the first observation to include in the response</param>
        /// <param name="to">The sequence number of the last observation to include in the response</param>
        /// <param name="count">The maximum number of observations to include in the response</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <param name="deviceType">The Device type to filter by (for example, <c>Device</c> or <c>Agent</c>).</param>
        /// <returns>MTConnectStreams Response Document</returns>
        public IStreamsResponseOutputDocument GetDeviceStreamsResponseDocument(IEnumerable<string> dataItemIds, ulong from, ulong to, uint count = 0, Version mtconnectVersion = null, string deviceType = null)
        {
            MulticastIsolation.Raise(StreamsRequestReceived, h => h(null));

            return GetStreamsResponseDocument(GetDevices(deviceType), dataItemIds ?? Enumerable.Empty<string>(), from, to, null, count, mtconnectVersion);
        }


        /// <summary>
        /// Get a MTConnectStreams Document containing the specified Device.
        /// </summary>
        /// <param name="deviceKey">The (name or uuid) of the requested Device</param>
        /// <param name="count">The maximum number of observations to include in the response</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <returns>MTConnectStreams Response Document</returns>
        public IStreamsResponseOutputDocument GetDeviceStreamsResponseDocument(string deviceKey, uint count = 0, Version mtconnectVersion = null)
        {
            MulticastIsolation.Raise(StreamsRequestReceived, h => h(deviceKey));

            return GetStreamsResponseDocument(deviceKey, null, 0, 0, null, count, mtconnectVersion);
        }

        /// <summary>
        /// Get a MTConnectStreams Document containing the specified Device.
        /// </summary>
        /// <param name="deviceKey">The (name or uuid) of the requested Device</param>
        /// <param name="at">The sequence number to include in the response</param>
        /// <param name="count">The maximum number of observations to include in the response</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <returns>MTConnectStreams Response Document</returns>
        public IStreamsResponseOutputDocument GetDeviceStreamsResponseDocument(string deviceKey, ulong at, uint count = 0, Version mtconnectVersion = null)
        {
            MulticastIsolation.Raise(StreamsRequestReceived, h => h(deviceKey));

            return GetStreamsResponseDocument(deviceKey, null, 0, 0, at, count, mtconnectVersion);
        }

        /// <summary>
        /// Get a MTConnectStreams Document containing the specified Device.
        /// </summary>
        /// <param name="deviceKey">The (name or uuid) of the requested Device</param>
        /// <param name="dataItemIds">A list of DataItemId's to specify what observations to include in the response</param>
        /// <param name="count">The maximum number of observations to include in the response</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <returns>MTConnectStreams Response Document</returns>
        public IStreamsResponseOutputDocument GetDeviceStreamsResponseDocument(string deviceKey, IEnumerable<string> dataItemIds, uint count = 0, Version mtconnectVersion = null)
        {
            MulticastIsolation.Raise(StreamsRequestReceived, h => h(deviceKey));

            return GetStreamsResponseDocument(deviceKey, dataItemIds ?? Enumerable.Empty<string>(), 0, 0, null, count, mtconnectVersion);
        }

        /// <summary>
        /// Get a MTConnectStreams Document containing the specified Device.
        /// </summary>
        /// <param name="deviceKey">The (name or uuid) of the requested Device</param>
        /// <param name="dataItemIds">A list of DataItemId's to specify what observations to include in the response</param>
        /// <param name="at">The sequence number to include in the response</param>
        /// <param name="count">The maximum number of observations to include in the response</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <returns>MTConnectStreams Response Document</returns>
        public IStreamsResponseOutputDocument GetDeviceStreamsResponseDocument(string deviceKey, IEnumerable<string> dataItemIds, ulong at, uint count = 0, Version mtconnectVersion = null)
        {
            MulticastIsolation.Raise(StreamsRequestReceived, h => h(deviceKey));

            return GetStreamsResponseDocument(deviceKey, dataItemIds ?? Enumerable.Empty<string>(), 0, 0, at, count, mtconnectVersion);
        }

        /// <summary>
        /// Get a MTConnectStreams Document containing the specified Device.
        /// </summary>
        /// <param name="deviceKey">The (name or uuid) of the requested Device</param>
        /// <param name="from">The sequence number of the first observation to include in the response</param>
        /// <param name="to">The sequence number of the last observation to include in the response</param>
        /// <param name="count">The maximum number of observations to include in the response</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <returns>MTConnectStreams Response Document</returns>
        public IStreamsResponseOutputDocument GetDeviceStreamsResponseDocument(string deviceKey, ulong from, ulong to, uint count = 0, Version mtconnectVersion = null)
        {
            MulticastIsolation.Raise(StreamsRequestReceived, h => h(deviceKey));

            return GetStreamsResponseDocument(deviceKey, null, from, to, null, count, mtconnectVersion);
        }

        /// <summary>
        /// Get a MTConnectStreams Document containing the specified Device.
        /// </summary>
        /// <param name="deviceKey">The (name or uuid) of the requested Device</param>
        /// <param name="dataItemIds">A list of DataItemId's to specify what observations to include in the response</param>
        /// <param name="from">The sequence number of the first observation to include in the response</param>
        /// <param name="to">The sequence number of the last observation to include in the response</param>
        /// <param name="count">The maximum number of observations to include in the response</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <returns>MTConnectStreams Response Document</returns>
        public IStreamsResponseOutputDocument GetDeviceStreamsResponseDocument(string deviceKey, IEnumerable<string> dataItemIds, ulong from, ulong to, uint count = 0, Version mtconnectVersion = null)
        {
            MulticastIsolation.Raise(StreamsRequestReceived, h => h(deviceKey));

            return GetStreamsResponseDocument(deviceKey, dataItemIds ?? Enumerable.Empty<string>(), from, to, null, count, mtconnectVersion);
        }


        #region "Create"

        // Position and length of one buffer key's run of observations within the query results
        private struct ObservationRange
        {
            public int Start;
            public int Length;
        }

        // The buffer returns observations grouped by ascending buffer key, so each key's observations
        // form one contiguous run. Index the first run of each key once per document instead of
        // rescanning the results for every DataItem.
        private static Dictionary<int, ObservationRange> GetObservationRanges(BufferObservation[] observations)
        {
            var ranges = new Dictionary<int, ObservationRange>();

            if (observations != null)
            {
                var i = 0;
                while (i < observations.Length)
                {
                    var key = observations[i]._key;
                    var start = i;
                    while (i < observations.Length && observations[i]._key == key) i++;

                    if (!ranges.ContainsKey(key))
                    {
                        ranges.Add(key, new ObservationRange { Start = start, Length = i - start });
                    }
                }
            }

            return ranges;
        }

        private IStreamsResponseOutputDocument CreateDeviceStreamsDocument(IEnumerable<IDevice> devices, ref IObservationBufferResults results, Version mtconnectVersion)
        {
            if (results != null)
            {
                var version = mtconnectVersion != null ? mtconnectVersion : MTConnectVersion;
                var lDevices = devices.ToArray();
                var ranges = GetObservationRanges(results.Observations);

                // Create list of DeviceStreams to return
                var deviceStreams = new IDeviceStreamOutput[lDevices.Length];
                for (var i = 0; i < lDevices.Length; i++)
                {
                    // Create a DeviceStream based on the query results from the buffer
                    deviceStreams[i] = CreateDeviceStream(lDevices[i], results, ranges, version);
                }

                if (!deviceStreams.IsNullOrEmpty())
                {
                    // Create MTConnectStreams Document
                    var doc = new StreamsResponseOutputDocument();
                    doc.Version = version;
                    doc.Header = GetStreamsHeader(results, version);
                    doc.Streams = deviceStreams;
                    doc.FirstObservationSequence = results.FirstObservationSequence;
                    doc.LastObservationSequence = results.LastObservationSequence;
                    doc.ObservationCount = results.ObservationCount;

                    return doc;
                }
            }

            return null;
        }

        private IDeviceStreamOutput CreateDeviceStream(IDevice device, IObservationBufferResults dataItemResults, Dictionary<int, ObservationRange> ranges, Version mtconnectVersion)
        {
            // Create DeviceStream
            var deviceStream = new DeviceStreamOutput();
            deviceStream.Name = device.Name;
            deviceStream.Uuid = device.Uuid;

            // Get a list of All Components for the Device
            var components = device.GetComponents();
            var componentStreams = new List<IComponentStreamOutput>();

            // Add ComponentStream for Device
            var deviceComponentStream = new ComponentStreamOutput();
            deviceComponentStream.ComponentId = device.Id;
            deviceComponentStream.ComponentType = device.Type;
            deviceComponentStream.Component = device;
            deviceComponentStream.Name = device.Name;
            deviceComponentStream.Uuid = device.Uuid;
            deviceComponentStream.Observations = GetObservations(device.Uuid, dataItemResults, ranges, device.DataItems, mtconnectVersion);
            if (deviceComponentStream.Observations != null && deviceComponentStream.Observations.Length > 0)
            {
                componentStreams.Add(deviceComponentStream);
            }

            if (!components.IsNullOrEmpty())
            {
                foreach (var component in components)
                {
                    // Process Component (to check MTConnect Version compatibility
                    if (Component.IsCompatible(component, mtconnectVersion))
                    {
                        // Get All DataItems (Component Root DataItems and Composition DataItems)
                        var dataItems = new List<IDataItem>();

                        // Add DataItems
                        if (!component.DataItems.IsNullOrEmpty()) dataItems.AddRange(component.DataItems);

                        // Add Composition DataItems
                        if (!component.Compositions.IsNullOrEmpty())
                        {
                            foreach (var composition in component.Compositions)
                            {
                                if (!composition.DataItems.IsNullOrEmpty()) dataItems.AddRange(composition.DataItems);
                            }
                        }

                        // Create a ComponentStream for the Component
                        var componentStream = new ComponentStreamOutput();
                        componentStream.ComponentId = component.Id;
                        componentStream.ComponentType = component.Type;
                        componentStream.Component = component;
                        componentStream.Name = component.Name;
                        componentStream.Uuid = component.Uuid;
                        componentStream.Observations = GetObservations(device.Uuid, dataItemResults, ranges, dataItems, mtconnectVersion);
                        if (componentStream.Observations != null && componentStream.Observations.Length > 0)
                        {
                            componentStreams.Add(componentStream);
                        }
                    }
                }
            }

            if (componentStreams.Count > 0)
            {
                deviceStream.ComponentStreams = componentStreams.ToArray();
            }

            return deviceStream;
        }

        private IObservationOutput[] GetObservations(string deviceUuid, IObservationBufferResults dataItemResults, Dictionary<int, ObservationRange> ranges, IEnumerable<IDataItem> dataItems, Version mtconnectVersion)
        {
            if (deviceUuid != null && dataItemResults != null && !dataItemResults.Observations.IsNullOrEmpty() && ranges.Count > 0 && !dataItems.IsNullOrEmpty())
            {
                // Pair each DataItem that has observations with its BufferKey
                var keyedDataItems = new List<KeyValuePair<int, IDataItem>>();
                var seenKeys = new HashSet<int>();

                lock (_lock)
                {
                    if (!_deviceIndexes.TryGetValue(deviceUuid, out var deviceIndex) || deviceIndex < 1) return null;

                    foreach (var dataItem in dataItems)
                    {
                        if (dataItem != null && dataItem.Id != null &&
                            _dataItemIndexes.TryGetValue(string.Concat(deviceUuid, ":", dataItem.Id), out var dataItemIndex) &&
                            dataItemIndex > 0)
                        {
                            var bufferKey = GenerateBufferKey(deviceIndex, dataItemIndex);
                            if (ranges.ContainsKey(bufferKey) && seenKeys.Add(bufferKey))
                            {
                                keyedDataItems.Add(new KeyValuePair<int, IDataItem>(bufferKey, dataItem));
                            }
                        }
                    }
                }

                // Check Version Compatibility
                keyedDataItems.RemoveAll(o => !DataItem.IsCompatible(o.Value, mtconnectVersion));

                if (keyedDataItems.Count > 0)
                {
                    // Output in BufferKey order (the order the buffer returned them in)
                    keyedDataItems.Sort((a, b) => a.Key.CompareTo(b.Key));

                    var observations = dataItemResults.Observations;
                    var objs = new List<IObservationOutput>();

                    foreach (var keyedDataItem in keyedDataItems)
                    {
                        var range = ranges[keyedDataItem.Key];
                        for (var i = range.Start; i < range.Start + range.Length; i++)
                        {
                            objs.Add(CreateObservation(keyedDataItem.Value, ref observations[i], mtconnectVersion));
                        }
                    }

                    return objs.ToArray();
                }
            }

            return null;
        }

        private IObservationOutput CreateObservation(IDataItem dataItem, ref BufferObservation bufferObservation, Version mtconnectVersion)
        {
            var observation = new ObservationOutput();
            observation._dataItem = dataItem;
            if (dataItem.Device != null) observation._deviceUuid = dataItem.Device.Uuid;
            observation._dataItemId = dataItem.Id;
            observation._category = dataItem.Category;
            observation._representation = dataItem.Representation;
            observation._type = dataItem.Type;
            observation._subType = dataItem.SubType;
            observation._name = dataItem.Name;
            observation._compositionId = dataItem.CompositionId;
            observation._sequence = bufferObservation.Sequence;

            observation._timestamp = bufferObservation.Timestamp.ToDateTime();
            observation._timeZoneTimestamp = MTConnectTimeZone.GetTimestamp(observation._timestamp, TimeZoneOutput);

            // Quality / deprecated / extended were introduced in 2.5; follow the requested version like the Header does
            if (mtconnectVersion >= MTConnectVersions.Version25)
            {
                observation._quality = bufferObservation.Quality;
                observation._deprecated = bufferObservation.Deprecated;
                observation._extended = bufferObservation.Extended;
            }
            else
            {
                observation._quality = Quality.UNVERIFIABLE;
            }

            observation._values = bufferObservation.Values;
            return observation;
        }

        #endregion

        #endregion

        #region "Assets"

        /// <summary>
        /// Get an MTConnectAssets Document containing all Assets.
        /// </summary>
        /// <param name="deviceKey">Optional  Device name or uuid. If not given, all devices are returned.</param>
        /// <param name="type">Defines the type of MTConnect Asset to be returned in the MTConnectAssets Response Document.</param>
        /// <param name="removed">
        /// An attribute that indicates whether the Asset has been removed from a piece of equipment.
        /// If the value of the removed parameter in the query is true, then Asset Documents for Assets that have been marked as removed from a piece of equipment will be included in the Response Document.
        /// If the value of the removed parameter in the query is false, then Asset Documents for Assets that have been marked as removed from a piece of equipment will not be included in the Response Document.
        /// </param>
        /// <param name="count">Defines the maximum number of Asset Documents to return in an MTConnectAssets Response Document.</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <returns>MTConnectAssets Response Document</returns>
        public IAssetsResponseDocument GetAssetsResponseDocument(string deviceKey = null, string type = null, bool removed = false, uint count = 0, Version mtconnectVersion = null)
        {
            MulticastIsolation.Raise(DeviceAssetsRequestReceived, h => h(deviceKey));

            if (_assetBuffer != null)
            {
                // Set MTConnect Version
                var version = mtconnectVersion != null ? mtconnectVersion : MTConnectVersion;

                var processedAssets = new List<IAsset>();

                // Get Device UUID from deviceKey
                string deviceUuid = GetDeviceUuid(deviceKey);

                // Get Assets from AssetsBuffer
                var assets = _assetBuffer.GetAssets(deviceUuid, type, removed, count);
                if (!assets.IsNullOrEmpty())
                {
                    // Process Assets
                    foreach (var asset in assets)
                    {
                        var processedAsset = asset.Process(version);
                        if (processedAsset != null) processedAssets.Add(processedAsset);
                    }
                }

                // Create AssetsHeader
                var header = GetAssetsHeader(version);
                header.InstanceId = InstanceId;

                // Create MTConnectAssets Response Document
                var document = new AssetsResponseDocument();
                document.Version = version;
                document.Header = header;
                document.Assets = processedAssets;

                MulticastIsolation.Raise(AssetsResponseSent, h => h(document));

                return document;
            }

            return null;
        }

        /// <summary>
        /// Get an MTConnectAssets Document containing the specified Asset
        /// </summary>
        /// <param name="assetIds">The IDs of the Assets to include in the response</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <returns>MTConnectAssets Response Document</returns>
        public IAssetsResponseDocument GetAssetsResponseDocument(IEnumerable<string> assetIds, Version mtconnectVersion = null)
        {
            MulticastIsolation.Raise(AssetsRequestReceived, h => h(assetIds));

            if (_assetBuffer != null)
            {
                // Set MTConnect Version
                var version = mtconnectVersion != null ? mtconnectVersion : MTConnectVersion;

                var processedAssets = new List<IAsset>();

                // Get Assets from AssetsBuffer
                var assets = _assetBuffer.GetAssets(assetIds);
                if (!assets.IsNullOrEmpty())
                {
                    // Process Assets
                    foreach (var asset in assets)
                    {
                        var processedAsset = asset.Process(version);
                        if (processedAsset != null) processedAssets.Add(processedAsset);
                    }
                }

                // Create AssetsHeader
                var header = GetAssetsHeader(version);
                header.InstanceId = InstanceId;

                // Create MTConnectAssets Response Document
                var document = new AssetsResponseDocument();
                document.Version = version;
                document.Header = header;
                document.Assets = processedAssets;

                MulticastIsolation.Raise(AssetsResponseSent, h => h(document));

                return document;
            }

            return null;
        }


        /// <summary>
        /// Remove the Asset with the specified Asset ID
        /// </summary>
        /// <param name="assetId">The ID of the Asset to remove</param>
        /// <param name="timestamp">The Timestamp of when the Asset was removed in Unix Ticks (1/10,000 of a millisecond)</param>
        /// <returns>Returns True if the Asset was successfully removed</returns>
        public override bool RemoveAsset(string assetId, long timestamp = 0)
        {
            if (!string.IsNullOrEmpty(assetId) && _assetBuffer != null)
            {
                var ts = timestamp > 0 ? timestamp : UnixDateTime.Now;

                // Get the Asset from the Buffer (an already removed Asset was already counted out)
                var asset = _assetBuffer.GetAsset(assetId);
                if (asset != null && !asset.Removed)
                {
                    var deviceUuid = asset.DeviceUuid;

                    // Remove the Asset from the Buffer
                    if (_assetBuffer.RemoveAsset(assetId))
                    {
                        // Get the Device from the Buffer (to set the AssetRemoved DataItem)
                        var device = GetDevice(deviceUuid);
                        if (device != null)
                        {
                            // Update AssetRemoved DataItem
                            if (!device.DataItems.IsNullOrEmpty())
                            {
                                var assetRemoved = device.DataItems.FirstOrDefault(o => o.Type == AssetRemovedDataItem.TypeId);
                                if (assetRemoved != null)
                                {
                                    AddObservation(deviceUuid, assetRemoved.Id, ValueKeys.Result, asset.AssetId, ts);
                                }

                                // Stop AssetChanged / AssetAdded pointing at the removed Asset
                                ClearAssetObservation(device, device.DataItems.FirstOrDefault(o => o.Type == AssetChangedDataItem.TypeId), asset, ts);
                                ClearAssetObservation(device, device.DataItems.FirstOrDefault(o => o.Type == AssetAddedDataItem.TypeId), asset, ts);
                            }
                        }

                        // Update Asset Count
                        DecrementAssetCount(deviceUuid, asset.Type);

                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Remove the Asset with the specified Asset ID
        /// </summary>
        /// <param name="assetId">The ID of the Asset to remove</param>
        /// <param name="timestamp">The Timestamp of when the Asset was removed</param>
        /// <returns>Returns True if the Asset was successfully removed</returns>
        public override bool RemoveAsset(string assetId, DateTime timestamp)
        {
            return RemoveAsset(assetId, timestamp.ToUnixTime());
        }


        /// <summary>
        /// Remove all Assets with the specified Type
        /// </summary>
        /// <param name="assetType">The Type of the Assets to remove</param>
        /// <param name="timestamp">The Timestamp of when the Assets were removed in Unix Ticks (1/10,000 of a millisecond)</param>
        /// <returns>Returns True if the Assets were successfully removed</returns>
        public override bool RemoveAllAssets(string assetType, long timestamp = 0)
        {
            if (!string.IsNullOrEmpty(assetType) && _assetBuffer != null)
            {
                var ts = timestamp > 0 ? timestamp : UnixDateTime.Now;

                // Get the (not yet removed) Assets of this Type from the Buffer
                var assets = _assetBuffer.GetAssets(type: assetType)?.ToList();
                if (!assets.IsNullOrEmpty())
                {
                    var deviceUuids = assets.Select(o => o.DeviceUuid).Distinct();

                    // Remove the Assets from the Buffer
                    if (_assetBuffer.RemoveAllAssets(assetType))
                    {
                        foreach (var deviceUuid in deviceUuids)
                        {
                            // Get the Device from the Buffer (to set the AssetRemoved DataItem)
                            var device = GetDevice(deviceUuid);
                            if (device != null)
                            {
                                var deviceAssets = assets.Where(o => o.DeviceUuid == deviceUuid);
                                if (!deviceAssets.IsNullOrEmpty())
                                {
                                    foreach (var asset in deviceAssets)
                                    {
                                        // Update AssetRemoved DataItem
                                        if (!device.DataItems.IsNullOrEmpty())
                                        {
                                            var assetRemoved = device.DataItems.FirstOrDefault(o => o.Type == AssetRemovedDataItem.TypeId);
                                            if (assetRemoved != null)
                                            {
                                                AddObservation(deviceUuid, assetRemoved.Id, ValueKeys.Result, asset.AssetId, ts);
                                            }

                                            // Stop AssetChanged / AssetAdded pointing at the removed Asset
                                            ClearAssetObservation(device, device.DataItems.FirstOrDefault(o => o.Type == AssetChangedDataItem.TypeId), asset, ts);
                                            ClearAssetObservation(device, device.DataItems.FirstOrDefault(o => o.Type == AssetAddedDataItem.TypeId), asset, ts);
                                        }

                                        // Update Asset Count
                                        DecrementAssetCount(deviceUuid, asset.Type);
                                    }
                                }
                            }
                        }

                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Remove all Assets with the specified Type
        /// </summary>
        /// <param name="assetType">The Type of the Assets to remove</param>
        /// <param name="timestamp">The Timestamp of when the Assets were removed</param>
        /// <returns>Returns True if the Assets were successfully removed</returns>
        public override bool RemoveAllAssets(string assetType, DateTime timestamp)
        {
            return RemoveAllAssets(assetType, timestamp.ToUnixTime());
        }


        private void AssetRemovedFromBuffer(object sender, IAsset asset)
        {
            // An Asset already marked removed was counted out (and reported) when it was removed
            if (asset != null && !asset.Removed)
            {
                var device = GetDevice(asset.DeviceUuid);
                if (device != null)
                {
                    // Update AssetRemoved DataItem
                    if (!device.DataItems.IsNullOrEmpty())
                    {
                        var assetRemoved = device.DataItems.FirstOrDefault(o => o.Type == AssetRemovedDataItem.TypeId);
                        if (assetRemoved != null)
                        {
                            var assetChangedObservation = new ObservationInput();
                            assetChangedObservation.DataItemKey = assetRemoved.Id;
                            assetChangedObservation.AddValue(ValueKeys.Result, asset.AssetId);
                            assetChangedObservation.AddValue(ValueKeys.AssetType, asset.Type);
                            assetChangedObservation.Timestamp = asset.Timestamp.ToUnixTime();
                            AddObservation(asset.DeviceUuid, assetChangedObservation);
                        }

                        // Stop AssetChanged / AssetAdded pointing at the removed Asset
                        ClearAssetObservation(device, device.DataItems.FirstOrDefault(o => o.Type == AssetChangedDataItem.TypeId), asset, asset.Timestamp.ToUnixTime());
                        ClearAssetObservation(device, device.DataItems.FirstOrDefault(o => o.Type == AssetAddedDataItem.TypeId), asset, asset.Timestamp.ToUnixTime());
                    }

                    // Update Asset Count
                    DecrementAssetCount(asset.DeviceUuid, asset.Type);
                }
            }
        }

        private void IncrementAssetCount(string deviceUuid, string assetType)
        {
            if (!string.IsNullOrEmpty(deviceUuid) && !string.IsNullOrEmpty(assetType))
            {
                var typeCount = 0;

                lock (_lock)
                {
                    var assetCount = _deviceAssetCounts.FirstOrDefault(o => o.DeviceUuid == deviceUuid && o.AssetType == assetType);
                    if (assetCount.IsValid)
                    {
                        _deviceAssetCounts.RemoveAll(o => o.DeviceUuid == deviceUuid && o.AssetType == assetType);
                        typeCount = assetCount.Count;
                    }
                    typeCount += 1;
                    _deviceAssetCounts.Add(new AssetCount(deviceUuid, assetType, typeCount));
                }

                // Update AssetCount DataItem
                if (_deviceDataItems.TryGetValue(deviceUuid, out var dataItems))
                {
                    if (!dataItems.IsNullOrEmpty())
                    {
                        var assetCountDataItem = dataItems.FirstOrDefault(o => o.Type == AssetCountDataItem.TypeId);
                        if (assetCountDataItem != null)
                        {
                            var entries = new List<IDataSetEntry>();
                            entries.Add(new DataSetEntry(assetType, typeCount));
                            var dataSet = new DataSetObservationInput(assetCountDataItem.Id, entries);

                            // Add Observation with updated DataSet Key for AssetType
                            AddObservation(deviceUuid, dataSet);
                        }
                    }
                }
            }
        }

        private void DecrementAssetCount(string deviceUuid, string assetType)
        {
            if (!string.IsNullOrEmpty(deviceUuid) && !string.IsNullOrEmpty(assetType))
            {
                var typeCount = 0;

                lock (_lock)
                {
                    var assetCount = _deviceAssetCounts.FirstOrDefault(o => o.DeviceUuid == deviceUuid && o.AssetType == assetType);
                    if (assetCount.IsValid)
                    {
                        _deviceAssetCounts.RemoveAll(o => o.DeviceUuid == deviceUuid && o.AssetType == assetType);
                        typeCount = assetCount.Count;
                        typeCount -= 1;

                        // Keep the entry while any Assets of this type remain
                        if (typeCount > 0)
                        {
                            _deviceAssetCounts.Add(new AssetCount(deviceUuid, assetType, typeCount));
                        }
                    }
                }

                // Update AssetCount DataItem
                if (_deviceDataItems.TryGetValue(deviceUuid, out var dataItems))
                {
                    if (!dataItems.IsNullOrEmpty())
                    {
                        var assetCountDataItem = dataItems.FirstOrDefault(o => o.Type == AssetCountDataItem.TypeId);
                        if (assetCountDataItem != null)
                        {
                            var entries = new List<IDataSetEntry>();

                            if (typeCount > 0) entries.Add(new DataSetEntry(assetType, typeCount));
                            else entries.Add(new DataSetEntry(assetType, true));

                            var dataSet = new DataSetObservationInput(assetCountDataItem.Id, entries);

                            // Add Observation with updated DataSet Key for AssetType
                            AddObservation(deviceUuid, dataSet);
                        }
                    }
                }
            }
        }

        #endregion

        #region "Errors"

        /// <summary>
        /// Get an MTConnectErrors Document containing the specified ErrorCode
        /// </summary>
        /// <param name="errorCode">Provides a descriptive code that indicates the type of error that was encountered by an Agent when attempting to respond to a Request for information.</param>
        /// <param name="value">A textual description of the error and any additional information an Agent is capable of providing regarding a specific error.</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <returns>MTConnectError Response Document</returns>
        public IErrorResponseDocument GetErrorResponseDocument(ErrorCode errorCode, string value = null, Version mtconnectVersion = null)
        {
            var version = mtconnectVersion != null ? mtconnectVersion : MTConnectVersion;

            var doc = new ErrorResponseDocument();
            doc.Version = version;

            doc.Header = GetErrorHeader(version);
            doc.Errors = new List<Error>
            {
                new Error(errorCode, value)
            };

            MulticastIsolation.Raise(ErrorResponseSent, h => h(doc));

            return doc;
        }

        /// <summary>
        /// Get an MTConnectErrors Document containing the specified Errors
        /// </summary>
        /// <param name="errors">A list of Errors to include in the response Document</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <returns>MTConnectError Response Document</returns>
        public IErrorResponseDocument GetErrorResponseDocument(IEnumerable<IError> errors, Version mtconnectVersion = null)
        {
            var version = mtconnectVersion != null ? mtconnectVersion : MTConnectVersion;

            var doc = new ErrorResponseDocument();
            doc.Version = version;

            doc.Header = GetErrorHeader(version);
            doc.Errors = errors != null ? errors.ToList() : null;

            MulticastIsolation.Raise(ErrorResponseSent, h => h(doc));

            return doc;
        }

        #endregion

        #region "Add"

        /// <inheritdoc />
        public override void InitializeDataItems(IDevice device, long timestamp = 0)
        {
            if (device != null && _observationBuffer != null)
            {
                // Get All DataItems for the Device
                var dataItems = device.GetDataItems();
                if (!dataItems.IsNullOrEmpty())
                {
                    // Assign indexes for every DataItem
                    GetDeviceIndex(device.Uuid);
                    foreach (var dataItem in dataItems)
                    {
                        GetDataItemIndex(device.Uuid, dataItem.Id);
                    }

                    // Get the BufferKeys to use for the ObservationBuffer
                    var bufferKeys = GenerateBufferKeys(device);

                    // Get the Current Observations for the Device. These survive the archive wrapping,
                    // so DataItems that have not changed recently are not mistaken for having no value.
                    var results = _observationBuffer.GetCurrentObservations(bufferKeys);
                    var existingKeys = new HashSet<int>();
                    if (results != null && results.Observations != null)
                    {
                        foreach (var result in results.Observations) existingKeys.Add(result.Key);
                    }

                    var ts = timestamp > 0 ? timestamp : UnixDateTime.Now;

                    foreach (var dataItem in dataItems)
                    {
                        // Lookup Buffer Key
                        var bufferKey = GetBufferKey(device.Uuid, dataItem);

                        // If no observation exists, then add an Unavailable observation
                        if (!existingKeys.Contains(bufferKey))
                        {
                            var valueType = dataItem.Category == DataItemCategory.CONDITION ? ValueKeys.Level : ValueKeys.Result;
                            var value = !string.IsNullOrEmpty(dataItem.InitialValue) ? dataItem.InitialValue : Observation.Unavailable;

                            // Add Unavailable Observation to ObservationBuffer
                            var observation = Observation.Create(dataItem);
                            observation.DeviceUuid = device.Uuid;
                            observation.InstanceId = InstanceId;
                            observation.Timestamp = ts.ToDateTime();
                            observation.AddValues(new List<ObservationValue>
                            {
                                new ObservationValue(valueType, value)
                            });

                            // Add Required Values
                            switch (dataItem.Representation)
                            {
                                case DataItemRepresentation.DATA_SET: observation.AddValue(ValueKeys.Count, 0); break;
                                case DataItemRepresentation.TABLE: observation.AddValue(ValueKeys.Count, 0); break;
                                case DataItemRepresentation.TIME_SERIES: observation.AddValue(ValueKeys.SampleCount, 0); break;
                            }

                            if (Configuration.EnableValidation)
                            {
                                // Validate only when the result is used (temporarily set a Sequence for validation)
                                observation.Sequence = 1;
                                var validationResult = dataItem.Validate(MTConnectVersion, observation);
                                observation.Sequence = 0;

                                // Set Quality using Validation
                                if (validationResult.IsValid) observation.Quality = Quality.VALID;
                                else observation.Quality = Quality.INVALID;

                                // Set Deprecated / Extended flags
                                observation.Deprecated = dataItem.MaximumVersion != null && dataItem.MaximumVersion < MTConnectVersion;
                                observation.Extended = dataItem.IsExtended || !validationResult.IsValid;
                            }

                            var bufferObservation = new BufferObservation(bufferKey, observation);
                            var sequence = _observationBuffer.AddObservation(ref bufferObservation);
                            observation.Sequence = sequence;

                            if (dataItem.Category == DataItemCategory.CONDITION)
                            {
                                UpdateCurrentCondition(device.Uuid, dataItem, observation);
                            }
                            else
                            {
                                UpdateCurrentObservation(device.Uuid, dataItem, observation);
                            }

                            OnObservationAdded(observation);
                        }
                    }
                }
            }
        }

        /// <inheritdoc />
        protected override ulong OnAddObservation(string deviceUuid, IDataItem dataItem, IObservationInput observationInput)
        {
            return OnAddObservation(deviceUuid, dataItem, observationInput, null);
        }

        /// <inheritdoc />
        protected override ulong OnAddObservation(string deviceUuid, IDataItem dataItem, IObservationInput observationInput, ValidationResult? validationResult)
        {
            if (_observationBuffer != null && dataItem != null && observationInput != null)
            {
                var quality = Quality.UNVERIFIABLE;
                var deprecated = false;
                var extended = false;

                if (Configuration.EnableValidation)
                {
                    // Reuse the caller's validation when available
                    var result = validationResult ?? dataItem.Validate(MTConnectVersion, observationInput);

                    // Set Quality
                    if (result.IsValid) quality = Quality.VALID;
                    else quality = Quality.INVALID;

                    // Set Deprecated / Extended flags
                    deprecated = dataItem.MaximumVersion != null && dataItem.MaximumVersion < MTConnectVersion;
                    extended = !result.IsValid;
                }


                // Get the BufferKey to use for the ObservationBuffer
                var bufferKey = GetBufferKey(deviceUuid, dataItem);
                var bufferObservation = new BufferObservation(
                    bufferKey,
                    dataItem.Category,
                    dataItem.Representation,
                    observationInput.Values,
                    0,
                    observationInput.Timestamp,
                    quality,
                    deprecated,
                    extended
                    );

                // Add Observation to Streaming Buffer
                return _observationBuffer.AddObservation(ref bufferObservation);
            }

            return 0;
        }

        /// <inheritdoc />
        protected override bool OnAssetUpdate(IAsset asset)
        {
            return _assetBuffer.AddAsset(asset);
        }

        /// <inheritdoc />
        protected override bool IsCurrentAsset(string assetId)
        {
            if (_assetBuffer != null && !string.IsNullOrEmpty(assetId))
            {
                var existing = _assetBuffer.GetAsset(assetId);
                return existing != null && !existing.Removed;
            }

            return false;
        }

        /// <inheritdoc />
        protected override bool OnNewAssetAdded(IAsset asset)
        {
            if (asset != null && !asset.Removed)
            {
                // Update Asset Count
                IncrementAssetCount(asset.DeviceUuid, asset.Type);
            }

            return base.OnNewAssetAdded(asset);
        }

        #endregion

    }
}