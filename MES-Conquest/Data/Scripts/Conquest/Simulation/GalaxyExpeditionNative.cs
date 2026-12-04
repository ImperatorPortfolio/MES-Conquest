using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using VRage;
using VRage.Game;
using VRage.ObjectBuilders;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyPhysicalAssets
    {
        private const string ColonyPrefab="CQ_ColonyLander";
        private const string ColonyPilotSeat="CQ Expedition | Pilot";
        private const string ColonyControl="CQ / Flight controller";
        private const string ColonyService="CQ Expedition | Service connector";
        private const string ColonyKitA="CQ Colony | Core kit A";
        private const string ColonyKitB="CQ Colony | Core kit B";
        private const double ColonyFootY=3.25,ColonyDockReach=1800;
        private static readonly double[] ColonyFeetX={-3.5,3.5};
        private static readonly double[] ColonyFeetZ={-1.5,4.5};
        private readonly Dictionary<long,int> colonyApronCursor=new Dictionary<long,int>();

        private static bool ColonyBlock(MyObjectBuilder_CubeGrid b,string subtype,int x,int y,int z)
        {
            return b.CubeBlocks.Exists(t=>t!=null&&t.SubtypeName==subtype&&
                t.Min.X==x&&t.Min.Y==y&&t.Min.Z==z);
        }
        private static bool ColonyTemplate(MyObjectBuilder_CubeGrid b)
        {
            return b!=null&&b.GridSizeEnum==MyCubeSize.Small&&b.CubeBlocks!=null&&
                ColonyBlock(b,"SmallBlockCockpit",-1,2,-11)&&ColonyBlock(b,"SmallBlockRemoteControl",-2,2,-10)&&
                ColonyBlock(b,"ConnectorMedium",-1,-4,-4)&&ColonyBlock(b,"SmallBlockMediumContainer",-5,2,-3)&&
                ColonyBlock(b,"SmallBlockMediumContainer",3,2,-3)&&
                ColonyBlock(b,"SmallBlockLandingGear",-7,-6,-4)&&ColonyBlock(b,"SmallBlockLandingGear",7,-6,8);
        }
        private static MyObjectBuilder_CubeGrid ColonyDefinition()
        {
            var manager=MyDefinitionManager.Static;
            if(manager==null)return null;
            var def=manager.GetPrefabDefinition(ColonyPrefab);
            return def==null||def.CubeGrids==null||def.CubeGrids.Length!=1||
                !ColonyTemplate(def.CubeGrids[0])?null:def.CubeGrids[0];
        }
        private static bool ColonyManifest(out Dictionary<string,int> parts)
        {
            parts=new Dictionary<string,int>(StringComparer.Ordinal);
            var manager=MyDefinitionManager.Static;
            if(manager==null)return false;
            foreach(string item in new[]{"MyObjectBuilder_RemoteControl/CQ_LargeControlCore",
                "MyObjectBuilder_BatteryBlock/LargeBlockBatteryBlock","MyObjectBuilder_CubeBlock/LargeBlockArmorBlock"})
            {
                MyCubeBlockDefinition def;
                if(!manager.TryGetCubeBlockDefinition(MyDefinitionId.Parse(item),out def)||
                    def.Components==null||def.Components.Length==0)return false;
                foreach(var c in def.Components)
                {
                    if(c==null||c.Definition==null||c.Count<=0)return false;
                    string subtype=c.Definition.Id.SubtypeName;
                    if(string.IsNullOrEmpty(subtype))return false;
                    int have;parts.TryGetValue(subtype,out have);parts[subtype]=have+c.Count;
                }
            }
            return parts.Count>0;
        }
        internal static bool ColonyLanderAvailable()
        {
            Dictionary<string,int> parts;
            return ColonyDefinition()!=null&&ColonyManifest(out parts);
        }

        private static string ColonyName(GalaxyCampaignSave s,GalaxyExpedition r)
        {
            return "Conquest Kestrel Colony Lander [CQX:"+s.Seed.ToString("X16",CultureInfo.InvariantCulture)+
                ":"+r.Id.ToString(CultureInfo.InvariantCulture)+"]";
        }
        private static Sandbox.ModAPI.IMyTerminalBlock ColonyTerminal(IMyCubeGrid grid,int x,int y,int z,string name,string subtype)
        {
            var block=grid.GetCubeBlock(new Vector3I(x,y,z));
            var terminal=block==null?null:block.FatBlock as Sandbox.ModAPI.IMyTerminalBlock;
            return terminal!=null&&terminal.BlockDefinition.SubtypeId==subtype&&terminal.CustomName==name?terminal:null;
        }
        private static IMyInventory ColonyLocker(IMyCubeGrid grid,bool first)
        {
            var terminal=first?ColonyTerminal(grid,-5,2,-3,ColonyKitA,"SmallBlockMediumContainer"):
                ColonyTerminal(grid,3,2,-3,ColonyKitB,"SmallBlockMediumContainer");
            return terminal==null?null:terminal.GetInventory(0) as IMyInventory;
        }
        internal static bool ColonyKitOnBoard(IMyCubeGrid grid)
        {
            var a=ColonyLocker(grid,true);var b=ColonyLocker(grid,false);
            Dictionary<string,int> parts;
            if(a==null||b==null||!ColonyManifest(out parts))return false;
            foreach(var p in parts)
            {
                var item=VRage.Game.ModAPI.Ingame.MyItemType.MakeComponent(p.Key);
                if(a.GetItemAmount(item)+b.GetItemAmount(item)<(MyFixedPoint)p.Value)return false;
            }
            return true;
        }
        private static bool StockNewColonyKit(IMyCubeGrid grid)
        {
            var a=ColonyLocker(grid,true);var b=ColonyLocker(grid,false);
            Dictionary<string,int> parts;
            if(a==null||b==null||!a.Empty()||!b.Empty()||!ColonyManifest(out parts))return false;
            foreach(var p in parts)
            {
                var item=VRage.Game.ModAPI.Ingame.MyItemType.MakeComponent(p.Key);
                var count=(MyFixedPoint)p.Value;
                var locker=a.CanItemsBeAdded(count,item)?a:b.CanItemsBeAdded(count,item)?b:null;
                if(locker==null)return false;
                var def=MyDefinitionId.Parse("MyObjectBuilder_Component/"+p.Key);
                var builder=MyObjectBuilderSerializer.CreateNewObject(def.TypeId,p.Key) as MyObjectBuilder_PhysicalObject;
                if(builder==null)return false;
                locker.AddItems(count,builder);
            }
            return ColonyKitOnBoard(grid);
        }
        private bool ColonySignature(GalaxyCampaignSave s,GalaxyExpedition r,IMyCubeGrid grid)
        {
            if(grid==null||grid.Closed||grid.MarkedForClose||grid.IsStatic||grid.DisplayName!=ColonyName(s,r)||
                r.Owner<0||r.Owner>=s.Factions.Count||s.Factions[r.Owner].NativeId==0||
                !SafeOwner(grid,s.Factions[r.Owner].NativeId,true,true))return false;
            return ColonyTerminal(grid,-1,2,-11,ColonyPilotSeat,"SmallBlockCockpit") is Sandbox.ModAPI.IMyCockpit&&
                ColonyTerminal(grid,-2,2,-10,ColonyControl,"SmallBlockRemoteControl") is Sandbox.ModAPI.IMyRemoteControl&&
                ColonyTerminal(grid,-1,-4,-4,ColonyService,"ConnectorMedium") is Sandbox.ModAPI.IMyShipConnector&&
                ColonyTerminal(grid,-5,2,-3,ColonyKitA,"SmallBlockMediumContainer") is Sandbox.ModAPI.IMyCargoContainer&&
                ColonyTerminal(grid,3,2,-3,ColonyKitB,"SmallBlockMediumContainer") is Sandbox.ModAPI.IMyCargoContainer;
        }
        internal bool ColonyCarrier(long carrier,GalaxyExpedition r,out IMyCubeGrid grid)
        {
            grid=null;
            var s=runtime.State;
            if(s==null||carrier==0||r==null||r.Kind!=GalaxyExpeditions.Lander||
                r.Carrier!=0&&r.Carrier!=carrier)return false;
            var candidate=Entity(carrier) as IMyCubeGrid;
            if(!ColonySignature(s,r,candidate))return false;
            grid=candidate;return true;
        }

        internal string CommissionColonyLander(GalaxyCampaignSave s,GalaxyExpedition r,Vector3D player,out long id)
        {
            id=0;
            if(s==null||r==null||r.Kind!=GalaxyExpeditions.Lander||!GalaxyExpeditions.AwaitingCommission(r)||
                r.Paid<=0||r.Carrier!=0||r.Owner<0||r.Owner>=s.Factions.Count||!s.Factions[r.Owner].Player||
                !s.Expeditions.Contains(r))
                return "This paid colony lander is not ready to commission.";
            var session=MyAPIGateway.Session;
            var user=session==null?null:session.Player;
            var faction=user==null?null:session.Factions.TryGetPlayerFaction(user.IdentityId);
            if(faction==null||faction.FactionId!=s.Factions[r.Owner].NativeId||
                MyAPIGateway.Multiplayer!=null&&!MyAPIGateway.Multiplayer.IsServer)
                return "Only the commissioning faction's host can place this lander.";
            var source=ColonyDefinition();
            if(source==null||!ColonyLanderAvailable())return "The dedicated Kestrel lander or the current colony kit block definitions are unavailable.";
            var launch=s.Operations.Find(x=>x.Id==r.LaunchSite&&x.Owner==r.Owner&&
                x.World==r.Origin&&x.Kind==(int)InstallationKind.OrbitalPort);
            var w=GalaxyCampaignRules.Find(s,r.Origin);
            var planet=runtime.Surface(r.Origin);
            if(w==null||planet==null||launch==null||!GalaxyProduction.Active(s,w,launch))
                return "The launch complex is not active and supplied.";
            Ensure(s);
            Vector3D position;
            if(!TryFixedPosition(launch.Id,out position)||
                Vector3D.DistanceSquared(player,position)>ColonyDockReach*ColonyDockReach)
                return "Approach within 1.8 km of the launch complex's verified site.";
            GalaxyPhysicalAssetRecord rec;
            if(!byId.TryGetValue(launch.Id,out rec)||Grid(rec)==null||
                !SafeOwner(Grid(rec),faction.FactionId,true,true))
                return "Wait for the owned launch-complex grid to finish streaming.";

            // If grid creation persisted but saving the new carrier's ID did not,
            // recover the one original grid. An ambiguous tag cannot create a copy.
            string name=ColonyName(s,r);
            var matches=new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(matches,e=>e is IMyCubeGrid&&!e.MarkedForClose&&((IMyCubeGrid)e).DisplayName==name);
            if(matches.Count!=0)
            {
                if(matches.Count!=1)return "Several native grids claim this expedition; none was commissioned.";
                foreach(var e in matches)
                {
                    var existing=e as IMyCubeGrid;
                    if(!ColonySignature(s,r,existing))return "The tagged native lander is obstructed, modified, or no longer yours.";
                    if(!ColonyKitOnBoard(existing))return "The existing lander's original colony kit is incomplete. It was not restocked.";
                    id=existing.EntityId;
                }
                return null;
            }
            MatrixD pose;
            if(!TryColonyApron(w,planet,r,launch.Home,position,player,out pose))
                return "No supported lander apron in this survey batch. Retry to survey more ground.";
            var builder=MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(
                MyAPIGateway.Utilities.SerializeToXML(source));
            if(!ColonyTemplate(builder))return "The lander template could not be cloned.";
            builder.DisplayName=name;builder.IsStatic=false;
            builder.PositionAndOrientation=new VRage.MyPositionAndOrientation(pose.Translation,(Vector3)pose.Forward,(Vector3)pose.Up);
            builder.LinearVelocity=Vector3.Zero;builder.AngularVelocity=Vector3.Zero;
            foreach(var b in builder.CubeBlocks)
            {b.Owner=user.IdentityId;b.BuiltBy=user.IdentityId;b.ShareMode=MyOwnershipShareModeEnum.Faction;}
            int expected=builder.CubeBlocks.Count;
            MyAPIGateway.Entities.RemapObjectBuilder(builder);
            var lander=MyAPIGateway.Entities.CreateFromObjectBuilderAndAdd(builder) as IMyCubeGrid;
            if(lander==null)return "The native engine did not create the lander.";
            lander.Save=false;
            facilityBlocks.Clear();lander.GetBlocks(facilityBlocks);
            try
            {
                if(facilityBlocks.Count!=expected||!ColonySignature(s,r,lander)||
                    Vector3D.DistanceSquared(pose.Translation,lander.GetPosition())>6.25||!StockNewColonyKit(lander))
                {
                    lander.Close();return "Native placement, ownership, or colony-kit loading failed. No lander was commissioned.";
                }
            }
            catch(Exception e)
            {
                lander.Close();log("GALAXY EXPEDITION "+r.Id+" native lander placement failed: "+e.Message);
                return "The native lander or colony kit could not be commissioned.";
            }
            lander.Save=true;id=lander.EntityId;colonyApronCursor.Remove(r.Id);
            log("GALAXY EXPEDITION "+r.Id+" commissioned "+ColonyPrefab+" grid="+id+" at "+lander.GetPosition());
            return null;
        }
        private bool TryColonyApron(GalaxyWorld w,EarthPlanet planet,GalaxyExpedition r,int sector,Vector3D site,Vector3D player,out MatrixD pose)
        {
            pose=MatrixD.Identity;
            var root=Vector3D.Normalize(site-w.Centre);
            var east=SurfaceSiteSurvey.Forward(root);var north=Vector3D.Cross(root,east);
            int cursor,val=0;
            colonyApronCursor.TryGetValue(r.Id,out cursor);
            for(int i=0;i<24&&val<3;i++)
            {
                int entry=(cursor+++(int)(r.Id%12))%96;
                double theta=(entry%12)*Math.PI/6+(entry/12%2)*Math.PI/12;
                double distance=60+45*(entry/12);
                var radial=east*Math.Cos(theta)+north*Math.Sin(theta);
                var up=Vector3D.Normalize(root+radial*distance/w.Radius);
                if(TerritorialControl.Region(up)!=sector)continue;
                Vector3D ground;
                if(!SurfaceSiteSurvey.Fit(up,w.Radius,planet.Surface,7.5,8.5,out ground)||
                    Vector3D.DistanceSquared(ground,player)>ColonyDockReach*ColonyDockReach||
                    Blocked(ground+up*2,15))continue;
                val++;
                var forward=Vector3D.Normalize(radial-up*Vector3D.Dot(radial,up));
                var frame=MatrixD.CreateWorld(ground,forward,up);
                double low=double.MaxValue,high=double.MinValue;
                bool clear=true;
                foreach(double x in ColonyFeetX)
                foreach(double z in ColonyFeetZ)
                for(int dz=-1;dz<=1;dz++)
                {
                    var foot=Voxel(planet,ground+frame.Right*x-frame.Forward*(z+.5*dz),up);
                    if(!foot.HasValue){clear=false;continue;}
                    double h=Vector3D.Dot(foot.Value-ground,up);
                    low=Math.Min(low,h);high=Math.Max(high,h);
                }
                if(!clear||double.IsNaN(high)||double.IsInfinity(high)||high-low>.40||Math.Abs(high)>5)continue;
                for(int x=-3;x<=3&&clear;x++)
                for(int z=-3;z<=4&&clear;z++)
                {
                    var rock=Voxel(planet,ground+frame.Right*(2.25*x)-frame.Forward*(2*z),up);
                    if(!rock.HasValue||Vector3D.Dot(rock.Value-ground,up)>high+.13)clear=false;
                }
                if(!clear)continue;
                frame.Translation=ground+up*(ColonyFootY+high+.18);
                if(Blocked(frame.Translation,15))continue;
                pose=frame;return true;
            }
            colonyApronCursor[r.Id]=cursor%96;
            return false;
        }

        internal bool ColonyDeparted(GalaxyCampaignSave s,GalaxyExpedition r,long carrier)
        {
            IMyCubeGrid grid;
            if(s==null||!ColonyCarrier(carrier,r,out grid)||!SafeOwner(grid,s.Factions[r.Owner].NativeId,true)||!ColonyKitOnBoard(grid))return false;
            var session=MyAPIGateway.Session;
            var player=session==null?null:session.Player;
            var seat=ColonyTerminal(grid,-1,2,-11,ColonyPilotSeat,"SmallBlockCockpit") as Sandbox.ModAPI.IMyCockpit;
            var pilot=seat==null?null:seat.Pilot as IMyCharacter;
            if(player==null||player.Character==null||pilot==null||pilot.EntityId!=player.Character.EntityId)return false;
            var origin=GalaxyCampaignRules.Find(s,r.Origin);
            var planet=runtime.Surface(r.Origin);
            if(origin==null||planet==null)return false;
            var point=grid.GetPosition();
            double radius=origin.Radius;
            var ground=planet.ProjectSurface(point);
            double magnitude=(point-origin.Centre).Length();
            return magnitude<Math.Max(3*radius,radius+25000)&&magnitude>(ground-origin.Centre).Length()+Math.Max(500,radius*.008);
        }

        internal bool ColonyLanded(GalaxyCampaignSave s,GalaxyExpedition r,long carrier,long world,int cell,out Vector3D position)
        {
            position=Vector3D.Zero;
            IMyCubeGrid grid;
            if(s==null||r==null||world!=r.Destination||cell!=r.DestinationCell||!ColonyCarrier(carrier,r,out grid)||
                ((VRage.Game.ModAPI.Ingame.IMyCubeGrid)grid).LinearVelocity.LengthSquared()>.25||
                !GalaxyExpeditions.ColonyWasLanded(r)&&!ColonyKitOnBoard(grid))return false;
            var w=GalaxyCampaignRules.Find(s,world);
            var planet=runtime.Surface(world);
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
            foreach(double x in ColonyFeetX)
            foreach(double z in ColonyFeetZ)
            {
                var shoe=centre+grid.WorldMatrix.Right*x-grid.WorldMatrix.Forward*z-grid.WorldMatrix.Up*ColonyFootY;
                var hit=Voxel(planet,shoe,up);
                if(!hit.HasValue)return false;
                double clearance=Vector3D.Dot(shoe-hit.Value,up);
                if(double.IsNaN(clearance)||clearance<-.30||clearance>.45)return false;
            }
            position=centre;return true;
        }
    }
}
