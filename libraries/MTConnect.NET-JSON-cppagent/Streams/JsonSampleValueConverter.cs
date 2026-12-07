// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MTConnect.Observations;
using MTConnect.Streams.Json;

namespace MTConnect.NET_JSON_cppagent.Streams
{
    /// <summary>
    /// Serializes a Sample observation's <c>value</c> property to the JSON
    /// token kind expected by the cppagent reference implementation:
    ///
    /// - numeric payloads (numeric primitives or strings that parse as a
    ///   <see cref="double"/> using <see cref="CultureInfo.InvariantCulture"/>)
    ///   are written as JSON number tokens via
    ///   <see cref="Utf8JsonWriter.WriteNumberValue(double)"/>.
    /// - the <see cref="Observation.Unavailable"/> sentinel ("UNAVAILABLE")
    ///   is written as a JSON string token.
    /// - any other non-numeric payload (e.g. a space-separated three-space
    ///   sample, a category enum string) is written as a JSON string token,
    ///   preserving backward compatibility for non-numeric Sample carriers.
    ///
    /// Read returns the boxed <see cref="double"/> for a JSON number token
    /// and the unboxed string for a JSON string token. A JSON array of
    /// numbers, which cppagent writes for a multi-value Sample such as a
    /// PATH_POSITION (<c>[94.181, 0.0, 641.4374]</c>), is returned as the
    /// space-separated string the XML document carries
    /// (<c>"94.181 0 641.4374"</c>). Any other token kind (boolean,
    /// object, nested array) signals feed corruption and surfaces as a
    /// <see cref="JsonException"/> so the failure is visible to the caller
    /// instead of being silently dropped.
    /// </summary>
    public class JsonSampleValueConverter : JsonConverter<object>
    {
        /// <summary>
        /// Reads a sample value, returning a boxed <see cref="double"/>
        /// for a JSON number token, the raw string for a JSON string
        /// token, and the space-separated values for a JSON array of
        /// numbers. Any other token kind throws to make feed corruption
        /// visible rather than silently dropped.
        /// </summary>
        public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.Number:
                    return reader.GetDouble();
                case JsonTokenType.String:
                    return reader.GetString();
                case JsonTokenType.StartArray:
                    return ReadArray(ref reader);
                default:
                    throw new JsonException(
                        $"Unsupported token kind '{reader.TokenType}' for a Sample value; " +
                        "expected a JSON number, string or array token.");
            }
        }

        // A multi-value Sample (for example a PATH_POSITION) is written by cppagent as an array of numbers.
        // The Observation carries it as the space-separated string that the XML document has
        private static string ReadArray(ref Utf8JsonReader reader)
        {
            var builder = new StringBuilder();

            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (builder.Length > 0) builder.Append(' ');

                switch (reader.TokenType)
                {
                    case JsonTokenType.Number:
                        builder.Append(JsonObservation.GetValueString(reader.GetDouble()));
                        break;
                    case JsonTokenType.String:
                        builder.Append(reader.GetString());
                        break;
                    default:
                        throw new JsonException(
                            $"Unsupported token kind '{reader.TokenType}' in a multi-value Sample; " +
                            "expected a JSON number or string token.");
                }
            }

            return builder.ToString();
        }

        /// <summary>
        /// Writes a sample value to the wire, emitting a JSON number
        /// for numeric primitives and numeric-string payloads, a JSON
        /// string for the <c>UNAVAILABLE</c> sentinel and any non-numeric
        /// payload, and a JSON null for null/blank strings so the
        /// carrier honours the
        /// <see cref="JsonIgnoreCondition.WhenWritingDefault"/> contract.
        /// </summary>
        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            if (value is null)
            {
                writer.WriteNullValue();
                return;
            }

            // Sentinel always writes as a string token, never as a number,
            // even though "UNAVAILABLE" cannot parse as a double anyway. Keep
            // the explicit branch so the contract is unambiguous to readers.
            if (value is string s)
            {
                if (s == Observation.Unavailable)
                {
                    writer.WriteStringValue(s);
                    return;
                }

                // Empty / whitespace-only strings serialize as a JSON null
                // token: the carrier omits the property entirely for null
                // Values via JsonIgnoreCondition.WhenWritingDefault, so the
                // wire shape stays consistent with "no value supplied".
                if (string.IsNullOrWhiteSpace(s))
                {
                    writer.WriteNullValue();
                    return;
                }

                // ThreeSpaceSampleValueType payloads contain a space — short
                // circuit before double.TryParse walks the whole string so
                // multi-component values stay on the cheap path.
                if (s.IndexOf(' ') < 0
                    && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                    && !double.IsNaN(parsed)
                    && !double.IsInfinity(parsed))
                {
                    writer.WriteNumberValue(parsed);
                    return;
                }

                writer.WriteStringValue(s);
                return;
            }

            // Numeric primitives serialize as JSON number tokens. Cover the
            // common cases explicitly so the converter does not depend on a
            // round-trip through ToString().
            switch (value)
            {
                case double d: writer.WriteNumberValue(d); return;
                case float f: writer.WriteNumberValue(f); return;
                case decimal m: writer.WriteNumberValue(m); return;
                case int i: writer.WriteNumberValue(i); return;
                case long l: writer.WriteNumberValue(l); return;
                case uint u: writer.WriteNumberValue(u); return;
                case ulong ul: writer.WriteNumberValue(ul); return;
                case short sh: writer.WriteNumberValue(sh); return;
                case ushort us: writer.WriteNumberValue(us); return;
                case byte b: writer.WriteNumberValue(b); return;
                case sbyte sb: writer.WriteNumberValue(sb); return;
            }

            // Final fallback: a non-string, non-numeric payload (e.g. a
            // bool or a custom struct). Format invariantly and emit as a
            // string token so the wire shape stays predictable.
            writer.WriteStringValue(Convert.ToString(value, CultureInfo.InvariantCulture));
        }
    }
}
