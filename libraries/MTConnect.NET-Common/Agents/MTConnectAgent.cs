// Copyright (c) 2025 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using MTConnect.Agents.Metrics;
using MTConnect.Assets;
using MTConnect.Configurations;
using MTConnect.Devices;
using MTConnect.Devices.DataItems;
using MTConnect.Input;
using MTConnect.Observations;
using MTConnect.Observations.Output;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace MTConnect.Agents
{
    /// <summary>
    /// An Agent is the centerpiece of an MTConnect implementation. 
    /// It organizes and manages individual pieces of information published by one or more pieces of equipment.
    /// </summary>
    public class MTConnectAgent : IMTConnectAgent, IDisposable
    {
        private const int InformationUpdateInterval = 1000;

        private readonly IAgentConfiguration _configuration;
        private readonly MTConnectAgentInformation _information;

        /// <summary>
        /// Reverse lookup of Device buffer index to Device UUID.
        /// </summary>
        protected readonly Dictionary<int, string> _deviceUuids = new Dictionary<int, string>();

        /// <summary>
        /// Reverse lookup of DataItem buffer index to DataItem Id.
        /// </summary>
        protected readonly Dictionary<int, string> _dataItemIds = new Dictionary<int, string>();

        /// <summary>
        /// The highest Device buffer index allocated so far; incremented when a new Device is encountered.
        /// </summary>
        protected int _lastDeviceIndex = 0;

        /// <summary>
        /// The highest DataItem buffer index allocated so far; incremented when a new DataItem is encountered.
        /// </summary>
        protected int _lastDataItemIndex = 0;

        /// <summary>
        /// Resolves either a Device Name or UUID to the canonical Device UUID.
        /// </summary>
        protected readonly ConcurrentDictionary<string, string> _deviceKeys = new ConcurrentDictionary<string, string>();

        /// <summary>
        /// Resolves either a Device Name or UUID to the corresponding Device.
        /// </summary>
        protected readonly ConcurrentDictionary<string, IDevice> _devices = new ConcurrentDictionary<string, IDevice>();

        /// <summary>
        /// Caches the DataItems belonging to each Device, keyed by Device UUID.
        /// </summary>
        protected readonly ConcurrentDictionary<string, IEnumerable<IDataItem>> _deviceDataItems = new ConcurrentDictionary<string, IEnumerable<IDataItem>>();

        /// <summary>
        /// Caches the DataItem Ids belonging to each Device, keyed by Device UUID.
        /// </summary>
        protected readonly ConcurrentDictionary<string, IEnumerable<string>> _deviceDataItemIds = new ConcurrentDictionary<string, IEnumerable<string>>();

        /// <summary>
        /// Caches the resolution of a <c>DeviceUuid:DataItemKey</c> pair to its canonical <c>DeviceUuid:DataItemId</c> form.
        /// </summary>
        protected readonly ConcurrentDictionary<string, string> _dataItemKeys = new ConcurrentDictionary<string, string>();

        /// <summary>
        /// Caches DataItems by their canonical <c>DeviceUuid:DataItemId</c> key.
        /// </summary>
        protected readonly ConcurrentDictionary<string, IDataItem> _dataItems = new ConcurrentDictionary<string, IDataItem>();

        private readonly ConcurrentDictionary<string, IObservation> _currentObservations = new ConcurrentDictionary<string, IObservation>();
        private readonly ConcurrentDictionary<string, IEnumerable<IObservation>> _currentConditions = new ConcurrentDictionary<string, IEnumerable<IObservation>>();

        // Change-detection state kept alongside the current values. Changes are detected by comparing values
        // (not ChangeId hashes, which also include the Device / DataItem key as sent and so never matched the
        // stored value when an Observation was addressed by Name, and cost an MD5 per observation)
        private readonly ConcurrentDictionary<string, CurrentObservationState> _currentObservationStates = new ConcurrentDictionary<string, CurrentObservationState>();
        private readonly ConcurrentDictionary<string, CurrentConditionState> _currentConditionStates = new ConcurrentDictionary<string, CurrentConditionState>();

        private static readonly string _conditionUnavailable = ConditionLevel.UNAVAILABLE.ToString();

        // DeviceUuid:DataItemKey lookups that found no DataItem, with the Device instance that was searched
        private const int MaxMissingDataItemKeys = 10000;
        private readonly ConcurrentDictionary<string, IDevice> _missingDataItemKeys = new ConcurrentDictionary<string, IDevice>();
        private MTConnectAgentMetrics _metrics;
        private readonly string _uuid;
        private readonly ulong _instanceId;
        private readonly TimeZoneInfo _timeZoneInfo;
        private long _deviceModelChangeTime;
        private Version _version;
        private Version _mtconnectVersion;
        private Agent _agent;
        private string _sender;
        private System.Timers.Timer _informationUpdateTimer;
        private bool _updateInformation;


        #region "Properties"

        /// <summary>
        /// Gets a representation of the specific instance of the Agent.
        /// </summary>
        public ulong InstanceId => _instanceId;

        /// <summary>
        /// Gets the Configuration associated with the Agent
        /// </summary>
        public IAgentConfiguration Configuration => _configuration;

        /// <summary>
        /// Gets the Information associated with the Agent
        /// </summary>
        public MTConnectAgentInformation Information => _information;

        /// <summary>
        /// Gets the Metrics associated with the Agent
        /// </summary>
        public MTConnectAgentMetrics Metrics => _metrics;

        /// <summary>
        /// Gets or Sets the Agent Device that represents the MTConnect Agent
        /// </summary>
        public Agent Agent => _agent;

        /// <summary>
        /// Gets the UUID that uniquely identifies the Agent
        /// </summary>
        public string Uuid => _uuid;

        /// <summary>
        /// Gets the Agent Version
        /// </summary>
        public Version Version => _version;

        /// <summary>
        /// Gets the MTConnect Version that the Agent is using.
        /// </summary>
        public Version MTConnectVersion
        {
            get => _mtconnectVersion;
            set
            {
                var version = value;
                if (version == null) version = MTConnectVersions.Max;

                _mtconnectVersion = version;
                if (_agent != null) _agent.MTConnectVersion = _mtconnectVersion;
            }
        }

        /// <summary>
        /// Gets the Sender that is hosting the Agent
        /// </summary>
        public string Sender
        {
            get
            {
                if (string.IsNullOrEmpty(_sender)) _sender = System.Net.Dns.GetHostName();
                return _sender;
            }
        }

        /// <summary>
        /// Get the TimeZone that is configured to Output
        /// </summary>
        public TimeZoneInfo TimeZoneOutput => _timeZoneInfo;

        /// <summary>
        /// A timestamp in 8601 format of the last update of the Device information for any device.
        /// </summary>
        public DateTime DeviceModelChangeTime => _deviceModelChangeTime.ToDateTime();


        /// <summary>
        /// The Function to use to Process Observations. This can be used to transform values or trigger custom actions
        /// </summary>
        public Func<ProcessObservation, IObservationInput> ProcessObservationFunction { get; set; }

        /// <summary>
        /// The Function to use to Process Assets. This can be used to transform values or trigger custom actions
        /// </summary>
        public Func<IAsset, IAsset> ProcessAssetFunction { get; set; }

        #endregion

        #region "Events"

        /// <summary>
        /// Raised when a new Device is added to the Agent
        /// </summary>
        public event EventHandler<IDevice> DeviceAdded;

        /// <summary>
        /// Raised when a new Observation is attempted to be added to the Agent
        /// </summary>
        public event EventHandler<IObservationInput> ObservationReceived;

        /// <summary>
        /// Raised when a new Observation is added to the Agent
        /// </summary>
        public event EventHandler<IObservation> ObservationAdded;

        /// <summary>
        /// Raised when a new Asset is attempted to be added to the Agent
        /// </summary>
#pragma warning disable CS0067 // event is part of the public API surface, raised by subclasses
        public event EventHandler<IAsset> AssetReceived;
#pragma warning restore CS0067

        /// <summary>
        /// Raised when a new Asset is added to the Agent
        /// </summary>
        public event EventHandler<IAsset> AssetAdded;


        /// <summary>
        /// Raised when an Invalid Device is Added
        /// </summary>
        public event MTConnectDeviceValidationHandler InvalidDeviceAdded;

        /// <summary>
        /// Raised when an Invalid Component is Added
        /// </summary>
        public event MTConnectComponentValidationHandler InvalidComponentAdded;

        /// <summary>
        /// Raised when an Invalid Composition is Added
        /// </summary>
        public event MTConnectCompositionValidationHandler InvalidCompositionAdded;

        /// <summary>
        /// Raised when an Invalid DataItem is Added
        /// </summary>
        public event MTConnectDataItemValidationHandler InvalidDataItemAdded;

        /// <summary>
        /// Raised when an Invalid Observation is Added
        /// </summary>
        public event MTConnectObservationValidationHandler InvalidObservationAdded;

        /// <summary>
        /// Raised when an Invalid Asset is Added
        /// </summary>
        public event MTConnectAssetValidationHandler InvalidAssetAdded;

        #endregion

        #region "Constructors"

        /// <summary>
        /// Initializes a new Agent with a default configuration.
        /// </summary>
        /// <param name="uuid">An optional UUID for the Agent; when omitted, one is generated.</param>
        /// <param name="instanceId">The InstanceId identifying the lifetime of the Agent buffer; when <c>0</c>, a new value is created.</param>
        /// <param name="deviceModelChangeTime">The timestamp, in Unix ticks, of the most recent Device model change.</param>
        /// <param name="initializeAgentDevice">When <c>true</c>, the built-in Agent Device is added during construction.</param>
        public MTConnectAgent(
            string uuid = null,
            ulong instanceId = 0,
            long deviceModelChangeTime = 0,
            bool initializeAgentDevice = true
            )
        {
            _uuid = !string.IsNullOrEmpty(uuid) ? uuid : Guid.NewGuid().ToString();
            _instanceId = instanceId > 0 ? instanceId : CreateInstanceId();
            _configuration = new AgentConfiguration();
            _information = new MTConnectAgentInformation(_uuid, _instanceId, _deviceModelChangeTime);
            _deviceModelChangeTime = deviceModelChangeTime;
            _mtconnectVersion = MTConnectVersions.Max;
            _version = GetAgentVersion();
            _timeZoneInfo = GetTimeZone(_configuration);
            InitializeAgentDevice(initializeAgentDevice);
        }

        /// <summary>
        /// Initializes a new Agent with an explicit configuration.
        /// </summary>
        /// <param name="configuration">The Agent configuration; when <c>null</c>, a default configuration is used.</param>
        /// <param name="uuid">An optional UUID for the Agent; when omitted, one is generated.</param>
        /// <param name="instanceId">The InstanceId identifying the lifetime of the Agent buffer; when <c>0</c>, a new value is created.</param>
        /// <param name="deviceModelChangeTime">The timestamp, in Unix ticks, of the most recent Device model change.</param>
        /// <param name="initializeAgentDevice">When <c>true</c>, the built-in Agent Device is added during construction.</param>
        public MTConnectAgent(
            IAgentConfiguration configuration,
            string uuid = null,
            ulong instanceId = 0,
            long deviceModelChangeTime = 0,
            bool initializeAgentDevice = true
            )
        {
            _uuid = !string.IsNullOrEmpty(uuid) ? uuid : Guid.NewGuid().ToString();
            _instanceId = instanceId > 0 ? instanceId : CreateInstanceId();
            _configuration = configuration != null ? configuration : new AgentConfiguration();
            if (!string.IsNullOrEmpty(_configuration.Sender))
                _sender = _configuration.Sender;
            _information = new MTConnectAgentInformation(_uuid, _instanceId, _deviceModelChangeTime);
            _deviceModelChangeTime = deviceModelChangeTime;
            _mtconnectVersion = _configuration != null && _configuration.DefaultVersion != null ? _configuration.DefaultVersion : MTConnectVersions.Max;
            _version = GetAgentVersion();
            _timeZoneInfo = GetTimeZone(_configuration);
            InitializeAgentDevice(initializeAgentDevice);
        }


        /// <summary>
        /// Start the MTConnect Agent
        /// </summary>
        public void Start()
        {
            if (_configuration.EnableMetrics)
            {
                _metrics = new MTConnectAgentMetrics(TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1));
                _metrics.DeviceMetricsUpdated += DeviceMetricsUpdated;
            }

            StartAgentInformationUpdateTimer();
        }

        /// <summary>
        /// Stop the MTConnect Agent
        /// </summary>
        public void Stop()
        {
            if (_metrics != null) _metrics.Dispose();
            StopAgentInformationUpdateTimer();
        }

        /// <summary>
        /// Stop the Agent and release its resources.
        /// </summary>
        public void Dispose()
        {
            Stop();
        }

        #endregion

        #region "Initialization"

        /// <summary>
        /// Create the built-in Agent Device that represents the Agent itself in the Information Model and register its keys.
        /// </summary>
        /// <param name="initializeDataItems">When <c>true</c>, the Agent Device DataItems are initialized with their default observations.</param>
        protected void InitializeAgentDevice(bool initializeDataItems = true)
        {
            if (_configuration.EnableAgentDevice)
            {
                _agent = new Agent(this);
                _agent.InitializeDataItems();
                _agent.Hash = _agent.GenerateHash();

                // Add Name and UUID to DeviceKey dictionary
                _deviceKeys.TryRemove(_agent.Name.ToLower(), out _);
                _deviceKeys.TryAdd(_agent.Name.ToLower(), _agent.Uuid);
                _deviceKeys.TryRemove(_agent.Uuid, out _);
                _deviceKeys.TryAdd(_agent.Uuid, _agent.Uuid);

                // Update Cached DataItems
                _deviceDataItems.TryRemove(_agent.Uuid, out _);
                _deviceDataItems.TryAdd(_agent.Uuid, _agent.GetDataItems());
                _deviceDataItemIds.TryRemove(_agent.Uuid, out _);
                _deviceDataItemIds.TryAdd(_agent.Uuid, _agent.GetDataItems().Select(o => o.Id));

                if (initializeDataItems)
                {
                    _agent.InitializeObservations();
                }
            }
        }

        internal void UpdateAgentDevice()
        {
            if (_agent != null)
            {
                // Update Cached DataItems
                _deviceDataItems.TryRemove(_agent.Uuid, out _);
                _deviceDataItems.TryAdd(_agent.Uuid, _agent.GetDataItems());
                _deviceDataItemIds.TryRemove(_agent.Uuid, out _);
                _deviceDataItemIds.TryAdd(_agent.Uuid, _agent.GetDataItems().Select(o => o.Id));
            }
        }

        #endregion

        #region "Entities"

        /// <summary>
        /// Resolve a Device key to its canonical Device UUID, accepting either a Device Name or UUID and falling back to a case-insensitive Name match.
        /// </summary>
        /// <param name="deviceKey">The Name or UUID of the Device.</param>
        /// <returns>The canonical Device UUID, or <c>null</c> if the key cannot be resolved.</returns>
        public string GetDeviceUuid(string deviceKey)
        {
            if (!string.IsNullOrEmpty(deviceKey))
            {
                // Lookup Device Uuid or Name
                if (_deviceKeys.TryGetValue(deviceKey, out var deviceUuid))
                {
                    return deviceUuid;
                }

                // Check for Case-Insensitive Device Name
                else if (_deviceKeys.TryGetValue(deviceKey.ToLower(), out deviceUuid))
                {
                    return deviceUuid;
                }
            }

            return null;
        }

        /// <summary>
        /// Project a set of Devices to the requested MTConnect Version, dropping any Device that is not valid for that Version.
        /// </summary>
        /// <param name="devices">The Devices to project.</param>
        /// <param name="mtconnectVersion">The target MTConnect Version; when <c>null</c>, the Agent's current Version is used.</param>
        /// <returns>The projected Devices.</returns>
        protected List<IDevice> ProcessDevices(IEnumerable<IDevice> devices, Version mtconnectVersion = null)
        {
            var objs = new List<IDevice>();

            if (!devices.IsNullOrEmpty())
            {
                foreach (var device in devices)
                {
                    var processedDevice = Device.Process(device, mtconnectVersion != null ? mtconnectVersion : MTConnectVersion);
                    if (processedDevice != null) objs.Add(processedDevice);
                }
            }

            return objs;
        }


        /// <inheritdoc />
        public IDevice GetDevice(string deviceKey)
        {
            var deviceUuid = GetDeviceUuid(deviceKey);
            if (deviceUuid != null)
            {
                IDevice device = null;
                if (_agent != null && deviceUuid == _agent.Uuid) device = _agent;
                if (device == null) _devices.TryGetValue(deviceUuid, out device);
                if (device != null)
                {
                    return device;
                }
            }

            return null;
        }

        /// <inheritdoc />
        public IDevice GetDevice(string deviceKey, Version mtconnectVersion)
        {
            var deviceUuid = GetDeviceUuid(deviceKey);
            if (deviceUuid != null)
            {
                IDevice device = null;
                if (_agent != null && deviceUuid == _agent.Uuid) device = _agent;
                if (device == null) _devices.TryGetValue(deviceUuid, out device);
                if (device != null)
                {
                    return Device.Process(device, mtconnectVersion != null ? mtconnectVersion : MTConnectVersion);
                }
            }

            return null;
        }

        /// <inheritdoc />
        public IEnumerable<IDevice> GetDevices()
        {
            var allDevices = new List<IDevice>();
            if (_agent != null) allDevices.Add(_agent);
            var devices = _devices.Select(o => o.Value).ToList();
            if (!devices.IsNullOrEmpty()) allDevices.AddRange(devices);

            if (!allDevices.IsNullOrEmpty())
            {
                return allDevices;
            }

            return null;
        }

        /// <inheritdoc />
        public IEnumerable<IDevice> GetDevices(Version mtconnectVersion)
        {
            var allDevices = new List<IDevice>();
            if (_agent != null) allDevices.Add(_agent);
            var devices = _devices.Select(o => o.Value).ToList();
            if (!devices.IsNullOrEmpty()) allDevices.AddRange(devices);

            if (!allDevices.IsNullOrEmpty())
            {
                return ProcessDevices(allDevices, mtconnectVersion);
            }

            return null;
        }

        /// <inheritdoc />
        public IEnumerable<IDevice> GetDevices(string deviceType)
        {
            var allDevices = new List<IDevice>();

            if (!string.IsNullOrEmpty(deviceType))
            {
                switch (deviceType)
                {
                    case Agent.TypeId:
                        if (_agent != null) allDevices.Add(_agent);
                        break;

                    case Device.TypeId:
                        var devices = _devices.Select(o => o.Value).ToList();
                        if (!devices.IsNullOrEmpty()) allDevices.AddRange(devices);
                        break;
                }
            }
            else
            {
                if (_agent != null) allDevices.Add(_agent);
                var devices = _devices.Select(o => o.Value).ToList();
                if (!devices.IsNullOrEmpty()) allDevices.AddRange(devices);
            }

            if (!allDevices.IsNullOrEmpty())
            {
                return allDevices;
            }

            return null;
        }

        /// <inheritdoc />
        public IEnumerable<IDevice> GetDevices(string deviceType, Version mtconnectVersion)
        {
            var allDevices = new List<IDevice>();

            if (!string.IsNullOrEmpty(deviceType))
            {
                switch (deviceType)
                {
                    case Agent.TypeId:
                        if (_agent != null) allDevices.Add(_agent);
                        break;

                    case Device.TypeId:
                        var devices = _devices.Select(o => o.Value).ToList();
                        if (!devices.IsNullOrEmpty()) allDevices.AddRange(devices);
                        break;
                }
            }
            else
            {
                if (_agent != null) allDevices.Add(_agent);
                var devices = _devices.Select(o => o.Value).ToList();
                if (!devices.IsNullOrEmpty()) allDevices.AddRange(devices);
            }

            if (!allDevices.IsNullOrEmpty())
            {
                return ProcessDevices(allDevices, mtconnectVersion);
            }

            return null;
        }


        /// <inheritdoc />
        public IDataItem GetDataItem(string deviceKey, string dataItemKey)
        {
            if (!string.IsNullOrEmpty(deviceKey) && !string.IsNullOrEmpty(dataItemKey))
            {
                // Lookup DeviceUuid from deviceKey
                var deviceUuid = GetDeviceUuid(deviceKey);
                if (!string.IsNullOrEmpty(deviceUuid))
                {
                    var lookupKey = deviceUuid + ":" + dataItemKey;

                    // Lookup DataItemId from DeviceUuid:DataItemKey
                    if (_dataItemKeys.TryGetValue(lookupKey, out var dataItemId))
                    {
                        // Lookup DataItem from cached list
                        if (_dataItems.TryGetValue(dataItemId, out var dataItem))
                        {
                            return dataItem;
                        }
                    }
                    else
                    {
                        // Get Device From DeviceBuffer
                        _devices.TryGetValue(deviceKey, out var device);
                        if (device == null && deviceUuid == _uuid) device = _agent;

                        // A key already known to be missing from this same Device instance is not searched again
                        // (re-adding / updating the Device replaces the instance, which invalidates the entry)
                        if (device != null && _missingDataItemKeys.TryGetValue(lookupKey, out var missingFromDevice) && ReferenceEquals(missingFromDevice, device))
                        {
                            return null;
                        }

                        // Get DataItem from Device DataItemKey
                        var dataItem = GetDataItemFromKey(device, dataItemKey);
                        if (dataItem == null && device != null)
                        {
                            if (_missingDataItemKeys.Count >= MaxMissingDataItemKeys) _missingDataItemKeys.Clear();
                            _missingDataItemKeys[lookupKey] = device;
                        }

                        if (dataItem != null)
                        {
                            // Update DataItem in cached list
                            if (!_dataItems.ContainsKey(dataItem.Id))
                            {
                                _dataItems.TryAdd(dataItem.Id, dataItem);
                            }

                            // Update DataItemKey in cached list
                            _dataItemKeys.TryAdd(lookupKey, dataItem.Id);

                            return dataItem;
                        }
                    }
                }
            }

            return null;
        }

        private IDataItem GetDataItemFromKey(IDevice device, string key)
        {
            if (device != null)
            {
                // Get list of all DataItems for Device
                var dataItems = device.GetDataItems();
                if (!dataItems.IsNullOrEmpty())
                {
                    // Check DataItem ID
                    var dataItem = dataItems.FirstOrDefault(o => o.Id == key);

                    // Check DataItem Name
                    if (dataItem == null) dataItem = dataItems.FirstOrDefault(o => o.Name == key);

                    // Check DataItem Source DataItemId
                    if (dataItem == null) dataItem = dataItems.FirstOrDefault(o => o.Source != null && o.Source.DataItemId == key);

                    // Check DataItem Source Value
                    if (dataItem == null) dataItem = dataItems.FirstOrDefault(o => o.Source != null && o.Source.Value == key);

                    // Return DataItem
                    return dataItem;
                }
            }

            return null;
        }

        /// <summary>
        /// Get all DataItems belonging to the specified Device.
        /// </summary>
        /// <param name="deviceKey">The Name or UUID of the Device.</param>
        /// <returns>The Device's DataItems, or <c>null</c> if the Device cannot be resolved.</returns>
        public IEnumerable<IDataItem> GetDataItems(string deviceKey)
        {
            if (!string.IsNullOrEmpty(deviceKey))
            {
                // Lookup DeviceUuid from deviceKey
                var deviceUuid = GetDeviceUuid(deviceKey);
                if (!string.IsNullOrEmpty(deviceUuid))
                {
                    if (_deviceDataItems.TryGetValue(deviceUuid, out var dataItems))
                    {
                        return dataItems;
                    }
                }
            }

            return null;
        }


        /// <inheritdoc />
        public IEnumerable<IObservationOutput> GetCurrentObservations(Version mtconnectVersion = null)
        {
            var observations = new List<IObservationOutput>();

            var version = mtconnectVersion != null ? mtconnectVersion : MTConnectVersion;

            var allDevices = new List<IDevice>();
            if (_agent != null) allDevices.Add(_agent);
            var devices = GetDevices(version);
            if (!devices.IsNullOrEmpty()) allDevices.AddRange(devices);

            if (!allDevices.IsNullOrEmpty())
            {
                foreach (var device in allDevices)
                {
                    observations.AddRange(GetCurrentObservations(device.Uuid, version));
                }
            }

            return observations;
        }

        /// <inheritdoc />
        public IEnumerable<IObservationOutput> GetCurrentObservations(string deviceKey, Version mtconnectVersion = null)
        {
            var observations = new List<IObservationOutput>();

            var version = mtconnectVersion != null ? mtconnectVersion : MTConnectVersion;

            var device = GetDevice(deviceKey, version);
            if (device != null)
            {
                var dataItems = GetDataItems(device.Uuid);
                if (!dataItems.IsNullOrEmpty())
                {
                    foreach (var dataItem in dataItems)
                    {
                        var hash = $"{device.Uuid}:{dataItem.Id}";

                        if (dataItem.Category == DataItemCategory.CONDITION)
                        {
                            if (_currentConditions.TryGetValue(hash, out var observationInputs))
                            {
                                if (!observationInputs.IsNullOrEmpty())
                                {
                                    foreach (var observationInput in observationInputs)
                                    {
                                        observations.Add(CreateObservation(dataItem, observationInput));
                                    }
                                }
                            }
                        }
                        else
                        {
                            if (_currentObservations.TryGetValue(hash, out var observationInput))
                            {
                                observations.Add(CreateObservation(dataItem, observationInput));
                            }
                        }
                    }
                }
            }

            return observations;
        }

        /// <inheritdoc />
        public IEnumerable<IObservationOutput> GetCurrentObservations(string deviceKey, string dataItemKey, Version mtconnectVersion = null)
        {
            var observations = new List<IObservationOutput>();

            var version = mtconnectVersion != null ? mtconnectVersion : MTConnectVersion;

            var device = GetDevice(deviceKey, version);
            if (device != null)
            {
                var dataItem = GetDataItem(device.Uuid, dataItemKey);
                if (dataItem != null)
                {
                    var hash = $"{device.Uuid}:{dataItem.Id}";

                    if (dataItem.Category == DataItemCategory.CONDITION)
                    {
                        if (_currentConditions.TryGetValue(hash, out var observationInputs))
                        {
                            if (!observationInputs.IsNullOrEmpty())
                            {
                                foreach (var observationInput in observationInputs)
                                {
                                    observations.Add(CreateObservation(dataItem, observationInput));
                                }
                            }
                        }
                    }
                    else
                    {
                        if (_currentObservations.TryGetValue(hash, out var observationInput))
                        {
                            observations.Add(CreateObservation(dataItem, observationInput));
                        }
                    }
                }
            }

            return observations;
        }

        private IObservationOutput CreateObservation(IDataItem dataItem, IObservation observation)
        {
            var observationOutput = new ObservationOutput();
            observationOutput._dataItem = dataItem;
            if (dataItem.Device != null) observationOutput._deviceUuid = dataItem.Device.Uuid;
            observationOutput._dataItemId = dataItem.Id;
            observationOutput._category = dataItem.Category;
            observationOutput._representation = dataItem.Representation;
            observationOutput._type = dataItem.Type;
            observationOutput._subType = dataItem.SubType;
            observationOutput._name = dataItem.Name;
            observationOutput._compositionId = dataItem.CompositionId;
            observationOutput._instanceId = _instanceId;
            observationOutput._sequence = observation.Sequence;
            observationOutput._timestamp = observation.Timestamp;
            observationOutput._quality = observation.Quality;
            observationOutput._deprecated = observation.Deprecated;
            observationOutput._extended = observation.Extended;
            observationOutput._values = observation.Values?.ToArray();
            return observationOutput;
        }


        /// <inheritdoc />
        public virtual IEnumerable<IAsset> GetAssets(Version mtconnectVersion = null)
        {
            return null;
        }

        /// <inheritdoc />
        public virtual IEnumerable<IAsset> GetAssets(string deviceKey, Version mtconnectVersion = null)
        {
            return null;
        }

        /// <summary>
        /// Remove the Asset with the specified Asset ID
        /// </summary>
        /// <param name="assetId">The ID of the Asset to remove</param>
        /// <param name="timestamp">The Timestamp of when the Asset was removed in Unix Ticks (1/10,000 of a millisecond)</param>
        /// <returns>Returns True if the Asset was successfully removed</returns>
        public virtual bool RemoveAsset(string assetId, long timestamp = 0)
        {
            return false;
        }

        /// <summary>
        /// Remove the Asset with the specified Asset ID
        /// </summary>
        /// <param name="assetId">The ID of the Asset to remove</param>
        /// <param name="timestamp">The Timestamp of when the Asset was removed</param>
        /// <returns>Returns True if the Asset was successfully removed</returns>
        public virtual bool RemoveAsset(string assetId, DateTime timestamp)
        {
            return false;
        }


        /// <summary>
        /// Remove all Assets with the specified Type
        /// </summary>
        /// <param name="assetType">The Type of the Assets to remove</param>
        /// <param name="timestamp">The Timestamp of when the Assets were removed in Unix Ticks (1/10,000 of a millisecond)</param>
        /// <returns>Returns True if the Assets were successfully removed</returns>
        public virtual bool RemoveAllAssets(string assetType, long timestamp = 0)
        {
            return false;
        }

        /// <summary>
        /// Remove all Assets with the specified Type
        /// </summary>
        /// <param name="assetType">The Type of the Assets to remove</param>
        /// <param name="timestamp">The Timestamp of when the Assets were removed</param>
        /// <returns>Returns True if the Assets were successfully removed</returns>
        public virtual bool RemoveAllAssets(string assetType, DateTime timestamp)
        {
            return false;
        }

        #endregion

        #region "Add"

        #region "Internal"

        /// <summary>
        /// Seed every DataItem of the given Device with an initial <c>UNAVAILABLE</c> observation so the Device has a complete current state immediately after it is added.
        /// </summary>
        /// <param name="device">The Device whose DataItems are initialized.</param>
        /// <param name="timestamp">The timestamp, in Unix ticks, applied to the initial observations; when <c>0</c>, the current time is used.</param>
        public virtual void InitializeDataItems(IDevice device, long timestamp = 0)
        {
            if (device != null)
            {
                // Get All DataItems for the Device
                var dataItems = device.GetDataItems();
                if (!dataItems.IsNullOrEmpty())
                {
                    var ts = timestamp > 0 ? timestamp : UnixDateTime.Now;

                    foreach (var dataItem in dataItems)
                    {
                        // Add Unavailable Observation to ObservationBuffer
                        var observation = new ObservationInput();
                        observation.DeviceKey = device.Uuid;
                        observation.DataItemKey = dataItem.Id;
                        observation.Timestamp = ts;

                        var values = new List<ObservationValue>();

                        var valueType = dataItem.Category == DataItemCategory.CONDITION ? ValueKeys.Level : ValueKeys.Result;
                        var value = !string.IsNullOrEmpty(dataItem.InitialValue) ? dataItem.InitialValue : Observation.Unavailable;
                        values.Add(new ObservationValue(valueType, value));

                        // Add Required Values
                        switch (dataItem.Representation)
                        {
                            case DataItemRepresentation.DATA_SET: values.Add(new ObservationValue(ValueKeys.Count, 0)); break;
                            case DataItemRepresentation.TABLE: values.Add(new ObservationValue(ValueKeys.Count, 0)); break;
                            case DataItemRepresentation.TIME_SERIES: values.Add(new ObservationValue(ValueKeys.SampleCount, 0)); break;
                        }

                        observation.Values = values;

                        AddObservation(device.Uuid, observation);
                    }
                }
            }
        }


        /// <summary>
        /// Determine whether a new observation should be stored by applying the DataItem's period and delta filters against the current observation, always accepting Discrete DataItems and first observations.
        /// </summary>
        /// <param name="deviceUuid">The UUID of the Device that owns the DataItem.</param>
        /// <param name="dataItem">The DataItem the observation is reported for.</param>
        /// <param name="observation">The incoming observation input.</param>
        /// <returns><c>true</c> if the observation passes the filters and should be stored; otherwise <c>false</c>.</returns>
        protected bool CheckCurrentObservation(string deviceUuid, IDataItem dataItem, IObservationInput observation)
        {
            if (_currentObservations != null && observation != null && !string.IsNullOrEmpty(deviceUuid) && dataItem != null)
            {
                var hash = GetCurrentKey(deviceUuid, dataItem);

                _currentObservationStates.TryGetValue(hash, out var existingState);
                if (observation != null && existingState != null)
                {
                    var timestamp = observation.Timestamp;
                    var existingTimestamp = existingState.Input.Timestamp;

                    var existingObservationInput = existingState.Input;

                    // Check Filters
                    var update = FilterPeriod(dataItem, timestamp, existingTimestamp);
                    if (update) update = FilterDelta(dataItem, observation, existingObservationInput);

                    // Update if Filters are passed or if the DataItem is set to Discrete
                    if (update || dataItem.Discrete)
                    {
                        return true;
                    }
                }
                else
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Determine whether a new condition observation changes the current condition state for the DataItem and therefore should be stored.
        /// </summary>
        /// <param name="deviceUuid">The UUID of the Device that owns the DataItem.</param>
        /// <param name="dataItem">The condition DataItem the observation is reported for.</param>
        /// <param name="observation">The incoming condition observation input.</param>
        /// <returns><c>true</c> if the condition state changes and the observation should be stored; otherwise <c>false</c>.</returns>
        protected bool CheckCurrentCondition(string deviceUuid, IDataItem dataItem, IObservationInput observation)
        {
            if (_currentConditions != null && observation != null && !string.IsNullOrEmpty(deviceUuid) && dataItem != null)
            {
                var observations = new List<IObservationInput>();
                var addedNew = false;
                var i = 0;

                // Get Existing Condition Observations for DataItem
                var hash = GetCurrentKey(deviceUuid, dataItem);

                _currentConditionStates.TryGetValue(hash, out var existingState);
                var existingObsevationInputs = existingState?.Inputs;

                if (existingObsevationInputs.IsNullOrEmpty() || !existingObsevationInputs.Any(o => SameValues(o, observation)))
                {
                    addedNew = true;
                    observations.Add(observation);
                    i++;
                }


                // Add previous Condition Observations (if new Condition is not NORMAL or UNAVAILABLE)
                if (!existingObsevationInputs.IsNullOrEmpty())
                {
                    var conditionLevelValue = observation.GetValue(ValueKeys.Level);
                    var conditionLevel = conditionLevelValue.ConvertEnum<ConditionLevel>();
                    var nativeCode = observation.GetValue(ValueKeys.NativeCode);

                    if (!(conditionLevel == ConditionLevel.NORMAL && string.IsNullOrEmpty(nativeCode)) && conditionLevel != ConditionLevel.UNAVAILABLE)
                    {
                        foreach (var existingObsevationInput in existingObsevationInputs)
                        {
                            var existingLevel = existingObsevationInput.GetValue(ValueKeys.Level);
                            var existingNativeCode = existingObsevationInput.GetValue(ValueKeys.NativeCode);

                            if (!string.IsNullOrEmpty(existingNativeCode) && existingNativeCode != nativeCode && existingLevel != _conditionUnavailable)
                            {
                                observations.Insert(i, existingObsevationInput);
                                i++;
                            }
                            else
                            {
                                if (!addedNew)
                                {
                                    observations.Insert(i, existingObsevationInput);
                                    i++;
                                }
                            }
                        }
                    }
                }

                if (!observations.IsNullOrEmpty())
                {
                    // If the resulting set of conditions differs from the current set, then update the current list
                    if (existingObsevationInputs.IsNullOrEmpty() || !SameConditionSet(existingObsevationInputs, observations))
                    {
                        return true;
                    }
                }
            }

            return false;
        }


        /// <summary>
        /// Replace the cached current observation for the given Device and DataItem with the supplied observation.
        /// </summary>
        /// <param name="deviceUuid">The UUID of the Device that owns the DataItem.</param>
        /// <param name="dataItem">The DataItem the observation is reported for.</param>
        /// <param name="observation">The observation to record as the current value.</param>
        /// <returns><c>true</c> if the current observation cache was updated.</returns>
        protected bool UpdateCurrentObservation(string deviceUuid, IDataItem dataItem, IObservation observation)
        {
            if (_currentObservations != null && observation != null && !string.IsNullOrEmpty(deviceUuid) && dataItem != null)
            {
                var hash = GetCurrentKey(deviceUuid, dataItem);

                _currentObservationStates[hash] = new CurrentObservationState(new ObservationInput(observation));

                _currentObservations.TryRemove(hash, out var _);
                return _currentObservations.TryAdd(hash, observation);
            }

            return false;
        }

        /// <summary>
        /// Update the cached current condition state for the given Device and DataItem with the supplied condition observation.
        /// </summary>
        /// <param name="deviceUuid">The UUID of the Device that owns the DataItem.</param>
        /// <param name="dataItem">The condition DataItem the observation is reported for.</param>
        /// <param name="observation">The condition observation to record in the current state.</param>
        /// <returns><c>true</c> if the current condition cache was updated.</returns>
        protected bool UpdateCurrentCondition(string deviceUuid, IDataItem dataItem, IObservation observation)
        {
            if (_currentConditions != null && observation != null && !string.IsNullOrEmpty(deviceUuid) && dataItem != null)
            {
                var observations = new List<IObservation>();
                var addedNew = false;
                var i = 0;

                // Get Existing Condition Observations for DataItem
                var hash = GetCurrentKey(deviceUuid, dataItem);

                _currentConditionStates.TryGetValue(hash, out var existingState);

                var observationInput = new ObservationInput(observation);
                var observationInputs = new List<IObservationInput>();

                var existingObservations = existingState?.Observations;
                var existingObservationInputs = existingState?.Inputs;

                if (existingObservationInputs.IsNullOrEmpty() || !existingObservationInputs.Any(o => SameValues(o, observationInput)))
                {
                    addedNew = true;
                    observations.Add(observation);
                    observationInputs.Add(observationInput);
                    i++;
                }


                // Add previous Condition Observations (if new Condition is not NORMAL or UNAVAILABLE)
                if (!existingObservationInputs.IsNullOrEmpty())
                {
                    var conditionLevelValue = observation.GetValue(ValueKeys.Level);
                    var conditionLevel = conditionLevelValue.ConvertEnum<ConditionLevel>();
                    var conditionId = observation.GetValue(ValueKeys.ConditionId);

                    if (!(conditionLevel == ConditionLevel.NORMAL && string.IsNullOrEmpty(conditionId)) && conditionLevel != ConditionLevel.UNAVAILABLE)
                    {
                        // Inputs and Observations are stored as parallel lists (same order)
                        for (var j = 0; j < existingObservationInputs.Count; j++)
                        {
                            var existingObservationInput = existingObservationInputs[j];
                            var existingLevel = existingObservationInput.GetValue(ValueKeys.Level);
                            var existingConditionId = existingObservationInput.GetValue(ValueKeys.ConditionId);

                            if ((!string.IsNullOrEmpty(existingConditionId) && existingConditionId != conditionId && existingLevel != _conditionUnavailable) || !addedNew)
                            {
                                observations.Insert(i, existingObservations[j]);
                                observationInputs.Insert(i, existingObservationInput);
                                i++;
                            }
                        }
                    }
                }

                if (!observations.IsNullOrEmpty())
                {
                    _currentConditionStates[hash] = new CurrentConditionState(observations, observationInputs);

                    _currentConditions.TryRemove(hash, out var _);
                    return _currentConditions.TryAdd(hash, observations);
                }
            }

            return false;
        }

        // DeviceUuid:DataItemId keys cached per DataItem instance (built once instead of on every observation)
        private sealed class CurrentKey
        {
            public readonly string DeviceUuid;
            public readonly string DataItemId;
            public readonly string Key;

            public CurrentKey(string deviceUuid, string dataItemId, string key) { DeviceUuid = deviceUuid; DataItemId = dataItemId; Key = key; }
        }

        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IDataItem, CurrentKey> _currentKeys = new System.Runtime.CompilerServices.ConditionalWeakTable<IDataItem, CurrentKey>();

        private string GetCurrentKey(string deviceUuid, IDataItem dataItem)
        {
            if (_currentKeys.TryGetValue(dataItem, out var cached) && cached.DeviceUuid == deviceUuid && cached.DataItemId == dataItem.Id)
            {
                return cached.Key;
            }

            var key = $"{deviceUuid}:{dataItem.Id}";
            _currentKeys.Remove(dataItem);
            try { _currentKeys.Add(dataItem, new CurrentKey(deviceUuid, dataItem.Id, key)); } catch (ArgumentException) { }
            return key;
        }

        private sealed class CurrentObservationState
        {
            public readonly IObservationInput Input;

            public CurrentObservationState(IObservationInput input) { Input = input; }
        }

        private sealed class CurrentConditionState
        {
            public readonly List<IObservation> Observations;
            public readonly List<IObservationInput> Inputs;

            public CurrentConditionState(List<IObservation> observations, List<IObservationInput> inputs)
            {
                Observations = observations;
                Inputs = inputs;
            }

        }

        // True when both inputs carry the same values (Key = Value pairs, in any order)
        private static bool SameValues(IObservationInput a, IObservationInput b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;

            var aValues = a.Values;
            var bValues = b.Values;
            if (aValues == null || bValues == null) return aValues == null && bValues == null;

            var aCount = 0;
            foreach (var value in aValues) aCount++;
            var bCount = 0;
            foreach (var value in bValues) bCount++;
            if (aCount != bCount) return false;

            if (aCount <= 8)
            {
                // Small sets (the common case): nested scan without allocating
                foreach (var value in aValues)
                {
                    var found = false;
                    foreach (var other in bValues)
                    {
                        if (other.Key == value.Key)
                        {
                            if (other.Value != value.Value) return false;
                            found = true;
                            break;
                        }
                    }
                    if (!found) return false;
                }
                return true;
            }

            var lookup = new Dictionary<string, string>(bCount);
            foreach (var value in bValues) if (value.Key != null) lookup[value.Key] = value.Value;
            foreach (var value in aValues)
            {
                if (value.Key == null || !lookup.TryGetValue(value.Key, out var other) || other != value.Value) return false;
            }
            return true;
        }

        // True when two condition sets hold the same conditions (compared in NativeCode order)
        private static bool SameConditionSet(IList<IObservationInput> a, IList<IObservationInput> b)
        {
            if (a.Count != b.Count) return false;

            var orderedA = a.OrderBy(o => o.GetValue(ValueKeys.NativeCode)).ToList();
            var orderedB = b.OrderBy(o => o.GetValue(ValueKeys.NativeCode)).ToList();
            for (var i = 0; i < orderedA.Count; i++)
            {
                if (!SameValues(orderedA[i], orderedB[i])) return false;
            }
            return true;
        }


        private static bool FilterPeriod(IDataItem dataItem, long newTimestamp, long existingTimestamp)
        {
            if (dataItem != null)
            {
                if (!dataItem.Filters.IsNullOrEmpty())
                {
                    foreach (var filter in dataItem.Filters)
                    {
                        if (filter.Type == DataItemFilterType.PERIOD)
                        {
                            if (filter.Value > 0)
                            {
                                // Get Period based on Seconds specified in Filter
                                var period = TimeSpan.FromSeconds(filter.Value);

                                // Get Duration between newTimestamp and existingTimestamp
                                var duration = TimeSpan.FromTicks(newTimestamp - existingTimestamp);

                                return duration > period;
                            }
                        }
                    }
                }

                return true;
            }

            return false;
        }

        private static bool FilterDelta(IDataItem dataItem, IObservationInput newObservation, IObservationInput existingObservation)
        {
            if (dataItem != null)
            {
                if (!SameValues(newObservation, existingObservation))
                {
                    if (!dataItem.Filters.IsNullOrEmpty() && dataItem.Representation == DataItemRepresentation.VALUE)
                    {
                        foreach (var filter in dataItem.Filters)
                        {
                            if (filter.Type == DataItemFilterType.MINIMUM_DELTA)
                            {
                                if (filter.Value > 0)
                                {
                                    var x = newObservation.GetValue(ValueKeys.Result).ToDouble();
                                    var y = existingObservation.GetValue(ValueKeys.Result).ToDouble();

                                    // If difference between New and Existing exceeds Filter Minimum Delta Value
                                    return Math.Abs(x - y) > filter.Value;
                                }
                            }
                        }
                    }

                    return true;
                }
            }

            return false;
        }

        #endregion


        #region "Devices"

        #region "Internal"

        private Device NormalizeDevice(IDevice device)
        {
            if (device != null)
            {
                Device obj = null;

                if (device.Type == Device.TypeId) obj = new Device();
                else if (device.Type == Agent.TypeId) obj = new Agent();

                if (obj != null)
                {
                    obj.Id = device.Id;
                    obj.Name = device.Name;
                    obj.NativeName = device.NativeName;
                    obj.Uuid = device.Uuid;
                    obj.InstanceId = _instanceId;
                    obj.Type = device.Type;
                    obj.SampleRate = device.SampleRate;
                    obj.SampleInterval = device.SampleInterval;
                    obj.Iso841Class = device.Iso841Class;
                    obj.CoordinateSystemIdRef = device.CoordinateSystemIdRef;
                    obj.MTConnectVersion = device.MTConnectVersion;
                    obj.Configuration = device.Configuration;
                    obj.References = device.References;
                    obj.Description = NormalizeDescription(device.Description);
                    obj.DataItems = NormalizeDataItems(device.DataItems, obj, obj);
                    obj.Compositions = NormalizeCompositions(device.Compositions, obj, obj);
                    obj.Components = NormalizeComponents(device.Components, obj, obj);

                    // Required DataItem backfill: enumerate `obj.DataItems` once
                    // into a List<IDataItem> and project the type set into a HashSet
                    // so each required-type lookup is O(1) instead of O(n) and we
                    // avoid the per-required-type ToList() allocation. Preserves the
                    // existing behavior pinned by NormalizeDeviceRequiredDataItemsTests.
                    var dataItemList = obj.DataItems != null
                        ? new List<IDataItem>(obj.DataItems)
                        : new List<IDataItem>();
#if NET472_OR_GREATER || NETSTANDARD2_1_OR_GREATER || NETCOREAPP2_0_OR_GREATER
                    var dataItemTypes = new HashSet<string>(dataItemList.Count);
#else
                    var dataItemTypes = new HashSet<string>();
#endif
                    for (var i = 0; i < dataItemList.Count; i++)
                    {
                        var t = dataItemList[i]?.Type;
                        if (t != null) dataItemTypes.Add(t);
                    }

                    // Add Required Availability DataItem
                    if (!dataItemTypes.Contains(AvailabilityDataItem.TypeId))
                    {
                        var availability = new AvailabilityDataItem(obj.Id);
                        availability.Device = obj;
                        availability.Container = obj;
                        availability.Name = AvailabilityDataItem.NameId;
                        dataItemList.Add(availability);
                        dataItemTypes.Add(AvailabilityDataItem.TypeId);
                    }

                    // Add Required AssetChanged DataItem
                    if (!dataItemTypes.Contains(AssetChangedDataItem.TypeId))
                    {
                        var assetChanged = new AssetChangedDataItem(obj.Id);
                        assetChanged.Device = obj;
                        assetChanged.Container = obj;
                        assetChanged.Name = AssetChangedDataItem.NameId;
                        assetChanged.Discrete = true;
                        dataItemList.Add(assetChanged);
                        dataItemTypes.Add(AssetChangedDataItem.TypeId);
                    }

                    // Add Required AssetRemoved DataItem
                    if (!dataItemTypes.Contains(AssetRemovedDataItem.TypeId))
                    {
                        var assetRemoved = new AssetRemovedDataItem(obj.Id);
                        assetRemoved.Device = obj;
                        assetRemoved.Container = obj;
                        assetRemoved.Name = AssetRemovedDataItem.NameId;
                        dataItemList.Add(assetRemoved);
                        dataItemTypes.Add(AssetRemovedDataItem.TypeId);
                    }

                    // Add Required AssetAdded DataItem. AssetAdded was introduced in
                    // v2.6 and v2.8 lists it among the DataItems every Device observes;
                    // cppagent adds it whenever its schema version is 2.6 or later.
                    var agentVersion = MTConnectVersion ?? MTConnectVersions.Max;
                    if (agentVersion >= MTConnectVersions.Version26 && !dataItemTypes.Contains(AssetAddedDataItem.TypeId))
                    {
                        var assetAdded = new AssetAddedDataItem(obj.Id);
                        assetAdded.Device = obj;
                        assetAdded.Container = obj;
                        assetAdded.Name = AssetAddedDataItem.NameId;
                        assetAdded.Discrete = true;
                        dataItemList.Add(assetAdded);
                        dataItemTypes.Add(AssetAddedDataItem.TypeId);
                    }

                    // Add Required AssetCount DataItem
                    if (!dataItemTypes.Contains(AssetCountDataItem.TypeId))
                    {
                        var assetcount = new AssetCountDataItem(obj.Id);
                        assetcount.Device = obj;
                        assetcount.Container = obj;
                        assetcount.Name = AssetCountDataItem.NameId;
                        dataItemList.Add(assetcount);
                        dataItemTypes.Add(AssetCountDataItem.TypeId);
                    }

                    obj.DataItems = dataItemList;


                    // Generic Components
                    var genericComponents = obj.GetComponents()?.Where(o => o.GetType() == typeof(Component));
                    if (!genericComponents.IsNullOrEmpty())
                    {
                        foreach (var genericComponent in genericComponents)
                        {
                            var validationResults = new ValidationResult(false, $"Invalid Component : \"{genericComponent.Type}\" Not Found");
                            if (_configuration.DeviceValidationLevel > DeviceValidationLevel.Ignore)
                            {
                                MulticastIsolation.Raise(InvalidComponentAdded, h => h(obj.Uuid, genericComponent, validationResults));

                                // Remove Component from Device
                                if (_configuration.DeviceValidationLevel == DeviceValidationLevel.Remove) obj.RemoveComponent(genericComponent.Id);

                                // Invalidate entire Device
                                if (_configuration.DeviceValidationLevel == DeviceValidationLevel.Strict) return null;
                            }
                        }
                    }

                    // Generic Compositions
                    var genericCompositions = obj.GetCompositions()?.Where(o => o.GetType() == typeof(Composition));
                    if (!genericCompositions.IsNullOrEmpty())
                    {
                        foreach (var genericComposition in genericCompositions)
                        {
                            var validationResults = new ValidationResult(false, $"Invalid Composition : \"{genericComposition.Type}\" Not Found");
                            if (_configuration.DeviceValidationLevel > DeviceValidationLevel.Ignore)
                            {
                                MulticastIsolation.Raise(InvalidCompositionAdded, h => h(obj.Uuid, genericComposition, validationResults));

                                // Remove Compsition from Device
                                if (_configuration.DeviceValidationLevel == DeviceValidationLevel.Remove) obj.RemoveComposition(genericComposition.Id);

                                // Invalidate entire Device
                                if (_configuration.DeviceValidationLevel == DeviceValidationLevel.Strict) return null;
                            }
                        }
                    }

                    // Generic DataItems
                    var genericDataItems = obj.GetDataItems()?.Where(o => o.GetType() == typeof(DataItem));
                    if (!genericDataItems.IsNullOrEmpty())
                    {
                        foreach (var genericDataItem in genericDataItems)
                        {
                            var validationResults = new ValidationResult(false, $"Invalid DataItem : \"{genericDataItem.Type}\" Not Found");
                            if (_configuration.DeviceValidationLevel > DeviceValidationLevel.Ignore)
                            {
                                MulticastIsolation.Raise(InvalidDataItemAdded, h => h(obj.Uuid, genericDataItem, validationResults));

                                // Remove DataItem from Device
                                if (_configuration.DeviceValidationLevel == DeviceValidationLevel.Remove) obj.RemoveDataItem(genericDataItem.Id);

                                // Invalidate entire Device
                                if (_configuration.DeviceValidationLevel == DeviceValidationLevel.Strict) return null;
                            }
                        }
                    }

                    // Generate Device Hash
                    obj.Hash = obj.GenerateHash();

                    return obj;
                }
            }

            return null;
        }

        private List<IComponent> NormalizeComponents(IEnumerable<IComponent> components, IContainer parent, IDevice device)
        {
            if (!components.IsNullOrEmpty())
            {
                var objs = new List<IComponent>();

                foreach (var component in components)
                {
                    var obj = Component.Create(component.Type);
                    obj.Id = component.Id;
                    obj.Uuid = component.Uuid;
                    obj.Name = component.Name;
                    obj.NativeName = component.NativeName;
                    obj.Type = component.Type;
                    obj.Description = component.Description;
                    obj.SampleRate = component.SampleRate;
                    obj.SampleInterval = component.SampleInterval;
                    obj.References = component.References;
                    obj.Configuration = component.Configuration;
                    obj.Parent = parent;

                    obj.Components = NormalizeComponents(component.Components, obj, device);
                    obj.Compositions = NormalizeCompositions(component.Compositions, obj, device);
                    obj.DataItems = NormalizeDataItems(component.DataItems, obj, device);

                    objs.Add(obj);
                }

                return objs;
            }

            return new List<IComponent>();
        }

        private List<IComposition> NormalizeCompositions(IEnumerable<IComposition> compositions, IContainer parent, IDevice device)
        {
            if (!compositions.IsNullOrEmpty())
            {
                var objs = new List<IComposition>();

                foreach (var composition in compositions)
                {
                    var obj = Composition.Create(composition.Type);
                    obj.Id = composition.Id;
                    obj.Uuid = composition.Uuid;
                    obj.Name = composition.Name;
                    obj.NativeName = composition.NativeName;
                    obj.Type = composition.Type;
                    obj.Description = composition.Description;
                    obj.SampleRate = composition.SampleRate;
                    obj.SampleInterval = composition.SampleInterval;
                    obj.References = composition.References;
                    obj.Configuration = composition.Configuration;
                    obj.Parent = parent;

                    obj.DataItems = NormalizeDataItems(composition.DataItems, obj, device);

                    objs.Add(obj);
                }

                return objs;
            }

            return new List<IComposition>();
        }

        private List<IDataItem> NormalizeDataItems(IEnumerable<IDataItem> dataItems, IContainer parent, IDevice device)
        {
            if (!dataItems.IsNullOrEmpty())
            {
                var objs = new List<IDataItem>();

                foreach (var dataItem in dataItems)
                {
                    var obj = DataItem.Create(dataItem);
                    obj.Category = dataItem.Category;
                    obj.Id = dataItem.Id;
                    obj.Name = dataItem.Name;
                    obj.Type = dataItem.Type;
                    obj.SubType = dataItem.SubType;
                    obj.NativeUnits = dataItem.NativeUnits;
                    obj.NativeScale = dataItem.NativeScale;
                    obj.SampleRate = dataItem.SampleRate;
                    obj.Source = dataItem.Source;
                    obj.CompositionId = dataItem.CompositionId;
                    obj.Relationships = dataItem.Relationships;
                    obj.Representation = dataItem.Representation;
                    obj.ResetTrigger = dataItem.ResetTrigger;
                    obj.CoordinateSystem = dataItem.CoordinateSystem;
                    obj.Constraints = dataItem.Constraints;
                    obj.Definition = dataItem.Definition;
                    obj.Units = dataItem.Units;
                    obj.Statistic = dataItem.Statistic;
                    obj.SignificantDigits = dataItem.SignificantDigits;
                    obj.Filters = dataItem.Filters;
                    obj.InitialValue = dataItem.InitialValue;
                    obj.Discrete = dataItem.Discrete;
                    obj.Device = device;
                    obj.Container = parent;

                    objs.Add(obj);
                }

                return objs;
            }

            return new List<IDataItem>();
        }

        private Description NormalizeDescription(IDescription description)
        {
            if (description != null)
            {
                var obj = new Description();
                obj.Manufacturer = !string.IsNullOrEmpty(description.Manufacturer) ? description.Manufacturer.Trim() : null;
                obj.Model = !string.IsNullOrEmpty(description.Model) ? description.Model.Trim() : null;
                obj.SerialNumber = !string.IsNullOrEmpty(description.SerialNumber) ? description.SerialNumber.Trim() : null;
                obj.Station = !string.IsNullOrEmpty(description.Station) ? description.Station.Trim() : null;
                obj.Value = !string.IsNullOrEmpty(description.Value) ? description.Value.Trim() : null;
                return obj;
            }

            return null;
        }



        private bool AddDeviceAddedObservation(IDevice device, long timestamp = 0)
        {
            if (_agent != null && device != null)
            {
                var dataItems = _agent.GetDataItems();
                if (!dataItems.IsNullOrEmpty())
                {
                    var dataItem = dataItems.FirstOrDefault(o => o.Type == DeviceAddedDataItem.TypeId);
                    if (dataItem != null)
                    {
                        // Create new Observation
                        var observation = Observation.Create(dataItem);
                        observation.DeviceUuid = _agent.Uuid;
                        observation.InstanceId = _instanceId;
                        observation.Timestamp = timestamp.ToDateTime();
                        observation.AddValues(new List<ObservationValue>
                        {
                            new ObservationValue(ValueKeys.Result, device.Uuid)
                        });

                        ObservationAdded.Raise(this, observation, null);

                        return true;
                    }
                }
            }

            return false;
        }


        private bool AddDeviceChangedObservation(IDevice device, long timestamp = 0)
        {
            if (_agent != null && device != null)
            {
                var dataItems = _agent.GetDataItems();
                if (!dataItems.IsNullOrEmpty())
                {
                    var dataItem = dataItems.FirstOrDefault(o => o.Type == DeviceChangedDataItem.TypeId);
                    if (dataItem != null)
                    {
                        // Create new Observation
                        var observation = Observation.Create(dataItem);
                        observation.DeviceUuid = _agent.Uuid;
                        observation.InstanceId = _instanceId;
                        observation.Timestamp = timestamp.ToDateTime();
                        observation.AddValues(new List<ObservationValue>
                        {
                            new ObservationValue(ValueKeys.Result, device.Uuid)
                        });

                        ObservationAdded.Raise(this, observation, null);

                        return true;
                    }
                }
            }

            return false;
        }

        private bool AddDeviceRemovedObservation(IDevice device, long timestamp = 0)
        {
            if (_agent != null && device != null)
            {
                var dataItems = _agent.GetDataItems();
                if (!dataItems.IsNullOrEmpty())
                {
                    var dataItem = dataItems.FirstOrDefault(o => o.Type == DeviceRemovedDataItem.TypeId);
                    if (dataItem != null)
                    {
                        // Create new Observation
                        var observation = Observation.Create(dataItem);
                        observation.DeviceUuid = _agent.Uuid;
                        observation.InstanceId = _instanceId;
                        observation.Timestamp = timestamp.ToDateTime();
                        observation.AddValues(new List<ObservationValue>
                        {
                            new ObservationValue(ValueKeys.Result, device.Uuid)
                        });

                        ObservationAdded.Raise(this, observation, null);

                        return true;
                    }
                }
            }

            return false;
        }

        #endregion


        /// <summary>
        /// Validate a Device at registration time, returning a
        /// <see cref="ValidationResult"/> describing whether the Device
        /// satisfies the startup-time invariants the agent enforces.
        /// </summary>
        /// <remarks>
        /// Pinned invariants:
        ///   - Uuid: per MTConnect v2.7 XSD (MTConnectDevices_2.7.xsd,
        ///     line 5245) the Device.uuid attribute is use='required'
        ///     with UuidType documented as the element's identity 'for
        ///     it's entire life'. A null or empty Uuid would defer the
        ///     error from startup-time configuration to wire-emission
        ///     XSD validation, surfacing far away from the operator
        ///     config that caused it.
        /// </remarks>
        /// <param name="device">The Device to validate.</param>
        /// <returns>The validation outcome. <see cref="ValidationResult.IsValid"/>
        /// is true when the Device may be registered; otherwise false and the
        /// <see cref="ValidationResult.Code"/> + <see cref="ValidationResult.Message"/>
        /// describe the violation.</returns>
        public ValidationResult ValidateDevice(IDevice device)
        {
            if (device == null)
            {
                return ValidationResult.Invalid(
                    "DeviceNull",
                    "Device is null.");
            }

            if (string.IsNullOrEmpty(device.Uuid))
            {
                var index = _devices.Count;
                var typeName = device.Type ?? device.GetType().Name;
                var nameSuffix = !string.IsNullOrEmpty(device.Name)
                    ? $" (name='{device.Name}')"
                    : string.Empty;
                return ValidationResult.Invalid(
                    "DeviceUuidMissing",
                    $"Device at registration index {index} has no Uuid. " +
                    $"Type='{typeName}'{nameSuffix}. " +
                    "Device.uuid is XSD-required (use='required', UuidType) since MTConnect v1.0. " +
                    "Set Device.Uuid to a stable, operator-assigned value before registering the device.");
            }

            return ValidationResult.Valid();
        }


        /// <summary>
        /// Add a new MTConnectDevice to the Agent's Buffer.
        /// </summary>
        /// <remarks>
        /// Returns null when the Device fails startup-time validation
        /// (e.g. missing Uuid). Validation failures are surfaced through
        /// the <see cref="InvalidDeviceAdded"/> event, matching the
        /// existing Invalid*Added family on this agent.
        /// </remarks>
        public IDevice AddDevice(IDevice device, bool initializeDataItems = true)
        {
            if (device != null)
            {
                // Startup-time validation. Failures route through the
                // family-consistent InvalidDeviceAdded event rather than
                // throwing, so subscribers can decide whether to log,
                // halt, or continue (mirroring InvalidComponentAdded /
                // InvalidCompositionAdded / InvalidDataItemAdded /
                // InvalidObservationAdded / InvalidAssetAdded).
                var validationResult = ValidateDevice(device);
                if (!validationResult.IsValid)
                {
                    OnInvalidDeviceAdded(device, validationResult);
                    return null;
                }

                // Create new object (to validate and prevent derived classes that won't serialize right with XML)
                var obj = NormalizeDevice(device);
                if (obj != null)
                {
                    // Get Existing Device (if exists)
                    _devices.TryGetValue(obj.Uuid, out var existingDevice);

                    // Check if Device Already Exists in the Device Buffer and is changed
                    if (existingDevice != null && obj.Hash == existingDevice.Hash)
                    {
                        return existingDevice;
                    }

                    // Add the Device to the Buffer
                    _devices.TryRemove(obj.Uuid, out _);
                    var success = _devices.TryAdd(obj.Uuid, obj);
                    if (success)
                    {
                        // Add Name and UUID to DeviceKey dictionary
                        _deviceKeys.TryAdd(obj.Name.ToLower(), obj.Uuid);
                        _deviceKeys.TryAdd(obj.Uuid, obj.Uuid);

                        // Update Cached DataItems
                        _deviceDataItems.TryRemove(obj.Uuid, out _);
                        _deviceDataItems.TryAdd(obj.Uuid, obj.GetDataItems());
                        _deviceDataItemIds.TryRemove(obj.Uuid, out _);
                        _deviceDataItemIds.TryAdd(obj.Uuid, obj.GetDataItems().Select(o => o.Id));

                        if (initializeDataItems)
                        {
                            var timestamp = UnixDateTime.Now;

                            if (existingDevice != null)
                            {
                                AddDeviceChangedObservation(obj, timestamp);
                            }
                            else
                            {
                                AddDeviceAddedObservation(obj, timestamp);
                            }

                            InitializeDataItems(obj);

                            _deviceModelChangeTime = timestamp;
                            _updateInformation = true;
                        }

                        DeviceAdded.Raise(this, obj, null);

                        return obj;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Add new MTConnectDevices to the Agent's Buffer
        /// </summary>
        public IEnumerable<IDevice> AddDevices(IEnumerable<IDevice> devices, bool initializeDataItems = true)
        {
            if (!devices.IsNullOrEmpty())
            {
                var addedDevices = new List<IDevice>();

                // An invalid Device is skipped; the rest are still added
                foreach (var device in devices)
                {
                    var addedDevice = AddDevice(device, initializeDataItems);
                    if (addedDevice != null) addedDevices.Add(addedDevice);
                }

                return addedDevices;
            }

            return null;
        }

        #endregion

        #region "Observations"

        #region "Internal"

        private IObservationInput ConvertObservationValue(IDataItem dataItem, IObservationInput observation)
        {
            if (dataItem != null && observation != null)
            {
                if (dataItem.Category == DataItemCategory.SAMPLE)
                {
                    // Get the Result Value
                    var result = observation.GetValue(ValueKeys.Result);
                    if (!string.IsNullOrEmpty(result) && result != Observation.Unavailable)
                    {
                        var units = dataItem.Units;
                        var nativeUnits = dataItem.NativeUnits;

                        if (!result.IsNumeric())
                        {
                            // Get the SampleValue for the DataItem Type
                            if (dataItem.Units == Units.DEGREE_3D)
                            {
                                // Remove the "_3D" suffix from the Units and NativeUnits
                                units = Remove3dSuffix(units);
                                nativeUnits = Remove3dSuffix(nativeUnits);

                                // Create a new Degree3D object to parse the Result
                                var degree3d = Degree3D.FromString(result);
                                if (degree3d != null)
                                {
                                    degree3d.A = Units.Convert(degree3d.A, units, nativeUnits);
                                    degree3d.B = Units.Convert(degree3d.B, units, nativeUnits);
                                    degree3d.C = Units.Convert(degree3d.C, units, nativeUnits);

                                    // Apply the NativeScale
                                    if (dataItem.NativeScale > 0)
                                    {
                                        degree3d.A = degree3d.A / dataItem.NativeScale;
                                        degree3d.B = degree3d.B / dataItem.NativeScale;
                                        degree3d.C = degree3d.C / dataItem.NativeScale;
                                    }

                                    // Convert _3D back to string using the appropriate format and set to Result
                                    result = degree3d.ToString();
                                }
                            }
                            else if (dataItem.Units == Units.MILLIMETER_3D || dataItem.Units == Units.UNIT_VECTOR_3D)
                            {
                                // Remove the "_3D" suffix from the Units and NativeUnits
                                units = Remove3dSuffix(units);
                                nativeUnits = Remove3dSuffix(nativeUnits);

                                // Create a new Position3D object to parse the Result
                                var position3d = Position3D.FromString(result);
                                if (position3d != null)
                                {
                                    position3d.X = Units.Convert(position3d.X, units, nativeUnits);
                                    position3d.Y = Units.Convert(position3d.Y, units, nativeUnits);
                                    position3d.Z = Units.Convert(position3d.Z, units, nativeUnits);

                                    // Apply the NativeScale
                                    if (dataItem.NativeScale > 0)
                                    {
                                        position3d.X = position3d.X / dataItem.NativeScale;
                                        position3d.Y = position3d.Y / dataItem.NativeScale;
                                        position3d.Z = position3d.Z / dataItem.NativeScale;
                                    }

                                    // Convert _3D back to string using the appropriate format and set Result
                                    result = position3d.ToString();
                                }
                            }
                        }
                        else
                        {
                            // Directly convert the Units if no SampleValue class is found
                            var value = Units.Convert(result.ToDouble(), units, nativeUnits);

                            // Apply the NativeScale
                            if (dataItem.NativeScale > 0) value = value / dataItem.NativeScale;

                            // Set Result to value
                            result = value.ToString();
                        }

                        // Replace the Result value in the Observation
                        observation.AddValue(ValueKeys.Result, result);
                    }
                }
            }

            return observation;
        }

        private string Remove3dSuffix(string s)
        {
            if (!string.IsNullOrEmpty(s))
            {
                var i = s.IndexOf("_3D");
                if (i >= 0)
                {
                    s = s.Substring(0, i);
                }
            }
            return s;
        }

        #endregion


        /// <summary>
        /// Add a new Observation to the Agent for the specified DataItem
        /// </summary>
        /// <param name="dataItem">The DataItem to report</param>
        /// <param name="value">The Value of the Observation (equivalent to ValueKey = Value)</param>
        /// <param name="convertUnits">Used to override the default configuration for the Agent to ConvertUnits</param>
        /// <param name="ignoreCase">Used to override the default configuration for the Agent to IgnoreCase of the Value</param>
        /// <param name="forceUpdate">Used to force the update of the Observation. This overrides any value or duplication filters.</param>
        /// <returns>True if the Observation was added successfully</returns>
        public bool AddObservation(IDataItem dataItem, object value, bool? convertUnits = null, bool? ignoreCase = null, bool forceUpdate = false)
        {
            if (dataItem != null && dataItem.Device != null && !string.IsNullOrEmpty(dataItem.Device.Uuid) && !string.IsNullOrEmpty(dataItem.Id))
            {
                var input = new ObservationInput
                {
                    DeviceKey = dataItem.Device.Uuid,
                    DataItemKey = dataItem.Id,
                    Values = new List<ObservationValue> { new ObservationValue(ValueKeys.Result, value) },
                    Timestamp = UnixDateTime.Now
                };

                return AddObservation(input, convertUnits: convertUnits, ignoreCase: ignoreCase, forceUpdate: forceUpdate);
            }

            return false;
        }

        /// <summary>
        /// Add a new Observation to the Agent for the specified Device and DataItem
        /// </summary>
        /// <param name="deviceKey">The (Name or Uuid) of the Device</param>
        /// <param name="dataItemKey">The (Name, ID, or Source) of the DataItem</param>
        /// <param name="value">The Value of the Observation (equivalent to ValueKey = Value)</param>
        /// <param name="convertUnits">Used to override the default configuration for the Agent to ConvertUnits</param>
        /// <param name="ignoreCase">Used to override the default configuration for the Agent to IgnoreCase of the Value</param>
        /// <param name="forceUpdate">Used to force the update of the Observation. This overrides any value or duplication filters.</param>
        /// <returns>True if the Observation was added successfully</returns>
        public bool AddObservation(string deviceKey, string dataItemKey, object value, bool? convertUnits = null, bool? ignoreCase = null, bool forceUpdate = false)
        {
            var input = new ObservationInput
            {
                DeviceKey = deviceKey,
                DataItemKey = dataItemKey,
                Values = new List<ObservationValue> { new ObservationValue(ValueKeys.Result, value) },
                Timestamp = UnixDateTime.Now
            };

            return AddObservation(input, convertUnits: convertUnits, ignoreCase: ignoreCase, forceUpdate: forceUpdate);
        }

        /// <summary>
        /// Add a new Observation to the Agent for the specified DataItem
        /// </summary>
        /// <param name="dataItem">The DataItem to report</param>
        /// <param name="value">The Value of the Observation (equivalent to ValueKey = Value)</param>
        /// <param name="timestamp">The Timestamp of the Observation in Unix Ticks (1/10,000 of a millisecond)</param>
        /// <param name="convertUnits">Used to override the default configuration for the Agent to ConvertUnits</param>
        /// <param name="ignoreCase">Used to override the default configuration for the Agent to IgnoreCase of the Value</param>
        /// <param name="forceUpdate">Used to force the update of the Observation. This overrides any value or duplication filters.</param>
        /// <returns>True if the Observation was added successfully</returns>
        public bool AddObservation(IDataItem dataItem, object value, long timestamp, bool? convertUnits = null, bool? ignoreCase = null, bool forceUpdate = false)
        {
            if (dataItem != null && dataItem.Device != null && !string.IsNullOrEmpty(dataItem.Device.Uuid) && !string.IsNullOrEmpty(dataItem.Id))
            {
                var input = new ObservationInput
                {
                    DeviceKey = dataItem.Device.Uuid,
                    DataItemKey = dataItem.Id,
                    Values = new List<ObservationValue> { new ObservationValue(ValueKeys.Result, value) },
                    Timestamp = timestamp
                };

                return AddObservation(input, convertUnits: convertUnits, ignoreCase: ignoreCase, forceUpdate: forceUpdate);
            }

            return false;
        }

        /// <summary>
        /// Add a new Observation to the Agent for the specified Device and DataItem
        /// </summary>
        /// <param name="deviceKey">The (Name or Uuid) of the Device</param>
        /// <param name="dataItemKey">The (Name, ID, or Source) of the DataItem</param>
        /// <param name="value">The Value of the Observation (equivalent to ValueKey = Value)</param>
        /// <param name="timestamp">The Timestamp of the Observation in Unix Ticks (1/10,000 of a millisecond)</param>
        /// <param name="convertUnits">Used to override the default configuration for the Agent to ConvertUnits</param>
        /// <param name="ignoreCase">Used to override the default configuration for the Agent to IgnoreCase of the Value</param>
        /// <param name="forceUpdate">Used to force the update of the Observation. This overrides any value or duplication filters.</param>
        /// <returns>True if the Observation was added successfully</returns>
        public bool AddObservation(string deviceKey, string dataItemKey, object value, long timestamp, bool? convertUnits = null, bool? ignoreCase = null, bool forceUpdate = false)
        {
            var input = new ObservationInput
            {
                DeviceKey = deviceKey,
                DataItemKey = dataItemKey,
                Values = new List<ObservationValue> { new ObservationValue(ValueKeys.Result, value) },
                Timestamp = timestamp
            };

            return AddObservation(input, convertUnits: convertUnits, ignoreCase: ignoreCase, forceUpdate: forceUpdate);
        }

        /// <summary>
        /// Add a new Observation to the Agent for the specified DataItem
        /// </summary>
        /// <param name="dataItem">The DataItem to report</param>
        /// <param name="value">The Value of the Observation (equivalent to ValueKey = Value)</param>
        /// <param name="timestamp">The Timestamp of the Observation</param>
        /// <param name="convertUnits">Used to override the default configuration for the Agent to ConvertUnits</param>
        /// <param name="ignoreCase">Used to override the default configuration for the Agent to IgnoreCase of the Value</param>
        /// <param name="forceUpdate">Used to force the update of the Observation. This overrides any value or duplication filters.</param>
        /// <returns>True if the Observation was added successfully</returns>
        public bool AddObservation(IDataItem dataItem, object value, DateTime timestamp, bool? convertUnits = null, bool? ignoreCase = null, bool forceUpdate = false)
        {
            if (dataItem != null && dataItem.Device != null && !string.IsNullOrEmpty(dataItem.Device.Uuid) && !string.IsNullOrEmpty(dataItem.Id))
            {
                var input = new ObservationInput
                {
                    DeviceKey = dataItem.Device.Uuid,
                    DataItemKey = dataItem.Id,
                    Values = new List<ObservationValue> { new ObservationValue(ValueKeys.Result, value) },
                    Timestamp = timestamp.ToUnixTime()
                };

                return AddObservation(input, convertUnits: convertUnits, ignoreCase: ignoreCase, forceUpdate: forceUpdate);
            }

            return false;
        }

        /// <summary>
        /// Add a new Observation to the Agent for the specified Device and DataItem
        /// </summary>
        /// <param name="deviceKey">The (Name or Uuid) of the Device</param>
        /// <param name="dataItemKey">The (Name, ID, or Source) of the DataItem</param>
        /// <param name="value">The Value of the Observation (equivalent to ValueKey = Value)</param>
        /// <param name="timestamp">The Timestamp of the Observation</param>
        /// <param name="convertUnits">Used to override the default configuration for the Agent to ConvertUnits</param>
        /// <param name="ignoreCase">Used to override the default configuration for the Agent to IgnoreCase of the Value</param>
        /// <param name="forceUpdate">Used to force the update of the Observation. This overrides any value or duplication filters.</param>
        /// <returns>True if the Observation was added successfully</returns>
        public bool AddObservation(string deviceKey, string dataItemKey, object value, DateTime timestamp, bool? convertUnits = null, bool? ignoreCase = null, bool forceUpdate = false)
        {
            var input = new ObservationInput
            {
                DeviceKey = deviceKey,
                DataItemKey = dataItemKey,
                Values = new List<ObservationValue> { new ObservationValue(ValueKeys.Result, value) },
                Timestamp = timestamp.ToUnixTime()
            };

            return AddObservation(input, convertUnits: convertUnits, ignoreCase: ignoreCase, forceUpdate: forceUpdate);
        }

        /// <summary>
        /// Add a new Observation to the Agent for the specified Device and DataItem
        /// </summary>
        /// <param name="deviceKey">The (Name or Uuid) of the Device</param>
        /// <param name="dataItemKey">The (Name, ID, or Source) of the DataItem</param>
        /// <param name="valueKey">The ValueKey to use for the Value parameter</param>
        /// <param name="value">The Value of the Observation</param>
        /// <param name="convertUnits">Used to override the default configuration for the Agent to ConvertUnits</param>
        /// <param name="ignoreCase">Used to override the default configuration for the Agent to IgnoreCase of the Value</param>
        /// <param name="forceUpdate">Used to force the update of the Observation. This overrides any value or duplication filters.</param>
        /// <returns>True if the Observation was added successfully</returns>
        public bool AddObservation(string deviceKey, string dataItemKey, string valueKey, object value, bool? convertUnits = null, bool? ignoreCase = null, bool forceUpdate = false)
        {
            var input = new ObservationInput
            {
                DeviceKey = deviceKey,
                DataItemKey = dataItemKey,
                Values = new List<ObservationValue> { new ObservationValue(valueKey, value) },
                Timestamp = UnixDateTime.Now
            };

            return AddObservation(input, convertUnits: convertUnits, ignoreCase: ignoreCase, forceUpdate: forceUpdate);
        }

        /// <summary>
        /// Add a new Observation to the Agent for the specified Device and DataItem
        /// </summary>
        /// <param name="deviceKey">The (Name or Uuid) of the Device</param>
        /// <param name="dataItemKey">The (Name, ID, or Source) of the DataItem</param>
        /// <param name="valueKey">The ValueKey to use for the Value parameter</param>
        /// <param name="value">The Value of the Observation</param>
        /// <param name="timestamp">The Timestamp of the Observation in Unix Ticks (1/10,000 of a millisecond)</param>
        /// <param name="convertUnits">Used to override the default configuration for the Agent to ConvertUnits</param>
        /// <param name="ignoreCase">Used to override the default configuration for the Agent to IgnoreCase of the Value</param>
        /// <param name="forceUpdate">Used to force the update of the Observation. This overrides any value or duplication filters.</param>
        /// <returns>True if the Observation was added successfully</returns>
        public bool AddObservation(string deviceKey, string dataItemKey, string valueKey, object value, long timestamp, bool? convertUnits = null, bool? ignoreCase = null, bool forceUpdate = false)
        {
            var input = new ObservationInput
            {
                DeviceKey = deviceKey,
                DataItemKey = dataItemKey,
                Values = new List<ObservationValue> { new ObservationValue(valueKey, value) },
                Timestamp = timestamp
            };

            return AddObservation(input, convertUnits: convertUnits, ignoreCase: ignoreCase, forceUpdate: forceUpdate);
        }

        /// <summary>
        /// Add a new Observation to the Agent for the specified Device and DataItem
        /// </summary>
        /// <param name="deviceKey">The (Name or Uuid) of the Device</param>
        /// <param name="dataItemKey">The (Name, ID, or Source) of the DataItem</param>
        /// <param name="valueKey">The ValueKey to use for the Value parameter</param>
        /// <param name="value">The Value of the Observation</param>
        /// <param name="timestamp">The Timestamp of the Observation</param>
        /// <param name="convertUnits">Used to override the default configuration for the Agent to ConvertUnits</param>
        /// <param name="ignoreCase">Used to override the default configuration for the Agent to IgnoreCase of the Value</param>
        /// <param name="forceUpdate">Used to force the update of the Observation. This overrides any value or duplication filters.</param>
        /// <returns>True if the Observation was added successfully</returns>
        public bool AddObservation(string deviceKey, string dataItemKey, string valueKey, object value, DateTime timestamp, bool? convertUnits = null, bool? ignoreCase = null, bool forceUpdate = false)
        {
            var input = new ObservationInput
            {
                DeviceKey = deviceKey,
                DataItemKey = dataItemKey,
                Values = new List<ObservationValue> { new ObservationValue(valueKey, value) },
                Timestamp = timestamp.ToUnixTime()
            };

            return AddObservation(input, convertUnits: convertUnits, ignoreCase: ignoreCase, forceUpdate: forceUpdate);
        }

        /// <summary>
        /// Add a new Observation to the Agent for the specified Device and DataItem
        /// </summary>
        /// <param name="observationInput">The Observation to add</param>
        /// <param name="ignoreTimestamp">Used to override the default configuration for the Agent to IgnoreTimestamp</param>
        /// <param name="convertUnits">Used to override the default configuration for the Agent to ConvertUnits</param>
        /// <param name="ignoreCase">Used to override the default configuration for the Agent to IgnoreCase of the Value</param>
        /// <param name="forceUpdate">Used to force the update of the Observation. This overrides any value or duplication filters.</param>
        /// <returns>True if the Observation was added successfully</returns>
        public bool AddObservation(IObservationInput observationInput, bool? ignoreTimestamp = null, bool? convertUnits = null, bool? ignoreCase = null, bool forceUpdate = false)
        {
            if (observationInput != null && !string.IsNullOrEmpty(observationInput.DeviceKey))
            {
                return AddObservation(observationInput.DeviceKey, observationInput, ignoreTimestamp, convertUnits, ignoreCase, forceUpdate: forceUpdate);
            }

            return false;
        }

        /// <summary>
		/// Add a new Observation to the Agent for the specified Device and DataItem
		/// </summary>
		/// <param name="deviceKey">The (Name or Uuid) of the Device. This overrides what is set in the "observationInput" parameter</param>
		/// <param name="observationInput">The Observation to add</param>
		/// <param name="ignoreTimestamp">Used to override the default configuration for the Agent to IgnoreTimestamp</param>
		/// <param name="convertUnits">Used to override the default configuration for the Agent to ConvertUnits</param>
		/// <param name="ignoreCase">Used to override the default configuration for the Agent to IgnoreCase of the Value</param>
        /// <param name="forceUpdate">Used to force the update of the Observation. This overrides any value or duplication filters.</param>
		/// <returns>True if the Observation was added successfully</returns>
		public bool AddObservation(string deviceKey, IObservationInput observationInput, bool? ignoreTimestamp = null, bool? convertUnits = null, bool? ignoreCase = null, bool forceUpdate = false)
        {
            if (observationInput != null)
            {
                ObservationReceived.Raise(this, observationInput, null);

                IObservationInput input = new ObservationInput();
                input.DeviceKey = deviceKey;
                input.DataItemKey = observationInput.DataItemKey;
                input.IsUnavailable = observationInput.IsUnavailable;

                // Convert Case (if Ignored)
                if ((!ignoreCase.HasValue && _configuration.IgnoreObservationCase) || (ignoreCase.HasValue && ignoreCase.Value))
                {
                    input.Values = Observation.UppercaseValues(observationInput.Values);
                }
                else input.Values = observationInput.Values;

                // Set Timestamp
                if ((!ignoreTimestamp.HasValue && _configuration.IgnoreTimestamps) || (ignoreTimestamp.HasValue && ignoreTimestamp.Value))
                {
                    input.Timestamp = UnixDateTime.Now;
                }
                else input.Timestamp = observationInput.Timestamp > 0 ? observationInput.Timestamp : UnixDateTime.Now;

                // Get Device UUID from deviceKey
                var deviceUuid = GetDeviceUuid(deviceKey);

                // Get DataItem based on Observation's Key
                var dataItem = GetDataItem(deviceUuid, input.DataItemKey);
                if (dataItem != null)
                {
                    // Coerce a null, empty, or whitespace-only Result to UNAVAILABLE according to the
                    // target DataItem's value class per the MTConnect Standard, Part 2 - Devices
                    // Information Model. The classification is derived once from the DataItem's
                    // Category, Representation, and Type; the coerce fires only for value classes
                    // whose Result grammar forbids an empty string.
                    //
                    //   * Numeric (all Samples; numeric-typed Events per the SysML model): the
                    //     "Sample MUST always be reported in float" requirement leaves no room for a
                    //     non-parseable value.
                    //   * Enumeration (Events whose Type has a controlled vocabulary): the Result MUST
                    //     be a member of that vocabulary. The AllowEmptyResultForEnumEvents flag lets
                    //     integrators opt out of the coerce for compatibility with adapters that emit
                    //     empty values for these Events.
                    //   * String (free-form Event Types such as PROGRAM, MESSAGE, TOOL_ID,
                    //     ASSET_CHANGED): the standard's Observation::result default value type is
                    //     `string` and does not forbid the empty string; the SDK preserves the Result
                    //     verbatim, matching the behaviour of the reference C++ agent.
                    if (ShouldCoerceEmptyResultToUnavailable(dataItem, input))
                    {
                        CoerceEmptyResultToUnavailable(input);
                    }

                    // Add required properties
                    switch (dataItem.Representation)
                    {
                        case DataItemRepresentation.DATA_SET: if (input.IsUnavailable) input.AddValue(ValueKeys.Count, 0); break;
                        case DataItemRepresentation.TABLE: if (input.IsUnavailable) input.AddValue(ValueKeys.Count, 0); break;
                        case DataItemRepresentation.TIME_SERIES: if (input.IsUnavailable) input.AddValue(ValueKeys.SampleCount, 0); break;
                    }

                    // Process Observation using Processers
                    if (ProcessObservationFunction != null)
                    {
                        input = ProcessObservationFunction(new ProcessObservation(this, dataItem, input));
                    }

                    var success = false;

                    // Validate once; the raw result is reused for the buffer (Quality) and the stored Observation
                    var rawValidationResult = dataItem.Validate(MTConnectVersion, input);
                    var validationResult = rawValidationResult;

                    if (_configuration.InputValidationLevel > InputValidationLevel.Ignore)
                    {
                        // Validate Observation Input with DataItem type
                        if (!validationResult.IsValid)
                        {
                            validationResult = new ValidationResult(
                                false,
                                $"{dataItem.Type} : {dataItem.Id} : {validationResult.Message}",
                                validationResult.Code);
                        }
                    }

                    if (validationResult.IsValid || _configuration.InputValidationLevel != InputValidationLevel.Strict)
                    {
                        // Convert Units (if needed)
                        if ((!convertUnits.HasValue && _configuration.ConvertUnits) || (convertUnits.HasValue && convertUnits.Value))
                        {
                            var convertedInput = ConvertObservationValue(dataItem, input);
                            if (convertedInput == null) return false;

                            // Converted values must be validated again
                            if (!ReferenceEquals(convertedInput, input)) rawValidationResult = dataItem.Validate(MTConnectVersion, convertedInput);
                            input = convertedInput;
                        }

                        bool update;

                        if (!forceUpdate)
                        {
                            // Check if Observation Needs to be Updated
                            if (dataItem.Category == DataItemCategory.CONDITION)
                            {
                                update = CheckCurrentCondition(deviceUuid, dataItem, input);
                            }
                            else
                            {
                                update = CheckCurrentObservation(deviceUuid, dataItem, input);
                            }
                        }
                        else
                        {
                            update = true;
                        }

                        // Check if Observation Needs to be Updated
                        if (update)
                        {
                            // Call Update to Observation Buffer - HERE
                            var sequence = OnAddObservation(deviceUuid, dataItem, input, rawValidationResult);
                            if (sequence > 0)
                            {
                                if (_metrics != null)
                                {
                                    if (dataItem.Type != ObservationUpdateRateDataItem.TypeId && dataItem.Type != AssetUpdateRateDataItem.TypeId)
                                    {
                                        // Update Agent Metrics
                                        _metrics.UpdateObservation(deviceUuid, dataItem.Id);
                                    }
                                }

                                var observation = Observation.Create(dataItem);
                                observation.DeviceUuid = deviceUuid;
                                observation.DataItem = dataItem;
                                observation.Sequence = sequence;
                                observation.InstanceId = _instanceId;
                                observation.Timestamp = input.Timestamp.ToDateTime();
                                observation.AddValues(input.Values);

                                // The Observation holds the same values as the validated input (and a valid Sequence)
                                validationResult = rawValidationResult;

                                if (_configuration.EnableValidation)
                                {
                                    // Set Quality using Validation
                                    if (validationResult.IsValid) observation.Quality = Quality.VALID;
                                    else observation.Quality = Quality.INVALID;

                                    // Set Deprecated / Extended flags
                                    observation.Deprecated = dataItem.MaximumVersion != null && dataItem.MaximumVersion < _mtconnectVersion;
                                    observation.Extended = dataItem.IsExtended || !validationResult.IsValid;
                                }

                                // Update Current Observations
                                if (dataItem.Category == DataItemCategory.CONDITION) UpdateCurrentCondition(deviceUuid, dataItem, observation);
                                else UpdateCurrentObservation(deviceUuid, dataItem, observation);

                                OnObservationAdded(observation);

                                success = true;
                            }
                        }
                        else success = true; // Return true if no update needed
                    }

                    if (!validationResult.IsValid)
                    {
                        MulticastIsolation.Raise(InvalidObservationAdded, h => h(deviceUuid, input.DataItemKey, validationResult));
                    }

                    return success;
                }
                else
                {
                    var missingKeyResult = new ValidationResult(false, $"DataItemKey \"{input.DataItemKey}\" not Found in Device");
                    MulticastIsolation.Raise(InvalidObservationAdded, h => h(deviceUuid, input.DataItemKey, missingKeyResult));
                }
            }

            return false;
        }


        /// <summary>
        /// Returns true when the observation's Result value is null, the empty string, or whitespace-only,
        /// AND the DataItem's value class forbids an empty Result under the active configuration.
        /// </summary>
        /// <remarks>
        /// Numeric-typed DataItems (Samples and the numeric-typed Events enumerated in the MTConnect
        /// Standard SysML) are coerced unconditionally: the Result MUST be parseable as a number.
        /// Enumeration-typed Events are coerced by default; setting
        /// <see cref="IAgentConfiguration.AllowEmptyResultForEnumEvents"/> to <c>true</c> preserves the
        /// empty Result for compatibility with adapters that emit empty values for these Events.
        /// Free-form String Event Types (PROGRAM, MESSAGE, TOOL_ID, ASSET_CHANGED, and every other
        /// non-vocabulary Type) are never coerced: the standard's default value type for
        /// <c>Observation::result</c> is <c>string</c> and does not forbid the empty string.
        /// </remarks>
        private bool ShouldCoerceEmptyResultToUnavailable(IDataItem dataItem, IObservationInput input)
        {
            if (dataItem == null || input == null) return false;
            if (dataItem.Category == DataItemCategory.CONDITION) return false;
            if (!IsEmptyResult(input)) return false;

            var valueClass = DataItem.GetValueClass(dataItem);
            switch (valueClass)
            {
                case DataItemValueClass.Numeric: return true;
                case DataItemValueClass.Enumeration: return !_configuration.AllowEmptyResultForEnumEvents;
                default: return false;
            }
        }

        /// <summary>
        /// Returns true when the observation's Result value is null, the empty string, or whitespace-only.
        /// </summary>
        private static bool IsEmptyResult(IObservationInput input)
        {
            var result = input.GetValue(ValueKeys.Result);
            if (result == null) return true;
            return string.IsNullOrWhiteSpace(result);
        }

        /// <summary>
        /// Rewrites the observation's Result value to <see cref="Observation.Unavailable"/> and flags the input as unavailable.
        /// </summary>
        /// <remarks>
        /// Removes any prior Result entry (so the Values collection does not carry a duplicate ValueKey),
        /// adds the UNAVAILABLE sentinel, and sets <see cref="IObservationInput.IsUnavailable"/> so downstream
        /// consumers that branch on the flag observe the coerced state. Spec authority: MTConnect Part 2
        /// Devices Information Model - Observation Information Model - Representation - Observation Values.
        /// </remarks>
        private static void CoerceEmptyResultToUnavailable(IObservationInput input)
        {
            var preserved = (input.Values ?? Enumerable.Empty<ObservationValue>())
                .Where(v => v.Key != ValueKeys.Result)
                .ToList();
            input.Values = preserved;
            input.AddValue(ValueKeys.Result, Observation.Unavailable);
            input.IsUnavailable = true;
        }


        /// <summary>
        /// Add new Observations for DataItems to the Agent
        /// </summary>
        public bool AddObservations(IEnumerable<IObservationInput> observationInputs)
        {
            if (!observationInputs.IsNullOrEmpty())
            {
                // Every observation is attempted (one invalid item no longer drops the rest);
                // returns true only when all were added
                var success = true;

                foreach (var observationInput in observationInputs)
                {
                    if (!AddObservation(observationInput)) success = false;
                }

                return success;
            }

            return false;
        }

        /// <summary>
        /// Add new Observations for DataItems to the Agent using the "deviceKey" property to override the DeviceKey set in each ObservationInput
        /// </summary>
        public bool AddObservations(string deviceKey, IEnumerable<IObservationInput> observationInputs)
        {
            if (!observationInputs.IsNullOrEmpty())
            {
                // Every observation is attempted (one invalid item no longer drops the rest);
                // returns true only when all were added
                var success = true;

                foreach (var observationInput in observationInputs)
                {
                    if (!AddObservation(deviceKey, observationInput)) success = false;
                }

                return success;
            }

            return false;
        }

        /// <summary>
        /// Extension point invoked when an observation is added so a derived Agent can persist it to a buffer; the base implementation stores nothing and returns <c>0</c>.
        /// </summary>
        /// <param name="deviceUuid">The UUID of the Device that owns the DataItem.</param>
        /// <param name="dataItem">The DataItem the observation is reported for.</param>
        /// <param name="observationInput">The observation input being added.</param>
        /// <returns>The sequence number assigned by the buffer, or <c>0</c> when the observation is not buffered.</returns>
        protected virtual ulong OnAddObservation(string deviceUuid, IDataItem dataItem, IObservationInput observationInput)
        {
            return 0;
        }

        /// <summary>
        /// Extension point invoked when an observation is added, with the result of validating it against the DataItem
        /// so a derived Agent does not need to validate it again. The base implementation calls
        /// <see cref="OnAddObservation(string, IDataItem, IObservationInput)"/>.
        /// </summary>
        /// <param name="deviceUuid">The UUID of the Device that owns the DataItem.</param>
        /// <param name="dataItem">The DataItem the observation is reported for.</param>
        /// <param name="observationInput">The observation input being added.</param>
        /// <param name="validationResult">The result of validating <paramref name="observationInput"/> against <paramref name="dataItem"/>.</param>
        /// <returns>The sequence number assigned by the buffer, or <c>0</c> when the observation is not buffered.</returns>
        protected virtual ulong OnAddObservation(string deviceUuid, IDataItem dataItem, IObservationInput observationInput, ValidationResult? validationResult)
        {
            return OnAddObservation(deviceUuid, dataItem, observationInput);
        }

        /// <inheritdoc />
        public void OnObservationAdded(IObservation observation)
        {
            ObservationAdded.Raise(this, observation, null);
        }

        /// <inheritdoc />
        public void OnInvalidObservationAdded(string deviceUuid, string dataItemId, ValidationResult result)
        {
            MulticastIsolation.Raise(InvalidObservationAdded, h => h(deviceUuid, dataItemId, result));
        }

        /// <inheritdoc />
        public void OnInvalidDeviceAdded(IDevice device, ValidationResult result)
        {
            MulticastIsolation.Raise(InvalidDeviceAdded, h => h(device, result));
        }

        #endregion

        #region "Assets"

        /// <summary>
        /// Extension point invoked when an existing Asset is updated so a derived Agent can persist the change; the base implementation does nothing and returns <c>true</c>.
        /// </summary>
        /// <param name="asset">The updated Asset.</param>
        /// <returns><c>true</c> if the update was handled successfully.</returns>
        protected virtual bool OnAssetUpdate(IAsset asset)
        {
            return true;
        }

        /// <summary>
        /// Reports <paramref name="assetId"/> on one of a Device's Asset DataItems (AssetAdded, AssetChanged or AssetRemoved).
        /// </summary>
        protected void AddAssetObservation(string deviceUuid, IDataItem dataItem, string assetId, string assetType, long timestamp)
        {
            if (dataItem == null) return;

            var observation = new ObservationInput();
            observation.DataItemKey = dataItem.Id;
            observation.AddValue(ValueKeys.Result, assetId);
            observation.AddValue(ValueKeys.AssetType, assetType);
            observation.Timestamp = timestamp;
            AddObservation(deviceUuid, observation);
        }

        /// <summary>
        /// Makes an Asset DataItem UNAVAILABLE when its current value is the given Asset, so it no longer points at an Asset that has since changed or been removed.
        /// </summary>
        protected void ClearAssetObservation(IDevice device, IDataItem dataItem, IAsset asset, long timestamp)
        {
            if (device == null || dataItem == null || asset == null) return;

            if (_currentObservations.TryGetValue($"{device.Uuid}:{dataItem.Id}", out var current) &&
                current != null && current.GetValue(ValueKeys.Result) == asset.AssetId)
            {
                AddAssetObservation(device.Uuid, dataItem, Observation.Unavailable, asset.Type, timestamp);
            }
        }

        /// <summary>
        /// Extension point invoked when a new Asset is added so a derived Agent can persist it; the base implementation does nothing and returns <c>true</c>.
        /// </summary>
        /// <param name="asset">The newly added Asset.</param>
        /// <returns><c>true</c> if the Asset was handled successfully.</returns>
        protected virtual bool OnNewAssetAdded(IAsset asset)
        {
            return true;
        }

        /// <summary>
        /// Extension point that reports whether an Asset with the given ID is currently held and not removed, so <c>AddAsset</c> can tell a new Asset (which triggers <see cref="OnNewAssetAdded"/>) from an update; the base implementation stores no Assets and returns <c>false</c>.
        /// </summary>
        /// <param name="assetId">The ID of the Asset being added.</param>
        /// <returns><c>true</c> if the Asset is already held and not marked removed.</returns>
        protected virtual bool IsCurrentAsset(string assetId)
        {
            return false;
        }


        /// <summary>
        /// Add a new Asset to the Agent for the specified Device and DataItem
        /// </summary>
        /// <param name="deviceKey">The (Name or Uuid) of the Device</param>
        /// <param name="asset">The Asset to add</param>
        /// <param name="ignoreTimestamp">Used to override the default configuration for the Agent to IgnoreTimestamp</param>
        /// <returns>True if the Asset was added successfully</returns>
        public bool AddAsset(string deviceKey, IAsset asset, bool? ignoreTimestamp = null)
        {
            // Get Device UUID from deviceKey
            var deviceUuid = GetDeviceUuid(deviceKey);
            if (!string.IsNullOrEmpty(deviceUuid))
            {
                // Get Device from DeviceBuffer
                _devices.TryGetValue(deviceUuid, out var device);
                if (device != null)
                {
                    // Set Device UUID Property
                    ((Asset)asset).DeviceUuid = device.Uuid;

                    // Set InstanceId
                    asset.InstanceId = _instanceId;

                    // Set Timestamp
                    if ((!ignoreTimestamp.HasValue && _configuration.IgnoreTimestamps) || (ignoreTimestamp.HasValue && ignoreTimestamp.Value))
                    {
                        ((Asset)asset).Timestamp = DateTime.Now;
                    }
                    else ((Asset)asset).Timestamp = asset.Timestamp > DateTime.Now ? asset.Timestamp : DateTime.Now;

                    // Set Asset Hash
                    ((Asset)asset).Hash = asset.GenerateHash();

                    // Validate Asset based on Device's MTConnectVersion
                    var validationResults = asset.IsValid(device.MTConnectVersion);
                    if (validationResults.IsValid || _configuration.InputValidationLevel < InputValidationLevel.Strict)
                    {
                        // Set flag whether the Asset already exists in the Buffer
                        var exists = IsCurrentAsset(asset.AssetId);

                        // Add Asset to AssetBuffer
                        if (OnAssetUpdate(asset))
                        {
                            // Report the Asset on AssetAdded when it is new and the Device has
                            // an AssetAdded DataItem (v2.6+), otherwise on AssetChanged. A change
                            // to the Asset currently reported as added makes AssetAdded
                            // UNAVAILABLE, as cppagent does.
                            if (!device.DataItems.IsNullOrEmpty())
                            {
                                var assetAdded = device.DataItems.FirstOrDefault(o => o.Type == AssetAddedDataItem.TypeId);
                                var assetChanged = device.DataItems.FirstOrDefault(o => o.Type == AssetChangedDataItem.TypeId);
                                var timestamp = asset.Timestamp.ToUnixTime();

                                if (exists || assetAdded == null)
                                {
                                    if (assetChanged != null) AddAssetObservation(deviceUuid, assetChanged, asset.AssetId, asset.Type, timestamp);
                                    ClearAssetObservation(device, assetAdded, asset, timestamp);
                                }
                                else
                                {
                                    AddAssetObservation(deviceUuid, assetAdded, asset.AssetId, asset.Type, timestamp);
                                }
                            }

                            // Update Agent Metrics
                            if (_metrics != null) _metrics.UpdateAsset(deviceUuid, asset.AssetId);

                            if (!exists)
                            {
                                OnNewAssetAdded(asset);

                                // Update Asset Count
                                //IncrementAssetCount(deviceUuid, asset.Type);
                            }

                            if (!validationResults.IsValid && _configuration.InputValidationLevel > InputValidationLevel.Ignore)
                            {
                                MulticastIsolation.Raise(InvalidAssetAdded, h => h(asset, validationResults));
                            }

                            AssetAdded.Raise(this, asset, null);
                            return true;
                        }
                    }
                    else
                    {
                        MulticastIsolation.Raise(InvalidAssetAdded, h => h(asset, validationResults));
                    }
                }
            }

            return false;
        }

        /// <summary>
        /// Add new Assets to the Agent
        /// </summary>
        /// <param name="deviceKey">The (Name or Uuid) of the Device</param>
        /// <param name="assets">The Assets to add</param>
        /// <returns>True if the Assets was added successfully</returns>
        public bool AddAssets(string deviceKey, IEnumerable<IAsset> assets)
        {
            if (!assets.IsNullOrEmpty())
            {
                // Every asset is attempted; returns true only when all were added
                var success = true;

                foreach (var asset in assets)
                {
                    if (!AddAsset(deviceKey, asset)) success = false;
                }

                return success;
            }

            return false;
        }

        #endregion

        #endregion

        #region "Metrics"

        private void DeviceMetricsUpdated(object sender, DeviceMetrics deviceMetrics)
        {
            if (deviceMetrics != null)
            {
                _devices.TryGetValue(deviceMetrics.DeviceUuid, out var device);
                if (device != null)
                {
                    var dataItems = device.GetDataItems();
                    if (!dataItems.IsNullOrEmpty())
                    {
                        // Update ObservationUpdateRate DataItem
                        var observationUpdateRate = dataItems.FirstOrDefault(o => o.Type == ObservationUpdateRateDataItem.TypeId);
                        if (observationUpdateRate != null)
                        {
                            AddObservation(device.Name, observationUpdateRate.Id, ValueKeys.Result, deviceMetrics.ObservationAverage);
                        }

                        // Update AssetUpdateRate DataItem
                        var assetUpdateRate = dataItems.FirstOrDefault(o => o.Type == AssetUpdateRateDataItem.TypeId);
                        if (assetUpdateRate != null)
                        {
                            AddObservation(device.Name, assetUpdateRate.Id, ValueKeys.Result, deviceMetrics.AssetAverage);
                        }
                    }
                }
            }
        }

        #endregion

        #region "Agent Information"

        private void StartAgentInformationUpdateTimer()
        {
            if (_informationUpdateTimer != null) _informationUpdateTimer.Dispose();
            _informationUpdateTimer = new System.Timers.Timer();
            _informationUpdateTimer.Interval = InformationUpdateInterval;
            _informationUpdateTimer.Elapsed += UpdateAgentInformation;
            _informationUpdateTimer.Enabled = true;
        }

        private void StopAgentInformationUpdateTimer()
        {
            if (_informationUpdateTimer != null) _informationUpdateTimer.Dispose();
        }

        private void UpdateAgentInformation(object sender, EventArgs args)
        {
            if (!_updateInformation)
            {
                // Check if InstanceId is the same
                if (_information.InstanceId != _instanceId)
                {
                    _information.InstanceId = _instanceId;
                    _updateInformation = true;
                }

                // Check if DeviceModelChangeTime is the same
                if (_information.DeviceModelChangeTime != _deviceModelChangeTime)
                {
                    _information.DeviceModelChangeTime = _deviceModelChangeTime;
                    _updateInformation = true;
                }
            }

            if (_updateInformation)
            {
                // Save to File
                _information.Save();
                _updateInformation = false;
            }
        }

        #endregion


        private static ulong CreateInstanceId()
        {
            return (ulong)(UnixDateTime.Now / 1000 / 10000);
        }

        private static Version GetAgentVersion()
        {
            return Assembly.GetExecutingAssembly().GetName().Version;
        }

        private static TimeZoneInfo GetTimeZone(IAgentConfiguration agentConfiguration)
        {
            if (agentConfiguration != null)
            {
                if (!string.IsNullOrEmpty(agentConfiguration.TimeZoneOutput))
                {
                    var timeZoneDefinition = MTConnectTimeZone.Get(agentConfiguration.TimeZoneOutput);
                    if (timeZoneDefinition != null)
                    {
                        var timeZoneInfo = timeZoneDefinition.ToTimeZoneInfo();
                        if (timeZoneInfo != null)
                        {
                            return timeZoneInfo;
                        }
                    }
                }
            }

            return TimeZoneInfo.Utc;
        }
    }
}