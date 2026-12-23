// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System.Linq;
using System.Text;
using MTConnect.Assets.Xml;
using MTConnect.Devices.Xml;
using MTConnect.Errors.Xml;
using NUnit.Framework;

namespace MTConnect.Tests.XML
{
    /// <summary>
    /// Response documents are read whatever namespace the Agent puts them in: the current
    /// <c>urn:mtconnect.org:*</c>, the <c>urn:mtconnect.com:*</c> of MTConnect 1.0 and 1.1, a vendor's
    /// extended schema used as the default namespace, or none at all.
    /// </summary>
    [TestFixture]
    public class XmlNamespaceReadTests
    {
        private const string VendorNamespace = "urn:example.com:ExampleDevices:1.3";

        private static readonly string[] _devicesNamespaces = new[]
        {
            "urn:mtconnect.org:MTConnectDevices:2.2",
            "urn:mtconnect.org:MTConnectDevices:1.2",
            "urn:mtconnect.com:MTConnectDevices:1.1",
            "URN:MTConnect.com:MTConnectDevices:1.0",
            VendorNamespace,
            null
        };


        private static string Xmlns(string ns)
        {
            return ns != null ? $" xmlns=\"{ns}\"" : null;
        }

        private static string Devices(string ns, string content = null, string rootAttributes = null)
        {
            return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                $"<MTConnectDevices{Xmlns(ns)}{rootAttributes}>" +
                "<Header creationTime=\"2026-01-01T00:00:00Z\" sender=\"test\" instanceId=\"1\" bufferSize=\"1000\" version=\"1.1\" />" +
                "<Devices><Device id=\"d1\" name=\"Mill\" uuid=\"mill-1\">" +
                "<DataItems><DataItem id=\"avail\" type=\"AVAILABILITY\" category=\"EVENT\" /></DataItems>" +
                content +
                "</Device></Devices></MTConnectDevices>";
        }


        /// <summary>A probe is read with the Device and its DataItem, whatever the namespace of the document.</summary>
        [TestCaseSource(nameof(_devicesNamespaces))]
        public void Devices_document_is_read_in_any_default_namespace(string ns)
        {
            var document = XmlDevicesResponseDocument.FromXml(Encoding.UTF8.GetBytes(Devices(ns)));

            Assert.That(document, Is.Not.Null);
            Assert.That(document.Devices.Count(), Is.EqualTo(1));

            var device = document.Devices.First();
            Assert.That(device.Uuid, Is.EqualTo("mill-1"));
            Assert.That(device.GetDataItems().Select(o => o.Id), Does.Contain("avail"));
        }

        /// <summary>
        /// The document's MTConnect version is taken from its namespace for every 2.x release,
        /// including 2.6 to 2.8 (2.6 and 2.7 used to read as version 0.0).
        /// </summary>
        [TestCase("urn:mtconnect.org:MTConnectDevices:2.5", 2, 5)]
        [TestCase("urn:mtconnect.org:MTConnectDevices:2.6", 2, 6)]
        [TestCase("urn:mtconnect.org:MTConnectDevices:2.7", 2, 7)]
        [TestCase("urn:mtconnect.org:MTConnectDevices:2.8", 2, 8)]
        public void Devices_document_version_is_read_from_the_namespace(string ns, int major, int minor)
        {
            var document = XmlDevicesResponseDocument.FromXml(Encoding.UTF8.GetBytes(Devices(ns)));

            Assert.That(document, Is.Not.Null);
            Assert.That(document.Version, Is.EqualTo(new System.Version(major, minor)));
        }

