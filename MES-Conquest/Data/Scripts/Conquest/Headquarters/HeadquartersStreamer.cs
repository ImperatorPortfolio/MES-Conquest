using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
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
        private const double SpawnRange = 3000, UnloadRange = 5000;
        private readonly CampaignData data;
        private readonly EarthPlanet planet;
        private readonly Action<string> log, say;
        private readonly Dictionary<int, int> retry = new Dictionary<int, int>();
        private readonly List<IMySlimBlock> blocks = new List<IMySlimBlock>();
        private readonly List<IMyCubeGrid> group = new List<IMyCubeGrid>();
        private bool stopped;
        private TerritoryRecord inFlight;
        private int tick, deadline;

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
            if (r.HqBlocked) return "Blocked; see log";
            if (r.HqUnloading) return "Unloading";
            if (r.HqProtected) return "Retained";
            if (r.HqGridId != 0) return "Spawned";
            if (r.HqSpawnPending) return "Spawning";
            return "Dormant";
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
            return active + " active/" + pending + " pending/" + retained + " retained/" + blocked + " blocked";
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

        public void Update(Vector3D player, Vector3D camera)
        {
            if (stopped) return;
            tick++;
            if (inFlight != null && tick >= deadline)
            {
                var timedOut = inFlight;
                inFlight = null;
                Block(timedOut, "spawn callback timed out; automatic retry blocked");
            }
            foreach (var r in data.Territories)
            {
                if (!r.HasHeadquarters) continue;
                double distance = Math.Min(Vector3D.Distance(player, r.Headquarters()), Vector3D.Distance(camera, r.Headquarters()));
                if (r.HqGridId != 0)
                {
                    IMyEntity entity;
                    MyAPIGateway.Entities.TryGetEntityById(r.HqGridId, out entity);
                    var grid = entity as IMyCubeGrid;
                    if (r.HqUnloading)
                    {
                        if (grid == null || grid.Closed)
                        {
                            r.HqGridId = 0; r.HqUnloading = false; r.HqBaseline = "";
                            CampaignStorage.Save(data);
                            log("HQ " + r.Id + " DORMANT (unloaded)");
                            continue;
                        }
                        if (grid.MarkedForClose) continue;
                        // A save can capture unload intent before the entity was closed.
                        // Re-evaluate current distance and all protection checks rather than force deletion.
                        r.HqUnloading = false;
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
                    if (r.HqProtected) continue;
                    if (distance <= UnloadRange) continue;
                    if (string.IsNullOrEmpty(r.HqBaseline) || !grid.IsStatic ||
                        !OwnedByFaction(grid, r.FactionId) || Fingerprint(grid) != r.HqBaseline)
                    {
                        r.HqProtected = true; CampaignStorage.Save(data);
                        log("HQ " + r.Id + " retained: changed, captured, or unknown baseline.");
                        continue;
                    }
                    if (ConnectedOrOccupied(grid)) continue;
                    r.HqUnloading = true; CampaignStorage.Save(data);
                    grid.Close();
                    log("HQ " + r.Id + " UNLOAD REQUEST grid=" + grid.EntityId);
                    continue;
                }
                if (r.HqBlocked || r.HqProtected || r.HqSpawnPending || inFlight != null || distance > SpawnRange) continue;
                int next;
                if (retry.TryGetValue(r.Id, out next) && tick < next) continue;
                retry[r.Id] = tick + 30;
                TrySpawn(r);
            }
        }

        private bool OwnedByFaction(IMyCubeGrid grid, long factionId)
        {
            if (grid.BigOwners.Count == 0) return false;
            foreach (long owner in grid.BigOwners)
            {
                var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(owner);
                if (faction == null || faction.FactionId != factionId) return false;
            }
            return true;
        }

        private bool ConnectedOrOccupied(IMyCubeGrid grid)
        {
            if (MyAPIGateway.GridGroups == null) return true;
            group.Clear();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.Physical, group);
            if (group.Count > 1) return true;
            group.Clear();
            MyAPIGateway.GridGroups.GetGroup(grid, GridLinkTypeEnum.NoContactDamage, group);
            if (group.Count > 1) return true;
            var near = new HashSet<IMyEntity>();
            var exclusion = new BoundingSphereD(grid.GetPosition(), 150);
            MyAPIGateway.Entities.GetEntities(near, e => e.EntityId != grid.EntityId &&
                !e.MarkedForClose && (e is IMyCubeGrid || e is IMyCharacter) && e.WorldAABB.Intersects(exclusion));
            return near.Count != 0;
        }

        private string Fingerprint(IMyCubeGrid grid)
        {
            // Deterministic sorted block-state hash. Detect structural, ownership,
            // paint and inventory changes, including native fuel/ammunition consumption.
            blocks.Clear(); grid.GetBlocks(blocks);
            blocks.Sort((a,b) => {
                int c = a.Position.X.CompareTo(b.Position.X);
                if (c != 0) return c;
                c = a.Position.Y.CompareTo(b.Position.Y);
                return c != 0 ? c : a.Position.Z.CompareTo(b.Position.Z);
            });
            var text = new StringBuilder();
            foreach (var b in blocks)
            {
                text.Append(b.Position).Append('|').Append(b.BlockDefinition.Id).Append('|')
                    .Append(b.OwnerId).Append('|').Append(b.BuiltBy).Append('|').Append(b.Orientation.Forward).Append('|').Append(b.Orientation.Up).Append('|').Append(b.BuildIntegrity.ToString("R", CultureInfo.InvariantCulture))
                    .Append('|').Append(b.HasDeformation).Append('|').Append(b.CurrentDamage.ToString("R", CultureInfo.InvariantCulture))
                    .Append('|').Append(b.ColorMaskHSV).Append('|').Append(b.SkinSubtypeId);
                var fat = b.FatBlock;
                var terminal = fat as Sandbox.ModAPI.IMyTerminalBlock;
                if (terminal != null) text.Append('|').Append(terminal.CustomName).Append('|').Append(terminal.CustomData);
                var functional = fat as Sandbox.ModAPI.IMyFunctionalBlock;
                if (functional != null) text.Append('|').Append(functional.Enabled);
                if (fat != null && fat.HasInventory)
                    for (int i = 0; i < fat.InventoryCount; i++)
                    {
                        var inv = fat.GetInventory(i);
                        if (inv == null) continue;
                        var items = new List<VRage.Game.ModAPI.Ingame.MyInventoryItem>();
                        inv.GetItems(items);
                        var itemText = new List<string>();
                        foreach (var item in items)
                            itemText.Add(item.Type.ToString() + ":" + item.Amount.ToString());
                        itemText.Sort(StringComparer.Ordinal);
                        text.Append('|').Append(i);
                        foreach (string item in itemText) text.Append('|').Append(item);
                    }
                text.Append(';');
            }
            // Stable FNV-1a, not process-dependent string.GetHashCode().
            ulong hash = 14695981039346656037UL;
            unchecked { for (int i = 0; i < text.Length; i++) { hash ^= text[i]; hash *= 1099511628211UL; } }
            return blocks.Count + ":" + hash.ToString("X16", CultureInfo.InvariantCulture);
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

        private void Complete(TerritoryRecord r, List<IMyCubeGrid> result, long owner)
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
                grid.ChangeGridOwnership(owner, MyOwnershipShareModeEnum.Faction);
                grid.DisplayName = "CQ HQ " + r.Id.ToString("00", CultureInfo.InvariantCulture) + " [" + r.AssignedTag + "]";
                // Immediate baseline: never accept changes made by the player during a grace period.
                r.HqBaseline = Fingerprint(grid);
                CampaignStorage.Save(data);
                string message = "HQ " + r.Id.ToString("00", CultureInfo.InvariantCulture) + " [" + r.AssignedTag + "] spawned";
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

        public void Stop() { stopped = true; inFlight = null; }
    }
}
