// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using MTConnect.Devices.Configurations;
using MTConnect.Devices.Json;
using MTConnect.Tests.JsonCppagent.TestHelpers;
using NUnit.Framework;
using System.Linq;
using System.Text.Json;

namespace MTConnect.Tests.JsonCppagent.Devices.Configurations
{
    /// <summary>
    /// Pins the <c>Specifications</c> layout of the cppagent JSON version 2
    /// shape: each specification appears once, under its own kind, with the
    /// limit set names of <c>MTConnectDevices_2.8.schema.json</c>.
    /// </summary>
    [TestFixture]
    public class SpecificationRoundTripTests
    {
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

        private static string Write(params ISpecification[] specifications)
        {
            return JsonRoundTripHelper.Serialize(new JsonConfiguration(new Configuration { Specifications = specifications }));
        }

        private static ISpecification[] Read(string json)
        {
            return JsonRoundTripHelper.Deserialize<JsonConfiguration>(json)!.ToConfiguration().Specifications.ToArray();
        }

        /// <summary>A ProcessSpecification is not repeated under <c>Specification</c>.</summary>
        [Test]
        public void ProcessSpecification_is_written_once_under_its_own_kind()
        {
            using var document = JsonDocument.Parse(Write(CreateProcessSpecification()));
            var specifications = document.RootElement.GetProperty("Specifications");

            Assert.That(specifications.TryGetProperty("Specification", out var other) && other.ValueKind != JsonValueKind.Null, Is.False);
            Assert.That(specifications.GetProperty("ProcessSpecification").GetArrayLength(), Is.EqualTo(1));
        }

        /// <summary>The limit sets are named as in the 2.8 JSON schema.</summary>
        [TestCase("ControlLimits", 50)]
        [TestCase("SpecificationLimits", 60)]
        [TestCase("AlarmLimits", 70)]
        public void ProcessSpecification_writes_the_schema_name_of_a_limit_set(string name, double upperLimit)
        {
            using var document = JsonDocument.Parse(Write(CreateProcessSpecification()));
            var actual = document.RootElement.GetProperty("Specifications").GetProperty("ProcessSpecification")[0];

            Assert.That(actual.TryGetProperty(name, out var limits), Is.True);
            Assert.That(limits.GetProperty("UpperLimit").GetDouble(), Is.EqualTo(upperLimit));
        }

        /// <summary>Each kind is read back once, with its limits.</summary>
        [Test]
        public void Specifications_of_both_kinds_round_trip()
        {
            var specification = new Specification { Id = "spec1", Type = "LOAD", Maximum = 100, Nominal = 0, Minimum = -100 };
            var processSpecification = CreateProcessSpecification();

            var actual = Read(Write(specification, processSpecification));

            Assert.That(actual.Select(o => o.Id), Is.EqualTo(new[] { "spec1", "proc1" }));
            Assert.That(actual[0], Is.Not.InstanceOf<IProcessSpecification>());
            Assert.That(actual[0].Maximum, Is.EqualTo(100));
            Assert.That(actual[0].Nominal, Is.EqualTo(0));
            Assert.That(actual[0].Minimum, Is.EqualTo(-100));
            AssertLimitSets(actual[1], processSpecification);
        }

        /// <summary>
        /// The single value limits a ProcessSpecification inherits, which the
        /// schema allows on it, are not dropped.
        /// </summary>
        [Test]
        public void ProcessSpecification_keeps_its_inherited_limits()
        {
            var expected = CreateProcessSpecification();
            expected.Maximum = 200;
            expected.Minimum = 0;

            var actual = Read(Write(expected)).Single(o => o is IProcessSpecification);

            Assert.That(actual.Maximum, Is.EqualTo(200));
            Assert.That(actual.Minimum, Is.EqualTo(0));
        }

        /// <summary>
        /// The schema names are read, and so are the camel case names that
        /// versions up to 7.3.0 wrote.
        /// </summary>
        [TestCase("ControlLimits", "SpecificationLimits", "AlarmLimits")]
        [TestCase("controlLimits", "specificationLimits", "alarmLimits")]
        public void Read_accepts_the_limit_set_names(string control, string specification, string alarm)
        {
            var json = CreateProcessSpecificationJson(control, specification, alarm);

            AssertLimitSets(Read(json).Single(), CreateProcessSpecification());
        }

        /// <summary>Both spellings also read with the library's own case insensitive options.</summary>
        [TestCase("ControlLimits", "SpecificationLimits", "AlarmLimits")]
        [TestCase("controlLimits", "specificationLimits", "alarmLimits")]
        public void Read_accepts_the_limit_set_names_when_case_insensitive(string control, string specification, string alarm)
        {
            var json = CreateProcessSpecificationJson(control, specification, alarm);

            var actual = JsonSerializer.Deserialize<JsonConfiguration>(json, JsonFunctions.DefaultOptions)!.ToConfiguration().Specifications.Single();

            AssertLimitSets(actual, CreateProcessSpecification());
        }

        /// <summary>The library's own write options, which are case insensitive, can write the limits.</summary>
        [Test]
        public void JsonFunctions_Convert_writes_the_limit_sets()
        {
            var configuration = new Configuration { Specifications = new ISpecification[] { CreateProcessSpecification() } };

            var json = JsonFunctions.Convert(new JsonConfiguration(configuration));

            AssertLimitSets(Read(json).Single(), CreateProcessSpecification());
        }

        private static string CreateProcessSpecificationJson(string control, string specification, string alarm)
        {
            return "{\"Specifications\":{\"ProcessSpecification\":[{\"id\":\"proc1\",\"type\":\"TEMPERATURE\","
                + "\"" + control + "\":{\"UpperLimit\":50,\"UpperWarning\":45,\"Nominal\":30,\"LowerWarning\":15,\"LowerLimit\":10},"
                + "\"" + specification + "\":{\"UpperLimit\":60,\"Nominal\":31,\"LowerLimit\":0},"
                + "\"" + alarm + "\":{\"UpperLimit\":70,\"UpperWarning\":65,\"LowerWarning\":-5,\"LowerLimit\":-10}}]}}";
        }

        private static void AssertLimitSets(ISpecification specification, IProcessSpecification expected)
        {
            Assert.That(specification, Is.InstanceOf<IProcessSpecification>());
            var actual = (IProcessSpecification)specification;

            Assert.Multiple(() =>
            {
                Assert.That(Describe(actual.ControlLimits), Is.EqualTo(Describe(expected.ControlLimits)));
                Assert.That(Describe(actual.SpecificationLimits), Is.EqualTo(Describe(expected.SpecificationLimits)));
                Assert.That(Describe(actual.AlarmLimits), Is.EqualTo(Describe(expected.AlarmLimits)));
            });
        }

        // Every value of a limit set as text, so one comparison covers them all
        private static string Describe(object? limits) => JsonSerializer.Serialize(limits);
    }
}
