// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using MTConnect.Agents;
using MTConnect.Configurations;
using MTConnect.Devices;
using MTConnect.Devices.DataItems;
using MTConnect.Observations;
using NUnit.Framework;

namespace MTConnect.Tests.Common.V2_8
{
    // METER is new in v2.8 as a unit; COUNT/MILLION and COUNT/TRILLION as native
    // units ("number of occurrences ... per one million / trillion total
    // occurrences"). PERCENT is "amount in or for every hundred".
    /// <summary>Pins conversion to and from the units v2.8 adds.</summary>
    [TestFixture]
    public class V2_8UnitConversionTests
    {
        /// <summary>Convert scales a value between a v2.8 unit and the units it can be reported in.</summary>
        [TestCase(1000, "FOOT", "METER", 304.8)]
        [TestCase(100, "INCH", "METER", 2.54)]
        [TestCase(1500, "MILLIMETER", "METER", 1.5)]
        [TestCase(2000000, "MICROMETER", "METER", 2)]
        [TestCase(1.5, "METER", "MILLIMETER", 1500)]
        [TestCase(304.8, "METER", "FOOT", 1000)]
        [TestCase(2.54, "METER", "INCH", 100)]
        [TestCase(12.5, "METER", "METER", 12.5)]
        [TestCase(500, "COUNT/MILLION", "PERCENT", 0.05)]
        [TestCase(5000000000, "COUNT/TRILLION", "PERCENT", 0.5)]
        public void Convert_scales_v2_8_units(double value, string nativeUnits, string units, double expected)
        {
            Assert.That(Units.Convert(value, units, nativeUnits), Is.EqualTo(expected).Within(1e-9));
        }

        /// <summary>A ratio cannot become a count without the total, so the value is left alone.</summary>
        [TestCase("COUNT/MILLION")]
        [TestCase("COUNT/TRILLION")]
        public void Ratio_is_not_converted_to_a_count(string nativeUnits)
        {
            Assert.That(Units.Convert(5, Units.COUNT, nativeUnits), Is.EqualTo(5));
        }

        /// <summary>The Agent publishes an Elevation reported in feet in meters.</summary>
        [Test]
        public void Agent_converts_elevation_from_feet_to_meters()
        {
            using var agent = new MTConnectAgentBroker(
                new AgentConfiguration { DefaultVersion = MTConnectVersions.Version28 }, initializeAgentDevice: false);
            agent.AddDevice(new Device
            {
                Id = "d1",
                Name = "mill",
                Uuid = "mill-1",
                DataItems = new List<IDataItem>
                {
                    new ElevationDataItem { Id = "elev", NativeUnits = NativeUnits.FOOT },
                },
            });

            agent.AddObservation("mill-1", "elev", "1000");

            var result = agent.GetCurrentObservations("mill-1", "elev").Single().GetValue(ValueKeys.Result);
            Assert.That(double.Parse(result, CultureInfo.CurrentCulture), Is.EqualTo(304.8).Within(1e-9));
        }

        /// <summary>The v2.8 units have display abbreviations.</summary>
        [Test]
        public void V2_8_units_have_abbreviations()
        {
            Assert.That(UnitAbbreviations.Get(Units.METER), Is.EqualTo("m"));
            Assert.That(NativeUnitAbbreviations.Get(NativeUnits.COUNT_PER_MILLION), Is.EqualTo("ppm"));
            Assert.That(NativeUnitAbbreviations.Get(NativeUnits.COUNT_PER_TRILLION), Is.EqualTo("ppt"));
        }
    }
}
