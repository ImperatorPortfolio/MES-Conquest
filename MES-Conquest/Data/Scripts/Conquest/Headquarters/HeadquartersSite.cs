using System;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    // One catalogue and one footprint policy for planning and native spawning.
    internal static class HeadquartersSite
    {
        public const double MaxVariation = 6;
        internal struct Prefab
        {
            public string Name;
            public int MinY, HalfWidth;
            public Prefab(string name, int minY, int halfWidth)
            { Name = name; MinY = minY; HalfWidth = halfWidth; }
        }

        // Vanilla reference archive: static single large grids, +Y local up.
        // Width is a conservative radial footprint around grid origin, metres.
        internal static Prefab Select(IMyFaction f, string saved)
        {
            var builder = new Prefab("P3_ManufacturingFacility", -2, 36);
            var miner = new Prefab("P6_OreProcessingFacility", -3, 39);
            var trader = new Prefab("P9_RegionalHeadquarters", -4, 43);
            var military = new Prefab("P12_MilitaryWatchtower", -2, 46);
            var pirate = new Prefab("P15_PirateStronghold", -4, 49);
            if (!string.IsNullOrEmpty(saved))
            {
                foreach (var p in new[] { builder, miner, trader, military, pirate })
                    if (p.Name == saved) return p;
                throw new InvalidOperationException("Unknown saved HQ prefab " + saved);
            }
            // Factorum has no verified surface HQ in the supplied catalogue.
            // Use the vanilla military station as its temporary exploration proxy.
            if (f.Tag == "FCTM") return military;
            switch (f.FactionType.ToString())
            {
                case "Builder": return builder;
                case "Miner": return miner;
                case "Trader": return trader;
                case "Military": return military;
                case "Pirate": return pirate;
                default: return f.Tag == "SPRT" ? pirate : military;
            }
        }

        public static void Measure(EarthPlanet planet, Vector3D site, Prefab prefab,
            out Vector3D up, out Vector3D forward, out double min, out double max)
        {
            up = Vector3D.Normalize(site - planet.Centre);
            forward = Vector3D.Normalize(Vector3D.Cross(Math.Abs(up.Y) < .9 ? Vector3D.Up : Vector3D.Right, up));
            Vector3D right = Vector3D.Normalize(Vector3D.Cross(forward, up));
            double radius = (site - planet.Centre).Length();
            min = double.MaxValue; max = double.MinValue;
            // Sample the actual selected prefab's radial footprint.
            for (int x = -2; x <= 2; x++)
            for (int z = -2; z <= 2; z++)
            {
                Vector3D offset = (right * x + forward * z) * (prefab.HalfWidth / 2.0);
                Vector3D d = Vector3D.Normalize(up + offset / radius);
                Vector3D surface = planet.Surface(d);
                double height = Vector3D.Dot(surface - site, up);
                min = Math.Min(min, height); max = Math.Max(max, height);
            }
        }
    }
}
