using System;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyPhysicalAssets
    {
        private const double LineReturnPortReach=450;

        // A failed native Board may not have added strategic Cargo yet.
        // Discover the squad by its durable physical voyage journal, not by
        // asking the player to choose a new unit or by inventing missing bots.
        internal long LineOperationForVoyage(GalaxyCampaignSave s,long voyageId)
        {
            if(s==null)return 0;
            EnsureLineTransfers(s);
            var manifest=lineTransfers.Records.Find(m=>m.Voyage==voyageId);
            return manifest==null?0:manifest.Operation;
        }

        private bool TryLineOriginPort(GalaxyCampaignSave s,GalaxyExpedition route,long faction,
            IMyCubeGrid carrier,out GalaxyWorld world,out Vector3D landing,out int sector)
        {
            world=GalaxyCampaignRules.Find(s,route.Origin);
            landing=Vector3D.Zero;sector=-1;
            var port=s.Operations.Find(x=>x.Id==route.LaunchSite&&x.Owner==route.Owner&&
                x.World==route.Origin&&x.Kind==(int)InstallationKind.OrbitalPort);
            if(world==null||port==null||port.Home<0||port.Home>=world.Control.Length||
                world.Control[port.Home]!=route.Owner||!GalaxyProduction.Active(s,world,port)||
                !JackalParkedAtOrigin(s,route,carrier))
                return false;
            GalaxyPhysicalAssetRecord dock;
            if(!byId.TryGetValue(port.Id,out dock)||dock.Faction!=faction||!dock.Surveyed)return false;
            var structure=Grid(dock);
            if(structure==null||!SafeOwner(structure,faction,true,true))return false;
            var here=carrier.GetPosition();
            if(Vector3D.DistanceSquared(here,structure.GetPosition())>LineReturnPortReach*LineReturnPortReach)
                return false;
            if(TerritorialControl.Region(Vector3D.Normalize(here-world.Centre))!=port.Home)return false;
            landing=here;sector=port.Home;
            return true;
        }

        private static bool LineReturnMemberReady(GalaxyPhysicalAssetRecord rec,IMyCubeGrid carrier,
            GalaxyLineSeatBinding b,Vector3D landing,out Sandbox.ModAPI.IMyCockpit chair,out IMyCharacter bot)
        {
            chair=BoundJackalSeat(carrier,b);bot=LineMember(rec,b.Character);
            if(bot==null)return false;
            if(LineSeated(chair,bot))return true;
            // A journal can be only partially boarded. An original member
            // already standing near the same returned carrier needs no move.
            // If seated elsewhere or missing, stop; that isn't proof of loss.
            return bot.Parent==null&&Vector3D.DistanceSquared(bot.GetPosition(),landing)<=LineSeatReach*LineSeatReach;
        }

        internal string ReturnLineTroops(GalaxyCampaignSave s,long operationId,long voyageId,IMyCubeGrid carrier,
            out Vector3D post,out int sector)
        {
            post=Vector3D.Zero;sector=-1;
            GalaxyOperation op;GalaxyExpedition route;GalaxyPhysicalAssetRecord rec;
            if(!TryLineTransport(s,operationId,voyageId,carrier,out op,out route,out rec)||
                !GalaxyExpeditions.Open(route)||op.World!=route.Origin||
                route.Cargo.Count>1||route.Cargo.Count==1&&!route.Cargo.Contains(operationId))
                return "Return the original paid line squad in its commissioned Jackal.";
            var manifest=LineManifest(s,operationId);
            if(manifest==null||manifest.Voyage!=voyageId||manifest.Carrier!=carrier.EntityId||
                manifest.Faction!=rec.Faction||manifest.Destination!=route.Destination)
                return "There is no matching native passenger manifest for this return.";
            if(!manifest.OriginReturn&&manifest.Phase>=LineUnloading)
                return "Destination disembarkation has already begun; complete that delivery.";
            GalaxyWorld world;Vector3D landing;
            if(!LineCommanderNear(rec.Faction,carrier)||
                !TryLineOriginPort(s,route,rec.Faction,carrier,out world,out landing,out sector))
                return "Land the exact Jackal within 450 m of the original working launch complex, in its own sector.";
            var staging=Grid(rec);
            if(staging!=null)
            {
                if(staging.EntityId!=manifest.Staging||staging.EntityId==carrier.EntityId||
                    !SafeOwner(staging,rec.Faction,true)||
                    Vector3D.DistanceSquared(staging.GetPosition(),landing)>LineApproach*LineApproach||
                    TerritorialControl.Region(Vector3D.Normalize(staging.GetPosition()-world.Centre))!=sector)
                    return "Keep the original standalone staging craft nearby and in the origin sector.";
                post=staging.GetPosition();
            }
            else
            {
                if(string.IsNullOrEmpty(rec.Snapshot)||!rec.Closing&&rec.Grid!=0)
                    return "The original staging archive is missing; the squad stays registered for recovery.";
                post=landing;
            }
            if(manifest.Phase==LineUnloaded)
            {
                // A failed strategic commit is retryable without detaching
                // any passenger a second time or relocating the same unit.
                if(Vector3D.DistanceSquared(post,manifest.Landing)>2.25)
                    return "Return to the recorded recovery location to finish posting the squad.";
                post=manifest.Landing;return null;
            }
            if(manifest.OriginReturn&&Vector3D.DistanceSquared(post,manifest.Landing)>2.25)
                return "Return to the recorded recovery location to resume unloading.";
            foreach(var b in manifest.Seats)
            {
                if(b.Released)continue;
                Sandbox.ModAPI.IMyCockpit chair;IMyCharacter bot;
                if(!LineReturnMemberReady(rec,carrier,b,landing,out chair,out bot))
                    return "An original squad member is absent. None was recreated or counted as a casualty.";
            }
            if(!manifest.OriginReturn)
            {
                manifest.OriginReturn=true;manifest.Phase=LineUnloading;manifest.Landing=post;
                SaveLineTransfers();
            }
            foreach(var b in manifest.Seats)
            {
                if(b.Released)continue;
                Sandbox.ModAPI.IMyCockpit chair;IMyCharacter bot;
                if(!LineReturnMemberReady(rec,carrier,b,landing,out chair,out bot))
                    return "Recovery paused. Keep the Jackal landed and locate the original squad member.";
                // The exact numbered seat ID plus immutable paid character
                // identity must agree. Never touch another occupant.
                if(LineSeated(chair,bot))chair.RemovePilot();
                if(LineSeated(chair,bot)||bot.Parent!=null)
                    return "An original squad member could not clear their seat. Clear the exit and retry.";
                b.Released=true;SaveLineTransfers();
            }
            manifest.Phase=LineUnloaded;SaveLineTransfers();
            post=manifest.Landing;
            log("GALAXY TROOP TRANSFER "+route.Id+" recovered the original line squad "+op.Id+" at the launch complex");
            return null;
        }

        internal void FinishLineOriginReturn(long operationId,long voyageId)
        {
            var s=runtime.State;
            if(s==null)return;
            var manifest=LineManifest(s,operationId);
            if(manifest==null||manifest.Voyage!=voyageId||!manifest.OriginReturn||manifest.Phase!=LineUnloaded)return;
            var op=s.Operations.Find(x=>x.Id==operationId);
            var route=s.Expeditions.Find(x=>x.Id==voyageId);
            if(op==null||route==null||route.Kind!=GalaxyExpeditions.Dropship||GalaxyExpeditions.Open(route)||
                route.Cargo.Contains(operationId)||op.Owner!=route.Owner||op.World!=route.Origin)return;
            var origin=GalaxyCampaignRules.Find(s,route.Origin);
            if(origin==null||TerritorialControl.Region(Vector3D.Normalize(manifest.Landing-origin.Centre))!=op.Home)return;
            Ensure(s);
            GalaxyPhysicalAssetRecord rec;
            if(!byId.TryGetValue(operationId,out rec)||rec.Faction!=manifest.Faction)return;
            var staging=Grid(rec);
            if(staging==null)
            {
                if(string.IsNullOrEmpty(rec.Snapshot)||!rec.Closing&&rec.Grid!=0)return;
                rec.Grid=0;rec.Closing=false;rec.Position=manifest.Landing;Save();
            }
            else
            {
                if(staging.EntityId!=manifest.Staging||!SafeOwner(staging,rec.Faction,true))return;
                // Keep the already existing native grid. A recovered interrupted
                // board may have written a snapshot before its close was issued.
                if(rec.Closing){rec.Closing=false;rec.Snapshot=null;Save();}
            }
            lineTransfers.Records.Remove(manifest);SaveLineTransfers();
        }
    }
}
