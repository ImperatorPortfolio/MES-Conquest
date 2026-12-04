using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Ingame;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyPhysicalAssets
    {
        private const string CargoClampName="CQ Carrier | Payload clamp";
        private const string CargoStores="CQ Carrier | Tie-down kit and service stores";
        private const string CargoSquadStores="CQ Troop | Squad stores";
        private const double CargoFootY=3.25;
        private sealed class CargoFrame
        {
            internal readonly string Prefab,Display;
            internal readonly bool Atlas;
            internal readonly int CockpitZ,ServiceZ;
            internal readonly double FootHalfX,NoseFootZ,AftFootZ,HalfX,NoseZ,AftZ;
            internal CargoFrame(string prefab,string display,bool atlas,int cockpitZ,int serviceZ,
                double footX,double noseFootZ,double aftFootZ,double halfX,double noseZ,double aftZ)
            {
                Prefab=prefab;Display=display;Atlas=atlas;CockpitZ=cockpitZ;ServiceZ=serviceZ;
                FootHalfX=footX;NoseFootZ=noseFootZ;AftFootZ=aftFootZ;HalfX=halfX;NoseZ=noseZ;AftZ=aftZ;
            }
        }
        // Native half-metre cells. These are authored bounds; voxel tests use the
        // four actual shoe positions, not the bounding box's bottom.
        private static readonly CargoFrame JackalFrame=
            new CargoFrame("CQ_TroopDropship","Jackal Troop Dropship",false,-13,-4,3.5,-5.5,6.5,6.75,-8.25,11.75);
        private static readonly CargoFrame AtlasFrame=
            new CargoFrame("CQ_HeavyGridCarrier","Atlas Heavy Grid Carrier",true,-14,-7,5,-5.5,6,8.25,-9.75,11.25);
        private readonly Dictionary<long,int> cargoApronCursor=new Dictionary<long,int>();

        private static CargoFrame CargoModel(int kind)
        {return kind==GalaxyExpeditions.Dropship?JackalFrame:kind==GalaxyExpeditions.GridCarrier?AtlasFrame:null;}
        private static string CargoSeatName(int index)
        {return "CQ Troop | Seat "+index.ToString("00",CultureInfo.InvariantCulture);}
        private static bool CargoTemplate(MyObjectBuilder_CubeGrid b,CargoFrame f)
        {
            if(f==null||b==null||b.GridSizeEnum!=MyCubeSize.Small||b.CubeBlocks==null||
                !ColonyBlock(b,"SmallBlockCockpit",-1,2,f.CockpitZ-1)||
                !ColonyBlock(b,"SmallBlockRemoteControl",-2,2,f.CockpitZ)||
                !ColonyBlock(b,"ConnectorMedium",-1,-4,f.ServiceZ)||
                !ColonyBlock(b,"SmallBlockMediumContainer",-1,2,-8))return false;
            for(int side=-1;side<=1;side+=2)
            {
                int x=(int)(side*f.FootHalfX*2);
                if(!ColonyBlock(b,"SmallBlockLandingGear",x,-6,(int)(f.NoseFootZ*2)-1)||
                    !ColonyBlock(b,"SmallBlockLandingGear",x,-6,(int)(f.AftFootZ*2)-1))return false;
            }
            if(f.Atlas)
            {
                return b.CubeBlocks.Exists(t=>t!=null&&t.SubtypeName=="ConnectorSmall"&&t.Min.X==1&&
                    t.Min.Y==4&&t.Min.Z==6&&t.BlockOrientation.Forward==Base6Directions.Direction.Up);
            }
            for(int row=0;row<6;row++)
            {
                if(!ColonyBlock(b,"PassengerSeatSmallNew",-5,2,-8+row*4)||
                    !ColonyBlock(b,"PassengerSeatSmallNew",3,2,-8+row*4))return false;
            }
            return true;
        }
        private static MyObjectBuilder_CubeGrid CargoDefinition(CargoFrame f)
        {
            var manager=MyDefinitionManager.Static;
            if(f==null||manager==null)return null;
            var def=manager.GetPrefabDefinition(f.Prefab);
            return def==null||def.CubeGrids==null||def.CubeGrids.Length!=1||
                !CargoTemplate(def.CubeGrids[0],f)?null:def.CubeGrids[0];
        }
        internal static bool CargoCarrierAvailable(int kind)
        {
            return CargoDefinition(CargoModel(kind))!=null;
        }
        private static string CargoCarrierName(GalaxyCampaignSave s,GalaxyExpedition r,CargoFrame f)
        {
            return "Conquest "+f.Display+" [CQX:"+s.Seed.ToString("X16",CultureInfo.InvariantCulture)+
                ":"+r.Id.ToString(CultureInfo.InvariantCulture)+"]";
        }
        // Expose the exact connector/seat blocks, but do not move, board,
        // authorize, or unlatch any cargo in the carrier commissioning layer.
        internal static Sandbox.ModAPI.IMyShipConnector AtlasPayloadClamp(IMyCubeGrid grid)
        {
            return grid==null?null:ColonyTerminal(grid,1,4,6,CargoClampName,"ConnectorSmall") as Sandbox.ModAPI.IMyShipConnector;
        }
        internal static Sandbox.ModAPI.IMyCockpit JackalPassengerSeat(IMyCubeGrid grid,int index)
        {
            if(grid==null||index<1||index>12)return null;
            int row=(index-1)/2;
            return ColonyTerminal(grid,(index%2==1?-5:3),2,-8+row*4,CargoSeatName(index),"PassengerSeatSmallNew") as Sandbox.ModAPI.IMyCockpit;
        }
        private bool CargoSignature(GalaxyCampaignSave s,GalaxyExpedition r,CargoFrame f,IMyCubeGrid grid)
        {
            if(grid==null||grid.Closed||grid.MarkedForClose||grid.IsStatic||grid.DisplayName!=CargoCarrierName(s,r,f)||
                r.Owner<0||r.Owner>=s.Factions.Count||s.Factions[r.Owner].NativeId==0||
                !SafeOwner(grid,s.Factions[r.Owner].NativeId,true,true)||
                !(ColonyTerminal(grid,-1,2,f.CockpitZ-1,ColonyPilotSeat,"SmallBlockCockpit") is Sandbox.ModAPI.IMyCockpit)||
                !(ColonyTerminal(grid,-2,2,f.CockpitZ,ColonyControl,"SmallBlockRemoteControl") is Sandbox.ModAPI.IMyRemoteControl)||
                !(ColonyTerminal(grid,-1,-4,f.ServiceZ,ColonyService,"ConnectorMedium") is Sandbox.ModAPI.IMyShipConnector)||
                !(ColonyTerminal(grid,-1,2,-8,f.Atlas?CargoStores:CargoSquadStores,"SmallBlockMediumContainer") is Sandbox.ModAPI.IMyCargoContainer))
                return false;
            // Exact native ID already binds a commissioned hull; one damaged
            // troop seat cannot turn that hull into a counterfeit or a duplicate.
            if(r.Carrier!=0)return true;
            if(f.Atlas)return AtlasPayloadClamp(grid)!=null;
            for(int seat=1;seat<=12;seat++)if(JackalPassengerSeat(grid,seat)==null)return false;
            return true;
        }
        internal bool TryCargoCarrier(long carrier,GalaxyExpedition r,out IMyCubeGrid grid)
        {
            grid=null;
            var s=runtime.State;var frame=r==null?null:CargoModel(r.Kind);
            if(s==null||frame==null||carrier==0||r.Carrier!=0&&r.Carrier!=carrier)return false;
            var candidate=Entity(carrier) as IMyCubeGrid;
            if(!CargoSignature(s,r,frame,candidate))return false;
            grid=candidate;return true;
        }

        internal string CommissionCargoCarrier(GalaxyCampaignSave s,GalaxyExpedition r,Vector3D player,out long id)
        {
            id=0;
            var f=r==null?null:CargoModel(r.Kind);
            if(s==null||f==null||!GalaxyExpeditions.AwaitingCargoCommission(r)||r.Paid<=0||r.Carrier!=0||
                r.Owner<0||r.Owner>=s.Factions.Count||s.Factions[r.Owner].Defeated||!s.Factions[r.Owner].Player||
                !s.Expeditions.Contains(r))
                return "This paid cargo carrier is not ready to commission.";
            var session=MyAPIGateway.Session;var user=session==null?null:session.Player;
            var faction=user==null?null:session.Factions.TryGetPlayerFaction(user.IdentityId);
            if(faction==null||faction.FactionId!=s.Factions[r.Owner].NativeId||
                MyAPIGateway.Multiplayer!=null&&!MyAPIGateway.Multiplayer.IsServer)
                return "Only the commissioning faction's host can place this carrier.";
            var source=CargoDefinition(f);
            if(source==null)return "The dedicated "+f.Display+" prefab is missing or incompatible.";
            var launch=s.Operations.Find(x=>x.Id==r.LaunchSite&&x.Owner==r.Owner&&
                x.World==r.Origin&&x.Kind==(int)InstallationKind.OrbitalPort);
            var w=GalaxyCampaignRules.Find(s,r.Origin);var planet=runtime.Surface(r.Origin);
            if(w==null||planet==null||launch==null||!GalaxyProduction.Active(s,w,launch))
                return "An active, supplied launch complex is required.";
            Ensure(s);
            Vector3D position;
            if(!TryFixedPosition(launch.Id,out position)||Vector3D.DistanceSquared(player,position)>ColonyDockReach*ColonyDockReach)
                return "Approach within 1.8 km of the launch complex's verified site.";
            GalaxyPhysicalAssetRecord rec;
            if(!byId.TryGetValue(launch.Id,out rec)||Grid(rec)==null||
                !SafeOwner(Grid(rec),faction.FactionId,true,true))
                return "Wait for the owned launch-complex grid to finish streaming.";

            // Recover, never clone, a native hull that survived before the save
            // of its ID. No payload, squad, kit or restock is generated here.
            string name=CargoCarrierName(s,r,f);
            var matches=new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(matches,e=>e is IMyCubeGrid&&!e.MarkedForClose&&((IMyCubeGrid)e).DisplayName==name);
            if(matches.Count!=0)
            {
                if(matches.Count!=1)return "Several native grids claim this expedition; none was commissioned.";
                foreach(var e in matches)
                {
                    var existing=e as IMyCubeGrid;
                    if(!CargoSignature(s,r,f,existing))return "The tagged native carrier is modified or no longer yours.";
                    id=existing.EntityId;
                }
                return null;
            }
            MatrixD pose;
            if(!TryCargoApron(w,planet,r,f,launch.Home,position,player,out pose))
                return "No supported cargo apron in this survey batch. Retry to survey more ground.";
            var builder=MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(
                MyAPIGateway.Utilities.SerializeToXML(source));
            if(!CargoTemplate(builder,f))return "The carrier template could not be cloned.";
            builder.DisplayName=name;builder.IsStatic=false;
            builder.PositionAndOrientation=new VRage.MyPositionAndOrientation(pose.Translation,(Vector3)pose.Forward,(Vector3)pose.Up);
            builder.LinearVelocity=Vector3.Zero;builder.AngularVelocity=Vector3.Zero;
            foreach(var b in builder.CubeBlocks)
            {b.Owner=user.IdentityId;b.BuiltBy=user.IdentityId;b.ShareMode=MyOwnershipShareModeEnum.Faction;}
            int expected=builder.CubeBlocks.Count;
            MyAPIGateway.Entities.RemapObjectBuilder(builder);
            var grid=MyAPIGateway.Entities.CreateFromObjectBuilderAndAdd(builder) as IMyCubeGrid;
            if(grid==null)return "The native engine did not create the carrier.";
            grid.Save=false;
            try
            {
                facilityBlocks.Clear();grid.GetBlocks(facilityBlocks);
                if(facilityBlocks.Count!=expected||!CargoSignature(s,r,f,grid)||
                    Vector3D.DistanceSquared(grid.GetPosition(),pose.Translation)>6.25)
                {
                    grid.Close();return "The native carrier failed placement or ownership verification.";
                }
            }
            catch(Exception e)
            {
                grid.Close();log("GALAXY EXPEDITION "+r.Id+" cargo commissioning failed: "+e.Message);
                return "The native carrier could not be commissioned.";
            }
            grid.Save=true;id=grid.EntityId;cargoApronCursor.Remove(r.Id);
            log("GALAXY EXPEDITION "+r.Id+" commissioned "+f.Prefab+" grid="+id+" at "+grid.GetPosition());
            return null;
        }
        private bool TryCargoApron(GalaxyWorld w,EarthPlanet planet,GalaxyExpedition r,CargoFrame f,
            int sector,Vector3D site,Vector3D player,out MatrixD pose)
        {
            pose=MatrixD.Identity;
            var root=Vector3D.Normalize(site-w.Centre);var tangent=SurfaceSiteSurvey.Forward(root);
            var cross=Vector3D.Cross(root,tangent);int cursor,deep=0;
            cargoApronCursor.TryGetValue(r.Id,out cursor);
            double frameZ=Math.Max(-f.NoseZ,f.AftZ),clearance=f.Atlas?21:19;
            for(int i=0;i<24&&deep<3;i++)
            {
                int entry=(cursor+++(int)(r.Id%12))%96;
                double theta=(entry%12)*Math.PI/6+(entry/12%2)*Math.PI/12,dist=75+52*(entry/12);
                var outward=tangent*Math.Cos(theta)+cross*Math.Sin(theta);
                var up=Vector3D.Normalize(root+outward*dist/w.Radius);
                if(TerritorialControl.Region(up)!=sector)continue;
                Vector3D ground;
                if(!SurfaceSiteSurvey.Fit(up,w.Radius,planet.Surface,f.HalfX+.75,frameZ+.75,out ground)||
                    Vector3D.DistanceSquared(ground,player)>ColonyDockReach*ColonyDockReach||
                    Blocked(ground+up*2,clearance))continue;
                deep++;
                var forward=Vector3D.Normalize(outward-up*Vector3D.Dot(outward,up));
                var frame=MatrixD.CreateWorld(ground,forward,up);
                double low=double.MaxValue,high=double.MinValue;
                bool clear=true;
                for(int side=-1;side<=1;side+=2)
                for(int foot=0;foot<2;foot++)
                for(int dz=-1;dz<=1;dz++)
                {
                    double z=(foot==0?f.NoseFootZ:f.AftFootZ)+.5*dz;
                    var shoe=Voxel(planet,ground+frame.Right*(side*f.FootHalfX)-frame.Forward*z,up);
                    if(!shoe.HasValue){clear=false;continue;}
                    double h=Vector3D.Dot(shoe.Value-ground,up);
                    low=Math.Min(low,h);high=Math.Max(high,h);
                }
                if(!clear||double.IsNaN(high)||double.IsInfinity(high)||high-low>.40||Math.Abs(high)>5)continue;
                for(int x=0;x<=8&&clear;x++)
                for(int z=0;z<=10&&clear;z++)
                {
                    var hit=Voxel(planet,ground+frame.Right*(f.HalfX*(x*.25-1))-
                        frame.Forward*(f.NoseZ+(f.AftZ-f.NoseZ)*z*.1),up);
                    if(!hit.HasValue||Vector3D.Dot(hit.Value-ground,up)>high+.13)clear=false;
                }
                if(!clear)continue;
                frame.Translation=ground+up*(CargoFootY+high+.18);
                if(Blocked(frame.Translation,clearance))continue;
                pose=frame;return true;
            }
            cargoApronCursor[r.Id]=cursor%96;
            return false;
        }
        private bool OnlyCargoLink(IMyCubeGrid grid,long payload)
        {
            if(MyAPIGateway.GridGroups==null)return false;
            linked.Clear();MyAPIGateway.GridGroups.GetGroup(grid,GridLinkTypeEnum.Physical,linked);
            bool payloadFound=payload==0;
            foreach(var g in linked)
            {
                if(g.EntityId==grid.EntityId)continue;
                if(g.EntityId!=payload)return false;
                payloadFound=true;
            }
            return payloadFound;
        }
        internal bool CargoDeparted(GalaxyCampaignSave s,GalaxyExpedition r,long carrier,long payloadGrid=0)
        {
            IMyCubeGrid grid;
            if(s==null||!TryCargoCarrier(carrier,r,out grid))return false;
            var f=CargoModel(r.Kind);
            if(f.Atlas)
            {
                var clamp=AtlasPayloadClamp(grid);
                var other=clamp==null?null:clamp.OtherConnector;
                if(payloadGrid==0||payloadGrid==carrier||clamp==null||clamp.Status!=MyShipConnectorStatus.Connected||
                    other==null||other.CubeGrid==null||other.CubeGrid.EntityId!=payloadGrid)return false;
            }
            else if(payloadGrid!=0)return false;
            if(!OnlyCargoLink(grid,payloadGrid))return false;
            var session=MyAPIGateway.Session;var player=session==null?null:session.Player;
            var seat=ColonyTerminal(grid,-1,2,f.CockpitZ-1,ColonyPilotSeat,"SmallBlockCockpit") as Sandbox.ModAPI.IMyCockpit;
            var pilot=seat==null?null:seat.Pilot as IMyCharacter;
            if(player==null||player.Character==null||pilot==null||pilot.EntityId!=player.Character.EntityId)return false;
            var w=GalaxyCampaignRules.Find(s,r.Origin);var planet=runtime.Surface(r.Origin);
            if(w==null||planet==null)return false;
            var pos=grid.GetPosition();double d=(pos-w.Centre).Length();
            var surface=planet.ProjectSurface(pos);
            return d<Math.Max(3*w.Radius,w.Radius+25000)&&d>(surface-w.Centre).Length()+Math.Max(500,w.Radius*.008);
        }
        internal bool CargoLanded(GalaxyCampaignSave s,GalaxyExpedition r,long carrier,long world,int cell,out Vector3D position)
        {
            position=Vector3D.Zero;
            IMyCubeGrid grid;
            if(s==null||r==null||world!=r.Destination||cell!=r.DestinationCell||!TryCargoCarrier(carrier,r,out grid)||
                ((VRage.Game.ModAPI.Ingame.IMyCubeGrid)grid).LinearVelocity.LengthSquared()>.25)return false;
            var f=CargoModel(r.Kind);
            var w=GalaxyCampaignRules.Find(s,world);var planet=runtime.Surface(world);
            if(w==null||planet==null)return false;
            var centre=grid.GetPosition();
            var session=MyAPIGateway.Session;
            var player=session==null?null:session.Player;
            if(player==null||Vector3D.DistanceSquared(player.GetPosition(),centre)>1200*1200)return false;
            var offset=centre-w.Centre;
            double radius=offset.Length();
            if(double.IsNaN(radius)||double.IsInfinity(radius)||radius<w.Radius*.8||radius>w.Radius*1.2)return false;
            var up=Vector3D.Normalize(offset);
            if(TerritorialControl.Region(up)!=cell||Vector3D.Dot(grid.WorldMatrix.Up,up)<.98)return false;
            for(int side=-1;side<=1;side+=2)
            for(int foot=0;foot<2;foot++)
            {
                double z=foot==0?f.NoseFootZ:f.AftFootZ;
                var pad=grid.GetCubeBlock(new Vector3I((int)(side*f.FootHalfX*2),-6,(int)(z*2)-1));
                if(pad==null||!(pad.FatBlock is SpaceEngineers.Game.ModAPI.IMyLandingGear))return false;
                var shoe=centre+grid.WorldMatrix.Right*(side*f.FootHalfX)-grid.WorldMatrix.Forward*z-grid.WorldMatrix.Up*CargoFootY;
                var hit=Voxel(planet,shoe,up);
                if(!hit.HasValue)return false;
                double gap=Vector3D.Dot(shoe-hit.Value,up);
                if(double.IsNaN(gap)||gap<-.30||gap>.45)return false;
            }
            position=centre;return true;
        }
    }
}
