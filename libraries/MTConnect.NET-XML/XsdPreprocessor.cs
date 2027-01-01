// Copyright (c) 2026 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace MTConnect
{
    /// <summary>
    /// Strips XSD 1.1-only constructs from an XSD source document so the
    /// .NET BCL <see cref="System.Xml.Schema.XmlSchemaSet"/> (XSD 1.0 only)
    /// can compile the schema's 1.0-compatible subset.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The official MTConnect XSDs (v1.3 onwards) carry XSD 1.1 constructs —
    /// <c>&lt;xs:assert&gt;</c>, <c>&lt;xs:override&gt;</c>, and the
    /// <c>notNamespace</c> attribute on <c>&lt;xs:any&gt;</c> /
    /// <c>&lt;xs:anyAttribute&gt;</c>. .NET's BCL XSD reader rejects these
    /// outright (<c>XmlSchemaException: notNamespace not supported</c>), so a
    /// downstream consumer that hands the official XSD to
    /// <see cref="System.Xml.Schema.XmlSchema.Read(System.IO.TextReader, System.Xml.Schema.ValidationEventHandler)"/>
    /// never gets to the validation step.
    /// </para>
    /// <para>
    /// This preprocessor removes those constructs (and downgrades
    /// <c>notNamespace</c> by stripping the attribute, which leaves the
    /// <c>xs:any</c>/<c>xs:anyAttribute</c> in its default-permissive
    /// XSD-1.0 form). The resulting schema is a valid XSD 1.0 subset that
    /// the BCL reader accepts; it loses some of the spec's negative-namespace
    /// constraints but keeps every structural rule the 1.0-compatible subset
    /// expresses. For full XSD 1.1 validation, a Saxon-HE-backed validator
    /// is the correct upgrade path.
    /// </para>
    /// </remarks>
    public static class XsdPreprocessor
    {
        private const string XsdNamespace = "http://www.w3.org/2001/XMLSchema";

        /// <summary>
        /// Returns a copy of <paramref name="xsdSourceXml"/> with every XSD
        /// 1.1-only construct removed. Idempotent: re-running on the
        /// preprocessed output is a no-op.
        /// </summary>
        /// <param name="xsdSourceXml">The raw XSD source as XML text.</param>
        /// <returns>An XSD-1.0-compatible XML string.</returns>
        /// <exception cref="ArgumentNullException">
        /// Thrown when <paramref name="xsdSourceXml"/> is null.
        /// </exception>
        public static string StripXsd11Constructs(string xsdSourceXml)
        {
            if (xsdSourceXml == null) throw new ArgumentNullException(nameof(xsdSourceXml));
            if (xsdSourceXml.Length == 0) return xsdSourceXml;

            XDocument doc;
            try
            {
                using (var reader = new StringReader(xsdSourceXml))
                {
                    doc = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
                }
            }
            catch (System.Xml.XmlException)
            {
                // Not well-formed XML — let the downstream BCL reader emit
                // the parse error so the caller's error path stays
                // consistent.
                return xsdSourceXml;
            }

            if (doc.Root == null) return xsdSourceXml;

            // xs:override and xs:assert have no XSD 1.0 equivalent — remove
            // wholesale. Snapshot the descendants list before mutating; the
            // live-axes view would otherwise mis-iterate after Remove().
            XName overrideName = XName.Get("override", XsdNamespace);
            XName assertName = XName.Get("assert", XsdNamespace);
            var toRemove = doc.Descendants()
                .Where(e => e.Name == overrideName || e.Name == assertName)
                .ToList();
            foreach (var element in toRemove)
            {
                element.Remove();
            }

            // notNamespace / notQName are XSD 1.1-only attributes on
            // xs:any / xs:anyAttribute. Two paths:
            //
            //   * xs:anyAttribute carrying notNamespace/notQName — strip the
            //     attribute and let the element fall back to its 1.0 default
            //     of namespace='##any'. Attribute wildcards do not create the
            //     content-model ambiguity below, so the permissive 1.0 form
            //     is structurally equivalent for load-time validation.
            //
            //   * xs:any carrying notNamespace/notQName — REMOVE the element.
            //     Falling back to '##any' would produce a wildcard adjacent
            //     to concrete elements in the target namespace and XSD 1.0
            //     would reject the schema with "Wildcard '##any' allows
            //     element '...' and causes the content model to become
            //     ambiguous" (unique-particle-attribution). Dropping the
            //     wildcard is lossy with respect to the spec's extensibility
            //     contract, but the 1.0-compatible subset is what the BCL
            //     reader can compile — full XSD 1.1 validation is the
            //     Saxon-HE upgrade path.
            XName anyName = XName.Get("any", XsdNamespace);
            XName anyAttributeName = XName.Get("anyAttribute", XsdNamespace);

            var anyAttributeWildcards = doc.Descendants(anyAttributeName).ToList();
            foreach (var wildcard in anyAttributeWildcards)
            {
                wildcard.Attribute("notNamespace")?.Remove();
                wildcard.Attribute("notQName")?.Remove();
            }

            var elementWildcardsToRemove = doc.Descendants(anyName)
                .Where(e => e.Attribute("notNamespace") != null || e.Attribute("notQName") != null)
                .ToList();
            foreach (var wildcard in elementWildcardsToRemove)
            {
                wildcard.Remove();
            }

            // Two more XSD 1.1 features the BCL XSD 1.0 reader rejects when
            // they appear inside xs:all:
            //
            //   * xs:any inside xs:all (XSD 1.1 §3.8.6 group all extension).
            //     XSD 1.0 disallows xs:any as an all-particle entirely; the
            //     reader emits "The 'http://www.w3.org/2001/XMLSchema:any'
            //     element is not supported in this context." Remove the
            //     offending xs:any.
            //
            //   * xs:element with maxOccurs > 1 inside xs:all (XSD 1.1
            //     relaxes the 1.0 constraint that all-particles must have
            //     maxOccurs in {0, 1}). XSD 1.0's reader rejects with "The
            //     'maxOccurs' attribute of all the particles of an 'all'
            //     group must be 0 or 1." Clamp maxOccurs to 1.
            XName allName = XName.Get("all", XsdNamespace);
            XName elementName = XName.Get("element", XsdNamespace);
            XName extensionName = XName.Get("extension", XsdNamespace);
            XName restrictionName = XName.Get("restriction", XsdNamespace);

            // XSD 1.0 allows xs:all inside an xs:extension only when it ends
            // up as the type's whole content model; otherwise the BCL reader
            // rejects it with "'all' is not the only particle in a group, or
            // is being used as an extension." Keep the xs:all groups it
            // accepts, so their children stay valid in any order, and rewrite
            // the rest to xs:sequence. Sequence is order-sensitive where all
            // is not, so those types are more restrictive than the 1.1
            // original. xs:all inside xs:restriction (not used by any
            // published MTConnect XSD) is always rewritten.
            var typesExtendedWithContent = GetTypesExtendedWithContent(doc);
            var allInsideDerivation = doc.Descendants(allName)
                .Where(a => a.Parent != null
                    && (a.Parent.Name == restrictionName
                        || (a.Parent.Name == extensionName && !CanKeepAllInExtension(a, typesExtendedWithContent))))
                .ToList();
            foreach (var allGroup in allInsideDerivation)
            {
                allGroup.Name = XName.Get("sequence", XsdNamespace);
            }

            foreach (var allGroup in doc.Descendants(allName))
            {
                var anyParticles = allGroup.Elements(anyName).ToList();
                foreach (var particle in anyParticles)
                {
                    particle.Remove();
                }

                foreach (var elementParticle in allGroup.Elements(elementName))
                {
                    var maxOccurs = elementParticle.Attribute("maxOccurs");
                    if (maxOccurs != null && !IsZeroOrOne(maxOccurs.Value))
                    {
                        maxOccurs.Value = "1";
                    }
                }
            }

            // Use a UTF-8-without-BOM writer so the output stays byte-
            // identical to what the BCL reader expects on the wire.
            var sb = new StringBuilder();
            using (var writer = System.Xml.XmlWriter.Create(sb, new System.Xml.XmlWriterSettings
            {
                OmitXmlDeclaration = doc.Declaration == null,
                Encoding = new UTF8Encoding(false),
                Indent = false,
            }))
            {
                doc.Save(writer);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Convenience batch overload — applies <see cref="StripXsd11Constructs(string)"/>
        /// to each entry in <paramref name="xsdSourceXmls"/>.
        /// </summary>
        public static IEnumerable<string> StripXsd11Constructs(IEnumerable<string> xsdSourceXmls)
        {
            if (xsdSourceXmls == null) throw new ArgumentNullException(nameof(xsdSourceXmls));
            return xsdSourceXmls.Select(StripXsd11Constructs);
        }

        // True when XSD 1.0 accepts the xs:all group inside its xs:extension: every particle is an element that
        // occurs at most once, no ancestor type has content, and no descendant type adds content after it.
        private static bool CanKeepAllInExtension(XElement allGroup, HashSet<XElement> typesExtendedWithContent)
        {
            if (allGroup.Elements(XName.Get("any", XsdNamespace)).Any()) return false;

            // Clamping maxOccurs to 1 would reject repeated elements, which a sequence still accepts
            if (allGroup.Elements(XName.Get("element", XsdNamespace))
                .Select(e => e.Attribute("maxOccurs"))
                .Any(o => o != null && !IsZeroOrOne(o.Value))) return false;

            var type = allGroup.Ancestors(XName.Get("complexType", XsdNamespace)).FirstOrDefault();
            if (type == null || typesExtendedWithContent.Contains(type)) return false;

            return TryGetAncestorTypes(type, out var ancestors) && !ancestors.Any(HasOwnContent);
        }

        // The types that another type in the schema extends, directly or indirectly, with content of its own
        private static HashSet<XElement> GetTypesExtendedWithContent(XDocument doc)
        {
            var types = new HashSet<XElement>();
            foreach (var type in doc.Descendants(XName.Get("complexType", XsdNamespace)))
            {
                if (GetDerivation(type)?.Name.LocalName == "extension" && HasOwnContent(type))
                {
                    TryGetAncestorTypes(type, out var ancestors);
                    types.UnionWith(ancestors);
                }
            }
            return types;
        }

        // Walks the base types of a complexType. Returns false when the chain leaves this schema document
        // (or is circular), in which case the content of the remaining ancestors is unknown.
        private static bool TryGetAncestorTypes(XElement type, out List<XElement> ancestors)
        {
            ancestors = new List<XElement>();

            for (var derivation = GetDerivation(type); derivation != null; derivation = GetDerivation(type))
            {
                type = FindBaseType(derivation);
                if (type == null || ancestors.Contains(type)) return false;
                ancestors.Add(type);
            }

            return true;
        }

        // The xs:extension / xs:restriction a complexType is defined by, or null when it has no explicit base
        private static XElement GetDerivation(XElement type)
        {
            return type.Elements()
                .Where(e => e.Name == XName.Get("complexContent", XsdNamespace) || e.Name == XName.Get("simpleContent", XsdNamespace))
                .Elements()
                .FirstOrDefault(e => e.Name == XName.Get("extension", XsdNamespace) || e.Name == XName.Get("restriction", XsdNamespace));
        }

        private static XElement FindBaseType(XElement derivation)
        {
            var qualifiedName = ((string)derivation.Attribute("base") ?? string.Empty).Trim();
            var separator = qualifiedName.IndexOf(':');
            var name = qualifiedName.Substring(separator + 1);
            var baseNamespace = separator < 0
                ? derivation.GetDefaultNamespace()
                : derivation.GetNamespaceOfPrefix(qualifiedName.Substring(0, separator));

            var schema = derivation.Document.Root;
            if (baseNamespace == null || baseNamespace.NamespaceName != ((string)schema.Attribute("targetNamespace") ?? string.Empty)) return null;

            return schema.Elements(XName.Get("complexType", XsdNamespace))
                .FirstOrDefault(t => (string)t.Attribute("name") == name);
        }

        // True when the complexType itself declares a content model, apart from anything it inherits
        private static bool HasOwnContent(XElement type)
        {
            return (GetDerivation(type) ?? type).Elements()
                .Any(e => e.Name.NamespaceName == XsdNamespace
                    && (e.Name.LocalName == "all" || e.Name.LocalName == "sequence" || e.Name.LocalName == "choice" || e.Name.LocalName == "group"));
        }

        private static bool IsZeroOrOne(string maxOccurs)
        {
            return string.Equals(maxOccurs, "0", StringComparison.Ordinal)
                || string.Equals(maxOccurs, "1", StringComparison.Ordinal);
        }
    }
}
