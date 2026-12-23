// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace MTConnect.Errors.Json
{
    /// <summary>
    /// JSON serialization surrogate for the top-level <c>MTConnectError</c>
    /// document in the cppagent-compatible shape. Errors are grouped by
    /// type: from v2.6 under a name for each code (such as <c>NoDevice</c>),
    /// and before v2.6 all under <c>Error</c>.
    /// </summary>
    public class JsonMTConnectError
    {
        /// <summary>
        /// The JSON representation version. Always 2.
        /// </summary>
        [JsonPropertyName("jsonVersion")]
        public int JsonVersion { get; set; }

        /// <summary>
        /// The MTConnect Version of the document.
        /// </summary>
        [JsonPropertyName("schemaVersion")]
        public string SchemaVersion { get; set; }

        /// <summary>
        /// The MTConnect Agent header.
        /// </summary>
        [JsonPropertyName("Header")]
        public JsonErrorHeader Header { get; set; }

        /// <summary>
        /// The Errors, grouped by type.
        /// </summary>
        [JsonPropertyName("Errors")]
        public Dictionary<string, List<JsonError>> Errors { get; set; }


        /// <summary>
        /// Initializes an empty instance for JSON deserialization.
        /// </summary>
        public JsonMTConnectError()
        {
            JsonVersion = 2;
        }

        /// <summary>
        /// Initializes the surrogate from an <see cref="IErrorResponseDocument"/>.
        /// </summary>
        public JsonMTConnectError(IErrorResponseDocument document, string requestUri = null, string requestDocument = null) : this()
        {
            if (document != null)
            {
                SchemaVersion = document.Version?.ToString(2);
                Header = new JsonErrorHeader(document.Header, SchemaVersion);

                var typed = document.Version == null || document.Version >= MTConnectVersions.Version26;

                Errors = new Dictionary<string, List<JsonError>>();
                foreach (var error in document.Errors ?? Enumerable.Empty<IError>())
                {
                    var name = typed ? JsonError.GetTypeName(error.ErrorCode) : "Error";
                    if (!Errors.TryGetValue(name, out var errors)) Errors[name] = errors = new List<JsonError>();
                    errors.Add(new JsonError(error, typed, requestUri, requestDocument));
                }
            }
        }


        /// <summary>
        /// Converts this surrogate to an <see cref="IErrorResponseDocument"/>.
        /// </summary>
        public IErrorResponseDocument ToErrorDocument()
        {
            Version.TryParse(SchemaVersion ?? Header?.SchemaVersion, out var version);

            return new ErrorResponseDocument
            {
                Version = version,
                Header = Header?.ToErrorHeader(),
                Errors = Errors?.Values.Where(o => o != null).SelectMany(o => o).Select(o => o.ToError()).ToList() ?? new List<IError>()
            };
        }
    }
}
