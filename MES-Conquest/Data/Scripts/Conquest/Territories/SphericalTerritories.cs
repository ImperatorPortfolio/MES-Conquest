using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    internal sealed class SphericalTerritories
    {
        public const int Count = 8;
        private const double Tau = Math.PI * 2;
        private readonly Vector3D[] seeds = new Vector3D[Count];
        public readonly List<BorderArc> Borders = new List<BorderArc>();

        public SphericalTerritories(List<TerritoryRecord> records)
        {
            if (records == null || records.Count != Count) throw new InvalidOperationException("Expected eight territories.");
            for (int i = 0; i < Count; i++)
            {
                var r = records[i];
                if (r == null || r.Id != i + 1) throw new InvalidOperationException("Invalid territory ID.");
                var seed = r.Seed();
                if (!(Math.Abs(seed.LengthSquared() - 1) < 1e-8)) throw new InvalidOperationException("Invalid unit seed.");
                for (int j = 0; j < i; j++)
                    if (Vector3D.Dot(seed, seeds[j]) > 1 - 1e-8) throw new InvalidOperationException("Duplicate seed.");
                seeds[i] = seed;
            }
            BuildBorders();
        }

        public static List<TerritoryRecord> Generate()
        {
            var result = new List<TerritoryRecord>();
            double golden = Math.PI * (3 - Math.Sqrt(5));
            for (int i = 0; i < Count; i++)
            {
                double y = 1 - 2 * (i + 0.5) / Count;
                double r = Math.Sqrt(1 - y * y), a = i * golden;
                result.Add(new TerritoryRecord { Id = i + 1, X = r * Math.Cos(a), Y = y, Z = r * Math.Sin(a) });
            }
            return result;
        }

        public int Classify(Vector3D direction)
        {
            if (!(direction.LengthSquared() > 0)) return -1;
            int best = 0;
            double score = Vector3D.Dot(direction, seeds[0]);
            for (int i = 1; i < Count; i++)
            {
                double next = Vector3D.Dot(direction, seeds[i]);
                if (next > score) { score = next; best = i; }
            }
            return best;
        }

        public Vector3D Seed(int index) { return seeds[index]; }

        public bool Interior(Vector3D d, int index, double marginRadians)
        {
            double margin = Math.Sin(marginRadians);
            for (int j = 0; j < Count; j++)
            {
                if (j == index) continue;
                if (Vector3D.Dot(d, Vector3D.Normalize(seeds[index] - seeds[j])) < margin) return false;
            }
            return true;
        }

        private void BuildBorders()
        {
            // Exact pairwise bisector circle, clipped by all competing seed half-spaces.
            for (int i = 0; i < Count; i++)
            for (int j = i + 1; j < Count; j++)
            {
                Vector3D normal = Vector3D.Normalize(seeds[i] - seeds[j]);
                Vector3D axis = Math.Abs(normal.Y) < 0.9 ? Vector3D.Up : Vector3D.Right;
                Vector3D u = Vector3D.Normalize(Vector3D.Cross(normal, axis));
                Vector3D v = Vector3D.Cross(normal, u);
                var cuts = new List<double> { 0, Tau };
                for (int k = 0; k < Count; k++)
                {
                    if (k == i || k == j) continue;
                    Vector3D plane = seeds[i] - seeds[k];
                    double a = Vector3D.Dot(u, plane), b = Vector3D.Dot(v, plane);
                    if (a * a + b * b < 1e-20) continue;
                    double angle = Math.Atan2(b, a) + Math.PI / 2;
                    cuts.Add(Wrap(angle)); cuts.Add(Wrap(angle + Math.PI));
                }
                cuts.Sort();
                for (int k = 1; k < cuts.Count; k++)
                {
                    double start = cuts[k - 1], end = cuts[k];
                    if (end - start < 1e-9) continue;
                    double mid = (start + end) / 2;
                    Vector3D d = u * Math.Cos(mid) + v * Math.Sin(mid);
                    double score = Vector3D.Dot(d, seeds[i]);
                    bool keep = true;
                    for (int n = 0; n < Count; n++)
                        if (Vector3D.Dot(d, seeds[n]) > score + 1e-10) { keep = false; break; }
                    if (!keep) continue;
                    if (Borders.Count > 0)
                    {
                        BorderArc last = Borders[Borders.Count - 1];
                        if (last.A == i && last.B == j && Math.Abs(last.End - start) < 1e-9)
                        { last.End = end; continue; }
                    }
                    Borders.Add(new BorderArc(i, j, u, v, start, end));
                }
            }
            if (Borders.Count == 0) throw new InvalidOperationException("No shared boundaries.");
        }

        private static double Wrap(double angle)
        {
            angle %= Tau;
            return angle < 0 ? angle + Tau : angle;
        }

        public Vector3D NearestBorder(Vector3D direction)
        {
            double score = double.NegativeInfinity;
            Vector3D nearest = Vector3D.Zero;
            foreach (var edge in Borders)
            {
                double t = Math.Atan2(Vector3D.Dot(direction, edge.V), Vector3D.Dot(direction, edge.U));
                for (int shift = -1; shift <= 1; shift++)
                {
                    double a = Math.Max(edge.Start, Math.Min(edge.End, t + shift * Tau));
                    Vector3D d = edge.Direction(a);
                    double dot = Vector3D.Dot(d, direction);
                    if (dot > score) { score = dot; nearest = d; }
                }
            }
            return nearest;
        }
    }

    internal sealed class BorderArc
    {
        public readonly int A, B;
        public readonly Vector3D U, V;
        public readonly double Start;
        public double End;
        public BorderArc(int a, int b, Vector3D u, Vector3D v, double start, double end)
        { A = a; B = b; U = u; V = v; Start = start; End = end; }
        public Vector3D Direction(double angle) { return U * Math.Cos(angle) + V * Math.Sin(angle); }
    }
}
