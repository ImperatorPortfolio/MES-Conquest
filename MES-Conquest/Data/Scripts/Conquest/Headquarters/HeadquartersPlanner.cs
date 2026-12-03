using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed class HeadquartersPlanner
    {
        private const int Candidates = 96;
        private readonly EarthPlanet planet;
        private readonly SphericalTerritories geometry;
        private readonly List<TerritoryRecord> records;
        private readonly List<Vector3D> occupied = new List<Vector3D>();
        private int index, attempt;
        public bool Complete { get { return index >= records.Count; } }

        public HeadquartersPlanner(EarthPlanet planet, SphericalTerritories geometry, List<TerritoryRecord> records)
        {
            this.planet = planet; this.geometry = geometry; this.records = records;
            var entities = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(entities, e => e is IMyCubeGrid);
            foreach (var e in entities)
                if (!e.MarkedForClose) occupied.Add(e.GetPosition());
        }

        public void Step(int budget)
        {
            while (budget-- > 0 && !Complete)
            {
                var r = records[index];
                if (r.FactionId == 0) { Next(); continue; }
                Vector3D seed = geometry.Seed(index);
                Vector3D axis = Math.Abs(seed.Y) < 0.9 ? Vector3D.Up : Vector3D.Right;
                Vector3D u = Vector3D.Normalize(Vector3D.Cross(seed, axis));
                Vector3D v = Vector3D.Cross(seed, u);
                double angle = 2.399963229728653 * attempt;
                double spread = Math.Min(0.35, 12000 / planet.Radius) * Math.Sqrt(attempt / (double)(Candidates - 1));
                Vector3D d = Vector3D.Normalize(seed * Math.Cos(spread) +
                    (u * Math.Cos(angle) + v * Math.Sin(angle)) * Math.Sin(spread));
                Vector3D site;
                if (geometry.Interior(d, index, 250 / planet.MinimumRadius) && Suitable(d, out site))
                {
                    r.HasHeadquarters = true;
                    r.HqX = site.X; r.HqY = site.Y; r.HqZ = site.Z;
                    occupied.Add(site); Next();
                }
                else if (++attempt >= Candidates) Next();
            }
        }

        private void Next() { index++; attempt = 0; }

        private bool Suitable(Vector3D d, out Vector3D site)
        {
            site = planet.Surface(d);
            foreach (var p in occupied) if (Vector3D.DistanceSquared(p, site) < 500 * 500) return false;
            Vector3D axis = Math.Abs(d.Y) < 0.9 ? Vector3D.Up : Vector3D.Right;
            Vector3D u = Vector3D.Normalize(Vector3D.Cross(d, axis));
            Vector3D v = Vector3D.Cross(d, u);
            double r = (site - planet.Centre).Length(), min = r, max = r;
            // Approximate 50 m x 50 m survey. Actual prefab clearance is a later spawning test.
            for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 1; y++)
            {
                if (x == 0 && y == 0) continue;
                Vector3D sample = Vector3D.Normalize(d + (u * x + v * y) * (25 / r));
                double h = (planet.Surface(sample) - planet.Centre).Length();
                min = Math.Min(min, h); max = Math.Max(max, h);
            }
            return max - min <= 3;
        }

        public static void DesignateStrategicHeadquarters(List<TerritoryRecord> records, FactionRegistry factions)
        {
            var designated = new HashSet<long>();
            foreach (var r in records)
                if (r.HasHeadquarters && factions.Relationship(r) == Relation.Hostile && designated.Add(r.FactionId))
                    r.StrategicHeadquarters = true;
        }
    }
}
