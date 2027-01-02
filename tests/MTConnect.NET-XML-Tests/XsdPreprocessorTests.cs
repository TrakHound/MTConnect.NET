// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using MTConnect.Formatters.Xml;
using MTConnect.Tests.XML.TestHelpers;
using NUnit.Framework;

namespace MTConnect.Tests.XML
{
    /// <summary>
    /// Pins how <see cref="XsdPreprocessor"/> treats <c>xs:all</c> groups inside an <c>xs:extension</c>:
    /// order-independent wherever XSD 1.0 permits it, <c>xs:sequence</c> where it does not.
    /// </summary>
    [TestFixture]
    public class XsdPreprocessorTests
    {
        private static readonly XNamespace Xs = "http://www.w3.org/2001/XMLSchema";

        // ProcessSpecification was added in 1.7
        private static readonly string[] Versions = { "1.7", "1.8", "2.0", "2.1", "2.2", "2.3", "2.4", "2.5", "2.6", "2.7" };


        private static string DevicesXml(string version, string specifications)
        {
            return $@"<?xml version=""1.0"" encoding=""UTF-8""?>
<MTConnectDevices xmlns=""urn:mtconnect.org:MTConnectDevices:{version}"">
  <Header creationTime=""2026-01-01T00:00:00Z"" sender=""test"" instanceId=""1"" version=""{version}.0.0"" deviceModelChangeTime=""2026-01-01T00:00:00Z"" bufferSize=""1024"" assetBufferSize=""1024"" assetCount=""0"" />
  <Devices>
    <Agent id=""agent"" name=""agent"" uuid=""uuid-agent"" mtconnectVersion=""{version}"">
      <DataItems><DataItem category=""EVENT"" id=""agent_avail"" type=""AVAILABILITY"" /></DataItems>
    </Agent>
    <Device id=""d1"" name=""dev"" uuid=""uuid-1"">
      <Configuration><Specifications>{specifications}</Specifications></Configuration>
      <DataItems><DataItem category=""EVENT"" id=""avail"" type=""AVAILABILITY"" /></DataItems>
    </Device>
  </Devices>
</MTConnectDevices>";
        }

        // Strict validation through the formatter, as an application configures it
        private static IReadOnlyList<string> ValidateDevices(string version, string specifications)
        {
            var schemaPath = XsdValidationHelper.GetSchemaPath(version, "Devices");
            var w3cDirectory = Path.Combine(Path.GetDirectoryName(schemaPath)!, "..", "w3c");

            var options = new List<KeyValuePair<string, string>> { new KeyValuePair<string, string>("validationLevel", "Strict") };
            foreach (var path in new[] { Path.Combine(w3cDirectory, "xml.xsd"), Path.Combine(w3cDirectory, "xlink.xsd"), schemaPath })
            {
                options.Add(new KeyValuePair<string, string>("schema", File.ReadAllText(path)));
            }

            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(DevicesXml(version, specifications)));
            var result = new XmlResponseDocumentFormatter().CreateDevicesResponseDocument(stream, options);

            return (result.Errors ?? Enumerable.Empty<string>()).ToList();
        }

        private static string Schema(string types)
        {
            return $@"<xs:schema xmlns:xs=""http://www.w3.org/2001/XMLSchema"" xmlns=""urn:test"" targetNamespace=""urn:test"" elementFormDefault=""qualified"">
  <xs:complexType name=""EmptyType""><xs:attribute name=""id"" type=""xs:string"" /></xs:complexType>
  {types}
</xs:schema>";
        }

        private static string Extension(string name, string baseName, string content)
        {
            return $@"<xs:complexType name=""{name}""><xs:complexContent><xs:extension base=""{baseName}"">{content}</xs:extension></xs:complexContent></xs:complexType>";
        }

        // The name of the group each type's extension holds after preprocessing, once the result is known to compile
        private static Dictionary<string, string> PreprocessedGroups(string xsd)
        {
            var preprocessed = XsdPreprocessor.StripXsd11Constructs(xsd);

            var schemas = new XmlSchemaSet { XmlResolver = null };
            using (var reader = XmlReader.Create(new StringReader(preprocessed)))
            {
                schemas.Add(null, reader);
            }
            Assert.That(() => schemas.Compile(), Throws.Nothing);

            return XDocument.Parse(preprocessed).Descendants(Xs + "extension")
                .Where(e => e.Elements().Any())
                .ToDictionary(
                    e => e.Ancestors(Xs + "complexType").First().Attribute("name")!.Value,
                    e => e.Elements().First().Name.LocalName);
        }


