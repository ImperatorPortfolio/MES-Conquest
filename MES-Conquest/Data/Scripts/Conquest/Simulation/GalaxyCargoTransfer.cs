using System;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Ingame;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyPhysicalAssets
    {
        private const string AtlasClamp="CQ Carrier | Payload clamp";
        private bool LiveGridCargo(GalaxyCampaignSave s,GalaxyExpedition route,long cargoId,out GalaxyOperation op,out IMyCubeGrid grid)
        {
            op=null;grid=null;
            if(route==null||cargoId==0)return false;
            op=s.Operations.Find(x=>x.Id==cargoId&&x.Owner==route.Owner&&x.World==route.Origin&&
                (x.Kind==GalaxyOperations.Scout||x.Kind==GalaxyOperations.Prospector));
            GalaxyPhysicalAssetRecord record;
            if(op==null||op.Ready>s.Turn||op.Target>=0||op.Returning||
                op.Kind==GalaxyOperations.Scout&&!GalaxyScout.IsOwnReady(op,s.Turn)||
                !byId.TryGetValue(cargoId,out record)||record.Faction!=s.Factions[route.Owner].NativeId)return false;
            var live=Grid(record);
            if(live==null||live.Closed||live.MarkedForClose||live.IsStatic||
                !SafeOwner(live,record.Faction,true,true))return false;
            grid=live;return true;
        }

        internal bool GridCargoAttached(GalaxyCampaignSave s,GalaxyExpedition route,long carrier,long cargoId,out long payloadGrid)
        {
            payloadGrid=0;
            GalaxyOperation op;IMyCubeGrid payload,ship;
            if(route==null||route.Kind!=GalaxyExpeditions.GridCarrier||!TryCargoCarrier(carrier,route,out ship)||
                !LiveGridCargo(s,route,cargoId,out op,out payload))return false;
            var clamp=AtlasPayloadClamp(ship);
            if(clamp==null||!clamp.IsWorking||clamp.Status!=MyShipConnectorStatus.Connected||
                clamp.OtherConnector==null||clamp.OtherConnector.CubeGrid.EntityId!=payload.EntityId)return false;
            payloadGrid=payload.EntityId;return true;
        }

        internal bool GridCargoRecovered(GalaxyCampaignSave s,GalaxyExpedition route,long carrier,long cargoId)
        {
            GalaxyOperation unit;IMyCubeGrid payload,ship;
            if(!TryCargoCarrier(carrier,route,out ship)||!LiveGridCargo(s,route,cargoId,out unit,out payload)||
                Vector3D.DistanceSquared(payload.GetPosition(),ship.GetPosition())>200*200||
                !SafeOwner(payload,s.Factions[route.Owner].NativeId,true))return false;
            var w=GalaxyCampaignRules.Find(s,route.Origin);
            var p=runtime.Surface(route.Origin);
            if(w==null||p==null||w.Control[unit.Home]!=unit.Owner||!GalaxyFronts.Supplied(s,unit.Owner,w,unit.Home))return false;
            var at=payload.GetPosition();var offset=at-w.Centre;
            if(offset.LengthSquared()<1||TerritorialControl.Region(Vector3D.Normalize(offset))!=unit.Home||
                Vector3D.DistanceSquared(at,p.ProjectSurface(at))>120*120)return false;
            var clamp=AtlasPayloadClamp(ship);
            return clamp!=null&&clamp.Status!=MyShipConnectorStatus.Connected&&
                ((VRage.Game.ModAPI.Ingame.IMyCubeGrid)payload).LinearVelocity.LengthSquared()<16;
        }

        internal bool GridCargoReleased(GalaxyCampaignSave s,GalaxyExpedition route,long carrier,long cargoId,long world,int cell)
        {
            if(route==null||route.Kind!=GalaxyExpeditions.GridCarrier||route.Destination!=world||route.DestinationCell!=cell||
                !GalaxyExpeditions.HoldsCargo(s,cargoId))return false;
            GalaxyOperation op;IMyCubeGrid payload,ship;
            if(!TryCargoCarrier(carrier,route,out ship)||!LiveGridCargo(s,route,cargoId,out op,out payload)||
                Vector3D.DistanceSquared(payload.GetPosition(),ship.GetPosition())>200*200||
                !SafeOwner(payload,s.Factions[route.Owner].NativeId,true))return false;
            var clamp=AtlasPayloadClamp(ship);
            if(clamp==null||clamp.Status==MyShipConnectorStatus.Connected)return false;
            var w=GalaxyCampaignRules.Find(s,world);
            var planet=runtime.Surface(world);
            if(w==null||planet==null)return false;
            var point=payload.GetPosition();
            var offset=point-w.Centre;
            if(offset.LengthSquared()<1||TerritorialControl.Region(Vector3D.Normalize(offset))!=cell)return false;
            return Vector3D.DistanceSquared(point,planet.ProjectSurface(point))<120*120&&
                ((VRage.Game.ModAPI.Ingame.IMyCubeGrid)payload).LinearVelocity.LengthSquared()<16;
        }
    }
}
