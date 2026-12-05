using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.ModAPI;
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
        private const int QuadBudget = 1800;
        private const double SignRange = 200;
        private readonly List<VRage.Game.ModAPI.IHitInfo> sightHits = new List<VRage.Game.ModAPI.IHitInfo>();
        private const double Tau = Math.PI * 2;
        private static readonly MyStringId Material = MyStringId.GetOrCompute("Square");
        private readonly EarthPlanet planet;
        private readonly SphericalTerritories geometry;
        private readonly List<BorderArc> arcs;
        private readonly List<TerritoryRecord> records;
        private readonly FactionRegistry factions;
        private readonly Func<BorderArc,Vector3D,int> ahead;
        private readonly Func<int,Sign> describe;
        private readonly Dictionary<int,Sign> labels=new Dictionary<int,Sign>();
        internal struct Sign {public string Name,Status,Location;public Color Colour;}
        private readonly Dictionary<long, Piece> cache = new Dictionary<long, Piece>();
        private readonly HashSet<long> wanted = new HashSet<long>();
        private readonly Queue<long> missing = new Queue<long>();
        private readonly List<long> remove = new List<long>();
        private readonly int[] segmentCounts;
        public bool Enabled = true;
        public int CachedSegments { get { return cache.Count; } }
        public int PendingSegments { get { return missing.Count; } }
        public int DrawnQuads { get; private set; }
        public bool SignDrawn { get; private set; }
        private bool selected;
        private Vector3D lastPosition;

        private sealed class Piece
        {
            public int Arc;
            public Vector3D Centre;
            public readonly List<MyQuadD> Quads = new List<MyQuadD>();
        }

        public BorderRenderer(EarthPlanet planet, SphericalTerritories geometry, List<TerritoryRecord> records, FactionRegistry factions,List<BorderArc> overrideArcs=null,
            Func<BorderArc,Vector3D,int> ahead=null,Func<int,Sign> describe=null)
        {
            this.planet = planet; this.geometry = geometry; this.records = records; this.factions = factions;
            this.ahead=ahead;this.describe=describe;
            arcs=overrideArcs??geometry.Borders;
            segmentCounts = new int[arcs.Count];
            for (int i = 0; i < segmentCounts.Length; i++)
            {
                var a = arcs[i];
                segmentCounts[i] = Math.Max(1, (int)Math.Ceiling((a.End - a.Start) * a.U.Length() * planet.Radius / SegmentLength));
            }
        }

        public Vector3D Nearest(Vector3D d)
        {
            double best=-2;Vector3D nearest=Vector3D.Zero;
            foreach(var arc in arcs)
            {
                double angle=Math.Atan2(Vector3D.Dot(d,arc.V),Vector3D.Dot(d,arc.U));
                for(int phase=-1;phase<=1;phase++)
                {
                    var p=arc.Direction(Math.Max(arc.Start,Math.Min(arc.End,angle+phase*Tau)));
                    double score=Vector3D.Dot(d,p);
                    if(score>best){best=score;nearest=p;}
                }
            }
            return nearest;
        }

        public void Clear()
        {
            cache.Clear(); wanted.Clear(); missing.Clear(); remove.Clear(); selected = false; DrawnQuads = 0; SignDrawn = false;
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
                BorderArc arc = arcs[a];
                double step = (arc.End - arc.Start) / segmentCounts[a];
                double start = arc.Start + s * step, end = start + step;
                Vector3D d0 = arc.Direction(start), d1 = arc.Direction(end);
                var piece = new Piece { Arc = a, Centre = planet.Centre + arc.Direction((start + end) / 2) * planet.Radius };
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
            for (int i = 0; i < arcs.Count; i++)
            {
                BorderArc arc = arcs[i];
                double x = Vector3D.Dot(d, arc.U), y = Vector3D.Dot(d, arc.V);
                double amplitude = Math.Sqrt(x * x + y * y);
                double required=threshold-Vector3D.Dot(d,arc.Offset);
                if (amplitude < required || amplitude < 1e-12) continue;
                double centre = Math.Atan2(y, x);
                double half = Math.Acos(Math.Max(-1, Math.Min(1, required / amplitude)));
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

        // All layers use the same terrain-following surface and the same winding.
        // Bands are disjoint, preventing extra opacity where their edges meet.
        private void DrawBand(MyQuadD q, double low, double high, Vector3D camera, Color c, float alpha)
        {
            if (DrawnQuads >= QuadBudget || alpha <= 0) return;
            var quad = new MyQuadD {
                Point0 = Vector3D.Lerp(q.Point0, q.Point3, low),
                Point1 = Vector3D.Lerp(q.Point1, q.Point2, low),
                Point2 = Vector3D.Lerp(q.Point1, q.Point2, high),
                Point3 = Vector3D.Lerp(q.Point0, q.Point3, high)
            };
            Vector3D centre = (quad.Point0 + quad.Point1 + quad.Point2 + quad.Point3) * .25;
            Vector3D normal = Vector3D.Cross(quad.Point1 - quad.Point0, quad.Point3 - quad.Point0);
            if (Vector3D.Dot(normal, camera - centre) < 0)
            {
                Vector3D swap = quad.Point1;
                quad.Point1 = quad.Point3;
                quad.Point3 = swap;
            }
            Vector4 color = new Vector4(c.R / 255f * alpha, c.G / 255f * alpha, c.B / 255f * alpha, alpha);
            if (MyTransparentGeometry.AddQuad(Material, ref quad, color, ref centre, -1, MyBillboard.BlendTypeEnum.Standard))
                DrawnQuads++;
        }

        // Two-sided ray/triangle intersection: the border can be inspected from either territory.
        // Tighten the distance in place so overlapping segments always select the first wall.
        private static bool HitTriangle(Vector3D origin, Vector3D direction, Vector3D a, Vector3D b, Vector3D c, ref double nearest)
        {
            Vector3D ab = b - a, ac = c - a;
            Vector3D p = Vector3D.Cross(direction, ac);
            double determinant = Vector3D.Dot(ab, p);
            if (Math.Abs(determinant) < 1e-8) return false;
            double inverse = 1 / determinant;
            Vector3D fromA = origin - a;
            double u = Vector3D.Dot(fromA, p) * inverse;
            if (u < 0 || u > 1) return false;
            Vector3D q = Vector3D.Cross(fromA, ab);
            double v = Vector3D.Dot(direction, q) * inverse;
            if (v < 0 || u + v > 1) return false;
            double distance = Vector3D.Dot(ac, q) * inverse;
            if (distance <= .01 || distance > nearest) return false;
            nearest = distance;
            return true;
        }

        private bool TerrainBlocksSign(Vector3D from, Vector3D to)
        {
            // In third person our own character or cockpit can be in front of the camera.
            // Only solid voxels should hide the border here.
            var physics = MyAPIGateway.Physics;
            if (physics == null) return true;
            sightHits.Clear();
            physics.CastRay(from, to, sightHits);
            foreach (var hit in sightHits)
                if (hit != null && hit.HitEntity is IMyVoxelBase) return true;
            return false;
        }

        public void Draw(IMyCamera view, int current, bool showSign)
        {
            DrawnQuads = 0; SignDrawn = false;
            if (!Enabled || view == null || cache.Count == 0) return;
            Vector3D camera = view.Position;
            Vector3D fromCentre = camera - planet.Centre;
            int signTarget=0;bool signFound=false;
            labels.Clear();
            double signDistance = SignRange;
            Vector3D aim = view.WorldMatrix.Forward;
            // Keep the existing hard geometry budget. Spend it on the nearest pieces first.
            drawOrder.Clear();
            foreach (var piece in cache.Values) drawOrder.Add(piece);
            drawOrder.Sort((a, b) => Vector3D.DistanceSquared(camera, a.Centre).CompareTo(Vector3D.DistanceSquared(camera, b.Centre)));
            foreach (var piece in drawOrder)
            {
                var arc = arcs[piece.Arc];
                int target = ahead!=null?ahead(arc,fromCentre):arc.B<0?arc.A:current == arc.A ? arc.B : current == arc.B ? arc.A :
                    Vector3D.Dot(fromCentre, geometry.Seed(arc.A) - geometry.Seed(arc.B)) >= 0 ? arc.B : arc.A;
                Color c = Label(target).Colour;
                // High-contrast edge color retains its faction hue while remaining legible in daylight.
                Color edge = new Color((int)c.R + (255 - c.R) / 5,
                    (int)c.G + (255 - c.G) / 5, (int)c.B + (255 - c.B) / 5);
                foreach (var q in piece.Quads)
                {
                    Vector3D centre = (q.Point0 + q.Point1 + q.Point2 + q.Point3) * .25;
                    double distance = Vector3D.Distance(camera, centre);
                    if (distance > Range) continue;
                    float fade = (float)Math.Min(1, (Range - distance) / 350);
                    if (fade <= 0) continue;
                    int before = DrawnQuads;
                    if (DrawnQuads <= QuadBudget - 5)
                    {
                        // Five non-overlapping bands: ground stripe, lower curtain,
                        // navigation stripe at roughly 25 m, upper curtain, crest.
                        DrawBand(q, 0, .035, camera, edge, .96f * fade);
                        DrawBand(q, .035, .17, camera, c, .48f * fade);
                        DrawBand(q, .17, .19, camera, edge, .92f * fade);
                        DrawBand(q, .19, .98, camera, c, .42f * fade);
                        DrawBand(q, .98, 1, camera, edge, .95f * fade);
                    }
                    if (!showSign || before == DrawnQuads) continue;
                    // Use the rendered curtain, not its projected label, as the aim target.
                    // Exclude the portion intentionally buried under the ground.
                    Vector3D base0 = Vector3D.Lerp(q.Point0, q.Point3, 3 / (Height + 3));
                    Vector3D base1 = Vector3D.Lerp(q.Point1, q.Point2, 3 / (Height + 3));
                    bool first = HitTriangle(camera, aim, base0, base1, q.Point2, ref signDistance);
                    bool second = HitTriangle(camera, aim, base0, q.Point2, q.Point3, ref signDistance);
                    if (first || second) { signFound = true; signTarget = target; }
                }
            }
            if (signFound && !TerrainBlocksSign(camera, camera + aim * signDistance))
            {
                var sign=Label(signTarget);
                Color color=sign.Colour;
                string owner=sign.Name,status=sign.Status;
                const float width = .36f, height = .092f;
                Vector2 signPosition = MyScreenSpace.PixelsToNormalized(view.ViewportOffset + new Vector2(view.ViewportSize.X * .5f, view.ViewportSize.Y * .5f));
                Vector2 top = signPosition - new Vector2(width * .5f, height + .025f);
                var align = MyGuiDrawAlignEnum.HORISONTAL_LEFT_AND_VERTICAL_TOP;
                var layer = MyScreenSpaceLayer.AboveHud;
                MyScreenSpaceSprite.Draw(Material, top, new Vector2(width, height), new Color(10, 20, 28, 230), align, 0, layer);
                MyScreenSpaceSprite.Draw(Material, top, new Vector2(.006f, height), color, align, 0, layer);
                MyScreenSpaceText.Draw("White", status, top + new Vector2(.014f, .006f), .64f, color, align, width - .024f, layer);
                MyScreenSpaceText.Draw("White", owner, top + new Vector2(.014f, .030f), .79f, Color.White, align, width - .024f, layer);
                MyScreenSpaceText.Draw("White", sign.Location + "  |  " +
                    signDistance.ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " m",
                    top + new Vector2(.014f, .061f), .60f, new Color(195, 211, 221), align, width - .024f, layer);
                SignDrawn = true;
            }
        }

        private Sign Label(int target)
        {
            Sign result;
            if(labels.TryGetValue(target,out result))return result;
            if(describe!=null)result=describe(target);
            else
            {
                var record=records[target];var relation=factions.Relationship(record);
                result=new Sign{Name=factions.Label(record),Colour=FactionRegistry.PoliticalColor(relation),
                    Status=relation==Relation.Unassigned?"UNCLAIMED TERRITORY":relation==Relation.Missing?"OWNER UNKNOWN":
                        relation.ToString().ToUpperInvariant()+" TERRITORY",
                    Location="EARTH / REGION "+record.Id.ToString("00")};
            }
            labels[target]=result;return result;
        }

        private readonly List<Piece> drawOrder = new List<Piece>();
    }
}
