// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using MTConnect.Agents;
using MTConnect.Configurations;
using MTConnect.Errors;
using MTConnect.Formatters;
using NUnit.Framework;

namespace MTConnect.Tests.JsonCppagent.Errors
{
    /// <summary>Pins the JSON v2 shape of MTConnectError documents, written and read.</summary>
    [TestFixture]
    public class JsonErrorDocumentTests
    {
        private const string FormatterId = "JSON-cppagent";

        // Captured from mtconnect/agent 2.8.0.7: GET /sample?from=99999999
        private const string CppAgentOutOfRange = @"{""$schema"":""https://schemas.mtconnect.org/schemas/MTConnectError_2.8.schema.json"",""MTConnectError"":{""jsonVersion"":2,""Header"":{""version"":""2.8.0.7"",""creationTime"":""2026-12-23T23:03:11.033573Z"",""testIndicator"":false,""instanceId"":1798066984,""sender"":""agent"",""schemaVersion"":""2.8"",""deviceModelChangeTime"":""2026-12-23T23:03:04.632234Z"",""bufferSize"":131072},""Errors"":{""OutOfRange"":[{""ErrorMessage"":""'from' must be less than 30"",""QueryParameter"":{""Maximum"":29,""Minimum"":1,""Value"":99999999,""name"":""from""},""Request"":""MTConnectStreams"",""URI"":""/sample?from=99999999"",""errorCode"":""OUT_OF_RANGE""}]}}}";

        private static byte[] Write(Version version, IEnumerable<IError> errors, params KeyValuePair<string, string>[] options)
        {
            using var agent = new MTConnectAgentBroker(new AgentConfiguration { DefaultVersion = version });
            var result = ResponseDocumentFormatter.Format(FormatterId, agent.GetErrorResponseDocument(errors, version), options);
            Assert.That(result.Success, Is.True);
            result.Content.Position = 0;
            using var copy = new MemoryStream();
            result.Content.CopyTo(copy);
            return copy.ToArray();
        }

        private static FormatReadResult<IErrorResponseDocument> Read(byte[] content) =>
            ResponseDocumentFormatter.CreateErrorResponseDocument(FormatterId, new MemoryStream(content));

        /// <summary>From v2.6 errors are grouped by type and carry the Request from the format options.</summary>
        [Test]
        public void Errors_are_grouped_by_type_from_v2_6()
        {
            var json = JsonNode.Parse(Write(MTConnectVersions.Version26,
                new[] { new Error(ErrorCode.NO_DEVICE, "a"), new Error(ErrorCode.INTERNAL_ERROR, "b"), new Error(ErrorCode.NO_DEVICE, "c") },
                new KeyValuePair<string, string>("requestUri", "/nope/current?at=1"),
                new KeyValuePair<string, string>("requestDocument", "MTConnectStreams")))!["MTConnectError"]!;

            Assert.That((int)json["jsonVersion"]!, Is.EqualTo(2));
            Assert.That((string)json["schemaVersion"]!, Is.EqualTo("2.6"));
            Assert.That((string)json["Header"]!["deviceModelChangeTime"]!, Is.Not.Empty);
            Assert.That((int)json["Header"]!["bufferSize"]!, Is.GreaterThan(0));
            Assert.That(json["Errors"]!["NoDevice"]!.AsArray().Select(o => (string)o!["ErrorMessage"]!), Is.EqualTo(new[] { "a", "c" }));
            Assert.That(json["Errors"]!["InternalError"]!.AsArray(), Has.Count.EqualTo(1));

            var error = json["Errors"]!["NoDevice"]![0]!;
            Assert.That((string)error["errorCode"]!, Is.EqualTo("NO_DEVICE"));
            Assert.That((string)error["URI"]!, Is.EqualTo("/nope/current?at=1"));
            Assert.That((string)error["Request"]!, Is.EqualTo("MTConnectStreams"));
        }

        /// <summary>Before v2.6 there is one Error type with only a code and a value.</summary>
        [Test]
        public void Errors_are_generic_before_v2_6()
        {
            var json = JsonNode.Parse(Write(MTConnectVersions.Version25, new[] { new Error(ErrorCode.NO_DEVICE, "a") },
                new KeyValuePair<string, string>("requestUri", "/nope/current")))!["MTConnectError"]!;

            Assert.That(json["Errors"]!.ToJsonString(), Is.EqualTo(@"{""Error"":[{""errorCode"":""NO_DEVICE"",""value"":""a""}]}"));
        }

        /// <summary>A written document reads back the same, in both shapes.</summary>
        [TestCase("2.5")]
        [TestCase("2.8")]
        public void Document_round_trips(string version)
        {
            var result = Read(Write(new Version(version), new[] { new Error(ErrorCode.ASSET_NOT_FOUND, "missing") { AssetId = "tool-1" } }));

            Assert.That(result.Success, Is.True);
            Assert.That(result.Content.Version, Is.EqualTo(new Version(version)));
            Assert.That(result.Content.Header.InstanceId, Is.GreaterThan(0));
            var error = (Error)result.Content.Errors.Single();
            Assert.That(error.ErrorCode, Is.EqualTo(ErrorCode.ASSET_NOT_FOUND));
            Assert.That(error.Value, Is.EqualTo("missing"));
            Assert.That(error.AssetId, Is.EqualTo(version == "2.8" ? "tool-1" : null));
        }

        /// <summary>An error written by cppagent is read, including its numeric parameter value.</summary>
        [Test]
        public void Cppagent_error_is_read()
        {
            var error = (Error)Read(Encoding.UTF8.GetBytes(CppAgentOutOfRange)).Content.Errors.Single();

            Assert.That(error.ErrorCode, Is.EqualTo(ErrorCode.OUT_OF_RANGE));
            Assert.That(error.Value, Is.EqualTo("'from' must be less than 30"));
            Assert.That(error.Uri, Is.EqualTo("/sample?from=99999999"));
            Assert.That(error.QueryParameter.Name, Is.EqualTo("from"));
            Assert.That(error.QueryParameter.Value, Is.EqualTo("99999999"));
            Assert.That(error.QueryParameter.Maximum, Is.EqualTo(29));
        }

        /// <summary>Another kind of document is not taken for an error.</summary>
        [Test]
        public void Other_document_is_not_an_error()
        {
            Assert.That(Read(Encoding.UTF8.GetBytes(@"{""MTConnectStreams"":{""jsonVersion"":2}}")).Success, Is.False);
        }
    }
}
