using System;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    // One catalogue and one footprint policy for planning and native spawning.
    internal static class HeadquartersSite
    {
        public const double MaxVariation = 6;
        internal const string District = "Pirate_Base_Large_mk.2";
        internal struct Prefab
        {
            public string Name;
            public int HalfWidth, HalfDepth;
            public Prefab(string name, int halfWidth, int halfDepth = 0)
            { Name = name; HalfWidth = halfWidth; HalfDepth = halfDepth == 0 ? halfWidth : halfDepth; }
        }

        // Vanilla reference archive: static single large grids, +Y local up.
        // Width is a conservative radial footprint around grid origin, metres.
        internal static Prefab Select(IMyFaction f, string saved, bool starter)
        { return Select(f.Tag, f.FactionType.ToString(), saved, starter); }

        internal static Prefab Select(string tag, string factionType, string saved, bool starter)
        {
            var builder = new Prefab("P3_ManufacturingFacility", 36);
            var miner = new Prefab("P6_OreProcessingFacility", 39);
            var trader = new Prefab("P9_RegionalHeadquarters", 43);
            var military = new Prefab("P12_MilitaryWatchtower", 46);
            var pirate = new Prefab("P15_PirateStronghold", 49);
            // Stock grid spans X [-65,61] and Z [-44,43] at 2.5 m per block.
            // Include the block boundary and clearance rather than the old 49 m pad.
            var district = new Prefab(District, 175, 120);
            if (!string.IsNullOrEmpty(saved))
            {
                foreach (var p in new[] { builder, miner, trader, military, pirate, district })
                    if (p.Name == saved) return p;
                throw new InvalidOperationException("Unknown saved HQ prefab " + saved);
            }
            if (tag == "SPRT") return district;
            if (starter) return trader;
            // Factorum has no verified surface HQ in the supplied catalogue.
            // Use the vanilla military station as its temporary exploration proxy.
            if (tag == "FCTM") return military;
            switch (factionType)
            {
                case "Builder": return builder;
                case "Miner": return miner;
                case "Trader": return trader;
                case "Military": return military;
                case "Pirate": return pirate;
                default: return military;
            }
        }

        internal static int Clearance(string prefab)
        { return prefab == District ? 250 : 150; }

        public static void Measure(EarthPlanet planet, Vector3D site, Prefab prefab,
            out Vector3D up, out Vector3D forward, out double min, out double max)
        {
            up = Vector3D.Normalize(site - planet.Centre);
            forward = SurfaceSiteSurvey.Forward(up);
            Vector3D right = Vector3D.Normalize(Vector3D.Cross(forward, up));
            double radius = (site - planet.Centre).Length();
            min = double.MaxValue; max = double.MinValue;
            // Sample the actual selected prefab's radial footprint.
            int samples = prefab.Name == District ? 4 : 2;
            for (int x = -samples; x <= samples; x++)
            for (int z = -samples; z <= samples; z++)
            {
                Vector3D offset = right * (x * (double)prefab.HalfWidth / samples) +
                    forward * (z * (double)prefab.HalfDepth / samples);
                Vector3D d = Vector3D.Normalize(up + offset / radius);
                Vector3D surface = planet.Surface(d);
                double height = Vector3D.Dot(surface - site, up);
                min = Math.Min(min, height); max = Math.Max(max, height);
            }
        }
    }
}
