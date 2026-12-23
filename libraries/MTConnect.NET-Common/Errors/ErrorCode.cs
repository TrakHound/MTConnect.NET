// Copyright (c) 2023 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

namespace MTConnect.Errors
{
    /// <summary>
    /// Provides a descriptive code that indicates the type of error that was encountered
    /// by an Agent when attempting to respond to a Request for information.
    /// </summary>
    public enum ErrorCode
    {
        /// <summary>
        /// The request did not have sufficient permissions to perform the request.
        /// </summary>
        UNAUTHORIZED,

        /// <summary>
        /// The device specified in the URI could not be found.
        /// </summary>
        NO_DEVICE,

        /// <summary>
        /// The sequence number was beyond the end of the buffer.
        /// </summary>
        OUT_OF_RANGE,

        /// <summary>
        /// The count given is too large.
        /// </summary>
        TOO_MANY,

        /// <summary>
        /// The URI provided was incorrect.
        /// </summary>
        INVALID_URI,

        /// <summary>
        /// The request was not one of the three specified requests.
        /// </summary>
        INVALID_REQUEST,

        /// <summary>
        /// Contact the software provider, the Agent did not behave correctly.
        /// </summary>
        INTERNAL_ERROR,

        /// <summary>
        /// The XPath could not be parsed. Invalid syntax or XPath did not match any valid elements in the document.
        /// </summary>
        INVALID_XPATH,

        /// <summary>
        /// A valid request was provided, but the Agent does not support the feature or request type.
        /// </summary>
        UNSUPPORTED,

        /// <summary>
        /// An asset ID cannot be located.
        /// </summary>
        ASSET_NOT_FOUND,

        /// <summary>
        /// The Agent experienced an error while processing a query parameter or query.
        /// </summary>
        QUERY_ERROR,

        /// <summary>
        /// The value of a query parameter in the Request is not valid (v2.6 and later).
        /// </summary>
        INVALID_PARAMETER_VALUE,

        /// <summary>
        /// The Request has a query parameter the Agent does not recognize (v2.6 and later).
        /// </summary>
        INVALID_QUERY_PARAMETER
    }
}