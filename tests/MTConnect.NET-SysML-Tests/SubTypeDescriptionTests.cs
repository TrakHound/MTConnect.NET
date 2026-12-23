// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System.IO;
using System.Xml.Serialization;
using MTConnect.SysML.Models.Devices;
using MTConnect.SysML.Xmi;
using MTConnect.SysML.Xmi.UML;
using NUnit.Framework;

namespace MTConnect.Tests.SysML
{
    /// <summary>Pins where a DataItem subType's description comes from.</summary>
    [TestFixture]
    public class SubTypeDescriptionTests
    {
        private static XmiDocument CreateDocument(string literalComment)
        {
            var comment = literalComment == null ? "" : $"<ownedComment xmi:type='uml:Comment' xmi:id='k1' body='{literalComment}'/>";
            var xml = $@"<xmi:XMI xmlns:xmi='http://www.omg.org/spec/XMI/20131001' xmlns:uml='http://www.omg.org/spec/UML/20131001'>
  <uml:Model xmi:type='uml:Model' xmi:id='m1' name='Model'>
    <packagedElement xmi:type='uml:Package' xmi:id='p1' name='DataTypes'>
      <packagedElement xmi:type='uml:Enumeration' xmi:id='e1' name='DataItemSubTypeEnum'>
        <ownedLiteral xmi:type='uml:EnumerationLiteral' xmi:id='l1' name='GROUND_LEVEL'>{comment}</ownedLiteral>
      </packagedElement>
    </packagedElement>
  </uml:Model>
</xmi:XMI>";

            using var reader = new StringReader(xml);
            return (XmiDocument)new XmlSerializer(typeof(XmiDocument)).Deserialize(reader)!;
        }

        private static string Describe(XmiDocument document, string comment) =>
            new MTConnectDataItemSubType(document, "Devices.Elevation", new UmlClass
            {
                Id = "c1",
                Name = "Elevation.GroundLevel",
                Comments = new[] { new UmlComment { Body = comment } },
            }).Description;

        /// <summary>A comment that only refers to the subType literal takes the literal's description.</summary>
        [Test]
        public void Reference_to_literal_uses_the_literal_description()
        {
            var description = Describe(CreateDocument("surface of the Earth"),
                "{{def(SampleEnum::ELEVATION)}} where the fixed reference point is {{def(DataItemSubType::GROUND_LEVEL)}}");

            Assert.That(description, Is.EqualTo("Surface of the Earth"));
        }

        /// <summary>Without a literal description the name is kept.</summary>
        [Test]
        public void Reference_to_undescribed_literal_keeps_the_name()
        {
            Assert.That(Describe(CreateDocument(null), "{{def(DataItemSubType::GROUND_LEVEL)}}"), Is.EqualTo("GROUND_LEVEL"));
        }

        /// <summary>A comment with its own text is used as it is.</summary>
        [Test]
        public void Own_text_is_kept()
        {
            Assert.That(Describe(CreateDocument("surface of the Earth"), "measured at the site."), Is.EqualTo("Measured at the site."));
        }
    }
}
