// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using MTConnect.Devices;
using MTConnect.Devices.Configurations;
using MTConnect.Devices.DataItems;
using MTConnect.Devices.Xml;
using MTConnect.Tests.XML.TestHelpers;
using NUnit.Framework;

namespace MTConnect.Tests.XML.Devices.Configurations
{
    /// <summary>
    /// Pins how the Specifications of a Device are written: each limit set of a
    /// <c>ProcessSpecification</c> once under its own name, the DataItem
    /// reference as <c>dataItemIdRef</c>, and every limit readable again.
    /// </summary>
    [TestFixture]
    public class SpecificationRoundTripTests
    {
        /// <summary>A Specification keeps its attributes and every limit when written and read.</summary>
        [Test]
        public void Specification_round_trips_every_limit()
        {
            var actual = RoundTrip().OfType<Specification>().Single(o => o.Id == "s1");

            Assert.Multiple(() =>
            {
                Assert.That(actual, Is.Not.InstanceOf<IProcessSpecification>());
                Assert.That(actual.Type, Is.EqualTo("TEMPERATURE"));
                Assert.That(actual.Units, Is.EqualTo("CELSIUS"));
                Assert.That(actual.DataItemIdRef, Is.EqualTo("t1"));
                Assert.That(actual.Originator, Is.EqualTo(Originator.MANUFACTURER));
                Assert.That(actual.Maximum, Is.EqualTo(100.5));
                Assert.That(actual.UpperLimit, Is.EqualTo(90));
                Assert.That(actual.UpperWarning, Is.EqualTo(80));
                Assert.That(actual.Nominal, Is.EqualTo(50));
                Assert.That(actual.LowerLimit, Is.EqualTo(20));
                Assert.That(actual.LowerWarning, Is.EqualTo(30));
                Assert.That(actual.Minimum, Is.EqualTo(-10.25));
            });
        }

        /// <summary>A ProcessSpecification keeps its attributes and all three limit sets when written and read.</summary>
        [Test]
        public void ProcessSpecification_round_trips_every_limit_set()
        {
            var actual = RoundTrip().OfType<IProcessSpecification>().Single();

            Assert.Multiple(() =>
            {
                Assert.That(actual.Id, Is.EqualTo("p1"));
                Assert.That(actual.Type, Is.EqualTo("LOAD"));
                Assert.That(actual.Units, Is.EqualTo("PERCENT"));
                Assert.That(actual.DataItemIdRef, Is.EqualTo("l1"));
                Assert.That(actual.Originator, Is.EqualTo(Originator.USER));

                Assert.That(actual.ControlLimits?.UpperLimit, Is.EqualTo(70.5));
                Assert.That(actual.ControlLimits?.UpperWarning, Is.EqualTo(65));
                Assert.That(actual.ControlLimits?.Nominal, Is.EqualTo(50));
                Assert.That(actual.ControlLimits?.LowerLimit, Is.EqualTo(30));
                Assert.That(actual.ControlLimits?.LowerWarning, Is.EqualTo(35));

                Assert.That(actual.SpecificationLimits?.UpperLimit, Is.EqualTo(75.5));
                Assert.That(actual.SpecificationLimits?.Nominal, Is.EqualTo(51));
                Assert.That(actual.SpecificationLimits?.LowerLimit, Is.EqualTo(25));

                Assert.That(actual.AlarmLimits?.UpperLimit, Is.EqualTo(95.5));
                Assert.That(actual.AlarmLimits?.UpperWarning, Is.EqualTo(85));
                Assert.That(actual.AlarmLimits?.LowerLimit, Is.EqualTo(5));
                Assert.That(actual.AlarmLimits?.LowerWarning, Is.EqualTo(15));
            });
        }

        /// <summary>Each limit set is written once, under its own name, with the limits directly inside it.</summary>
        [TestCase("ControlLimits", "UpperLimit,UpperWarning,Nominal,LowerLimit,LowerWarning")]
        [TestCase("SpecificationLimits", "UpperLimit,Nominal,LowerLimit")]
        [TestCase("AlarmLimits", "UpperLimit,UpperWarning,LowerLimit,LowerWarning")]
        public void ProcessSpecification_writes_limit_set_once_under_its_own_name(string limitSet, string limits)
        {
            var process = XDocument.Parse(WriteDevice()).Descendants("ProcessSpecification").Single();

            Assert.Multiple(() =>
            {
                Assert.That(process.Descendants(limitSet).Count(), Is.EqualTo(1));
                Assert.That(process.Element(limitSet)?.Elements().Select(o => o.Name.LocalName), Is.EqualTo(limits.Split(',')));
            });
        }

        /// <summary>The DataItem reference is written with the attribute name the schema defines.</summary>
        [TestCase("Specification", "t1")]
        [TestCase("ProcessSpecification", "l1")]
        public void DataItemIdRef_is_written_as_dataItemIdRef(string element, string expected)
        {
            var specification = XDocument.Parse(WriteDevice()).Descendants(element).Single();

            Assert.Multiple(() =>
            {
                Assert.That(specification.Attribute("dataItemIdRef")?.Value, Is.EqualTo(expected));
                Assert.That(specification.Attribute("dataItemRef"), Is.Null);
            });
        }

