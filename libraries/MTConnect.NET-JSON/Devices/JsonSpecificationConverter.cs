// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MTConnect.Devices.Json
{
    /// <summary>
    /// Reads and writes the members of the <c>specifications</c> array, which
    /// holds both <see cref="JsonSpecification"/> and
    /// <see cref="JsonProcessSpecification"/> entries.
    /// </summary>
    /// <remarks>
    /// The array has no member that names the kind of an entry. An entry with
    /// any of <c>controlLimits</c>, <c>specificationLimits</c> or
    /// <c>alarmLimits</c> is read as a ProcessSpecification, and every other
    /// entry as a Specification.
    /// </remarks>
    public sealed class JsonSpecificationConverter : JsonConverter<JsonAbstractSpecification>
    {
        /// <summary>
        /// Reads an entry as the kind its members indicate.
        /// </summary>
        public override JsonAbstractSpecification Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using (var document = JsonDocument.ParseValue(ref reader))
            {
                var json = document.RootElement.GetRawText();

                if (IsProcessSpecification(document.RootElement, options))
                {
                    return JsonSerializer.Deserialize<JsonProcessSpecification>(json, options);
                }

                return JsonSerializer.Deserialize<JsonSpecification>(json, options);
            }
        }

        /// <summary>
        /// Writes an entry with all of the members of its runtime type.
        /// </summary>
        public override void Write(Utf8JsonWriter writer, JsonAbstractSpecification value, JsonSerializerOptions options)
        {
            // The base type is handled by this converter, so writing it as itself would never end
            if (value.GetType() == typeof(JsonAbstractSpecification)) value = new JsonSpecification(value.ToSpecification());

            JsonSerializer.Serialize(writer, value, value.GetType(), options);
        }


        private static bool IsProcessSpecification(JsonElement element, JsonSerializerOptions options)
        {
            if (element.ValueKind != JsonValueKind.Object) return false;

            var comparison = options.PropertyNameCaseInsensitive ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, "controlLimits", comparison) ||
                    string.Equals(property.Name, "specificationLimits", comparison) ||
                    string.Equals(property.Name, "alarmLimits", comparison))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
