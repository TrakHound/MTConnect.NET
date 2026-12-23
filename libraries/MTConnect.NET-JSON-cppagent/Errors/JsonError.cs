// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System;
using System.Text.Json.Serialization;

namespace MTConnect.Errors.Json
{
    /// <summary>
    /// JSON serialization surrogate for a single Error in the
    /// cppagent-compatible shape. From v2.6 the text is in
    /// <c>ErrorMessage</c> along with details of the Request; before v2.6
    /// it is in <c>value</c>.
    /// </summary>
    public class JsonError
    {
        /// <summary>
        /// The code that indicates the type of Error.
        /// </summary>
        [JsonPropertyName("errorCode")]
        public string ErrorCode { get; set; }

        /// <summary>
        /// The text of the Error, before v2.6.
        /// </summary>
        [JsonPropertyName("value")]
        public string Value { get; set; }

        /// <summary>
        /// The HTTP Request that caused the Error.
        /// </summary>
        [JsonPropertyName("URI")]
        public string Uri { get; set; }

        /// <summary>
        /// The text of the Error, from v2.6.
        /// </summary>
        [JsonPropertyName("ErrorMessage")]
        public string ErrorMessage { get; set; }

        /// <summary>
        /// The Response Document type that was requested.
        /// </summary>
        [JsonPropertyName("Request")]
        public string Request { get; set; }

        /// <summary>
        /// The AssetId that was requested, for an AssetNotFound Error.
        /// </summary>
        [JsonPropertyName("AssetId")]
        public string AssetId { get; set; }

        /// <summary>
        /// The query parameter that caused the Error.
        /// </summary>
        [JsonPropertyName("QueryParameter")]
        public JsonErrorQueryParameter QueryParameter { get; set; }


        /// <summary>
        /// Initializes an empty instance for JSON deserialization.
        /// </summary>
        public JsonError() { }

        /// <summary>
        /// Initializes the surrogate from an <see cref="IError"/>.
        /// </summary>
        /// <param name="error">The Error to write.</param>
        /// <param name="typed">Whether to write the v2.6 shape rather than the older one.</param>
        /// <param name="requestUri">The Request to report when the Error does not have its own.</param>
        /// <param name="requestDocument">The requested document type to report when the Error does not have its own.</param>
        public JsonError(IError error, bool typed, string requestUri = null, string requestDocument = null)
        {
            if (error == null) return;

            ErrorCode = error.ErrorCode.ToString();

            if (!typed)
            {
                Value = error.Value;
                return;
            }

            var details = error as Error;
            ErrorMessage = error.Value;
            Uri = details?.Uri ?? requestUri;
            Request = details?.Request ?? requestDocument;
            AssetId = details?.AssetId;
            if (details?.QueryParameter != null) QueryParameter = new JsonErrorQueryParameter(details.QueryParameter);
        }


        /// <summary>
        /// Converts this surrogate to an <see cref="IError"/>. A code this
        /// library does not know is read as <c>INTERNAL_ERROR</c>.
        /// </summary>
        public IError ToError()
        {
            if (!Enum.TryParse<ErrorCode>(ErrorCode, out var errorCode)) errorCode = Errors.ErrorCode.INTERNAL_ERROR;

            return new Error(errorCode, ErrorMessage ?? Value)
            {
                Uri = Uri,
                Request = Request,
                AssetId = AssetId,
                QueryParameter = QueryParameter?.ToQueryParameter()
            };
        }

        /// <summary>
        /// The key that Errors with the given code are listed under from v2.6.
        /// </summary>
        public static string GetTypeName(ErrorCode errorCode)
        {
            switch (errorCode)
            {
                case Errors.ErrorCode.UNAUTHORIZED: return "Unauthorized";
                case Errors.ErrorCode.NO_DEVICE: return "NoDevice";
                case Errors.ErrorCode.OUT_OF_RANGE: return "OutOfRange";
                case Errors.ErrorCode.TOO_MANY: return "TooMany";
                case Errors.ErrorCode.INVALID_URI: return "InvalidURI";
                case Errors.ErrorCode.INVALID_REQUEST: return "InvalidRequest";
                case Errors.ErrorCode.INVALID_XPATH: return "InvalidXPath";
                case Errors.ErrorCode.UNSUPPORTED: return "Unsupported";
                case Errors.ErrorCode.ASSET_NOT_FOUND: return "AssetNotFound";
                case Errors.ErrorCode.QUERY_ERROR: return "QueryError";
                case Errors.ErrorCode.INVALID_PARAMETER_VALUE: return "InvalidParameterValue";
                case Errors.ErrorCode.INVALID_QUERY_PARAMETER: return "InvalidQueryParameter";
                default: return "InternalError";
            }
        }
    }
}
