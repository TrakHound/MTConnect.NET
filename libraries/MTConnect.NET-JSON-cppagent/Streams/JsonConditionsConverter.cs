// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MTConnect.Streams.Json
{
    /// <summary>
    /// Reads and writes the <c>Condition</c> member of a ComponentStream.
    /// </summary>
    /// <remarks>
    /// Two layouts are read:
    /// <list type="bullet">
    /// <item>an array with one single-key object per Condition, which is
    /// also the layout that is written:
    /// <c>[{"Normal":{...}},{"Fault":{...}}]</c></item>
    /// <item>an object keyed by level where each level holds an array of
    /// Conditions, which is what cppagent serves (observed from cppagent
    /// 2.8 with <c>jsonVersion</c> 2):
    /// <c>{"Normal":[{...},{...}],"Fault":[{...}]}</c></item>
    /// </list>
    /// A level name other than <c>Fault</c>, <c>Warning</c>,
    /// <c>Normal</c> or <c>Unavailable</c> is skipped in the keyed layout,
    /// as an unknown property is in the array layout.
    /// </remarks>
    public sealed class JsonConditionsConverter : JsonConverter<JsonConditions>
    {
        /// <summary>
        /// Reads the Conditions from either layout, in document order.
        /// </summary>
        public override JsonConditions Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var conditions = new JsonConditions();

            switch (reader.TokenType)
            {
                case JsonTokenType.StartArray:
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        conditions.Add(JsonSerializer.Deserialize<JsonConditionWrapper>(ref reader, options));
                    }
                    break;

                case JsonTokenType.StartObject:
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                    {
                        var level = reader.GetString();
                        reader.Read();

                        var factory = GetFactory(level);
                        if (factory == null)
                        {
                            reader.Skip();
                        }
                        else if (reader.TokenType == JsonTokenType.StartArray)
                        {
                            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                            {
                                var condition = JsonSerializer.Deserialize<JsonCondition>(ref reader, options);
                                if (condition != null) conditions.Add(factory(condition));
                            }
                        }
                        else if (reader.TokenType == JsonTokenType.StartObject)
                        {
                            var condition = JsonSerializer.Deserialize<JsonCondition>(ref reader, options);
                            if (condition != null) conditions.Add(factory(condition));
                        }
                        else
                        {
                            reader.Skip();
                        }
                    }
                    break;

                default:
                    throw new JsonException(
                        $"Unsupported token kind '{reader.TokenType}' for Condition; " +
                        "expected a JSON array or object token.");
            }

            return conditions;
        }

        /// <summary>
        /// Writes the Conditions as an array with one single-key object per
        /// Condition, in list order.
        /// </summary>
        public override void Write(Utf8JsonWriter writer, JsonConditions value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();

            foreach (var wrapper in value)
            {
                JsonSerializer.Serialize(writer, wrapper, options);
            }

            writer.WriteEndArray();
        }


        private static Func<JsonCondition, JsonConditionWrapper> GetFactory(string level)
        {
            switch (level)
            {
                case "Fault": return JsonConditionWrapper.OfFault;
                case "Warning": return JsonConditionWrapper.OfWarning;
                case "Normal": return JsonConditionWrapper.OfNormal;
                case "Unavailable": return JsonConditionWrapper.OfUnavailable;
                default: return null;
            }
        }
    }
}
