using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.Definitions;
using Sandbox.Common.ObjectBuilders;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    // Only the recorded objective cell on a registered headquarters can award territory.
    internal sealed class HeadquartersCapture
    {
        private const int InstallRevision = 4;
        private const string MarkerDescription = "MES-Conquest active HQ capture objective";
        private readonly CampaignData data;
        private readonly FactionRegistry factions;
        private readonly Action<string> log, say;
        private readonly List<IMySlimBlock> blocks = new List<IMySlimBlock>();
        private long markerIdentity;
        private int markerRegion;
        private int tick;
        private readonly Dictionary<int, int> nextAttempt = new Dictionary<int, int>();

        public HeadquartersCapture(CampaignData data, FactionRegistry factions, Action<string> log, Action<string> say)
        { this.data = data; this.factions = factions; this.log = log; this.say = say; }

        public void Update(Vector3D position, Vector3D observer, long identity)
        {
            tick++;
            TerritoryRecord target = null;
            Vector3D markerPosition = Vector3D.Zero;
            double nearest = 500 * 500;
            foreach (var r in data.Territories)
            {
                if (r.CapturedBy != 0 || r.HqGridId == 0 || r.HqUnloading || r.HqSpawnPending) continue;
                IMyEntity entity;
                MyAPIGateway.Entities.TryGetEntityById(r.HqGridId, out entity);
                var grid = entity as IMyCubeGrid;
                if (grid == null || grid.Closed || grid.MarkedForClose || !grid.IsStatic) continue;
                if (r.HqBlocked && r.CapturePendingBy == 0) continue;
                if (!r.CoreInstalled)
                {
                    if (r.CoreInstallFailed && r.CoreInstallRevision >= InstallRevision) continue;
                    int nextInstall;
                    if (nextAttempt.TryGetValue(r.Id, out nextInstall) && tick < nextInstall) continue;
                    nextAttempt[r.Id] = tick + 10;
                    if (!Install(r, grid)) continue;
                    nextAttempt.Remove(r.Id);
                }
                var core = grid.GetCubeBlock(new Vector3I(r.CoreX, r.CoreY, r.CoreZ));
                if (!CoreReplacementCatalogue.IsCore(core) || core.FatBlock == null) continue;
                if (r.CapturePendingBy != 0)
                {
                    FinishPending(r, grid, core);
                    continue;
                }
                Vector3D point = core.FatBlock.GetPosition();
                double distance = Vector3D.DistanceSquared(observer, point);
                if (distance < nearest)
                { nearest = distance; target = r; markerPosition = point; }
                if (factions.Relationship(r) != Relation.Hostile) continue;
                if (core.OwnerId != identity || !core.IsFullIntegrity || !core.FatBlock.IsFunctional) continue;
                // The native grind-and-reweld ownership mechanic is the proof of capture.
                // Require the actual engineer, not a spectator camera, near the objective.
                if (Vector3D.DistanceSquared(position, point) > 50 * 50) continue;
                r.CapturePendingBy = identity;
                var faction = MyAPIGateway.Session.Factions.TryGetPlayerFaction(identity);
                r.CapturePendingFaction = faction == null ? 0 : faction.FactionId;
                r.CapturePendingTag = faction == null ? "PLAYER" : faction.Tag;
                r.HqProtected = true;
                CampaignStorage.Save(data);
                log("HQ " + r.Id + " CAPTURE INTENT player=" + identity);
                FinishPending(r, grid, core);
                if (r.CapturedBy != 0 && target == r) target = null;
            }
            UpdateMarker(identity, target, markerPosition);
        }

        private bool Install(TerritoryRecord r, IMyCubeGrid grid)
        {
            // Recover an existing objective before considering any other block.
            blocks.Clear();
            grid.GetBlocks(blocks, b => CoreReplacementCatalogue.IsCore(b) ||
                CoreReplacementCatalogue.Priority(b) != int.MaxValue);
            IMySlimBlock existing = null;
            int cores = 0;
            foreach (var block in blocks)
                if (CoreReplacementCatalogue.IsCore(block)) { existing = block; cores++; }
            if (cores > 1) { FailInstall(r, "multiple existing capture cores"); return false; }
            if (cores == 1)
            {
                if (!NpcOwned(existing, r)) { FailInstall(r, "unregistered core has unexpected ownership"); return false; }
                Register(r, existing); return true;
            }

            // Prioritize command functions; inside a tier prefer a sheltered block
            // with a free adjacent cell. Deterministic coordinates break ties.
            blocks.Sort((a, b) => {
                int c = CoreReplacementCatalogue.Priority(a).CompareTo(CoreReplacementCatalogue.Priority(b));
                if (c != 0) return c;
                c = ShelterScore(grid, b.Position).CompareTo(ShelterScore(grid, a.Position));
                if (c != 0) return c;
                c = a.Position.X.CompareTo(b.Position.X);
                if (c != 0) return c;
                c = a.Position.Y.CompareTo(b.Position.Y);
                return c != 0 ? c : a.Position.Z.CompareTo(b.Position.Z);
            });
            foreach (var source in blocks)
            {
                string reason;
                string variant = CoreReplacementCatalogue.Variant(source, out reason);
                if (reason == null && !NpcOwned(source, r)) reason = "not owned by assigned NPC faction";
                if (reason == null && ShelterScore(grid, source.Position) < 0) reason = "no open horizontal face";
                if (reason == null && grid.WillRemoveBlockSplitGrid(source)) reason = "removal would split grid";
                if (reason != null)
                {
                    log("HQ " + r.Id + " CORE CANDIDATE REJECTED subtype=" + source.BlockDefinition.Id.SubtypeName +
                        " cell=" + source.Position + " owner=" + source.OwnerId + " reason=" + reason);
                    continue;
                }

                var original = source.GetObjectBuilder(true);
                // Preserve native type and its serialized state. In particular, keep
                // battery charge, automation settings, toolbar and custom data.
                var replacement = source.GetObjectBuilder(true);
                replacement.SubtypeName = variant;
                replacement.EntityId = 0;
                Vector3I cell = source.Position;
                string sourceType = source.BlockDefinition.Id.SubtypeName;
                try
                {
                    grid.RemoveBlock(source, true);
                    if (grid.GetCubeBlock(cell) != null)
                        throw new InvalidOperationException("original cell not cleared");
                    var added = grid.AddBlock(replacement, false);
                    if (!CoreReplacementCatalogue.IsCore(added) || added.FatBlock == null ||
                        added.Position != cell || !NpcOwned(added, r))
                        throw new InvalidOperationException("replacement did not create the expected NPC core");
                    // Preserve existing terminal name and settings for automation.
                    var control = added.FatBlock as IMyRemoteControl;
                    if (control != null) control.SetAutoPilotEnabled(false);
                    Register(r, added);
                    log("HQ " + r.Id + " replaced " + sourceType + " with " + variant);
                    return true;
                }
                catch (Exception ex)
                {
                    var current = grid.GetCubeBlock(cell);
                    if (CoreReplacementCatalogue.IsCore(current)) grid.RemoveBlock(current, true);
                    if (grid.GetCubeBlock(cell) == null)
                    {
                        original.EntityId = 0;
                        grid.AddBlock(original, false);
                    }
                    // Stop on mutation failure; do not make further edits to a questionable grid.
                    FailInstall(r, ex.Message);
                    return false;
                }
            }

            // No compatible replacement: retain the existing command and power blocks.
            return PlaceDedicatedCore(r, grid);
        }

        private static readonly Vector3I[] Horizontal = {
            new Vector3I(1,0,0), new Vector3I(-1,0,0), new Vector3I(0,0,1), new Vector3I(0,0,-1)
        };
        private static readonly Vector3I Up = new Vector3I(0,1,0);

        private static int ShelterScore(IMyCubeGrid grid, Vector3I cell)
        {
            int open = 0, walls = 0;
            foreach (var direction in Horizontal)
            {
                if (grid.GetCubeBlock(cell + direction) == null) open++;
                for (int i = 2; i <= 5; i++)
                    if (grid.GetCubeBlock(cell + direction * i) != null) { walls++; break; }
            }
            int roof = 0;
            for (int i = 1; i <= 5; i++)
                if (grid.GetCubeBlock(cell + Up * i) != null) { roof = 1; break; }
            return open == 0 ? -100 : walls * 4 + roof * 8 + open;
        }

        private bool PlaceDedicatedCore(TerritoryRecord r, IMyCubeGrid grid)
        {
            var faction = MyAPIGateway.Session.Factions.TryGetFactionById(r.FactionId);
            if (faction == null || faction.FounderId == 0 || !faction.IsEveryoneNpc())
            { FailInstall(r, "assigned NPC faction unavailable for dedicated core"); return false; }

            MyCubeBlockDefinition definition;
            var builder = new MyObjectBuilder_RemoteControl {
                SubtypeName = CoreReplacementCatalogue.Remote,
                Owner = faction.FounderId, BuiltBy = faction.FounderId,
                ShareMode = MyOwnershipShareModeEnum.Faction,
                BuildPercent = 1f, IntegrityPercent = 1f
            };
            if (!MyDefinitionManager.Static.TryGetCubeBlockDefinition(new MyDefinitionId(builder.TypeId, builder.SubtypeName), out definition) ||
                definition == null || definition.Size != Vector3I.One)
            { FailInstall(r, "dedicated core definition unavailable"); return false; }

            // A dedicated placement is an addition to the grid, so refuse it on
            // partially captured or otherwise non-NPC-owned structures.
            if (grid.BigOwners.Count == 0)
            { FailInstall(r, "dedicated core requires assigned NPC grid ownership"); return false; }
            foreach (long owner in grid.BigOwners)
            {
                var f = MyAPIGateway.Session.Factions.TryGetPlayerFaction(owner);
                if (f == null || f.FactionId != r.FactionId)
                { FailInstall(r, "dedicated core refused on non-NPC grid"); return false; }
            }
            foreach (long owner in grid.SmallOwners)
            {
                if (owner == 0) continue;
                var f = MyAPIGateway.Session.Factions.TryGetPlayerFaction(owner);
                if (f == null || f.FactionId != r.FactionId)
                { FailInstall(r, "dedicated core refused on partially captured grid"); return false; }
            }

            // Search existing one-cell structural floors rather than the whole grid volume.
            // Require a sheltered, roomy location above a floor, not a narrow corridor.
            Vector3I anchor = blocks.Count > 0 ? blocks[0].Position : Vector3I.Zero;
            blocks.Clear(); grid.GetBlocks(blocks, b => b.FatBlock == null);
            Vector3I best = Vector3I.Zero;
            IMySlimBlock support = null;
            int bestScore = int.MinValue;
            double bestDistance = double.MaxValue;
            foreach (var floor in blocks)
            {
                MyCubeBlockDefinition floorDefinition;
                if (!MyDefinitionManager.Static.TryGetCubeBlockDefinition(floor.BlockDefinition.Id, out floorDefinition) ||
                    floorDefinition == null || floorDefinition.Size != Vector3I.One) continue;
                Vector3I cell = floor.Position + Up;
                if (cell.X <= grid.Min.X || cell.X >= grid.Max.X ||
                    cell.Z <= grid.Min.Z || cell.Z >= grid.Max.Z ||
                    cell.Y <= grid.Min.Y || cell.Y >= grid.Max.Y) continue;
                if (grid.GetCubeBlock(cell) != null || !grid.CanAddCube(cell)) continue;
                int open = 0;
                foreach (var direction in Horizontal)
                    if (grid.GetCubeBlock(cell + direction) == null &&
                        grid.GetCubeBlock(cell + direction - Up) != null) open++;
                if (open < 3) continue;
                bool roof = false;
                for (int i = 1; i <= 4; i++)
                    if (grid.GetCubeBlock(cell + Up * i) != null) { roof = true; break; }
                if (!roof) continue;
                int score = ShelterScore(grid, cell);
                if (score < 16) continue;
                double distance = Vector3D.DistanceSquared(cell, anchor);
                if (support == null || score > bestScore || (score == bestScore &&
                    (distance < bestDistance || (distance == bestDistance &&
                    (cell.X < best.X || (cell.X == best.X && (cell.Y < best.Y ||
                    (cell.Y == best.Y && cell.Z < best.Z))))))))
                { support = floor; best = cell; bestScore = score; bestDistance = distance; }
            }
            if (support == null) { FailInstall(r, "no compatible source or sheltered vacant floor cell"); return false; }
            var point = grid.GridIntegerToWorld(best);
            var nearby = new HashSet<IMyEntity>();
            var sphere = new BoundingSphereD(point, grid.GridSize);
            MyAPIGateway.Entities.GetEntities(nearby, e => e.EntityId != grid.EntityId && !e.MarkedForClose &&
                (e is IMyCharacter || e is IMyCubeGrid) && e.WorldAABB.Intersects(sphere));
            if (nearby.Count != 0)
            { log("HQ " + r.Id + " dedicated core placement deferred: cell occupied by entity"); return false; }

            builder.Min = best;
            builder.BlockOrientation = support.GetObjectBuilder(true).BlockOrientation;
            try
            {
                var added = grid.AddBlock(builder, false);
                if (!CoreReplacementCatalogue.IsCore(added) || added.Position != best || added.FatBlock == null || !NpcOwned(added, r))
                    throw new InvalidOperationException("dedicated core placement failed");
                var terminal = added.FatBlock as IMyTerminalBlock;
                if (terminal != null) terminal.CustomName = "CONQUEST - HQ Control Core";
                Register(r, added);
                log("HQ " + r.Id + " dedicated core installed at sheltered floor cell " + best);
                return true;
            }
            catch (Exception ex)
            {
                var current = grid.GetCubeBlock(best);
                if (CoreReplacementCatalogue.IsCore(current)) grid.RemoveBlock(current, true);
                FailInstall(r, ex.Message);
                return false;
            }
        }

        private static bool NpcOwned(IMySlimBlock block, TerritoryRecord r)
        {
            var owner = MyAPIGateway.Session.Factions.TryGetPlayerFaction(block.OwnerId);
            return owner != null && owner.FactionId == r.FactionId && owner.IsEveryoneNpc();
        }

        private void Register(TerritoryRecord r, IMySlimBlock block)
        {
            r.CoreInstalled = true; r.CoreInstallFailed = false; r.CoreInstallRevision = InstallRevision; r.CoreX = block.Position.X; r.CoreY = block.Position.Y; r.CoreZ = block.Position.Z;
            CampaignStorage.Save(data);
            log("HQ " + r.Id + " CORE REGISTERED cell=" + block.Position);
        }

        private void FailInstall(TerritoryRecord r, string reason)
        {
            r.CoreInstallFailed = true; r.CoreInstallRevision = InstallRevision;
            CampaignStorage.Save(data);
            log("HQ " + r.Id + " CORE INSTALL FAILED: " + reason);
            say("HQ " + r.Id + " capture core unavailable; see log.");
        }

        private void FinishPending(TerritoryRecord r, IMyCubeGrid grid, IMySlimBlock core)
        {
            long owner = r.CapturePendingBy;
            if (core.OwnerId != owner || !core.IsFullIntegrity || !core.FatBlock.IsFunctional) return;
            bool complete = grid.BigOwners.Count > 0;
            foreach (long id in grid.BigOwners) if (id != owner) complete = false;
            foreach (long id in grid.SmallOwners) if (id != 0 && id != owner) complete = false;
            if (!complete)
            {
                int next;
                if (nextAttempt.TryGetValue(r.Id, out next) && tick < next) return;
                nextAttempt[r.Id] = tick + 5;
                grid.ChangeGridOwnership(owner, r.CapturePendingFaction == 0 ?
                    MyOwnershipShareModeEnum.None : MyOwnershipShareModeEnum.Faction);
                return; // Verify ownership on a later update before awarding the territory.
            }
            r.CapturedBy = owner; r.CapturedFaction = r.CapturePendingFaction;
            r.CapturedTag = r.CapturePendingTag;
            r.CapturePendingBy = 0; r.CapturePendingFaction = 0; r.CapturePendingTag = "";
            r.HqProtected = true; r.HqSnapshot = ""; r.HqBlocked = false;
            grid.Save = true;
            grid.DisplayName = "CQ HQ " + r.Id.ToString("00", CultureInfo.InvariantCulture) + " [" + r.CapturedTag + "]";
            CampaignStorage.Save(data);
            factions.Refresh(owner);
            string message = "EARTH REGION " + r.Id.ToString("00", CultureInfo.InvariantCulture) + " CAPTURED | " + r.CapturedTag;
            log(message); say(message);
            MyAPIGateway.Utilities.ShowNotification(message, 8000, "Green");
            int remaining = 0, hostileWithoutHQ = 0;
            foreach (var region in data.Territories)
            {
                if (factions.Relationship(region) != Relation.Hostile) continue;
                remaining++;
                if (!region.HasHeadquarters) hostileWithoutHQ++;
            }
            say("Hostile territories remaining: " + remaining + " | without surveyed HQ: " + hostileWithoutHQ);
        }

        private void UpdateMarker(long identity, TerritoryRecord target, Vector3D point)
        {
            int region = target == null ? 0 : target.Id;
            var gps = MyAPIGateway.Session.GPS;
            if (gps == null) return;
            if (markerIdentity == identity && markerRegion == region)
            {
                if (region == 0) return;
                foreach (var item in gps.GetGpsList(identity))
                    if (item.Description == MarkerDescription && item.ShowOnHud &&
                        Vector3D.DistanceSquared(item.Coords, point) < 1) return;
                // Marker removed, hidden or stale: recreate from the actual registered block.
            }
            if (markerIdentity != 0)
                foreach (var item in gps.GetGpsList(markerIdentity))
                    if (item.Description == MarkerDescription) gps.RemoveGps(markerIdentity, item.Hash);
            if (markerIdentity != identity)
                foreach (var item in gps.GetGpsList(identity))
                    if (item.Description == MarkerDescription) gps.RemoveGps(identity, item.Hash);
            markerIdentity = identity; markerRegion = region;
            if (target == null) return;
            var marker = gps.Create("CQ CAPTURE CORE " + region.ToString("00", CultureInfo.InvariantCulture),
                MarkerDescription, point, true, false);
            marker.GPSColor = new Color(255, 170, 35);
            foreach (var existing in gps.GetGpsList(identity))
                if (existing.Hash == marker.Hash && existing.Description != MarkerDescription)
                { log("Capture GPS conflict; personal marker retained."); return; }
            gps.AddGps(identity, marker);
            log("HQ " + region + " CORE GPS " + point);
            say(factions.Relationship(target) == Relation.Hostile ?
                "Control Core located. Grind below ownership line, then weld until fully repaired and owned by you." :
                "Control Core located. This territory is not hostile.");
        }

        public void Stop()
        {
            if (MyAPIGateway.Session != null && markerIdentity != 0)
                UpdateMarker(markerIdentity, null, Vector3D.Zero);
        }
    }
}
