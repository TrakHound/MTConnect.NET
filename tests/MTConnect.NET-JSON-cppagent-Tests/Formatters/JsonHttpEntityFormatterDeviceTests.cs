// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using MTConnect.Devices;
using MTConnect.Devices.Configurations;
using MTConnect.Formatters;
using NUnit.Framework;
using System.IO;
using System.Linq;
using System.Text;

namespace MTConnect.Tests.JsonCppagent.Formatters
{
    /// <summary>
    /// Pins the two layouts of a single Device that
    /// <see cref="JsonHttpEntityFormatter.CreateDevice"/> reads: the bare
    /// device that <c>Format</c> writes, and the device wrapped in a
    /// <c>Device</c> or <c>Agent</c> member.
    /// </summary>
    [TestFixture]
    public class JsonHttpEntityFormatterDeviceTests
    {
        private static FormatReadResult<IDevice> Read(string json)
        {
            return new JsonHttpEntityFormatter().CreateDevice(new MemoryStream(Encoding.UTF8.GetBytes(json)));
        }

        /// <summary>The formatter reads what it writes, including the limits of a specification.</summary>
        [Test]
        public void CreateDevice_reads_the_output_of_Format()
        {
            var device = new Device { Id = "d1", Uuid = "u1", Name = "dev" };
            device.Configuration = new Configuration
            {
                Specifications = new ISpecification[]
                {
                    new ProcessSpecification { Id = "p1", Type = "LOAD", AlarmLimits = new AlarmLimits { UpperLimit = 70 } }
                }
            };
            var formatter = new JsonHttpEntityFormatter();

            var actual = formatter.CreateDevice(formatter.Format(device).Content);

            Assert.That(actual.Success, Is.True);
            Assert.That(actual.Content.Id, Is.EqualTo("d1"));
            Assert.That(actual.Content.Uuid, Is.EqualTo("u1"));
            Assert.That(actual.Content.Name, Is.EqualTo("dev"));
            var specification = actual.Content.Configuration.Specifications.Single() as IProcessSpecification;
            Assert.That(specification?.AlarmLimits?.UpperLimit, Is.EqualTo(70));
        }

        /// <summary>Each layout is read.</summary>
        [TestCase("{\"Device\":{\"id\":\"d1\",\"uuid\":\"u1\"}}")]
        [TestCase("{\"Agent\":{\"id\":\"d1\",\"uuid\":\"u1\"}}")]
        [TestCase("{\"id\":\"d1\",\"uuid\":\"u1\"}")]
        public void CreateDevice_reads_a_wrapped_or_bare_device(string json)
        {
            var actual = Read(json);

            Assert.That(actual.Success, Is.True);
            Assert.That(actual.Content.Id, Is.EqualTo("d1"));
            Assert.That(actual.Content.Uuid, Is.EqualTo("u1"));
        }

        /// <summary>JSON that is not a device does not become an empty device.</summary>
        [TestCase("{}")]
        [TestCase("[]")]
        [TestCase("null")]
        [TestCase("not json")]
        [TestCase("{\"Device\":null}")]
        [TestCase("{\"MTConnectError\":{\"schemaVersion\":\"2.0\"}}")]
        public void CreateDevice_fails_when_the_content_is_not_a_device(string json)
        {
            var actual = Read(json);

            Assert.That(actual.Success, Is.False);
            Assert.That(actual.Content, Is.Null);
        }
    }
}
