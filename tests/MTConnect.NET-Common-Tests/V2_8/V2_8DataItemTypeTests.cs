// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System;
using MTConnect.Devices;
using MTConnect.Devices.DataItems;
using NUnit.Framework;

namespace MTConnect.Tests.Common.V2_8
{
    // Pins the model changes the v2.8 SysML XMI brings to DataItems and units.
    //
    //   - XMI: mtconnect/mtconnect_sysml_portal, Version2.8/MTConnectSysMLModel.xml
    //          (mtconnect_sysml_model has no v2.8 tag yet). Elements annotated
    //          introduced='2.8': Elevation, Elevation.GroundLevel,
    //          Elevation.MeanSeaLevel, ELEVATION (SampleEnum), GROUND_LEVEL and
    //          MEAN_SEA_LEVEL (DataItemSubTypeEnum), METER (UnitEnum),
    //          COUNT/MILLION and COUNT/TRILLION (NativeUnitEnum).
    //   - Also in v2.8: the class misspelled FeaturePersisitentId through v2.7 is
    //     renamed FeaturePersistentId (introduced 2.2), and SwingAngle's units
    //     change from MILLIMETER to DEGREE.
    /// <summary>Pins the DataItem types and units the v2.8 SysML model adds or corrects.</summary>
    [TestFixture]
    public class V2_8DataItemTypeTests
    {
        /// <summary>Elevation is a v2.8 SAMPLE in meters with GROUND_LEVEL and MEAN_SEA_LEVEL subTypes.</summary>
        [Test]
        public void Elevation_is_a_v2_8_sample_in_meters()
        {
            var di = new ElevationDataItem();

            Assert.That(di.Type, Is.EqualTo("ELEVATION"));
            Assert.That(di.Category, Is.EqualTo(DataItemCategory.SAMPLE));
            Assert.That(di.Units, Is.EqualTo(Units.METER));
            Assert.That(di.MinimumVersion, Is.EqualTo(MTConnectVersions.Version28));
            Assert.That(Enum.GetNames(typeof(ElevationDataItem.SubTypes)),
                Is.EquivalentTo(new[] { "GROUND_LEVEL", "MEAN_SEA_LEVEL" }));
        }

        /// <summary>The subType constructor builds the id from the parent and subType.</summary>
        [Test]
        public void Elevation_subType_constructor_sets_subType()
        {
            var di = new ElevationDataItem("dev1", ElevationDataItem.SubTypes.MEAN_SEA_LEVEL);

            Assert.That(di.SubType, Is.EqualTo("MEAN_SEA_LEVEL"));
            Assert.That(di.Id, Does.StartWith("dev1"));
        }

        /// <summary>Each Elevation subType carries the model's description, not just its name.</summary>
        [TestCase("GROUND_LEVEL", "Physical interface between the Earth's surface and the atmosphere")]
        [TestCase("MEAN_SEA_LEVEL", "Surface representing the arithmetic mean of all sea levels")]
        public void Elevation_subType_has_the_model_description(string subType, string expected)
        {
            Assert.That(ElevationDataItem.GetSubTypeDescription(subType), Does.StartWith(expected));
        }

        /// <summary>FeaturePersistentId exists as an EVENT DataItem, available from v2.2 as the model says.</summary>
        [Test]
        public void FeaturePersistentId_is_an_event_available_from_v2_2()
        {
            var di = new FeaturePersistentIdDataItem();

            Assert.That(di.Type, Is.EqualTo("FEATURE_PERSISTENT_ID"));
            Assert.That(di.Category, Is.EqualTo(DataItemCategory.EVENT));
            Assert.That(di.MinimumVersion, Is.EqualTo(MTConnectVersions.Version22));
        }

        /// <summary>Both new types are found by type id, so probes that use them read as typed DataItems.</summary>
        [TestCase("ELEVATION", typeof(ElevationDataItem))]
        [TestCase("FEATURE_PERSISTENT_ID", typeof(FeaturePersistentIdDataItem))]
        public void New_types_are_found_by_type_id(string typeId, Type expected)
        {
            var di = DataItem.Create(typeId);

            Assert.That(di, Is.InstanceOf(expected));
        }

        /// <summary>v2.8 corrects SwingAngle's default units from MILLIMETER to DEGREE.</summary>
        [Test]
        public void SwingAngle_default_units_are_degrees()
        {
            Assert.That(SwingAngleDataItem.DefaultUnits, Is.EqualTo(Units.DEGREE));
        }

        /// <summary>The v2.8 units and native units carry their wire values.</summary>
        [Test]
        public void V2_8_units_have_their_wire_values()
        {
            Assert.That(Units.METER, Is.EqualTo("METER"));
            Assert.That(NativeUnits.COUNT_PER_MILLION, Is.EqualTo("COUNT/MILLION"));
            Assert.That(NativeUnits.COUNT_PER_TRILLION, Is.EqualTo("COUNT/TRILLION"));
            Assert.That(UnitsDescriptions.Get(Units.METER), Is.Not.Null.And.Not.Empty);
        }
    }
}
