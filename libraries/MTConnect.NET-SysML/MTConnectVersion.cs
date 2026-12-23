using MTConnect.SysML.Xmi;
using System;
using System.Linq;

namespace MTConnect.SysML
{
    /// <summary>
    /// Maps MTConnect Standard version numbers to their generated
    /// <c>MTConnectVersions</c> constant names and resolves the version a
    /// model element was introduced in or deprecated at from the XMI profile
    /// stereotypes.
    /// </summary>
    public class MTConnectVersion
    {
        /// <summary>
        /// Returns the fully qualified <c>MTConnectVersions.VersionXY</c>
        /// constant name for the given version, or <c>null</c> when the
        /// version is null or outside the known v1.0-v2.8 range.
        /// </summary>
        public static string GetVersionEnum(Version version)
        {
            if (version != null)
            {
                switch (version.Major)
                {
                    case 2:
                        switch (version.Minor)
                        {
                            case 8: return "MTConnectVersions.Version28";
                            case 7: return "MTConnectVersions.Version27";
                            case 6: return "MTConnectVersions.Version26";
                            case 5: return "MTConnectVersions.Version25";
                            case 4: return "MTConnectVersions.Version24";
                            case 3: return "MTConnectVersions.Version23";
                            case 2: return "MTConnectVersions.Version22";
                            case 1: return "MTConnectVersions.Version21";
                            case 0: return "MTConnectVersions.Version20";
                        }
                        break;

                    case 1:
                        switch (version.Minor)
                        {
                            case 8: return "MTConnectVersions.Version18";
                            case 7: return "MTConnectVersions.Version17";
                            case 6: return "MTConnectVersions.Version16";
                            case 5: return "MTConnectVersions.Version15";
                            case 4: return "MTConnectVersions.Version14";
                            case 3: return "MTConnectVersions.Version13";
                            case 2: return "MTConnectVersions.Version12";
                            case 1: return "MTConnectVersions.Version11";
                            case 0: return "MTConnectVersions.Version10";
                        }
                        break;
                }
            }

            return null;
        }

        /// <summary>
        /// Resolves the MTConnect version an element became normative in by
        /// matching the element id against the XMI's normative-introduction
        /// stereotypes. Returns <c>null</c> when no introduction is recorded.
        /// </summary>
        public static Version LookupNormative(XmiDocument xmiDocument, string id)
        {
            if (xmiDocument != null && !string.IsNullOrEmpty(id))
            {
                var x = xmiDocument.NormativeIntroductions?.FirstOrDefault(o => o.BaseElement == id);
                if (x != null)
                {
                    if (Version.TryParse(x.Introduced, out var version))
                    {
                        return version;
                    }

                    //if (Version.TryParse(x.Version, out var version))
                    //{
                    //    return version;
                    //}
                }
            }

            return null;
        }

        /// <summary>
        /// Resolves the MTConnect version an element was deprecated at by
        /// matching the element id against the XMI's deprecation stereotypes.
        /// Returns <c>null</c> when the element is not deprecated.
        /// </summary>
        public static Version LookupDeprecated(XmiDocument xmiDocument, string id)
        {
            if (xmiDocument != null && !string.IsNullOrEmpty(id))
            {
                var x = xmiDocument.Deprecations?.FirstOrDefault(o => o.BaseElement == id);
                if (x != null)
                {
                    if (Version.TryParse(x.Version, out var version))
                    {
                        return version;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Returns the raw <c>deprecated</c> attribute value from the
        /// <see cref="Xmi.Profile.Normative"/> stereotype attached to the
        /// element with the supplied <paramref name="id"/>, or <c>null</c>
        /// when the element is either absent or not carrying a deprecation
        /// marker on its Normative stereotype.
        /// </summary>
        /// <remarks>
        /// Vendored from mtconnect/MtconnectTranspiler v2.8. The value is
        /// preserved as its raw string (e.g. <c>"2.5"</c>) rather than
        /// coerced through <see cref="Version.TryParse"/> — downstream
        /// consumers emit the exact upstream version literal into the
        /// generated <c>[Obsolete("Deprecated in v{Version}")]</c>
        /// attribute so callers can round-trip the spec metadata without
        /// lossy normalisation (e.g. <c>"1.4.0"</c> vs <c>"1.4"</c>).
        /// This complements <see cref="LookupDeprecated"/> which reads the
        /// legacy <c>&lt;Profile:deprecated /&gt;</c> element.
        /// </remarks>
        public static string LookupNormativeDeprecated(XmiDocument xmiDocument, string id)
        {
            if (xmiDocument != null && !string.IsNullOrEmpty(id))
            {
                var x = xmiDocument.NormativeIntroductions?.FirstOrDefault(o => o.BaseElement == id);
                if (x != null && !string.IsNullOrEmpty(x.Deprecated))
                {
                    return x.Deprecated;
                }
            }

            return null;
        }
    }
}
