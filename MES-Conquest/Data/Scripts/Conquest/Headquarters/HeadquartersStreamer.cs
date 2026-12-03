using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    // Single-player exploration streaming. It never adopts or deletes an unrelated grid.
    internal sealed class HeadquartersStreamer
    {
        private readonly CampaignData data;
        private readonly EarthPlanet planet;
        private readonly Action<string> log, say;
        private readonly Dictionary<int, int> retry = new Dictionary<int, int>();
        private readonly Dictionary<int, string> waitReasons = new Dictionary<int, string>();
        private readonly List<IMyCubeGrid> group = new List<IMyCubeGrid>();
        private bool stopped;
        private TerritoryRecord inFlight;
        private int tick, deadline, viewDistance = -1;

        public HeadquartersStreamer(CampaignData data, EarthPlanet planet, Action<string> log, Action<string> say)
        {
            this.data = data; this.planet = planet; this.log = log; this.say = say;
            // Do not guess whether an interrupted async spawn completed before a save.
            foreach (var r in data.Territories)
                if (r.HqSpawnPending && r.HqGridId == 0)
                { r.HqBlocked = true; log("HQ " + r.Id + " interrupted spawn: automatic retry blocked."); }
        }

        public string Status(TerritoryRecord r)
        {
            if (!r.HasHeadquarters) return r.FactionId == 0 ? "Unassigned" : "No surveyed site";
            if (r.CapturedBy != 0) return "Captured / persistent player property";
            if (r.CapturePendingBy != 0) return "Capture ownership pending";
            if (r.CoreInstallFailed) return "Capture core installation failed; see log";
            if (r.HqBlocked) return "Blocked; see log";
            if (r.HqUnloading) return "Unloading";
            string reason;
            if (waitReasons.TryGetValue(r.Id, out reason)) return reason;
            if (r.HqProtected) return "Retained (ownership or previous protection)";
            if (r.HqGridId != 0) return "Spawned";
            if (r.HqSpawnPending) return "Spawning";
            return string.IsNullOrEmpty(r.HqSnapshot) ? "Dormant (new)" : "Dormant (saved)";
        }

        public string Summary()
        {
            int active = 0, pending = 0, retained = 0, blocked = 0;
            foreach (var r in data.Territories)
            {
                if (r.HqGridId != 0) active++;
                if (r.HqSpawnPending) pending++;
                if (r.HqProtected) retained++;
                if (r.HqBlocked) blocked++;
            }
            return active + " active/" + pending + " pending/" + retained + " retained/" + blocked + " blocked" +
                " | ViewDistance=" + (viewDistance > 0 ? viewDistance.ToString(CultureInfo.InvariantCulture) + " m" : "unavailable");
        }

        private struct Prefab
        {
            public string Name;
            public int MinY, HalfWidth;
            public Prefab(string name, int minY, int halfWidth)
            { Name = name; MinY = minY; HalfWidth = halfWidth; }
        }

        // Vanilla reference archive: static single large grids, +Y local up.
        // Width is a conservative radial footprint around grid origin, metres.
        private static Prefab Select(IMyFaction f, string saved)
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

        public void Update(Vector3D player, Vector3D observer)
        {
            if (stopped) return;
            tick++;
            if (inFlight != null && tick >= deadline)
            {
                var timedOut = inFlight;
                inFlight = null;
                Block(timedOut, "spawn callback timed out; automatic retry blocked");
            }
            // Offline worlds use the native world view distance. One value for
            // both transitions; no separate mod distance or spatial hysteresis.
            var settings = MyAPIGateway.Session.SessionSettings;
            int range = settings == null ? 0 : settings.ViewDistance;
            if (viewDistance != range)
            {
                viewDistance = range;
                log(range > 0 ? "HQ streaming ViewDistance=" + range + " m (load and unload)" :
                    "HQ streaming paused: native ViewDistance unavailable or invalid");
            }
            if (range <= 0) return;
            foreach (var r in data.Territories)
            {
                if (!r.HasHeadquarters || r.CapturedBy != 0 || r.CapturePendingBy != 0) continue;
                double distance = Vector3D.Distance(observer, r.Headquarters());
                if (r.HqGridId != 0)
                {
                    IMyEntity entity;
                    MyAPIGateway.Entities.TryGetEntityById(r.HqGridId, out entity);
                    var grid = entity as IMyCubeGrid;
                    if (r.HqUnloading)
                    {
                        if (grid == null || grid.Closed)
                        {
                            r.HqGridId = 0; r.HqUnloading = false; r.HqBaseline = ""; r.HqProtected = false;
                            waitReasons.Remove(r.Id); retry.Remove(r.Id);
                            CampaignStorage.Save(data);
                            log("HQ " + r.Id + " DORMANT (unloaded)");
                            continue;
                        }
                        if (grid.MarkedForClose) continue;
                        // A save can capture unload intent before the entity was closed.
                        // Re-evaluate current distance and all protection checks rather than force deletion.
                        r.HqUnloading = false;
                        r.HqSnapshot = ""; // Live entity remains authoritative.
                        CampaignStorage.Save(data);
                    }
                    if (r.HqBlocked) continue;
                    if (grid == null || grid.Closed || grid.MarkedForClose)
                    {
                        // Unexpected removal by combat, native trash or another mod is not a despawn.
                        r.HqBlocked = true; r.HqProtected = true;
                        CampaignStorage.Save(data);
                        log("HQ " + r.Id + " unexpectedly missing; automatic respawn blocked.");
                        continue;
                    }
                    if (distance <= range)
                    {
                        waitReasons.Remove(r.Id);
                        continue;
                    }
                    if (!grid.IsStatic || !OwnedByFaction(grid, r.FactionId))
                    {
                        if (!r.HqProtected) { r.HqProtected = true; CampaignStorage.Save(data); }
                        Wait(r, "Retained: not a static station wholly owned by its assigned NPC faction");
                        continue;
                    }
                    string occupied = OccupancyReason(grid, player);
                    if (occupied != null) { Wait(r, occupied); continue; }
                    int nextUnload;
                    if (retry.TryGetValue(r.Id, out nextUnload) && tick < nextUnload) continue;
                    retry[r.Id] = tick + 30;
                    // Older protection flags caused by a changing inventory are no longer
                    // permanent. Capture the real current grid before removing it.
                    try
                    {
                        var builder = grid.GetObjectBuilder() as MyObjectBuilder_CubeGrid;
                        if (builder == null || builder.CubeBlocks == null || builder.CubeBlocks.Count == 0)
                            throw new InvalidOperationException("empty grid snapshot");
                        string snapshot = MyAPIGateway.Utilities.SerializeToXML(builder);
                        var check = MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(snapshot);
                        if (check == null || check.EntityId != grid.EntityId || !check.IsStatic ||
                            check.CubeBlocks == null || check.CubeBlocks.Count != builder.CubeBlocks.Count ||
                            !check.PositionAndOrientation.HasValue)
                            throw new InvalidOperationException("grid snapshot validation failed");
                        r.HqSnapshot = snapshot;
                        r.HqProtected = false; r.HqBaseline = ""; r.HqUnloading = true;
                        CampaignStorage.Save(data);
                        waitReasons.Remove(r.Id);
                        grid.Close();
                        log("HQ " + r.Id + " UNLOAD REQUEST grid=" + grid.EntityId +
                            " observer distance=" + distance.ToString("F0", CultureInfo.InvariantCulture) +
                            " view distance=" + range + " m snapshot blocks=" + check.CubeBlocks.Count);
                        return; // Bound snapshot/close work to one station per update.
                    }
                    catch (Exception ex)
                    {
                        Wait(r, "Retained: snapshot/unload failed: " + ex.Message);
                        r.HqProtected = true;
                        // Do not discard the snapshot or unload intent if Close was attempted.
                        CampaignStorage.Save(data);
                    }
                    continue;
                }
                if (r.HqBlocked || r.HqProtected || r.HqSpawnPending || inFlight != null || distance > range) continue;
                int next;
                if (retry.TryGetValue(r.Id, out next) && tick < next) continue;
                retry[r.Id] = tick + 30;
                if (string.IsNullOrEmpty(r.HqSnapshot)) TrySpawn(r);
                else TryRestore(r);
            }
        }

        private void Wait(TerritoryRecord r, string reason)
        {
            string previous;
            if (waitReasons.TryGetValue(r.Id, out previous) && previous == reason) return;
            waitReasons[r.Id] = reason;
            log("HQ " + r.Id + " " + reason);
        }

        private bool OwnedByFaction(IMyCubeGrid grid, long factionId)
        {
            if (grid.BigOwners.Count == 0) return false;
            foreach (long owner in grid.BigOwners)
            {
                var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(owner);
                if (faction == null || faction.FactionId != factionId) return false;
            }
            foreach (long owner in grid.SmallOwners)
            {
                if (owner == 0) continue;
                var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(owner);
                if (faction == null || faction.FactionId != factionId) return false;
            }
            return true;
        }

        private string OccupancyReason(IMyCubeGrid grid, Vector3D player)
        {
            var exclusion = new BoundingSphereD(grid.GetPosition(), 150);
            if (Vector3D.DistanceSquared(player, grid.GetPosition()) < 150 * 150)
                return "Retained: physical player within 150 m";
            if (MyAPIGateway.GridGroups == null) return "Retained: grid group API unavailable";
            group.Clear();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Physical, group);
            if (group.Count > 1) return "Retained: physically connected grid";
            group.Clear();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.NoContactDamage, group);
            if (group.Count > 1) return "Retained: linked grid";
            var near = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(near, e => e.EntityId != grid.EntityId &&
                !e.MarkedForClose && (e is IMyCubeGrid || e is IMyCharacter) && e.WorldAABB.Intersects(exclusion));
            return near.Count == 0 ? null : "Retained: nearby character or grid";
        }

        private void TryRestore(TerritoryRecord r)
        {
            var nearby = new HashSet<IMyEntity>();
            var exclusion = new BoundingSphereD(r.Headquarters(), 150);
            MyAPIGateway.Entities.GetEntities(nearby, e => !e.MarkedForClose &&
                (e is IMyCubeGrid || e is IMyCharacter) && e.WorldAABB.Intersects(exclusion));
            if (nearby.Count != 0) { Wait(r, "Restore deferred: site occupied"); return; }
            try
            {
                var builder = MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(r.HqSnapshot);
                if (builder == null || !builder.IsStatic || !builder.PositionAndOrientation.HasValue ||
                    builder.CubeBlocks == null || builder.CubeBlocks.Count == 0 ||
                    Vector3D.Distance(builder.PositionAndOrientation.Value.Position, r.Headquarters()) > 120)
                    throw new InvalidOperationException("invalid saved HQ snapshot");
                MyAPIGateway.Entities.RemapObjectBuilder(builder);
                r.HqSpawnPending = true; inFlight = r; deadline = tick + 60;
                CampaignStorage.Save(data);
                log("HQ " + r.Id + " RESTORE REQUEST blocks=" + builder.CubeBlocks.Count);
                MyAPIGateway.Entities.CreateFromObjectBuilderParallel(builder, true, entity =>
                {
                    if (stopped) return;
                    var result = new List<IMyCubeGrid>();
                    var grid = entity as IMyCubeGrid;
                    if (grid != null) result.Add(grid);
                    Complete(r, result, 0, true);
                });
            }
            catch (Exception ex)
            {
                if (inFlight == r) inFlight = null;
                Block(r, "snapshot restore failed: " + ex.Message);
            }
        }

        private void TrySpawn(TerritoryRecord r)
        {
            var faction = MyAPIGateway.Session.Factions.TryGetFactionById(r.FactionId);
            if (faction == null || faction.FounderId == 0 || !faction.IsEveryoneNpc())
            { Block(r, "assigned NPC faction unavailable"); return; }
            Prefab prefab = Select(faction, r.HqPrefab);
            if (MyDefinitionManager.Static.GetPrefabDefinition(prefab.Name) == null)
            { Block(r, "native prefab missing: " + prefab.Name); return; }
            Vector3D site = r.Headquarters();
            Vector3D up = Vector3D.Normalize(site - planet.Centre);
            Vector3D forward = Vector3D.Normalize(Vector3D.Cross(Math.Abs(up.Y) < .9 ? Vector3D.Up : Vector3D.Right, up));
            Vector3D right = Vector3D.Normalize(Vector3D.Cross(forward, up));
            double radius = (site - planet.Centre).Length(), min = double.MaxValue, max = double.MinValue;
            // Resurvey the larger prefab footprint at the existing GPS, never move the plan.
            for (int x = -2; x <= 2; x++)
            for (int z = -2; z <= 2; z++)
            {
                Vector3D offset = (right * x + forward * z) * (prefab.HalfWidth / 2.0);
                Vector3D d = Vector3D.Normalize(up + offset / radius);
                Vector3D surface = planet.Surface(d);
                double height = Vector3D.Dot(surface - site, up);
                min = Math.Min(min, height); max = Math.Max(max, height);
            }
            if (max - min > 6)
            { Block(r, "prefab terrain varies " + (max - min).ToString("F1", CultureInfo.InvariantCulture) + " m; site needs resurvey"); return; }
            var nearby = new HashSet<IMyEntity>();
            var exclusion = new BoundingSphereD(site, 150);
            MyAPIGateway.Entities.GetEntities(nearby, e => !e.MarkedForClose &&
                (e is IMyCubeGrid || e is IMyCharacter) && e.WorldAABB.Intersects(exclusion));
            if (nearby.Count != 0) { log("HQ " + r.Id + " spawn deferred: site occupied"); return; }

            // Grid origin offset from the archive's minimum local Y block coordinate.
            Vector3D origin = site + up * (max - prefab.MinY * 2.5 + 0.75);
            var result = new List<IMyCubeGrid>();
            r.HqPrefab = prefab.Name;
            r.HqSpawnPending = true; inFlight = r; deadline = tick + 60;
            CampaignStorage.Save(data);
            log("HQ " + r.Id + " SPAWN REQUEST " + prefab.Name + " owner=" + faction.Tag + " origin=" + origin);
            try
            {
                MyAPIGateway.PrefabManager.SpawnPrefab(result, prefab.Name, origin, (Vector3)forward, (Vector3)up,
                    Vector3.Zero, Vector3.Zero, null, SpawningOptions.UseGridOrigin | SpawningOptions.UseOnlyWorldMatrix |
                    SpawningOptions.SetAuthorship, faction.FounderId, false, () => {
                        MyAPIGateway.Utilities.InvokeOnGameThread(() => Complete(r, result, faction.FounderId));
                    });
            }
            catch (Exception ex)
            {
                // Async outcome uncertain: preserve the pending guard rather than risk a second spawn.
                if (inFlight == r) inFlight = null;
                Block(r, "spawn exception: " + ex.Message);
            }
        }

        private void Complete(TerritoryRecord r, List<IMyCubeGrid> result, long owner, bool restored = false)
        {
            if (inFlight == r) inFlight = null;
            if (stopped) return;
            try
            {
                if (result.Count != 1 || result[0] == null || result[0].MarkedForClose)
                { Block(r, "unexpected prefab result count=" + result.Count); return; }
                var grid = result[0];
                // Persist returned identity before validation; never abandon and spawn duplicates.
                r.HqGridId = grid.EntityId; r.HqSpawnPending = false;
                grid.Save = true;
                CampaignStorage.Save(data);
                if (!grid.IsStatic || Vector3D.Distance(grid.GetPosition(), r.Headquarters()) > 120)
                { r.HqProtected = true; Block(r, "spawned grid is not static or not at expected site; retained"); return; }
                if (!restored)
                {
                    grid.ChangeGridOwnership(owner, MyOwnershipShareModeEnum.Faction);
                    grid.DisplayName = "CQ HQ " + r.Id.ToString("00", CultureInfo.InvariantCulture) + " [" + r.AssignedTag + "]";
                }
                r.HqSnapshot = ""; r.HqBaseline = "";
                waitReasons.Remove(r.Id); retry.Remove(r.Id);
                CampaignStorage.Save(data);
                string message = "HQ " + r.Id.ToString("00", CultureInfo.InvariantCulture) + " [" + r.AssignedTag + (restored ? "] restored" : "] spawned");
                log(message + " grid=" + grid.EntityId + " prefab=" + r.HqPrefab); say(message);
            }
            catch (Exception ex) { r.HqProtected = true; Block(r, "spawn completion: " + ex.Message); }
        }

        private void Block(TerritoryRecord r, string reason)
        {
            r.HqBlocked = true;
            CampaignStorage.Save(data);
            string message = "HQ " + r.Id.ToString("00", CultureInfo.InvariantCulture) + " BLOCKED: " + reason;
            log(message); say(message);
        }

        public void Stop() { stopped = true; inFlight = null; waitReasons.Clear(); }
    }
}
