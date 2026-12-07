// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using MTConnect.Devices;
using MTConnect.Formatters;
using MTConnect.Formatters.Xml;
using MTConnect.Observations;
using MTConnect.Streams;
using MTConnect.Tests.JsonCppagent.TestHelpers;
using NUnit.Framework;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace MTConnect.Tests.JsonCppagent.Formatters
{
    // Reads MTConnectStreams documents saved from cppagent 2.8.0.4
    // (https://demo.mtconnect.org/OKUMA, 2026-11-28). Each JSON document
    // (Accept: application/json) has an XML document saved for the same
    // request (current?at=184207703, sample?from=184204703&count=50), which
    // is what the JSON reader's Observations are compared against.
    /// <summary>
    /// Coverage for <see cref="JsonHttpResponseDocumentFormatter.CreateStreamsResponseDocument"/>
    /// reading the MTConnectStreams JSON that cppagent serves.
    /// </summary>
    [TestFixture]
    public class JsonHttpResponseDocumentFormatterStreamsTests
    {
        private const string Current = "cppagent-2.8-current";
        private const string Sample = "cppagent-2.8-sample";


        private static string FixturePath(string fileName) =>
            Path.Combine(RepoRootLocator.LocateRoot(), "tests", "MTConnect.NET-JSON-cppagent-Tests", "Fixtures", fileName);

        private static IStreamsResponseDocument ReadJson(string name)
        {
            using var stream = File.OpenRead(FixturePath(name + ".json"));
            var result = new JsonHttpResponseDocumentFormatter().CreateStreamsResponseDocument(stream);

            Assert.That(result.Success, Is.True);
            return result.Content;
        }

        private static IStreamsResponseDocument ReadXml(string name)
        {
            using var stream = File.OpenRead(FixturePath(name + ".xml"));
            var result = new XmlResponseDocumentFormatter().CreateStreamsResponseDocument(stream);

            Assert.That(result.Success, Is.True);
            return result.Content;
        }

        private static List<IObservation> Observations(IStreamsResponseDocument document) =>
            document.Streams.SelectMany(o => o.ComponentStreams).SelectMany(o => o.Observations).ToList();

        private static IObservation Observation(IStreamsResponseDocument document, string dataItemId) =>
            Observations(document).First(o => o.DataItemId == dataItemId);

        // cppagent writes a number with up to 15 significant digits in XML (1.06111166666667) and up to 17 in
        // JSON (1.0611116666666667), so a number is compared to 12 significant digits
        private static string DescribeValue(string value)
        {
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
            {
                return number.ToString("G12", CultureInfo.InvariantCulture);
            }

            return value;
        }

        // One line per Observation, holding everything that is compared between the JSON and XML readers
        private static List<string> Describe(IStreamsResponseDocument document)
        {
            var lines = new List<string>();

            foreach (var deviceStream in document.Streams)
            {
                foreach (var componentStream in deviceStream.ComponentStreams)
                {
                    foreach (var observation in componentStream.Observations)
                    {
                        var values = observation.Values
                            .Where(o => !string.IsNullOrEmpty(o.Value))
                            .OrderBy(o => o.Key, System.StringComparer.Ordinal)
                            .Select(o => $"{o.Key}={DescribeValue(o.Value)}");

                        lines.Add(string.Join(" | ",
                            deviceStream.Uuid,
                            componentStream.ComponentType,
                            componentStream.ComponentId,
                            observation.DataItemId,
                            observation.Name,
                            observation.Category,
                            // The XML reader gives a Sample or Event type as its element name (AccumulatedTime)
                            // where the JSON reader gives the type itself (ACCUMULATED_TIME)
                            DataItem.GetPascalCaseType(observation.Type),
                            observation.SubType,
                            observation.Representation,
                            observation.Sequence.ToString(CultureInfo.InvariantCulture),
                            observation.Timestamp.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                            string.Join(", ", values)));
                    }
                }
            }

            lines.Sort(System.StringComparer.Ordinal);
            return lines;
        }


        /// <summary>The JSON reader gives the Observations the XML reader gives for the same request.</summary>
        /// <param name="name">The saved document.</param>
        [TestCase(Current)]
        [TestCase(Sample)]
        public void CreateStreamsResponseDocument_reads_the_same_observations_as_the_xml_document(string name)
        {
            var expected = Describe(ReadXml(name));

            var actual = Describe(ReadJson(name));

            Assert.That(expected, Is.Not.Empty);
            Assert.That(actual, Is.EqualTo(expected));
        }

        /// <summary>The Header's sequence numbers are read.</summary>
        [Test]
        public void CreateStreamsResponseDocument_reads_the_header()
        {
            var actual = ReadJson(Sample).Header;

            Assert.Multiple(() =>
            {
                Assert.That(actual.InstanceId, Is.EqualTo(1791887049UL));
                Assert.That(actual.FirstSequence, Is.EqualTo(184076658UL));
                Assert.That(actual.LastSequence, Is.EqualTo(184207729UL));
                Assert.That(actual.NextSequence, Is.EqualTo(184204802UL));
            });
        }

        /// <summary>
        /// A Condition is read from <c>"Condition": { "Normal": [ { .. } ] }</c>:
        /// an object keyed by level, each level an array.
        /// </summary>
        [Test]
        public void CreateStreamsResponseDocument_reads_conditions_keyed_by_level()
        {
            var document = ReadJson(Current);

            var conditions = Observations(document).OfType<IConditionObservation>().ToList();
            var actual = conditions.First(o => o.DataItemId == "LBarFeederSystem1_cond");

            Assert.Multiple(() =>
            {
                Assert.That(conditions, Has.Count.EqualTo(10));
                Assert.That(conditions.Select(o => o.Level), Is.All.EqualTo(ConditionLevel.NORMAL));
                Assert.That(actual.Category, Is.EqualTo(DataItemCategory.CONDITION));
                Assert.That(actual.Type, Is.EqualTo("SYSTEM"));
                Assert.That(actual.Name, Is.EqualTo("BarFeederSystem1_cond"));
                Assert.That(actual.Sequence, Is.EqualTo(418UL));
                Assert.That(actual.Timestamp.ToUniversalTime(), Is.EqualTo(new System.DateTime(2026, 10, 13, 10, 24, 10, System.DateTimeKind.Utc).AddTicks(9466110)));
            });
        }

        /// <summary>
        /// A multi-value Sample (<c>"value": [70.7581, 0.0, 3.6658]</c>) is
        /// read as the space-separated value the XML document has.
        /// </summary>
        [Test]
        public void CreateStreamsResponseDocument_reads_a_multi_value_sample()
        {
            var actual = Observation(ReadJson(Current), "Lp1LPathPos");

            Assert.Multiple(() =>
            {
                Assert.That(actual.Category, Is.EqualTo(DataItemCategory.SAMPLE));
                Assert.That(actual.Type, Is.EqualTo("PATH_POSITION"));
                Assert.That(actual.SubType, Is.EqualTo("ACTUAL"));
                Assert.That(actual.Representation, Is.EqualTo(DataItemRepresentation.VALUE));
                Assert.That(actual.Sequence, Is.EqualTo(184207702UL));
                Assert.That(actual.GetValue(ValueKeys.Result), Is.EqualTo("70.7581 0 3.6658"));
            });
        }

        /// <summary>Every multi-value Sample of a sample document is read.</summary>
        [Test]
        public void CreateStreamsResponseDocument_reads_each_multi_value_sample_of_a_sample_document()
        {
            var actual = Observations(ReadJson(Sample)).Where(o => o.Type == "PATH_POSITION").ToList();

            Assert.Multiple(() =>
            {
                Assert.That(actual, Has.Count.EqualTo(8));
                Assert.That(actual.First(o => o.Sequence == 184204708UL).GetValue(ValueKeys.Result), Is.EqualTo("-119.9999 0 -10.4217"));
            });
        }

        /// <summary>
        /// A Data Set (<c>"AssetCountDataSet": [ { "value": { "CuttingTool": 16 }, "count": 1 } ]</c>)
        /// is read with its entries.
        /// </summary>
        [Test]
        public void CreateStreamsResponseDocument_reads_a_data_set()
        {
            var actual = Observation(ReadJson(Current), "OKUMA.123456_asset_count");

            var entries = (actual as IEventDataSetObservation)?.Entries?.ToList();

            Assert.Multiple(() =>
            {
                Assert.That(actual.Category, Is.EqualTo(DataItemCategory.EVENT));
                Assert.That(actual.Type, Is.EqualTo("ASSET_COUNT"));
                Assert.That(actual.Representation, Is.EqualTo(DataItemRepresentation.DATA_SET));
                Assert.That(actual.Sequence, Is.EqualTo(184206869UL));
                Assert.That(entries, Has.Count.EqualTo(1));
                Assert.That(entries![0].Key, Is.EqualTo("CuttingTool"));
                Assert.That(entries[0].Value, Is.EqualTo("16"));
            });
        }

        /// <summary>A Data Set whose value is <c>"UNAVAILABLE"</c> is read as unavailable.</summary>
        [Test]
        public void CreateStreamsResponseDocument_reads_an_unavailable_data_set()
        {
            var actual = Observation(ReadJson(Current), "Lp1CommonVariable");

            Assert.Multiple(() =>
            {
                Assert.That(actual.Representation, Is.EqualTo(DataItemRepresentation.DATA_SET));
                Assert.That(actual.GetValue(ValueKeys.Result), Is.EqualTo(MTConnect.Observations.Observation.Unavailable));
            });
        }

        /// <summary>
        /// An Event whose value is a JSON number is read as the text the XML
        /// document has (<c>100.0</c> is <c>100</c>).
        /// </summary>
        /// <param name="dataItemId">The DataItem.</param>
        /// <param name="expected">The value in the XML document.</param>
        [TestCase("Lppartcount", "0")]
        [TestCase("Lp1BlockNumber", "48")]
        [TestCase("LpFovr", "100")]
        public void CreateStreamsResponseDocument_reads_a_numeric_event_value(string dataItemId, string expected)
        {
            var observation = Observation(ReadJson(Current), dataItemId);

            var actual = observation.GetValue(ValueKeys.Result);

            Assert.Multiple(() =>
            {
                Assert.That(observation.Category, Is.EqualTo(DataItemCategory.EVENT));
                Assert.That(actual, Is.EqualTo(expected));
            });
        }

        /// <summary>
        /// In a Data Set, a number is read as the XML document's text, and
        /// an entry written as <c>{"removed": true}</c> is read as removed.
        /// </summary>
        [Test]
        public void CreateStreamsResponseDocument_reads_data_set_numbers_and_removed_entries()
        {
            const string json =
                "{\"MTConnectStreams\":{\"jsonVersion\":2,\"schemaVersion\":\"2.8\"," +
                "\"Header\":{\"version\":\"2.8.0.4\",\"instanceId\":1,\"sender\":\"test\",\"bufferSize\":8,\"nextSequence\":2,\"lastSequence\":1,\"firstSequence\":1}," +
                "\"Streams\":{\"DeviceStream\":[{\"name\":\"d\",\"uuid\":\"u\",\"ComponentStream\":[{\"component\":\"Path\",\"componentId\":\"p\"," +
                "\"Events\":{\"VariableDataSet\":[{\"value\":{\"a\":1,\"b\":2.0,\"c\":3.25,\"d\":\"text\",\"e\":{\"removed\":true}}," +
                "\"count\":5,\"dataItemId\":\"vars\",\"sequence\":1,\"timestamp\":\"2026-11-28T19:22:19.657429Z\"}]}}]}]}}}";

            using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(json));
            var document = new JsonHttpResponseDocumentFormatter().CreateStreamsResponseDocument(stream).Content;

            var actual = ((IEventDataSetObservation)Observation(document, "vars")).Entries.ToDictionary(o => o.Key);

            Assert.Multiple(() =>
            {
                Assert.That(actual["a"].Value, Is.EqualTo("1"));
                Assert.That(actual["b"].Value, Is.EqualTo("2"));
                Assert.That(actual["c"].Value, Is.EqualTo("3.25"));
                Assert.That(actual["d"].Value, Is.EqualTo("text"));
                Assert.That(actual["a"].Removed, Is.False);
                Assert.That(actual["e"].Removed, Is.True);
            });
        }
    }
}
