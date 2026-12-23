// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using MTConnect.Agents;
using MTConnect.Assets.CuttingTools;
using MTConnect.Configurations;
using MTConnect.Devices;
using MTConnect.Devices.DataItems;
using MTConnect.Errors;
using MTConnect.Formatters;
using NUnit.Framework;

namespace MTConnect.Tests.Compliance.L1_JsonSchemaValidation
{
    // Validates JSON-cppagent (JSON v2) documents written by a v2.8 Agent
    // against the JSON schemas MTConnect publishes for v2.8.
    //
    // Source: https://github.com/mtconnect/schema, MTConnect*_2.8.schema.json,
    // embedded unmodified from Schemas/v2_8/.
    //
    // Two defects in the published Streams schema are worked around here:
    //   - It still has the FeaturePersisitentId typo that the v2.8 model fixed,
    //     so LoadSchema corrects the name in memory.
    //   - UNAVAILABLE matches both branches of Availability's oneOf, so no
    //     document can report it. The tests set Availability to AVAILABLE.
    //
    // Where our output does not match the schema, the difference is asserted by
    // name or the test is ignored with the reason, so neither
    // a fix nor a new difference goes unnoticed.
    /// <summary>Validates v2.8 JSON v2 documents against the published v2.8 JSON schemas.</summary>
    [TestFixture]
    public class V2_8JsonSchemaValidationTests
    {
        private const string FormatterId = "JSON-cppagent";
        private const string ResourcePrefix = "MTConnect.Tests.Compliance.Schemas.v2_8.";

        private static readonly Dictionary<string, JsonSchema> Schemas = new[] { "Devices", "Streams", "Assets", "Error" }
            .ToDictionary(o => o, LoadSchema);

        private static JsonSchema LoadSchema(string document)
        {
            using var stream = typeof(V2_8JsonSchemaValidationTests).Assembly
                .GetManifestResourceStream($"{ResourcePrefix}MTConnect{document}_2.8.schema.json");
            using var reader = new StreamReader(stream!);
            return JsonSchema.FromText(reader.ReadToEnd().Replace("FeaturePersisitentId", "FeaturePersistentId"));
        }

        private static MTConnectAgentBroker CreateAgent()
        {
            var agent = new MTConnectAgentBroker(new AgentConfiguration { DefaultVersion = MTConnectVersions.Version28 });

            agent.AddDevice(new Device
            {
                Id = "d1",
                Name = "mill",
                Uuid = "mill-1",
                DataItems = new List<IDataItem>
                {
                    new AvailabilityDataItem { Id = "avail" },
                    new ElevationDataItem { Id = "msl", SubType = "MEAN_SEA_LEVEL", NativeUnits = NativeUnits.FOOT },
                    new ElevationDataItem { Id = "ground", SubType = "GROUND_LEVEL" },
                    new SwingAngleDataItem { Id = "swing" },
                    new FeaturePersistentIdDataItem { Id = "fpid" },
                },
            });

            agent.AddObservation("mill-1", "avail", "AVAILABLE");
            agent.AddObservation("mill-1", "msl", "1000");
            agent.AddObservation("mill-1", "ground", "12.5");
            agent.AddObservation("mill-1", "swing", "90");
            agent.AddObservation("mill-1", "fpid", "550e8400-e29b-41d4-a716-446655440000");
            agent.AddAsset("mill-1", new CuttingToolAsset
            {
                AssetId = "tool-1",
                ToolId = "T1",
                SerialNumber = "1",
                Timestamp = new DateTime(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc),
                CuttingToolLifeCycle = new CuttingToolLifeCycle
                {
                    CuttingItems = new ICuttingItem[] { new CuttingItem { Indices = "1", ItemId = "insert-1" } },
                },
            });

            return agent;
        }

        private static JsonNode ToJson(FormatWriteResult result)
        {
            Assert.That(result.Success, Is.True);
            if (result.Content.CanSeek) result.Content.Position = 0;
            return JsonNode.Parse(result.Content)!;
        }

        private static List<string> Validate(string document, JsonNode json)
        {
            var results = Schemas[document].Evaluate(json, new EvaluationOptions { OutputFormat = OutputFormat.List });
            if (results.IsValid) return new List<string>();

            return results.Details
                .Where(o => o.HasErrors)
                .SelectMany(o => o.Errors!.Select(e => $"{o.InstanceLocation} [{e.Key}] {e.Value}"))
                .Distinct()
                .ToList();
        }

        private static void AssertValid(string document, JsonNode json)
        {
            var errors = Validate(document, json);
            Assert.That(errors, Is.Empty, string.Join(Environment.NewLine, errors) + Environment.NewLine + json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }

        // Each path must be present and invalid; the document must be valid without them.
        private static void AssertValidExceptFor(string document, JsonNode json, params string[] knownDeviations)
        {
            foreach (var path in knownDeviations)
            {
                Assert.That(Validate(document, json).Any(o => o.StartsWith("/" + path)), Is.True,
                    $"{path} now matches the schema: remove it from the known deviations." + Environment.NewLine + json);

                var segments = path.Split('/');
                var parent = segments.SkipLast(1).Aggregate(json, (node, segment) =>
                    node is JsonArray array ? array[int.Parse(segment)]! : node[segment]!);
                Assert.That(parent.AsObject().Remove(segments[^1]), Is.True, path);
            }

            AssertValid(document, json);
        }

        /// <summary>A probe with the v2.8 DataItems is a valid MTConnectDevices v2.8 document.</summary>
        [Test]
        public void Devices_document_is_valid()
        {
            using var agent = CreateAgent();

            AssertValid("Devices", ToJson(ResponseDocumentFormatter.Format(FormatterId, agent.GetDevicesResponseDocument())));
        }

        /// <summary>Current observations of the v2.8 DataItems are a valid MTConnectStreams v2.8 document.</summary>
        [Test]
        public void Streams_document_is_valid()
        {
            using var agent = CreateAgent();
            var document = agent.GetDeviceStreamsResponseDocument();

            var json = ToJson(ResponseDocumentFormatter.Format(FormatterId, ref document));

            // Events with units, such as SwingAngle, are written as strings; the schema wants numbers.
            AssertValidExceptFor("Streams", json, "MTConnectStreams/Streams/DeviceStream/1/ComponentStream/0/Events/SwingAngle");
        }

        /// <summary>A Cutting Tool is a valid MTConnectAssets v2.8 document.</summary>
        [Test]
        public void Assets_document_is_valid()
        {
            using var agent = CreateAgent();

            var json = ToJson(ResponseDocumentFormatter.Format(FormatterId, agent.GetAssetsResponseDocument()));

            // The Asset's type and instanceId are written but are not in the schema.
            // Cutting items are under "list", as in cppagent; the schema calls it "CuttingItem".
            AssertValidExceptFor("Assets", json,
                "MTConnectAssets/Assets/CuttingTool/0/type",
                "MTConnectAssets/Assets/CuttingTool/0/instanceId",
                "MTConnectAssets/Assets/CuttingTool/0/CuttingToolLifeCycle/CuttingItems/list");
        }

        /// <summary>An error response is a valid MTConnectError v2.8 document.</summary>
        [Test]
        [Ignore("JSON-cppagent writes errors in the library's own model (no MTConnectError root, numeric ErrorCode), not in the JSON v2 shape.")]
        public void Error_document_is_valid()
        {
            using var agent = CreateAgent();

            AssertValid("Error", ToJson(ResponseDocumentFormatter.Format(FormatterId, agent.GetErrorResponseDocument(ErrorCode.NO_DEVICE, "No device"))));
        }
    }
}
