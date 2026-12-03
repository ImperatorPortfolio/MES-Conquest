using System;
using System.Collections.Generic;
using VRage.Game;
using VRage.Utils;
using VRageMath;
using VRageRender;

namespace Conquest
{
    internal sealed class BorderRenderer
    {
        public const double Height = 150;
        public const double Range = 3000;
        private const double SegmentLength = 50;
        private const double Tau = Math.PI * 2;
        private static readonly MyStringId Material = MyStringId.GetOrCompute("Square");
        private readonly EarthPlanet planet;
        private readonly SphericalTerritories geometry;
        private readonly List<TerritoryRecord> records;
        private readonly FactionRegistry factions;
        private readonly Dictionary<long, Piece> cache = new Dictionary<long, Piece>();
        private readonly HashSet<long> wanted = new HashSet<long>();
        private readonly Queue<long> missing = new Queue<long>();
        private readonly List<long> remove = new List<long>();
        private readonly int[] segmentCounts;
        public bool Enabled = true;
        public int CachedSegments { get { return cache.Count; } }
        public int PendingSegments { get { return missing.Count; } }
        public int DrawnQuads { get; private set; }
        private bool selected;
        private Vector3D lastPosition;

        private sealed class Piece
        {
            public int Arc;
            public readonly List<MyQuadD> Quads = new List<MyQuadD>();
        }

        public BorderRenderer(EarthPlanet planet, SphericalTerritories geometry, List<TerritoryRecord> records, FactionRegistry factions)
        {
            this.planet = planet; this.geometry = geometry; this.records = records; this.factions = factions;
            segmentCounts = new int[geometry.Borders.Count];
            for (int i = 0; i < segmentCounts.Length; i++)
            {
                var a = geometry.Borders[i];
                segmentCounts[i] = Math.Max(1, (int)Math.Ceiling((a.End - a.Start) * planet.Radius / SegmentLength));
            }
        }

        public void Clear()
        {
            cache.Clear(); wanted.Clear(); missing.Clear(); remove.Clear(); selected = false; DrawnQuads = 0;
        }

        public void Update(Vector3D position, bool refresh)
        {
            if (!Enabled || !planet.Contains(position)) { if (selected) Clear(); return; }
            if (!selected || refresh || Vector3D.DistanceSquared(position, lastPosition) > 200 * 200)
                SelectNearby(position);
            // At most four 50 m segments (up to 17 surface queries each) per update.
            for (int budget = 0; budget < 4 && missing.Count > 0; budget++)
            {
                long key = missing.Dequeue();
                if (!wanted.Contains(key) || cache.ContainsKey(key)) continue;
                int a = (int)(key >> 32), s = (int)(key & 0xffffffffL);
                BorderArc arc = geometry.Borders[a];
                double step = (arc.End - arc.Start) / segmentCounts[a];
                double start = arc.Start + s * step, end = start + step;
                Vector3D d0 = arc.Direction(start), d1 = arc.Direction(end);
                var piece = new Piece { Arc = a };
                Refine(piece, arc, start, end, d0, d1, planet.Surface(d0), planet.Surface(d1), 0);
                cache.Add(key, piece);
            }
        }

        private void SelectNearby(Vector3D position)
        {
            selected = true; lastPosition = position;
            wanted.Clear(); missing.Clear();
            Vector3D offset = position - planet.Centre;
            double radius = offset.Length();
            double cap = Math.Min(Math.PI, 2 * Math.Asin(Math.Min(1, (Range + 400) / (2 * Math.Sqrt(radius * planet.MinimumRadius)))));
            double threshold = Math.Cos(cap);
            Vector3D d = offset / radius;
            for (int i = 0; i < geometry.Borders.Count; i++)
            {
                BorderArc arc = geometry.Borders[i];
                double x = Vector3D.Dot(d, arc.U), y = Vector3D.Dot(d, arc.V);
                double amplitude = Math.Sqrt(x * x + y * y);
                if (amplitude < threshold || amplitude < 1e-12) continue;
                double centre = Math.Atan2(y, x);
                double half = Math.Acos(Math.Max(-1, Math.Min(1, threshold / amplitude)));
                double step = (arc.End - arc.Start) / segmentCounts[i];
                for (int shift = -1; shift <= 1; shift++)
                {
                    double lo = Math.Max(arc.Start, centre + shift * Tau - half);
                    double hi = Math.Min(arc.End, centre + shift * Tau + half);
                    if (hi < lo) continue;
                    int first = Math.Max(0, (int)Math.Floor((lo - arc.Start) / step));
                    int last = Math.Min(segmentCounts[i] - 1, (int)Math.Floor((hi - arc.Start) / step));
                    for (int j = first; j <= last; j++)
                    {
                        long key = ((long)i << 32) | (uint)j;
                        if (wanted.Add(key) && !cache.ContainsKey(key)) missing.Enqueue(key);
                    }
                }
            }
            remove.Clear();
            foreach (long key in cache.Keys) if (!wanted.Contains(key)) remove.Add(key);
            foreach (long key in remove) cache.Remove(key);
        }

        private void Refine(Piece piece, BorderArc arc, double start, double end, Vector3D d0, Vector3D d1,
            Vector3D p0, Vector3D p1, int depth)
        {
            double mid = (start + end) / 2;
            Vector3D dm = arc.Direction(mid), pm = planet.Surface(dm);
            double expected = ((p0 - planet.Centre).Length() + (p1 - planet.Centre).Length()) / 2;
            if (depth < 3 && Math.Abs((pm - planet.Centre).Length() - expected) > 3)
            {
                Refine(piece, arc, start, mid, d0, dm, p0, pm, depth + 1);
                Refine(piece, arc, mid, end, dm, d1, pm, p1, depth + 1);
                return;
            }
            piece.Quads.Add(new MyQuadD { Point0 = p0 - d0 * 3, Point1 = p1 - d1 * 3,
                Point2 = p1 + d1 * Height, Point3 = p0 + d0 * Height });
        }

        public void Draw(Vector3D camera, int current)
        {
            DrawnQuads = 0;
            if (!Enabled) return;
            foreach (var piece in cache.Values)
            {
                var arc = geometry.Borders[piece.Arc];
                int target = current == arc.A ? arc.B : current == arc.B ? arc.A :
                    geometry.Classify(camera - planet.Centre) == arc.A ? arc.B : arc.A;
                Color c = FactionRegistry.PoliticalColor(factions.Relationship(records[target]));
                foreach (var q in piece.Quads)
                {
                    MyQuadD quad = q;
                    Vector3D centre = (q.Point0 + q.Point1 + q.Point2 + q.Point3) * 0.25;
                    double distance = Vector3D.Distance(camera, centre);
                    if (distance > Range || DrawnQuads >= 1800) continue;
                    float a = 0.23f * (float)Math.Min(1, (Range - distance) / 500);
                    if (a <= 0) continue;
                    Vector3D normal = Vector3D.Cross(q.Point1 - q.Point0, q.Point3 - q.Point0);
                    if (Vector3D.Dot(normal, camera - centre) < 0)
                    { quad.Point1 = q.Point3; quad.Point3 = q.Point1; }
                    Vector4 color = new Vector4(c.R / 255f * a, c.G / 255f * a, c.B / 255f * a, a);
                    if (MyTransparentGeometry.AddQuad(Material, ref quad, color, ref centre, -1, MyBillboard.BlendTypeEnum.Standard))
                        DrawnQuads++;
                }
            }
        }
    }
}