        /// <summary>A prefixed document (every element in the namespace through a prefix) is read too.</summary>
        [Test]
        public void Devices_document_is_read_with_a_prefixed_namespace()
        {
            var xml = "<m:MTConnectDevices xmlns:m=\"urn:mtconnect.com:MTConnectDevices:1.1\">" +
                "<m:Header creationTime=\"2026-01-01T00:00:00Z\" sender=\"test\" instanceId=\"1\" bufferSize=\"1000\" version=\"1.1\" />" +
                "<m:Devices><m:Device id=\"d1\" name=\"Mill\" uuid=\"mill-1\" /></m:Devices></m:MTConnectDevices>";

            var document = XmlDevicesResponseDocument.FromXml(Encoding.UTF8.GetBytes(xml));

            Assert.That(document, Is.Not.Null);
            Assert.That(document.Devices.First().Uuid, Is.EqualTo("mill-1"));
        }

        /// <summary>
        /// Only the root element's namespace is treated as the document's own: an extension element in another
        /// namespace keeps it (so it isn't mistaken for a standard element) and the rest of the Device is still read.
        /// </summary>
        [TestCaseSource(nameof(_devicesNamespaces))]
        public void Extension_element_in_another_namespace_does_not_stop_the_read(string ns)
        {
            var xml = Devices(ns, "<x:DataItems xmlns:x=\"urn:example.com:Extension:1.0\"><x:Thing id=\"t1\" /></x:DataItems>");

            var document = XmlDevicesResponseDocument.FromXml(Encoding.UTF8.GetBytes(xml));

            Assert.That(document, Is.Not.Null);

            var dataItemIds = document.Devices.First().GetDataItems().Select(o => o.Id).ToList();
            Assert.That(dataItemIds, Does.Contain("avail"));
            Assert.That(dataItemIds, Does.Not.Contain("t1"));
        }

        /// <summary>An Error document is read in the MTConnect 1.1 and a vendor namespace.</summary>
        [TestCase("urn:mtconnect.org:MTConnectError:2.2")]
        [TestCase("urn:mtconnect.com:MTConnectError:1.1")]
        [TestCase(VendorNamespace)]
        [TestCase(null)]
        public void Error_document_is_read_in_any_default_namespace(string ns)
        {
            var xml = $"<MTConnectError{Xmlns(ns)}>" +
                "<Header creationTime=\"2026-01-01T00:00:00Z\" sender=\"test\" instanceId=\"1\" bufferSize=\"1000\" version=\"1.1\" />" +
                "<Errors><Error errorCode=\"OUT_OF_RANGE\">'from' is out of range</Error></Errors></MTConnectError>";

            var document = XmlErrorResponseDocument.FromXml(Encoding.UTF8.GetBytes(xml));

            Assert.That(document, Is.Not.Null);
            Assert.That(document.Errors.Count(), Is.EqualTo(1));
            Assert.That(document.Errors.First().ErrorCode, Is.EqualTo(MTConnect.Errors.ErrorCode.OUT_OF_RANGE));
        }

        /// <summary>An Assets document is read in the MTConnect 1.1 and a vendor namespace.</summary>
        [TestCase("urn:mtconnect.org:MTConnectAssets:2.2")]
        [TestCase("urn:mtconnect.com:MTConnectAssets:1.1")]
        [TestCase(VendorNamespace)]
        [TestCase(null)]
        public void Assets_document_is_read_in_any_default_namespace(string ns)
        {
            var xml = $"<MTConnectAssets{Xmlns(ns)}>" +
                "<Header creationTime=\"2026-01-01T00:00:00Z\" sender=\"test\" instanceId=\"1\" assetBufferSize=\"100\" assetCount=\"1\" version=\"1.1\" />" +
                "<Assets><CuttingTool assetId=\"tool-1\" timestamp=\"2026-01-01T00:00:00Z\" deviceUuid=\"mill-1\" toolId=\"T1\" serialNumber=\"1\" /></Assets></MTConnectAssets>";

            var document = XmlAssetsResponseDocument.FromXml(Encoding.UTF8.GetBytes(xml));

            Assert.That(document, Is.Not.Null);
            Assert.That(document.Assets.Select(o => o.AssetId), Is.EqualTo(new[] { "tool-1" }));
        }
    }
}
