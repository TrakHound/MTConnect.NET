// Copyright (c) 2024 TrakHound Inc., All Rights Reserved.
// TrakHound Inc. licenses this file to you under the MIT license.

using System;

namespace MTConnect
{
    /// <summary>
    /// Canonical <see cref="Version"/> instances for every MTConnect Standard release the library understands, used throughout for version gating of entities, attributes, and document shaping.
    /// </summary>
    public static class MTConnectVersions
    {
        /// <summary>
        /// The newest MTConnect Standard version this library advertises
        /// support for. Bumped when a new Version<c>NM</c> constant is
        /// introduced after the v<c>N.M</c> SysML XMI is regenerated.
        /// </summary>
        public static Version Max => Version28;

        /// <summary>MTConnect Standard v1.0.</summary>
        public static readonly Version Version10 = new Version(1, 0);

        /// <summary>MTConnect Standard v1.1.</summary>
        public static readonly Version Version11 = new Version(1, 1);

        /// <summary>MTConnect Standard v1.2.</summary>
        public static readonly Version Version12 = new Version(1, 2);

        /// <summary>MTConnect Standard v1.3.</summary>
        public static readonly Version Version13 = new Version(1, 3);

        /// <summary>MTConnect Standard v1.4.</summary>
        public static readonly Version Version14 = new Version(1, 4);

        /// <summary>MTConnect Standard v1.5.</summary>
        public static readonly Version Version15 = new Version(1, 5);

        /// <summary>MTConnect Standard v1.6.</summary>
        public static readonly Version Version16 = new Version(1, 6);

        /// <summary>MTConnect Standard v1.7.</summary>
        public static readonly Version Version17 = new Version(1, 7);

        /// <summary>MTConnect Standard v1.8.</summary>
        public static readonly Version Version18 = new Version(1, 8);

        /// <summary>MTConnect Standard v2.0.</summary>
        public static readonly Version Version20 = new Version(2, 0);

        /// <summary>MTConnect Standard v2.1.</summary>
        public static readonly Version Version21 = new Version(2, 1);

        /// <summary>MTConnect Standard v2.2 (introduces the asset Hash).</summary>
        public static readonly Version Version22 = new Version(2, 2);

        /// <summary>MTConnect Standard v2.3.</summary>
        public static readonly Version Version23 = new Version(2, 3);

        /// <summary>MTConnect Standard v2.4.</summary>
        public static readonly Version Version24 = new Version(2, 4);

        /// <summary>MTConnect Standard v2.5.</summary>
        public static readonly Version Version25 = new Version(2, 5);

        /// <summary>
        /// MTConnect Standard v2.6. Adds <c>AssetAdded</c> +
        /// <c>AssociatedAssetId</c> DataItems, <c>CuttingTorch</c> +
        /// <c>Electrode</c> Components, the <c>QIF_MBD</c> media-type
        /// enum value, and narrows the <c>AssetChanged</c> description
        /// to the changed-not-added case.
        /// </summary>
        public static readonly Version Version26 = new Version(2, 6);

        /// <summary>
        /// MTConnect Standard v2.7. Adds <c>BindingState</c>,
        /// <c>Depth</c>, <c>FixtureAssetId</c>, <c>SwingAngle</c> /
        /// <c>SwingDiameter</c> / <c>SwingRadius</c>, <c>TaskAssetId</c>,
        /// <c>WaterHardness</c> DataItems; <c>PinTool</c> +
        /// <c>ToolHolder</c> Components; the <c>Axis</c> / <c>Origin</c>
        /// / <c>Rotation</c> / <c>Scale</c> / <c>Translation</c>
        /// configuration primitives plus their <c>*DataSet</c>
        /// representation siblings; the <c>BindingState</c> Event
        /// observation enum; and Pallet asset measurement description
        /// revisions.
        /// </summary>
        public static readonly Version Version27 = new Version(2, 7);

        /// <summary>
        /// MTConnect Standard v2.8. Adds the <c>Elevation</c> Sample
        /// (<c>GROUND_LEVEL</c> / <c>MEAN_SEA_LEVEL</c> subTypes), the
        /// <c>METER</c> unit and <c>COUNT/MILLION</c> / <c>COUNT/TRILLION</c>
        /// native units; makes <c>AssetAdded</c> a DataItem every Device
        /// observes; corrects the <c>FeaturePersistentId</c> class name and
        /// the <c>SwingAngle</c> default units (<c>DEGREE</c>).
        /// </summary>
        public static readonly Version Version28 = new Version(2, 8);
    }
}
