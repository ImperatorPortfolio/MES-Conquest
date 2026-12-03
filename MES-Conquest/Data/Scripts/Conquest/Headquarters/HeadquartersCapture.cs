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
        public const string CoreSubtype = "CQ_LargeControlCore";
        public const string BatteryCoreSubtype = "CQ_LargeBatteryControlCore";
        private const int InstallRevision = 3;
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

        private static bool IsCore(IMySlimBlock block)
        { return block != null && (block.BlockDefinition.Id.SubtypeName == CoreSubtype ||
            block.BlockDefinition.Id.SubtypeName == BatteryCoreSubtype); }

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
                    if (!Install(r, grid)) continue;
                }
                var core = grid.GetCubeBlock(new Vector3I(r.CoreX, r.CoreY, r.CoreZ));
                if (!IsCore(core) || core.FatBlock == null) continue;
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
            // Recover a unique existing core, even if other native remotes remain.
            blocks.Clear();
            grid.GetBlocks(blocks, b => IsCore(b) || b.FatBlock is IMyRemoteControl || b.FatBlock is IMyBatteryBlock);
            IMySlimBlock existing = null;
            int cores = 0, remotes = 0, batteries = 0;
            foreach (var block in blocks)
            {
                if (IsCore(block)) { existing = block; cores++; }
                else if (block.FatBlock is IMyRemoteControl) remotes++;
                else if (block.FatBlock is IMyBatteryBlock) batteries++;
            }
            if (cores > 1) { FailInstall(r, "multiple existing capture cores"); return false; }
            if (cores == 1)
            {
                if (!NpcOwned(existing, r)) { FailInstall(r, "unregistered core has unexpected ownership"); return false; }
                Register(r, existing); return true;
            }

            // Stable ordering, remote first, then a supported one-cell native battery.
            // P12 uses the Warfare 2 cosmetic variant exclusively; both variants share power stats.
            // Never replace a block belonging to a player or split the grid.
            blocks.Sort((a, b) => {
                int c = a.Position.X.CompareTo(b.Position.X);
                if (c != 0) return c;
                c = a.Position.Y.CompareTo(b.Position.Y);
                return c != 0 ? c : a.Position.Z.CompareTo(b.Position.Z);
            });
            IMySlimBlock source = null;
            bool battery = false;
            for (int pass = 0; pass < 2 && source == null; pass++)
            {
                foreach (var block in blocks)
                {
                    bool isBattery = block.FatBlock is IMyBatteryBlock;
                    if (pass == 0 ? !(block.FatBlock is IMyRemoteControl) : !isBattery) continue;
                    string subtype = block.BlockDefinition.Id.SubtypeName;
                    string reason = null;
                    if (isBattery && subtype != "LargeBlockBatteryBlock" && subtype != "LargeBlockBatteryBlockWarfare2")
                        reason = "unsupported battery variant";
                    else if (block.FatBlock == null || block.FatBlock.Min != block.FatBlock.Max)
                        reason = "not a single-cell block";
                    else if (!NpcOwned(block, r)) reason = "not owned by assigned NPC faction";
                    else if (grid.WillRemoveBlockSplitGrid(block)) reason = "removal would split grid";
                    if (reason != null)
                    {
                        log("HQ " + r.Id + " CORE CANDIDATE REJECTED subtype=" + subtype +
                            " cell=" + block.Position + " owner=" + block.OwnerId + " reason=" + reason);
                        continue;
                    }
                    source = block; battery = isBattery; break;
                }
            }
            if (source == null)
            {
                FailInstall(r, "no safe NPC-owned one-cell remote or compatible battery; remotes=" + remotes + " batteries=" + batteries);
                return false;
            }

            var original = source.GetObjectBuilder(true);
            MyObjectBuilder_CubeBlock replacement;
            if (battery)
            {
                // Preserve original charge, mode and Enabled fields with the native battery builder.
                replacement = source.GetObjectBuilder(true);
                if (!(replacement is MyObjectBuilder_BatteryBlock))
                { FailInstall(r, "battery builder type mismatch"); return false; }
                replacement.SubtypeName = BatteryCoreSubtype;
            }
            else
            {
                replacement = new MyObjectBuilder_RemoteControl {
                    SubtypeName = CoreSubtype,
                    Min = original.Min,
                    BlockOrientation = original.BlockOrientation,
                    ColorMaskHSV = original.ColorMaskHSV,
                    Owner = original.Owner,
                    BuiltBy = original.BuiltBy,
                    ShareMode = original.ShareMode
                };
            }
            replacement.EntityId = 0;
            replacement.BuildPercent = original.BuildPercent;
            replacement.IntegrityPercent = original.IntegrityPercent;
            MyCubeBlockDefinition definition;
            if (!MyDefinitionManager.Static.TryGetCubeBlockDefinition(new MyDefinitionId(replacement.TypeId, replacement.SubtypeName), out definition) ||
                definition == null || definition.Size != Vector3I.One)
            { FailInstall(r, "capture core definition missing or not one cell: " + replacement.SubtypeName); return false; }
            Vector3I cell = source.Position;
            string sourceType = source.BlockDefinition.Id.SubtypeName;
            try
            {
                grid.RemoveBlock(source, true);
                var added = grid.AddBlock(replacement, false);
                if (!IsCore(added) || added.FatBlock == null || added.Position != cell || !NpcOwned(added, r))
                    throw new InvalidOperationException("replacement did not create the expected NPC core");
                var control = added.FatBlock as IMyRemoteControl;
                if (control != null) control.SetAutoPilotEnabled(false);
                var terminal = added.FatBlock as IMyTerminalBlock;
                if (terminal != null) terminal.CustomName = "CONQUEST - HQ Control Core";
                Register(r, added);
                log("HQ " + r.Id + " replaced " + sourceType + " with " + replacement.SubtypeName);
                return true;
            }
            catch (Exception ex)
            {
                var current = grid.GetCubeBlock(cell);
                // Remove only the core we just attempted to install, not unrelated blocks.
                if (IsCore(current)) grid.RemoveBlock(current, true);
                if (grid.GetCubeBlock(cell) == null)
                {
                    original.EntityId = 0;
                    grid.AddBlock(original, false);
                }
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