        /// <summary>Limits use a decimal point, as xs:double requires, whatever the culture of the computer.</summary>
        [Test]
        [SetCulture("de-DE")]
        public void Limits_are_written_with_a_decimal_point_when_culture_uses_a_comma()
        {
            var specifications = XDocument.Parse(WriteDevice()).Descendants("Specifications").Single();
            var process = specifications.Element("ProcessSpecification");

            Assert.Multiple(() =>
            {
                Assert.That(specifications.Element("Specification")?.Element("Maximum")?.Value, Is.EqualTo("100.5"));
                Assert.That(specifications.Element("Specification")?.Element("Minimum")?.Value, Is.EqualTo("-10.25"));
                Assert.That(process?.Element("ControlLimits")?.Descendants("UpperLimit").Single().Value, Is.EqualTo("70.5"));
                Assert.That(process?.Element("SpecificationLimits")?.Descendants("UpperLimit").Single().Value, Is.EqualTo("75.5"));
                Assert.That(process?.Element("AlarmLimits")?.Descendants("UpperLimit").Single().Value, Is.EqualTo("95.5"));
            });
        }

        /// <summary>The written Specifications are valid against the MTConnectDevices schema.</summary>
        [TestCase("1.7")]
        [TestCase("1.8")]
        [TestCase("2.0")]
        [TestCase("2.1")]
        [TestCase("2.2")]
        [TestCase("2.3")]
        [TestCase("2.4")]
        [TestCase("2.5")]
        [TestCase("2.6")]
        [TestCase("2.7")]
        public void Written_specifications_are_xsd_valid(string version)
        {
            var errors = XsdValidationHelper.Validate(
                Envelope(version, WriteDevice()),
                XsdValidationHelper.GetXsd10SchemaPath(version, "Devices"),
                stripXsd11Constructs: false);

            Assert.That(errors, Is.Empty, string.Join("\n", errors));
        }


        private static IEnumerable<ISpecification> RoundTrip()
        {
            var device = XmlDevice.FromXml(Encoding.UTF8.GetBytes(WriteDevice()));
            Assert.That(device, Is.Not.Null);
            return device.Configuration.Specifications;
        }

        private static string WriteDevice()
        {
            using var stream = new MemoryStream(XmlDevice.ToXml(CreateDevice()));
            return XDocument.Load(stream).Root!.ToString();
        }

        private static Device CreateDevice()
        {
            return new Device
            {
                Id = "d1",
                Name = "mill",
                Uuid = "mill-1",
                DataItems = new List<IDataItem>
                {
                    new AvailabilityDataItem { Id = "avail" },
                    new TemperatureDataItem { Id = "t1" },
                    new LoadDataItem { Id = "l1" }
                },
                Configuration = new Configuration
                {
                    Specifications = new List<ISpecification>
                    {
                        new Specification
                        {
                            Id = "s1",
                            Type = "TEMPERATURE",
                            Units = "CELSIUS",
                            DataItemIdRef = "t1",
                            Maximum = 100.5,
                            UpperLimit = 90,
                            UpperWarning = 80,
                            Nominal = 50,
                            LowerLimit = 20,
                            LowerWarning = 30,
                            Minimum = -10.25
                        },
                        new ProcessSpecification
                        {
                            Id = "p1",
                            Type = "LOAD",
                            Units = "PERCENT",
                            DataItemIdRef = "l1",
                            Originator = Originator.USER,
                            ControlLimits = new ControlLimits
                            {
                                UpperLimit = 70.5,
                                UpperWarning = 65,
                                Nominal = 50,
                                LowerLimit = 30,
                                LowerWarning = 35
                            },
                            SpecificationLimits = new SpecificationLimits
                            {
                                UpperLimit = 75.5,
                                Nominal = 51,
                                LowerLimit = 25
                            },
                            AlarmLimits = new AlarmLimits
                            {
                                UpperLimit = 95.5,
                                UpperWarning = 85,
                                LowerLimit = 5,
                                LowerWarning = 15
                            }
                        }
                    }
                }
            };
        }

        private static string Envelope(string version, string device)
        {
            return $@"<MTConnectDevices xmlns=""urn:mtconnect.org:MTConnectDevices:{version}"">
  <Header creationTime=""2026-01-01T00:00:00Z"" sender=""test"" instanceId=""1"" version=""{version}.0.0"" assetBufferSize=""1024"" assetCount=""0"" bufferSize=""8192"" deviceModelChangeTime=""2026-01-01T00:00:00Z""/>
  <Devices>
    <Agent id=""agent"" name=""Agent"" uuid=""agent-1"" mtconnectVersion=""{version}""><DataItems><DataItem id=""agent_avail"" category=""EVENT"" type=""AVAILABILITY""/></DataItems></Agent>
    {device}
  </Devices>
</MTConnectDevices>";
        }
    }
}
