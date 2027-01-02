// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using MTConnect.Devices;
using MTConnect.Devices.Configurations;
using MTConnect.Devices.Json;
using MTConnect.Formatters;
using MTConnect.Tests.Json.TestHelpers;
using NUnit.Framework;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace MTConnect.Tests.Json.Devices.Configurations
{
    /// <summary>
    /// Pins that the limits and the kind of each Specification survive the
    /// JSON (version 1) write and read.
    /// </summary>
    [TestFixture]
    public class SpecificationRoundTripTests
    {
        private static Specification CreateSpecification() => new Specification
        {
            Id = "spec1",
            Name = "load",
            Type = "LOAD",
            SubType = "ACTUAL",
            DataItemIdRef = "di1",
            Units = "PERCENT",
            CompositionIdRef = "comp1",
            CoordinateSystemIdRef = "cs1",
            Originator = Originator.USER,
            Maximum = 100.5,
            UpperLimit = 90,
            UpperWarning = 80,
            Nominal = 0,
            LowerLimit = -90,
            LowerWarning = -80,
            Minimum = -100.5
        };

        private static ProcessSpecification CreateProcessSpecification() => new ProcessSpecification
        {
            Id = "proc1",
            Name = "temp",
            Type = "TEMPERATURE",
            Units = "CELSIUS",
            Originator = Originator.USER,
            ControlLimits = new ControlLimits { UpperLimit = 50, UpperWarning = 45, Nominal = 30, LowerWarning = 15, LowerLimit = 10 },
            SpecificationLimits = new SpecificationLimits { UpperLimit = 60, Nominal = 31, LowerLimit = 0 },
            AlarmLimits = new AlarmLimits { UpperLimit = 70, UpperWarning = 65, LowerWarning = -5, LowerLimit = -10 }
        };

        private static ISpecification[] RoundTrip(params ISpecification[] specifications)
        {
            var configuration = new Configuration { Specifications = specifications };
            var json = JsonRoundTripHelper.Serialize(new JsonConfiguration(configuration));
            return JsonRoundTripHelper.Deserialize<JsonConfiguration>(json)!.ToConfiguration().Specifications.ToArray();
        }

        /// <summary>Every attribute and limit of a Specification is read back.</summary>
        [Test]
        public void Specification_keeps_its_attributes_and_limits()
        {
            var expected = CreateSpecification();

            var actual = RoundTrip(expected).Single();

            Assert.Multiple(() =>
            {
                Assert.That(actual, Is.Not.InstanceOf<IProcessSpecification>());
                Assert.That(actual.Id, Is.EqualTo(expected.Id));
                Assert.That(actual.Name, Is.EqualTo(expected.Name));
                Assert.That(actual.Type, Is.EqualTo(expected.Type));
                Assert.That(actual.SubType, Is.EqualTo(expected.SubType));
                Assert.That(actual.DataItemIdRef, Is.EqualTo(expected.DataItemIdRef));
                Assert.That(actual.Units, Is.EqualTo(expected.Units));
                Assert.That(actual.CompositionIdRef, Is.EqualTo(expected.CompositionIdRef));
                Assert.That(actual.CoordinateSystemIdRef, Is.EqualTo(expected.CoordinateSystemIdRef));
                Assert.That(actual.Originator, Is.EqualTo(expected.Originator));
                AssertScalarLimits(actual, expected);
            });
        }

        /// <summary>A ProcessSpecification is read back as one, with its three limit sets.</summary>
        [Test]
        public void ProcessSpecification_keeps_its_kind_and_limit_sets()
        {
            var expected = CreateProcessSpecification();

            var actual = RoundTrip(expected).Single() as IProcessSpecification;

            Assert.That(actual, Is.Not.Null);
            AssertProcessSpecification(actual!, expected);
        }

        /// <summary>One limit set is enough to recognise a ProcessSpecification.</summary>
        [TestCase("controlLimits")]
        [TestCase("specificationLimits")]
        [TestCase("alarmLimits")]
        public void Read_recognises_a_ProcessSpecification_by_one_limit_set(string name)
        {
            var json = "{\"specifications\":[{\"id\":\"p1\",\"type\":\"LOAD\",\"" + name + "\":{\"upperLimit\":5}}]}";

            var actual = JsonRoundTripHelper.Deserialize<JsonConfiguration>(json)!.ToConfiguration().Specifications.Single();

            Assert.That(actual, Is.InstanceOf<IProcessSpecification>());
        }

        /// <summary>The single value limits a ProcessSpecification inherits are not dropped.</summary>
        [Test]
        public void ProcessSpecification_keeps_its_inherited_limits()
        {
            var expected = CreateProcessSpecification();
            expected.Maximum = 200;
            expected.Minimum = 0;

            var actual = RoundTrip(expected).Single();

            AssertScalarLimits(actual, expected);
        }

        /// <summary>Both kinds stay in one array, in order.</summary>
        [Test]
        public void Specifications_of_both_kinds_keep_their_order()
        {
            var actual = RoundTrip(CreateProcessSpecification(), CreateSpecification());

            Assert.That(actual.Select(o => o.Id), Is.EqualTo(new[] { "proc1", "spec1" }));
            Assert.That(actual.Select(o => o is IProcessSpecification), Is.EqualTo(new[] { true, false }));
        }

        /// <summary>The existing flat array layout is kept; limits are only added to it.</summary>
        [Test]
        public void Write_keeps_the_flat_specifications_array()
        {
            var configuration = new Configuration { Specifications = new ISpecification[] { CreateSpecification(), CreateProcessSpecification() } };

            using var document = JsonDocument.Parse(JsonRoundTripHelper.Serialize(new JsonConfiguration(configuration)));
            var specifications = document.RootElement.GetProperty("specifications");

            Assert.Multiple(() =>
            {
                Assert.That(specifications.ValueKind, Is.EqualTo(JsonValueKind.Array));
                Assert.That(specifications[0].GetProperty("id").GetString(), Is.EqualTo("spec1"));
                Assert.That(specifications[0].GetProperty("maximum").GetDouble(), Is.EqualTo(100.5));
                Assert.That(specifications[1].GetProperty("controlLimits").GetProperty("upperLimit").GetDouble(), Is.EqualTo(50));
            });
        }

        /// <summary>JSON written before limits were included can still be read.</summary>
        [Test]
        public void Read_accepts_a_specification_without_limits()
        {
            var json = "{\"specifications\":[{\"id\":\"spec1\",\"type\":\"LOAD\",\"originator\":\"MANUFACTURER\"}]}";

            var actual = JsonRoundTripHelper.Deserialize<JsonConfiguration>(json)!.ToConfiguration().Specifications.Single();

            Assert.That(actual.Id, Is.EqualTo("spec1"));
            Assert.That(actual.Maximum, Is.Null);
        }

        /// <summary>A surrogate created as the shared base type is still written.</summary>
        [Test]
        public void Write_accepts_the_abstract_surrogate()
        {
            var configuration = new JsonConfiguration { Specifications = new[] { new JsonAbstractSpecification(CreateSpecification()) } };

            var json = JsonRoundTripHelper.Serialize(configuration);

            Assert.That(json, Does.Contain("\"id\":\"spec1\""));
        }

        /// <summary>The limits survive the entity formatter, which uses the library's own options.</summary>
        [Test]
        public void EntityFormatter_keeps_the_limits_of_a_device()
        {
            var expected = CreateProcessSpecification();
            var device = new Device { Id = "d1", Uuid = "u1", Name = "dev" };
            device.Configuration = new Configuration { Specifications = new ISpecification[] { CreateSpecification(), expected } };
            var formatter = new JsonEntityFormatter();

            var content = new MemoryStream();
            formatter.Format(device).Content.CopyTo(content);
            content.Position = 0;
            var actual = formatter.CreateDevice(content).Content.Configuration.Specifications.ToArray();

            Assert.That(actual, Has.Length.EqualTo(2));
            AssertScalarLimits(actual[0], CreateSpecification());
            Assert.That(actual[1], Is.InstanceOf<IProcessSpecification>());
            AssertProcessSpecification((IProcessSpecification)actual[1], expected);
        }

        private static void AssertScalarLimits(ISpecification actual, ISpecification expected)
        {
            Assert.Multiple(() =>
            {
                Assert.That(actual.Maximum, Is.EqualTo(expected.Maximum));
                Assert.That(actual.UpperLimit, Is.EqualTo(expected.UpperLimit));
                Assert.That(actual.UpperWarning, Is.EqualTo(expected.UpperWarning));
                Assert.That(actual.Nominal, Is.EqualTo(expected.Nominal));
                Assert.That(actual.LowerLimit, Is.EqualTo(expected.LowerLimit));
                Assert.That(actual.LowerWarning, Is.EqualTo(expected.LowerWarning));
                Assert.That(actual.Minimum, Is.EqualTo(expected.Minimum));
            });
        }

        private static void AssertProcessSpecification(IProcessSpecification actual, IProcessSpecification expected)
        {
            Assert.Multiple(() =>
            {
                Assert.That(actual.Id, Is.EqualTo(expected.Id));
                Assert.That(actual.Name, Is.EqualTo(expected.Name));
                Assert.That(actual.Type, Is.EqualTo(expected.Type));
                Assert.That(actual.Units, Is.EqualTo(expected.Units));
                Assert.That(actual.Originator, Is.EqualTo(expected.Originator));
                Assert.That(Describe(actual.ControlLimits), Is.EqualTo(Describe(expected.ControlLimits)));
                Assert.That(Describe(actual.SpecificationLimits), Is.EqualTo(Describe(expected.SpecificationLimits)));
                Assert.That(Describe(actual.AlarmLimits), Is.EqualTo(Describe(expected.AlarmLimits)));
            });
        }

        // Every value of a limit set as text, so one comparison covers them all
        private static string Describe(object? limits) => JsonSerializer.Serialize(limits);
    }
}
