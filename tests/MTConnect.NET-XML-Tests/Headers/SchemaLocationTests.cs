// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Xml.Linq;
using MTConnect.Agents;
using MTConnect.Assets.Xml;
using MTConnect.Configurations;
using MTConnect.Devices;
using MTConnect.Devices.Xml;
using MTConnect.Errors;
using MTConnect.Errors.Xml;
using NUnit.Framework;

namespace MTConnect.Tests.XML.Headers
{
    /// <summary>
    /// Each response document's <c>xsi:schemaLocation</c> names its own schema, as cppagent writes it
    /// (an MTConnectDevices document points at MTConnectDevices_x.y.xsd, not the Streams schema).
    /// </summary>
    [TestFixture]
    public class SchemaLocationTests
    {
        private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

        private static MTConnectAgentBroker CreateBroker(Version version)
        {
            var broker = new MTConnectAgentBroker(new AgentConfiguration { DefaultVersion = version });
            broker.AddDevice(new Device { Id = "d1", Name = "d1", Uuid = "d1" });
            return broker;
        }

        private static string SchemaLocation(Stream xml)
        {
            Assert.That(xml, Is.Not.Null);
            xml.Position = 0;
            return XDocument.Load(xml).Root.Attribute(Xsi + "schemaLocation")?.Value;
        }

        /// <summary>The Devices document points at the Devices schema.</summary>
        [TestCase(2, 5)]
        [TestCase(2, 8)]
        public void Devices_document_names_the_devices_schema(int major, int minor)
        {
            using var broker = CreateBroker(new Version(major, minor));

            var location = SchemaLocation(XmlDevicesResponseDocument.ToXmlStream(broker.GetDevicesResponseDocument()));

            Assert.That(location, Is.EqualTo($"urn:mtconnect.org:MTConnectDevices:{major}.{minor} /schemas/MTConnectDevices_{major}.{minor}.xsd"));
        }

        /// <summary>The Assets document points at the Assets schema.</summary>
        [TestCase(2, 5)]
        [TestCase(2, 8)]
        public void Assets_document_names_the_assets_schema(int major, int minor)
        {
            using var broker = CreateBroker(new Version(major, minor));

            var location = SchemaLocation(XmlAssetsResponseDocument.ToXmlStream(broker.GetAssetsResponseDocument()));

            Assert.That(location, Is.EqualTo($"urn:mtconnect.org:MTConnectAssets:{major}.{minor} /schemas/MTConnectAssets_{major}.{minor}.xsd"));
        }

        /// <summary>The Error document points at the Error schema.</summary>
        [TestCase(2, 5)]
        [TestCase(2, 8)]
        public void Error_document_names_the_error_schema(int major, int minor)
        {
            using var broker = CreateBroker(new Version(major, minor));

            var location = SchemaLocation(XmlErrorResponseDocument.ToXmlStream(broker.GetErrorResponseDocument(ErrorCode.INVALID_REQUEST, "test")));

            Assert.That(location, Is.EqualTo($"urn:mtconnect.org:MTConnectError:{major}.{minor} /schemas/MTConnectError_{major}.{minor}.xsd"));
        }
    }
}
