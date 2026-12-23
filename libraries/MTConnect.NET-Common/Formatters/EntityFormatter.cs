// Copyright (c) 2024 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using MTConnect.Assets;
using MTConnect.Devices;
using MTConnect.Extensions;
using MTConnect.Observations;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace MTConnect.Formatters
{
    /// <summary>
    /// Static facade that discovers and caches the <see cref="IEntityFormatter"/> implementations available across loaded assemblies and dispatches entity serialization/deserialization to the one matching a requested document format, timing each operation.
    /// </summary>
    public static class EntityFormatter
    {
        private static readonly ConcurrentDictionary<string, IEntityFormatter> _formatters = new ConcurrentDictionary<string, IEntityFormatter>(StringComparer.OrdinalIgnoreCase);
        private static readonly object _loadLock = new object();
        private static volatile bool _firstRead = true;


        /// <summary>
        /// Registers a formatter explicitly, replacing any formatter with the same Id. Formatters are otherwise found by scanning the DLLs in the application directory; registering them explicitly also works where that scan finds nothing (single-file, trimmed or AOT publishing). A registered formatter takes precedence over one found by the scan.
        /// </summary>
        /// <param name="formatter">The formatter to register.</param>
        public static void Register(IEntityFormatter formatter)
        {
            if (formatter == null) throw new ArgumentNullException(nameof(formatter));
            if (string.IsNullOrEmpty(formatter.Id)) throw new ArgumentException("Formatter Id is required", nameof(formatter));

            _formatters[formatter.Id.ToLower()] = formatter;
        }


        /// <summary>
        /// Returns the MIME content type produced by the entity formatter registered for the given format, or null when no such formatter exists.
        /// </summary>
        /// <param name="documentFormatterId">The identifier of the document format.</param>
        public static string GetContentType(string documentFormatterId)
        {
            // Get the Formatter with the specified ID
            var formatter = GetFormatter(documentFormatterId);
            if (formatter != null)
            {
                return formatter.ContentType;
            }

            return null;
        }


        /// <summary>
        /// Serializes a device using the entity formatter for the given format, returning an error result when no matching formatter exists. The result's response duration is set to the elapsed time.
        /// </summary>
        /// <param name="documentFormatterId">The identifier of the document format.</param>
        /// <param name="device">The device to serialize.</param>
        /// <param name="options">Optional format-specific key/value options.</param>
        public static FormatWriteResult Format(string documentFormatterId, IDevice device, IEnumerable<KeyValuePair<string, string>> options = null)
        {
            var stpw = Stopwatch.StartNew();

            FormatWriteResult result = FormatWriteResult.Error();

            // Get the Formatter with the specified ID
            var formatter = GetFormatter(documentFormatterId);
            if (formatter != null)
            {
                // Create the string representation of the Entity using the Formatter
                result = formatter.Format(device, options);
            }

            stpw.Stop();
            result.ResponseDuration = stpw.GetElapsedMilliseconds();

            return result;
        }

        /// <summary>
        /// Serializes a single observation using the entity formatter for the given format, returning an error result when no matching formatter exists. The result's response duration is set to the elapsed time.
        /// </summary>
        /// <param name="documentFormatterId">The identifier of the document format.</param>
        /// <param name="observation">The observation to serialize.</param>
        /// <param name="options">Optional format-specific key/value options.</param>
        public static FormatWriteResult Format(string documentFormatterId, IObservation observation, IEnumerable<KeyValuePair<string, string>> options = null)
        {
            var stpw = Stopwatch.StartNew();

            FormatWriteResult result = FormatWriteResult.Error();

            // Get the Formatter with the specified ID
            var formatter = GetFormatter(documentFormatterId);
            if (formatter != null)
            {
                // Create the string representation of the Entity using the Formatter
                result = formatter.Format(observation, options);
            }

            stpw.Stop();
            result.ResponseDuration = stpw.GetElapsedMilliseconds();

            return result;
        }

        /// <summary>
        /// Serializes a batch of observations using the entity formatter for the given format, returning an error result when no matching formatter exists. The result's response duration is set to the elapsed time.
        /// </summary>
        /// <param name="documentFormatterId">The identifier of the document format.</param>
        /// <param name="observations">The observations to serialize.</param>
        /// <param name="options">Optional format-specific key/value options.</param>
        public static FormatWriteResult Format(string documentFormatterId, IEnumerable<IObservation> observations, IEnumerable<KeyValuePair<string, string>> options = null)
        {
            var stpw = Stopwatch.StartNew();

            FormatWriteResult result = FormatWriteResult.Error();

            // Get the Formatter with the specified ID
            var formatter = GetFormatter(documentFormatterId);
            if (formatter != null)
            {
                // Create the string representation of the Entity using the Formatter
                result = formatter.Format(observations, options);
            }

            stpw.Stop();
            result.ResponseDuration = stpw.GetElapsedMilliseconds();

            return result;
        }

        /// <summary>
        /// Serializes an asset using the entity formatter for the given format, returning an error result when no matching formatter exists. The result's response duration is set to the elapsed time.
        /// </summary>
        /// <param name="documentFormatterId">The identifier of the document format.</param>
        /// <param name="asset">The asset to serialize.</param>
        /// <param name="options">Optional format-specific key/value options.</param>
        public static FormatWriteResult Format(string documentFormatterId, IAsset asset, IEnumerable<KeyValuePair<string, string>> options = null)
        {
            var stpw = Stopwatch.StartNew();

            FormatWriteResult result = FormatWriteResult.Error();

            // Get the Formatter with the specified ID
            var formatter = GetFormatter(documentFormatterId);
            if (formatter != null)
            {
                // Create the string representation of the Entity using the Formatter
                result = formatter.Format(asset, options);
            }

            stpw.Stop();
            result.ResponseDuration = stpw.GetElapsedMilliseconds();

            return result;
        }


        /// <summary>
        /// Deserializes a device from the given content stream using the entity formatter for the given format; returns an error result when no matching formatter exists.
        /// </summary>
        /// <param name="documentFormatterId">The identifier of the document format.</param>
        /// <param name="content">The serialized device content.</param>
        public static FormatReadResult<IDevice> CreateDevice(string documentFormatterId, Stream content)
        {
            // Get the Formatter with the specified ID
            var formatter = GetFormatter(documentFormatterId);
            if (formatter != null)
            {
                // Create the Entity using the Formatter
                return formatter.CreateDevice(content);
            }

            return FormatReadResult<IDevice>.Error(null, $"Entity Formatter Not found for \"{documentFormatterId}\"");
        }

        /// <summary>
        /// Deserializes a component from the given content stream using the entity formatter for the given format; returns an error result when no matching formatter exists.
        /// </summary>
        /// <param name="documentFormatterId">The identifier of the document format.</param>
        /// <param name="content">The serialized component content.</param>
        public static FormatReadResult<IComponent> CreateComponent(string documentFormatterId, Stream content)
        {
            // Get the Formatter with the specified ID
            var formatter = GetFormatter(documentFormatterId);
            if (formatter != null)
            {
                // Create the Entity using the Formatter
                return formatter.CreateComponent(content);
            }

            return FormatReadResult<IComponent>.Error(null, $"Entity Formatter Not found for \"{documentFormatterId}\"");
        }

        /// <summary>
        /// Deserializes a composition from the given content stream using the entity formatter for the given format; returns an error result when no matching formatter exists.
        /// </summary>
        /// <param name="documentFormatterId">The identifier of the document format.</param>
        /// <param name="content">The serialized composition content.</param>
        public static FormatReadResult<IComposition> CreateComposition(string documentFormatterId, Stream content)
        {
            // Get the Formatter with the specified ID
            var formatter = GetFormatter(documentFormatterId);
            if (formatter != null)
            {
                // Create the Entity using the Formatter
                return formatter.CreateComposition(content);
            }

            return FormatReadResult<IComposition>.Error(null, $"Entity Formatter Not found for \"{documentFormatterId}\"");
        }

        /// <summary>
        /// Deserializes a data item from the given content stream using the entity formatter for the given format; returns an error result when no matching formatter exists.
        /// </summary>
        /// <param name="documentFormatterId">The identifier of the document format.</param>
        /// <param name="content">The serialized data item content.</param>
        public static FormatReadResult<IDataItem> CreateDataItem(string documentFormatterId, Stream content)
        {
            // Get the Formatter with the specified ID
            var formatter = GetFormatter(documentFormatterId);
            if (formatter != null)
            {
                // Create the Entity using the Formatter
                return formatter.CreateDataItem(content);
            }

            return FormatReadResult<IDataItem>.Error(null, $"Entity Formatter Not found for \"{documentFormatterId}\"");
        }

        /// <summary>
        /// Deserializes an asset of the given type from the content stream using the entity formatter for the given format; returns an error result when no matching formatter exists.
        /// </summary>
        /// <param name="documentFormatterId">The identifier of the document format.</param>
        /// <param name="assetType">The MTConnect asset type to deserialize as.</param>
        /// <param name="content">The serialized asset content.</param>
        public static FormatReadResult<IAsset> CreateAsset(string documentFormatterId, string assetType, Stream content)
        {
            // Get the Formatter with the specified ID
            var formatter = GetFormatter(documentFormatterId);
            if (formatter != null)
            {
                // Create the Entity using the Formatter
                return formatter.CreateAsset(assetType, content);
            }

            return FormatReadResult<IAsset>.Error(null, $"Entity Formatter Not found for \"{documentFormatterId}\"");
        }


        /// <summary>
        /// Returns whether an entity formatter exists for the given format.
        /// </summary>
        /// <param name="documentFormatterId">The identifier of the document format.</param>
        public static bool IsSupported(string documentFormatterId) => GetFormatter(documentFormatterId) != null;

        private static IEntityFormatter GetFormatter(string id)
        {
            if (!string.IsNullOrEmpty(id))
            {
                if (_firstRead)
                {
                    // Only one caller scans the assemblies; the rest wait for it
                    lock (_loadLock)
                    {
                        if (_firstRead)
                        {
                            AddFormatters();
                            _firstRead = false;
                        }
                    }
                }

                // Lookup is case-insensitive (no per-call ToLower allocation)
                _formatters.TryGetValue(id, out var formatter);
                return formatter;
            }

            return null;
        }


        private static void AddFormatters()
        {
            var assemblies = Assemblies.Get();
            if (!assemblies.IsNullOrEmpty())
            {
                // Get IEntityFormatter Types
                var types = assemblies
                    .SelectMany(
                        x => x.GetMatchingTypesInAssembly(
                            t => typeof(IEntityFormatter).IsAssignableFrom(t) && !t.IsInterface && !t.IsAbstract));

                if (!types.IsNullOrEmpty())
                {
                    foreach (var type in types)
                    {
                        try
                        {
                            // Create new Instance of the Formatter and add to cached dictionary
                            var formatter = (IEntityFormatter)Activator.CreateInstance(type);

                            // Normalize the FormatterId
                            var formatterId = formatter.Id.ToLower();

                            _formatters.TryAdd(formatterId, formatter);
                        }
                        catch { }
                    }
                }
            }
        }
    }
}