// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System.Text.Json.Serialization;

namespace MTConnect.Errors.Json
{
    /// <summary>
    /// Outer JSON envelope for an Error response document in the
    /// cppagent-compatible shape, with the content in a single
    /// <c>MTConnectError</c> property to mirror the XML root element name.
    /// </summary>
    public class JsonErrorResponseDocument
    {
        /// <summary>
        /// The wrapped Error document.
        /// </summary>
        [JsonPropertyName("MTConnectError")]
        public JsonMTConnectError MTConnectError { get; set; }


        /// <summary>
        /// Initializes an empty instance for JSON deserialization.
        /// </summary>
        public JsonErrorResponseDocument() { }

        /// <summary>
        /// Initializes the envelope from an <see cref="IErrorResponseDocument"/>.
        /// </summary>
        public JsonErrorResponseDocument(IErrorResponseDocument document, string requestUri = null, string requestDocument = null)
        {
            MTConnectError = new JsonMTConnectError(document, requestUri, requestDocument);
        }


        /// <summary>
        /// Unwraps the envelope, returning <c>null</c> when it does not hold an Error document.
        /// </summary>
        public IErrorResponseDocument ToErrorDocument()
        {
            return MTConnectError?.ToErrorDocument();
        }
    }
}
