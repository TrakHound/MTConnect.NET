// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System.Linq;
using System.Xml.Linq;
using MTConnect.Agents;
using MTConnect.Configurations;
using MTConnect.Devices;
using MTConnect.Devices.Xml;
using NUnit.Framework;

namespace MTConnect.Tests.XML.Devices
{
    /// <summary>
    /// <c>discrete</c> is an xs:boolean, whose only lexical forms are <c>true</c>, <c>false</c>, <c>1</c>
    /// and <c>0</c>; it used to be written as <c>True</c>, which an XSD validator rejects.
    /// </summary>
    [TestFixture]
    public class XmlDataItemDiscreteTests
    {
        /// <summary>A discrete DataItem is written with <c>discrete="true"</c>.</summary>
        [Test]
        public void Discrete_is_written_as_lowercase_true()
        {
            using var broker = new MTConnectAgentBroker(new AgentConfiguration { DefaultVersion = MTConnectVersions.Version28 });
            broker.AddDevice(new Device { Id = "d1", Name = "d1", Uuid = "d1" });

            var xml = XmlDevicesResponseDocument.ToXmlStream(broker.GetDevicesResponseDocument());
            xml.Position = 0;
            var discrete = XDocument.Load(xml).Descendants()
                .Where(e => e.Name.LocalName == "DataItem" && e.Attribute("discrete") != null)
                .Select(e => e.Attribute("discrete").Value)
                .ToList();

            Assert.That(discrete, Is.Not.Empty, "the Agent's AssetAdded / AssetChanged DataItems are discrete");
            Assert.That(discrete, Is.All.EqualTo("true"));
        }
    }
}
