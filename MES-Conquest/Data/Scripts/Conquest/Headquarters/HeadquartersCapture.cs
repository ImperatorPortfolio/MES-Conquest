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
        { return block != null && block.BlockDefinition.Id.SubtypeName == CoreSubtype; }

        public void Update(Vector3D position, long identity)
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
                    if (r.CoreInstallFailed) continue;
                    if (!Install(r, grid)) continue;
                }
                var core = grid.GetCubeBlock(new Vector3I(r.CoreX, r.CoreY, r.CoreZ));
                if (!IsCore(core) || core.FatBlock == null) continue;
                if (r.CapturePendingBy != 0)
                {
                    FinishPending(r, grid, core);
                    continue;
                }
                if (factions.Relationship(r) != Relation.Hostile) continue;
                Vector3D point = core.FatBlock.GetPosition();
                double distance = Vector3D.DistanceSquared(position, point);
                if (distance < nearest)
                { nearest = distance; target = r; markerPosition = point; }
                if (core.OwnerId != identity || !core.IsFullIntegrity || !core.FatBlock.IsFunctional) continue;
                // The native grind-and-reweld ownership mechanic is the proof of capture.
                // Require the actual engineer, not a spectator camera, near the objective.
                if (distance > 50 * 50) continue;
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
            // Recover an already-added core if a save occurred between placement and registration.
            blocks.Clear(); grid.GetBlocks(blocks, b => IsCore(b) || b.FatBlock is IMyRemoteControl);
            IMySlimBlock existing = null, remote = null;
            int cores = 0, remotes = 0;
            foreach (var block in blocks)
            {
                if (IsCore(block)) { existing = block; cores++; }
                else { remote = block; remotes++; }
            }
            if (cores == 1 && remotes == 0)
            {
                var existingOwner = MyAPIGateway.Session.Factions.TryGetPlayerFaction(existing.OwnerId);
                if (existingOwner == null || existingOwner.FactionId != r.FactionId)
                { FailInstall(r, "unregistered core has unexpected ownership"); return false; }
                Register(r, existing); return true;
            }
            if (cores != 0 || remotes != 1 || remote.FatBlock == null ||
                remote.FatBlock.Min != remote.FatBlock.Max || grid.WillRemoveBlockSplitGrid(remote))
            { FailInstall(r, "expected exactly one replaceable single-cell remote control"); return false; }
            var owner = MyAPIGateway.Session.Factions.TryGetPlayerFaction(remote.OwnerId);
            if (owner == null || owner.FactionId != r.FactionId)
            { FailInstall(r, "remote control not owned by the registered NPC faction"); return false; }
            var original = remote.GetObjectBuilder(true);
            // Fresh builder: do not inherit waypoint, toolbar or drone AI state.
            var replacement = new MyObjectBuilder_RemoteControl {
                SubtypeName = CoreSubtype,
                Min = original.Min,
                BlockOrientation = original.BlockOrientation,
                ColorMaskHSV = original.ColorMaskHSV,
                Owner = original.Owner,
                BuiltBy = original.BuiltBy,
                ShareMode = original.ShareMode,
                BuildPercent = 1f,
                IntegrityPercent = 1f
            };
            MyCubeBlockDefinition definition;
            if (!MyDefinitionManager.Static.TryGetCubeBlockDefinition(new MyDefinitionId(replacement.TypeId, CoreSubtype), out definition) ||
                definition == null || definition.Size != Vector3I.One)
            { FailInstall(r, "capture core definition missing or not one cell"); return false; }
            Vector3I cell = remote.Position;
            try
            {
                grid.RemoveBlock(remote, true);
                var added = grid.AddBlock(replacement, false);
                if (!IsCore(added) || added.FatBlock == null || added.Position != cell)
                    throw new InvalidOperationException("replacement did not create the expected core");
                var control = added.FatBlock as IMyRemoteControl;
                if (control != null) control.SetAutoPilotEnabled(false);
                var terminal = added.FatBlock as IMyTerminalBlock;
                if (terminal != null) terminal.CustomName = "CONQUEST - HQ Control Core";
                Register(r, added);
                return true;
            }
            catch (Exception ex)
            {
                // Never overwrite an occupied cell. Restore original remote if placement failed.
                if (grid.GetCubeBlock(cell) == null)
                {
                    original.EntityId = 0;
                    grid.AddBlock(original, false);
                }
                FailInstall(r, ex.Message);
                return false;
            }
        }

        private void Register(TerritoryRecord r, IMySlimBlock block)
        {
            r.CoreInstalled = true; r.CoreX = block.Position.X; r.CoreY = block.Position.Y; r.CoreZ = block.Position.Z;
            CampaignStorage.Save(data);
            log("HQ " + r.Id + " CORE REGISTERED cell=" + block.Position);
        }

        private void FailInstall(TerritoryRecord r, string reason)
        {
            r.CoreInstallFailed = true;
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
            if (markerIdentity == identity && markerRegion == region) return;
            var gps = MyAPIGateway.Session.GPS;
            if (gps == null) return;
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
            say("Control Core located. Grind below ownership line, then weld until fully repaired and owned by you.");
        }

        public void Stop()
        {
            if (MyAPIGateway.Session != null && markerIdentity != 0)
                UpdateMarker(markerIdentity, null, Vector3D.Zero);
        }
    }
}
