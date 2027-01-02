// Copyright (c) 2023 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using MTConnect.Devices.Configurations;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MTConnect.Devices.Json
{
    /// <summary>
    /// JSON serialization surrogate for a
    /// <c>ProcessSpecification</c> in the cppagent-compatible shape,
    /// extending <see cref="JsonSpecification"/>
    /// with separate sub-objects for control, specification,
    /// and alarm limits. Converts to and from the strongly-typed
    /// <see cref="ProcessSpecification"/> model.
    /// </summary>
    public class JsonProcessSpecification : JsonSpecification
    {
        /// <summary>
        /// Control limits that the process should be operated within.
        /// </summary>
        [JsonPropertyName("ControlLimits")]
        public JsonControlLimits ControlLimits { get; set; }

        /// <summary>
        /// Specification limits the process must remain inside to be
        /// conforming.
        /// </summary>
        [JsonPropertyName("SpecificationLimits")]
        public JsonSpecificationLimits SpecificationLimits { get; set; }

        /// <summary>
        /// Alarm limits whose breach should raise an alarm condition.
        /// </summary>
        [JsonPropertyName("AlarmLimits")]
        public JsonAlarmLimits AlarmLimits { get; set; }

        /// <summary>
        /// Members that match no other property. Versions up to 7.3.0 wrote
        /// the limit sets as <c>controlLimits</c>,
        /// <c>specificationLimits</c> and <c>alarmLimits</c>, which arrive
        /// here and are still read by <see cref="ToSpecification"/>.
        /// </summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement> AdditionalProperties { get; set; }


        /// <summary>
        /// Initializes an empty instance for JSON deserialization.
        /// </summary>
        public JsonProcessSpecification() { }

        /// <summary>
        /// Initializes the surrogate from a strongly-typed
        /// <see cref="IProcessSpecification"/>, suppressing any limit
        /// sub-object when the source has none.
        /// </summary>
        public JsonProcessSpecification(IProcessSpecification specification) : base(specification)
        {
            if (specification != null)
            {
                if (specification.ControlLimits != null) ControlLimits = new JsonControlLimits(specification.ControlLimits);
                if (specification.SpecificationLimits != null) SpecificationLimits = new JsonSpecificationLimits(specification.SpecificationLimits);
                if (specification.AlarmLimits != null) AlarmLimits = new JsonAlarmLimits(specification.AlarmLimits);
            }
        }


        /// <summary>
        /// Converts this surrogate to a strongly-typed
        /// <see cref="ProcessSpecification"/>, applying the limit
        /// sub-objects in addition to the shared attributes parsed from
        /// the base.
        /// </summary>
        public override ISpecification ToSpecification()
        {
            var specification = new ProcessSpecification();
            specification.Id = Id;
            specification.Name = Name;
            specification.Type = Type;
            specification.SubType = SubType;
            specification.DataItemIdRef = DataItemIdRef;
            specification.Units = Units;
            specification.CompositionIdRef = CompositionIdRef;
            specification.CoordinateSystemIdRef = CoordinateSystemIdRef;
            specification.Originator = Originator.ConvertEnum<Originator>();
            specification.Maximum = Maximum;
            specification.UpperLimit = UpperLimit;
            specification.UpperWarning = UpperWarning;
            specification.Nominal = Nominal;
            specification.LowerLimit = LowerLimit;
            specification.LowerWarning = LowerWarning;
            specification.Minimum = Minimum;

            var controlLimits = ControlLimits ?? GetAdditionalProperty<JsonControlLimits>("controlLimits");
            if (controlLimits != null) specification.ControlLimits = controlLimits.ToControlLimits();

            var specificationLimits = SpecificationLimits ?? GetAdditionalProperty<JsonSpecificationLimits>("specificationLimits");
            if (specificationLimits != null) specification.SpecificationLimits = specificationLimits.ToSpecificationLimits();

            var alarmLimits = AlarmLimits ?? GetAdditionalProperty<JsonAlarmLimits>("alarmLimits");
            if (alarmLimits != null) specification.AlarmLimits = alarmLimits.ToAlarmLimits();

            return specification;
        }

        private T GetAdditionalProperty<T>(string name) where T : class
        {
            if (AdditionalProperties != null && AdditionalProperties.TryGetValue(name, out var element) && element.ValueKind == JsonValueKind.Object)
            {
                return JsonSerializer.Deserialize<T>(element.GetRawText());
            }

            return null;
        }
    }
}