using System;
using System.Collections.Generic;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    // Incremental deterministic survey: never abandon an assigned region after a finite sample count.
    // Only records with no existing HQ or capture lifecycle state are eligible.
    internal sealed class HeadquartersPlanner
    {
        private const int LocalCandidates = 96;
        private const double GoldenAngle = 2.399963229728653;
        private readonly EarthPlanet planet;
        private readonly SphericalTerritories geometry;
        private readonly List<TerritoryRecord> records;
        private readonly Action<string> log, say;
        private readonly string[] lastBlocker;
        private readonly int[] retryAt;
        private int index, tick;

        public HeadquartersPlanner(EarthPlanet planet, SphericalTerritories geometry,
            List<TerritoryRecord> records, Action<string> log, Action<string> say)
        {
            this.planet = planet; this.geometry = geometry; this.records = records;
            this.log = log; this.say = say;
            lastBlocker = new string[records.Count]; retryAt = new int[records.Count];
        }

        public static bool CanSurvey(TerritoryRecord r)
        {
            return r.FactionId != 0 && !r.HasHeadquarters && !r.StrategicHeadquarters &&
                r.CapturedBy == 0 && r.CapturedFaction == 0 && r.CapturePendingBy == 0 &&
                r.CapturePendingFaction == 0 && r.HqGridId == 0 && !r.HqSpawnPending &&
                !r.HqUnloading && !r.HqProtected && !r.HqBlocked && !r.CoreInstalled &&
                !r.CoreInstallFailed && r.CoreInstallRevision == 0 &&
                r.HqX == 0 && r.HqY == 0 && r.HqZ == 0 &&
                r.CoreX == 0 && r.CoreY == 0 && r.CoreZ == 0 &&
                string.IsNullOrEmpty(r.HqPrefab) && string.IsNullOrEmpty(r.HqSnapshot) &&
                string.IsNullOrEmpty(r.HqBaseline);
        }

        public bool Complete
        {
            get
            {
                foreach (var r in records) if (CanSurvey(r)) return false;
                return true;
            }
        }

        // Budget is candidate directions per simulation update, not an overall search limit.
        // Round-robin scheduling prevents a difficult region from starving other regions.
        public bool Step(int budget)
        {
            tick++;
            bool changed = false;
            while (budget-- > 0)
            {
                int selected = -1;
                for (int i = 0; i < records.Count; i++)
                {
                    int candidate = index;
                    index = (index + 1) % records.Count;
                    if (CanSurvey(records[candidate]) && tick >= retryAt[candidate])
                    { selected = candidate; break; }
                }
                if (selected < 0) break;
                var r = records[selected];
                try
                {
                    var faction = MyAPIGateway.Session.Factions.TryGetFactionById(r.FactionId);
                    if (faction == null || faction.FounderId == 0 || !faction.IsEveryoneNpc())
                    { Defer(selected, "assigned NPC faction unavailable"); continue; }
                    var prefab = HeadquartersSite.Select(faction, r.HqPrefab, geometry.Starter);
                    if (MyDefinitionManager.Static.GetPrefabDefinition(prefab.Name) == null)
                    { Defer(selected, "native prefab missing: " + prefab.Name); continue; }
                    lastBlocker[selected] = null;
                    long attempt = Math.Max(0L, r.HqSurveyAttempts);
                    if (attempt == long.MaxValue) attempt = LocalCandidates;
                    Vector3D d = Direction(selected, attempt);
                    r.HqSurveyAttempts = attempt + 1;
                    string rejection;
                    Vector3D point;
                    if (!geometry.Interior(d, selected, 250 / planet.MinimumRadius))
                        rejection = "outside territory or border clearance";
                    else if (!Suitable(d, prefab, out point, out rejection)) { }
                    else
                    {
                        r.HqX = point.X; r.HqY = point.Y; r.HqZ = point.Z;
                        r.HasHeadquarters = true;
                        r.HqPrefab=prefab.Name;
                        if(geometry.Starter){r.ClaimX=d.X;r.ClaimY=d.Y;r.ClaimZ=d.Z;}
                        changed = true;
                        log("HQ " + r.Id + " SITE SURVEYED after " + r.HqSurveyAttempts +
                            " candidates | prefab=" + prefab.Name + " | site=" + point);
                        say("HQ " + r.Id.ToString("00") + " [" + r.AssignedTag +
                            "] site ready. Use /cq hqs for GPS.");
                        continue;
                    }
                    if (r.HqSurveyAttempts % 4096 == 0)
                        log("HQ " + r.Id + " survey continues | candidates=" +
                            r.HqSurveyAttempts + " | last rejection=" + rejection);
                }
                catch (Exception ex) { Defer(selected, "survey exception: " + ex.Message); }
            }
            return changed;
        }

        private void Defer(int selected, string reason)
        {
            if (lastBlocker[selected] != reason)
                log("HQ " + records[selected].Id + " survey deferred: " + reason);
            lastBlocker[selected] = reason;
            retryAt[selected] = tick + 300;
        }

        private Vector3D Direction(int selected, long attempt)
        {
            Vector3D seed = geometry.Seed(selected);
            Vector3D axis = Math.Abs(seed.Y) < 0.9 ? Vector3D.Up : Vector3D.Right;
            Vector3D u = Vector3D.Normalize(Vector3D.Cross(seed, axis));
            Vector3D v = Vector3D.Cross(seed, u);
            double angle, cosine;
            if (attempt < LocalCandidates)
            {
                angle = GoldenAngle * attempt;
                double spread = Math.Min(0.35, 12000 / planet.Radius) *
                    Math.Sqrt(attempt / (double)(LocalCandidates - 1));
                cosine = Math.Cos(spread);
            }
            else
            {
                // Progressive equal-area low-discrepancy sphere sequence. Territory clipping
                // accepts every interior direction, including far beyond the old 12 km cap.
                // Unlike a fixed Fibonacci grid, extending the sequence never changes its prefix.
                long n = attempt - LocalCandidates + 1;
                cosine = 1 - 2 * RadicalInverse(n, 2);
                angle = 2 * Math.PI * RadicalInverse(n, 3);
            }
            double sine = Math.Sqrt(Math.Max(0, 1 - cosine * cosine));
            return Vector3D.Normalize(seed * cosine +
                (u * Math.Cos(angle) + v * Math.Sin(angle)) * sine);
        }

        private static double RadicalInverse(long value, int radix)
        {
            double result = 0, factor = 1.0 / radix;
            while (value > 0)
            {
                result += (value % radix) * factor;
                value /= radix;
                factor /= radix;
            }
            return result;
        }

        private bool Suitable(Vector3D d, HeadquartersSite.Prefab prefab,
            out Vector3D site, out string rejection)
        {
            site = planet.Surface(d);
            foreach (var other in records)
                if (other.HasHeadquarters &&
                    ForecastFrontier.Distance(d,Vector3D.Normalize(other.Headquarters()-planet.Centre),planet.Radius)<CampaignRules.HeadquartersSpacing)
                { rejection = "existing HQ within 20 km"; return false; }
            Vector3D up, forward;
            double min, max;
            HeadquartersSite.Measure(planet, site, prefab, out up, out forward, out min, out max);
            if (max - min > HeadquartersSite.MaxVariation)
            { rejection = "prefab terrain variation " + (max - min).ToString("F1") + " m"; return false; }
            // Re-query live grids rather than relying on a stale startup occupancy snapshot.
            var occupied = new HashSet<IMyEntity>();
            var exclusion = new BoundingSphereD(site, 500);
            MyAPIGateway.Entities.GetEntities(occupied, e => e is IMyCubeGrid &&
                !e.MarkedForClose && e.WorldAABB.Intersects(exclusion));
            if (occupied.Count != 0) { rejection = "existing grid within 500 m"; return false; }
            rejection = null;
            return true;
        }

        public static void DesignateStrategicHeadquarters(List<TerritoryRecord> records, FactionRegistry factions)
        {
            var designated = new HashSet<long>();
            // Preserve existing strategic assignments (including historical captured HQs).
            foreach (var r in records)
                if (r.StrategicHeadquarters) designated.Add(r.FactionId);
            foreach (var r in records)
                if (r.HasHeadquarters && !r.StrategicHeadquarters && r.CapturedBy == 0 &&
                    factions.Relationship(r) == Relation.Hostile && designated.Add(r.FactionId))
                    r.StrategicHeadquarters = true;
        }
    }
}
