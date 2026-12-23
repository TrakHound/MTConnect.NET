// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System;
using System.Globalization;
using System.Text.Json.Serialization;

namespace MTConnect.Errors.Json
{
    /// <summary>
    /// JSON serialization surrogate for the <c>QueryParameter</c> of an
    /// Error in the cppagent-compatible shape.
    /// </summary>
    public class JsonErrorQueryParameter
    {
        /// <summary>
        /// The name of the query parameter.
        /// </summary>
        [JsonPropertyName("name")]
        public string Name { get; set; }

        /// <summary>
        /// The value given in the Request. Written as a string, as the JSON schema
        /// requires; cppagent writes a number for numeric parameters, so either is read.
        /// </summary>
        [JsonPropertyName("Value")]
        public object Value { get; set; }

        /// <summary>
        /// The lowest value the Agent accepts.
        /// </summary>
        [JsonPropertyName("Minimum")]
        public ulong? Minimum { get; set; }

        /// <summary>
        /// The highest value the Agent accepts.
        /// </summary>
        [JsonPropertyName("Maximum")]
        public ulong? Maximum { get; set; }

        /// <summary>
        /// The type the value must have.
        /// </summary>
        [JsonPropertyName("Type")]
        public string Type { get; set; }

        /// <summary>
        /// The format the value must have.
        /// </summary>
        [JsonPropertyName("Format")]
        public string Format { get; set; }


        /// <summary>
        /// Initializes an empty instance for JSON deserialization.
        /// </summary>
        public JsonErrorQueryParameter() { }

        /// <summary>
        /// Initializes the surrogate from an <see cref="ErrorQueryParameter"/>.
        /// </summary>
        public JsonErrorQueryParameter(ErrorQueryParameter parameter)
        {
            if (parameter != null)
            {
                Name = parameter.Name;
                Value = parameter.Value;
                Minimum = parameter.Minimum;
                Maximum = parameter.Maximum;
                Type = parameter.Type;
                Format = parameter.Format;
            }
        }


        /// <summary>
        /// Converts this surrogate to an <see cref="ErrorQueryParameter"/>.
        /// </summary>
        public ErrorQueryParameter ToQueryParameter()
        {
            return new ErrorQueryParameter
            {
                Name = Name,
                Value = Convert.ToString(Value, CultureInfo.InvariantCulture),
                Minimum = Minimum,
                Maximum = Maximum,
                Type = Type,
                Format = Format
            };
        }
    }
}