        [Test]
        public void Specification_children_validate_in_any_order([ValueSource(nameof(Versions))] string version)
        {
            var actual = ValidateDevices(version,
                @"<Specification id=""s1"" type=""POSITION""><UpperWarning>9</UpperWarning><Nominal>5</Nominal><Minimum>1</Minimum><Maximum>10</Maximum></Specification>");

            Assert.That(actual, Is.Empty);
        }

        [Test]
        public void ProcessSpecification_children_validate_in_any_order([ValueSource(nameof(Versions))] string version)
        {
            var actual = ValidateDevices(version,
                @"<ProcessSpecification id=""s1"" type=""POSITION""><SpecificationLimits><UpperLimit>9</UpperLimit></SpecificationLimits><AlarmLimits><UpperLimit>10</UpperLimit></AlarmLimits><ControlLimits><UpperLimit>8</UpperLimit></ControlLimits></ProcessSpecification>");

            Assert.That(actual, Is.Empty);
        }

        [Test]
        public void Specifications_still_validate_with_more_than_one_child([ValueSource(nameof(Versions))] string version)
        {
            var actual = ValidateDevices(version,
                @"<Specification id=""s1"" type=""POSITION""><Maximum>10</Maximum></Specification><Specification id=""s2"" type=""POSITION""><Maximum>10</Maximum></Specification>");

            Assert.That(actual, Is.Empty);
        }

        [Test]
        public void Specification_rejects_a_repeated_child([ValueSource(nameof(Versions))] string version)
        {
            var actual = ValidateDevices(version,
                @"<Specification id=""s1"" type=""POSITION""><Maximum>10</Maximum><Maximum>11</Maximum></Specification>");

            Assert.That(actual, Has.Some.Contains("Maximum"));
        }

        [Test]
        public void StripXsd11Constructs_keeps_all_when_extending_a_type_without_content()
        {
            var xsd = Schema(
                Extension("MiddleType", "EmptyType", "<xs:attribute name='b' type='xs:string' />") +
                Extension("LeafType", "MiddleType", "<xs:all><xs:element name='A' /><xs:element name='B' /></xs:all>"));

            var actual = PreprocessedGroups(xsd);

            Assert.That(actual["LeafType"], Is.EqualTo("all"));
        }

        [Test]
        public void StripXsd11Constructs_uses_sequence_when_base_and_derived_types_both_have_content()
        {
            var xsd = Schema(
                Extension("ParentType", "EmptyType", "<xs:all><xs:element name='A' /></xs:all>") +
                Extension("ChildType", "ParentType", "<xs:all><xs:element name='B' /></xs:all>"));

            var actual = PreprocessedGroups(xsd);

            Assert.Multiple(() =>
            {
                Assert.That(actual["ParentType"], Is.EqualTo("sequence"));
                Assert.That(actual["ChildType"], Is.EqualTo("sequence"));
            });
        }

        [Test]
        public void StripXsd11Constructs_uses_sequence_when_content_is_added_by_an_indirect_descendant()
        {
            var xsd = Schema(
                Extension("ParentType", "EmptyType", "<xs:all><xs:element name='A' /></xs:all>") +
                Extension("MiddleType", "ParentType", "<xs:attribute name='b' type='xs:string' />") +
                Extension("ChildType", "MiddleType", "<xs:sequence><xs:element name='B' /></xs:sequence>"));

            var actual = PreprocessedGroups(xsd);

            Assert.That(actual["ParentType"], Is.EqualTo("sequence"));
        }

        [TestCase("<xs:element name='A' maxOccurs='unbounded' />")]
        [TestCase("<xs:element name='A' /><xs:any namespace='##other' processContents='lax' />")]
        public void StripXsd11Constructs_uses_sequence_when_all_holds_particles_xsd_1_0_forbids(string particles)
        {
            var actual = PreprocessedGroups(Schema(Extension("LeafType", "EmptyType", $"<xs:all>{particles}</xs:all>")));

            Assert.That(actual["LeafType"], Is.EqualTo("sequence"));
        }
    }
}
