// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

namespace MTConnect.Errors
{
    /// <summary>
    /// The query parameter of a Request that caused an <see cref="Error"/>.
    /// </summary>
    public class ErrorQueryParameter
    {
        /// <summary>
        /// The name of the query parameter (for example "from").
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// The value given in the Request.
        /// </summary>
        public string Value { get; set; }

        /// <summary>
        /// The lowest value the Agent accepts, when there is one.
        /// </summary>
        public ulong? Minimum { get; set; }

        /// <summary>
        /// The highest value the Agent accepts, when there is one.
        /// </summary>
        public ulong? Maximum { get; set; }

        /// <summary>
        /// The type the value must have (for example "integer").
        /// </summary>
        public string Type { get; set; }

        /// <summary>
        /// The format the value must have (for example "uint64").
        /// </summary>
        public string Format { get; set; }
    }
}
