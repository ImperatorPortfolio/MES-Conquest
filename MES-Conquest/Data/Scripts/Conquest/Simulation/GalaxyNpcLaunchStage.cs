using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Ingame;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Game.Models;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyPhysicalAssets
    {
        private const double StagedNpcAltitude=525,StageObserve=1400,StageTube=16;
        private sealed class NpcLaunchFlight
        {
            internal long Grid;
            internal Vector3D Pad,Goal,Up,Proof;
            internal double Started,LastProgress,Peak,LastMonitor;
            internal bool Verified,Aborted,HoldNative;
            internal string Status;
        }
        private long npcLaunchSeed;
        private readonly Dictionary<long,NpcLaunchFlight> npcLaunchFlights=new Dictionary<long,NpcLaunchFlight>();
        private readonly Dictionary<long,double> npcLaunchRetry=new Dictionary<long,double>();
        private readonly List<IMySlimBlock> npcLaunchSystems=new List<IMySlimBlock>();
        private readonly List<MyWaypointInfo> npcLaunchWaypoints=new List<MyWaypointInfo>();
        private readonly HashSet<IMyEntity> npcLaunchColumn=new HashSet<IMyEntity>();

        internal bool NpcLaunchMustRemainNative(long voyage)
        {
            NpcLaunchFlight flight;
            return npcLaunchFlights.TryGetValue(voyage,out flight)&&flight.HoldNative&&!flight.Verified;
        }
        internal string NpcLaunchStatus(long voyage)
        {
            NpcLaunchFlight flight;
            return npcLaunchFlights.TryGetValue(voyage,out flight)?flight.Status:null;
        }
        internal bool TryNpcLaunchProof(long voyage,out Vector3D point)
        {
            point=Vector3D.Zero;NpcLaunchFlight flight;
            if(!npcLaunchFlights.TryGetValue(voyage,out flight)||!flight.Verified)return false;
            var grid=Entity(flight.Grid) as IMyCubeGrid;
            if(grid==null||Vector3D.DistanceSquared(grid.GetPosition(),flight.Proof)>18*18||
                ((VRage.Game.ModAPI.Ingame.IMyCubeGrid)grid).LinearVelocity.LengthSquared()>4||
                Vector3D.Dot(grid.WorldMatrix.Up,flight.Up)<.98)return false;
            var s=runtime.State;GalaxyNpcCarrierRecord record;
            if(s==null||!npcVoyages.TryGetValue(voyage,out record)||record.Grid!=grid.EntityId||!SafeOwner(grid,record.Faction))return false;
            var route=s.Expeditions.Find(q=>q.Id==voyage&&q.NpcManaged&&GalaxyExpeditions.Open(q));
            if(route==null||grid.DisplayName!=NpcCruiseName(s,route))return false;
            point=grid.GetPosition();return true;
        }

        // Host-side opt-in only. Call before cruise processing and don't pack
        // NpcLaunchMustRemainNative routes. This module is a surface climb and
        // hold, never orbit insertion, native landing, or combat autopilot.
        internal void TickNpcLaunchStages(GalaxyCampaignSave s,Vector3D view,Vector3D player)
        {
            if(s==null||MyAPIGateway.Session==null||
                MyAPIGateway.Multiplayer!=null&&!MyAPIGateway.Multiplayer.IsServer)return;
            EnsureNpcCruise(s);
            if(npcCruiseArchiveFailed)return;
            StopUnownedLaunchOrders(s);
            if(!s.NpcExpeditionsEnabled)return;
            if(npcLaunchSeed!=s.Seed){npcLaunchSeed=s.Seed;npcLaunchFlights.Clear();npcLaunchRetry.Clear();}
            double now=MyAPIGateway.Session.ElapsedPlayTime.TotalSeconds;
            ReadNpcCruisePeople();
            foreach(var r in s.Expeditions)
            {
                if(!GalaxyExpeditions.AwaitingNpcLaunch(r)||r.Kind!=GalaxyExpeditions.Lander||
                    !r.ColonyKit||r.Paid<=0||r.Owner<0||r.Owner>=s.Factions.Count||
                    s.Factions[r.Owner].Player||s.Factions[r.Owner].Defeated)continue;
                GalaxyNpcCarrierRecord record;
                if(npcVoyages.TryGetValue(r.Id,out record))
                {
                    if(record.Grid!=0)
                    {
                        var grid=Entity(record.Grid) as IMyCubeGrid;
                        if(grid!=null)MonitorNpcLaunch(s,r,record,grid,now);
                        continue;
                    }
                    // If the already paid physical hull is archived, don't create
                    // a replacement or restock. Cruise restoration owns that hull.
                    if(record.Issued||!string.IsNullOrEmpty(record.Snapshot))continue;
                }
                if(!s.NativeNpcLaunch)continue;
                double after;
                if(npcLaunchRetry.TryGetValue(r.Id,out after)&&now<after)continue;
                var w=GalaxyCampaignRules.Find(s,r.Origin);var planet=runtime.Surface(r.Origin);
                var site=s.Operations.Find(x=>x.Id==r.LaunchSite&&x.Owner==r.Owner&&
                    x.World==r.Origin&&x.Kind==(int)InstallationKind.OrbitalPort);
                Vector3D location;
                if(w==null||planet==null||site==null||!GalaxyProduction.Active(s,w,site)||
                    !TryFixedPosition(site.Id,out location)||CruiseDistance(location,view,player)>StageObserve*StageObserve)continue;
                GalaxyPhysicalAssetRecord port;
                long factionId=s.Factions[r.Owner].NativeId;
                if(!byId.TryGetValue(site.Id,out port)||Grid(port)==null||!SafeOwner(Grid(port),factionId))continue;
                // At most one new native hull each invocation.
                npcLaunchRetry[r.Id]=now+4;
                StageOwnedNpcKestrel(s,r,w,planet,site,location,view,player);
                break;
            }
        }

        private void StopUnownedLaunchOrders(GalaxyCampaignSave s)
        {
            foreach(var record in npcCruiseArchive.Carriers)
            {
                if(record.Grid==0)continue;
                var route=s.Expeditions.Find(q=>q.Id==record.Route);
                if(route==null||s.NpcExpeditionsEnabled&&GalaxyExpeditions.Open(route))continue;
                var grid=Entity(record.Grid) as IMyCubeGrid;
                if(grid==null||grid.DisplayName!=NpcCruiseName(s,route)||!SafeOwner(grid,record.Faction)||NpcCruiseOccupied(grid))continue;
                var remote=ColonyTerminal(grid,-2,2,-10,ColonyControl,"SmallBlockRemoteControl") as Sandbox.ModAPI.IMyRemoteControl;
                if(remote==null||remote.IsUnderControl||!remote.IsAutoPilotEnabled||
                    remote.CurrentWaypoint.Name!=LaunchWaypointName(route.Id))continue;
                remote.SetAutoPilotEnabled(false);
                remote.DampenersOverride=true;
                log("GALAXY NPC LAUNCH "+route.Id+" stopped an inactive campaign climb");
            }
        }

        private void StageOwnedNpcKestrel(GalaxyCampaignSave s,GalaxyExpedition r,GalaxyWorld w,EarthPlanet planet,
            GalaxyOperation site,Vector3D location,Vector3D view,Vector3D player)
        {
            var faction=MyAPIGateway.Session.Factions.TryGetFactionById(s.Factions[r.Owner].NativeId);
            if(faction==null||!faction.IsEveryoneNpc()||faction.FounderId==0)return;
            var source=ColonyDefinition();
            if(source==null||!ColonyLanderAvailable()||npcVoyages.ContainsKey(r.Id))return;
            string name=NpcCruiseName(s,r);
            var prior=new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(prior,e=>e is IMyCubeGrid&&!e.MarkedForClose&&((IMyCubeGrid)e).DisplayName==name);
            if(prior.Count!=0)
            {
                if(prior.Count!=1)return;
                foreach(var e in prior)
                {
                    var existing=e as IMyCubeGrid;
                    if(existing==null||!NpcCruiseKnownHull(existing)||!SafeOwner(existing,faction.FactionId)||!ColonyKitOnBoard(existing))return;
                    npcLaunchSystems.Clear();existing.GetBlocks(npcLaunchSystems);
                    var adopted=new GalaxyNpcCarrierRecord{Route=r.Id,Grid=existing.EntityId,Faction=faction.FactionId,
                        OriginalBlocks=npcLaunchSystems.Count,Issued=true,Position=existing.GetPosition()};
                    npcVoyages.Add(r.Id,adopted);npcCruiseArchive.Carriers.Add(adopted);SaveNpcCruise();
                }
                return;
            }
            Vector3D observer=location;
            double near=double.MaxValue;
            if(HasView(view)){observer=view;near=Vector3D.DistanceSquared(location,view);}
            if(HasView(player)&&Vector3D.DistanceSquared(location,player)<near)
            {observer=player;near=Vector3D.DistanceSquared(location,player);}
            foreach(var viewer in npcCruisePeople)
            {
                var character=viewer.Character;
                if(character==null||character.IsDead)continue;
                var seen=character.GetPosition();
                double d=Vector3D.DistanceSquared(location,seen);
                if(d<near){observer=seen;near=d;}
            }
            MatrixD pose;
            if(!TryColonyApron(w,planet,r,site.Home,location,observer,out pose))return;
            if(!NpcLaunchTubeClear(planet,pose.Translation,pose.Up,0))
            {
                int next;colonyApronCursor.TryGetValue(r.Id,out next);colonyApronCursor[r.Id]=(next+7)%96;
                return;
            }
            var builder=MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(
                MyAPIGateway.Utilities.SerializeToXML(source));
            if(!ColonyTemplate(builder))return;
            builder.DisplayName=name;builder.IsStatic=false;
            builder.PositionAndOrientation=new VRage.MyPositionAndOrientation(pose.Translation,(Vector3)pose.Forward,(Vector3)pose.Up);
            builder.LinearVelocity=Vector3.Zero;builder.AngularVelocity=Vector3.Zero;
            foreach(var b in builder.CubeBlocks)
            {b.Owner=faction.FounderId;b.BuiltBy=faction.FounderId;b.ShareMode=MyOwnershipShareModeEnum.Faction;}
            int expected=builder.CubeBlocks.Count;
            MyAPIGateway.Entities.RemapObjectBuilder(builder);
            var grid=MyAPIGateway.Entities.CreateFromObjectBuilderAndAdd(builder) as IMyCubeGrid;
            if(grid==null)return;
            grid.Save=false;GalaxyNpcCarrierRecord registered=null;
            try
            {
                npcLaunchSystems.Clear();grid.GetBlocks(npcLaunchSystems);
                if(grid.IsStatic||grid.DisplayName!=name||npcLaunchSystems.Count!=expected||
                    Vector3D.DistanceSquared(grid.GetPosition(),pose.Translation)>6.25||
                    !SafeOwner(grid,faction.FactionId)||!NpcCruiseKnownHull(grid)||!StockNewColonyKit(grid))
                {grid.Close();return;}
                registered=new GalaxyNpcCarrierRecord{Route=r.Id,Grid=grid.EntityId,Faction=faction.FactionId,
                    OriginalBlocks=expected,Issued=true,Position=grid.GetPosition()};
                npcVoyages.Add(r.Id,registered);npcCruiseArchive.Carriers.Add(registered);
                SaveNpcCruise();grid.Save=true;
                log("GALAXY NPC LAUNCH "+r.Id+" staged paid native Kestrel grid="+grid.EntityId);
            }
            catch
            {
                if(registered!=null){npcVoyages.Remove(r.Id);npcCruiseArchive.Carriers.Remove(registered);}
                grid.Close();throw;
            }
        }

        private static string LaunchWaypointName(long id)
        {return "CQ Kestrel vertical hold "+id.ToString(CultureInfo.InvariantCulture);}
        private bool TryRecoverNpcLaunch(GalaxyWorld w,GalaxyExpedition r,IMyCubeGrid grid,
            Sandbox.ModAPI.IMyRemoteControl remote,double now,out NpcLaunchFlight flight)
        {
            flight=null;npcLaunchWaypoints.Clear();remote.GetWaypointInfo(npcLaunchWaypoints);
            if(npcLaunchWaypoints.Count!=1||npcLaunchWaypoints[0].Name!=LaunchWaypointName(r.Id))return false;
            var goal=npcLaunchWaypoints[0].Coords;
            var radial=goal-w.Centre;
            if(!FiniteCruisePoint(goal)||radial.LengthSquared()<1)return false;
            var up=Vector3D.Normalize(radial);var pad=goal-up*StagedNpcAltitude;
            var delta=grid.GetPosition()-pad;double height=Vector3D.Dot(delta,up);
            if((delta-up*height).LengthSquared()>30*30||height< -6||height>StagedNpcAltitude+25)return false;
            flight=new NpcLaunchFlight{Grid=grid.EntityId,Pad=pad,Goal=goal,Up=up,Started=now,
                LastProgress=now,Peak=height,Status="Native vertical hold recovered",HoldNative=true};
            return true;
        }
        private void MonitorNpcLaunch(GalaxyCampaignSave s,GalaxyExpedition r,GalaxyNpcCarrierRecord record,
            IMyCubeGrid grid,double now)
        {
            if(grid.DisplayName!=NpcCruiseName(s,r)||record.Faction!=s.Factions[r.Owner].NativeId)return;
            var w=GalaxyCampaignRules.Find(s,r.Origin);var planet=runtime.Surface(r.Origin);
            if(w==null||planet==null)return;
            var remote=ColonyTerminal(grid,-2,2,-10,ColonyControl,"SmallBlockRemoteControl") as Sandbox.ModAPI.IMyRemoteControl;
            if(remote==null)return;
            var position=grid.GetPosition();var offset=position-w.Centre;
            if(offset.LengthSquared()<1)return;
            var up=Vector3D.Normalize(offset);
            NpcLaunchFlight f;
            if(!npcLaunchFlights.TryGetValue(r.Id,out f)||f.Grid!=grid.EntityId)
            {
                if(TryRecoverNpcLaunch(w,r,grid,remote,now,out f))npcLaunchFlights[r.Id]=f;
                else
                {
                    if(!s.NativeNpcLaunch)return;
                    var launch=s.Operations.Find(x=>x.Id==r.LaunchSite&&x.Owner==r.Owner&&
                        x.World==r.Origin&&x.Kind==(int)InstallationKind.OrbitalPort);
                    GalaxyPhysicalAssetRecord port;
                    Vector3D launchGround;
                    if(launch==null||!GalaxyProduction.Active(s,w,launch)||!TryFixedPosition(launch.Id,out launchGround)||
                        Vector3D.DistanceSquared(position,launchGround)>650*650||
                        !byId.TryGetValue(launch.Id,out port)||Grid(port)==null||!SafeOwner(Grid(port),record.Faction)||
                        !remote.IsWorking||remote.IsUnderControl||remote.IsAutoPilotEnabled||
                        !SafeOwner(grid,record.Faction)||NpcCruiseOccupied(grid)||!ColonyKitOnBoard(grid)||
                        !NpcFeetOnGround(planet,grid,up)||!NpcLaunchLift(grid,remote,up,1.30)||
                        !NpcLaunchTubeClear(planet,position,up,grid.EntityId))return;
                    f=new NpcLaunchFlight{Grid=grid.EntityId,Pad=position,Up=up,Goal=position+up*StagedNpcAltitude,
                        Started=now,LastProgress=now,Status="Verified upright lift; climbing",HoldNative=true};
                    npcLaunchFlights[r.Id]=f;
                    remote.ClearWaypoints();
                    remote.DampenersOverride=true;
                    remote.Direction=Base6Directions.Direction.Up;
                    remote.FlightMode=FlightMode.OneWay;remote.SpeedLimit=8;
                    remote.SetCollisionAvoidance(true);remote.WaitForFreeWay=true;
                    remote.AddWaypoint(f.Goal,LaunchWaypointName(r.Id));remote.SetAutoPilotEnabled(true);
                    log("GALAXY NPC LAUNCH "+r.Id+" native radial climb and hold queued");
                    return;
                }
            }
            if(f.Verified)return;
            if(f.Aborted)
            {
                if(NpcFeetOnGround(planet,grid,up))f.HoldNative=false;
                return;
            }
            if(now-f.LastMonitor<1)return;
            f.LastMonitor=now;
            var displacement=position-f.Pad;
            double h=Vector3D.Dot(displacement,f.Up);
            double off=(displacement-f.Up*h).LengthSquared();
            if(remote.IsUnderControl||!SafeOwner(grid,record.Faction)||NpcCruiseOccupied(grid))
            {
                AbortNpcLaunch(r,remote,f,"Native control, docking or ownership changed");return;
            }
            if(h>=StagedNpcAltitude-6&&h<=StagedNpcAltitude+8&&off<14*14&&
                Vector3D.Dot(grid.WorldMatrix.Up,f.Up)>.98&&
                ((VRage.Game.ModAPI.Ingame.IMyCubeGrid)grid).LinearVelocity.LengthSquared()<=4&&
                !remote.IsAutoPilotEnabled&&NpcLaunchLift(grid,remote,f.Up,1.18)&&ColonyKitOnBoard(grid))
            {
                f.Verified=true;f.Proof=position;f.Status="Verified native altitude hold, not orbit";
                log("GALAXY NPC LAUNCH "+r.Id+" achieved native hold at "+position);return;
            }
            if(h>f.Peak+.7){f.Peak=h;f.LastProgress=now;}
            var obstruction=NpcLaunchTubeBlocked(position+f.Up*5,f.Goal,grid.EntityId,planet.Entity.EntityId);
            if(!remote.IsWorking||h< -4||h>StagedNpcAltitude+15||off>24*24||
                Vector3D.Dot(grid.WorldMatrix.Up,f.Up)<.90||!NpcLaunchLift(grid,remote,f.Up,1.15)||
                obstruction||now-f.Started>130||now-f.LastProgress>16)
                AbortNpcLaunch(r,remote,f,"Vertical climb paused by limit, weak lift, obstruction or no progress");
        }

        private void AbortNpcLaunch(GalaxyExpedition r,Sandbox.ModAPI.IMyRemoteControl remote,NpcLaunchFlight f,string why)
        {
            f.Aborted=true;f.Status=why;f.HoldNative=true;
            // Do not disable someone else's route or touch linked-grid motion.
            if(!remote.IsUnderControl&&remote.IsAutoPilotEnabled&&remote.CurrentWaypoint.Name==LaunchWaypointName(r.Id))
            {remote.SetAutoPilotEnabled(false);remote.DampenersOverride=true;}
            log("GALAXY NPC LAUNCH "+r.Id+" "+why);
        }
        private bool NpcLaunchLift(IMyCubeGrid grid,Sandbox.ModAPI.IMyRemoteControl remote,Vector3D up,double ratio)
        {
            if(MyAPIGateway.Physics==null||!remote.IsWorking)return false;
            float interference;
            Vector3D gravity=MyAPIGateway.Physics.CalculateNaturalGravityAt(grid.GetPosition(),out interference);
            double g=gravity.Length(),mass=remote.CalculateShipMass().PhysicalMass;
            if(double.IsNaN(g)||double.IsNaN(mass)||g<.015||mass<=0||
                Vector3D.Dot(-gravity/g,up)<.97)return false;
            npcLaunchSystems.Clear();
            grid.GetBlocks(npcLaunchSystems,b=>b.FatBlock is Sandbox.ModAPI.IMyThrust);
            double sum=0;
            foreach(var b in npcLaunchSystems)
            {
                var jet=b.FatBlock as Sandbox.ModAPI.IMyThrust;
                if(jet!=null&&jet.IsWorking&&jet.IsFunctional)
                    sum+=Math.Max(0,Vector3D.Dot(jet.WorldMatrix.Backward,up))*jet.MaxEffectiveThrust;
            }
            return sum>=mass*Math.Max(g*ratio,g+.7);
        }
        private bool NpcFeetOnGround(EarthPlanet planet,IMyCubeGrid grid,Vector3D up)
        {
            if(Vector3D.Dot(grid.WorldMatrix.Up,up)<.98||
                ((VRage.Game.ModAPI.Ingame.IMyCubeGrid)grid).LinearVelocity.LengthSquared()>.25)return false;
            var centre=grid.GetPosition();
            foreach(double x in ColonyFeetX)
            foreach(double z in ColonyFeetZ)
            {
                var foot=grid.GetCubeBlock(new Vector3I((int)(x*2),-6,(int)(z*2)-1));
                if(foot==null||!(foot.FatBlock is SpaceEngineers.Game.ModAPI.IMyLandingGear))return false;
                var shoe=centre+grid.WorldMatrix.Right*x-grid.WorldMatrix.Forward*z-grid.WorldMatrix.Up*ColonyFootY;
                var hit=Voxel(planet,shoe,up);
                if(!hit.HasValue)return false;
                double gap=Vector3D.Dot(shoe-hit.Value,up);
                if(double.IsNaN(gap)||gap<-.30||gap>.45)return false;
            }
            return true;
        }
        private bool NpcLaunchTubeClear(EarthPlanet planet,Vector3D pad,Vector3D up,long self)
        {
            var start=pad+up*6;var finish=pad+up*(StagedNpcAltitude+9);
            var voxel=(IMyEntity)planet.Entity;
            var x=SurfaceSiteSurvey.Forward(up);var z=Vector3D.Cross(up,x);
            for(int i=-1;i<=1;i++)for(int j=-1;j<=1;j++)
            {
                var offset=(x*i+z*j)*9;
                var ray=new LineD(start+offset,finish+offset);MyIntersectionResultLineTriangleEx? hit;
                if(voxel.GetIntersectionWithLine(ref ray,out hit,IntersectionFlags.DIRECT_TRIANGLES)&&hit.HasValue)return false;
            }
            return !NpcLaunchTubeBlocked(start,finish,self,voxel.EntityId);
        }
        private bool NpcLaunchTubeBlocked(Vector3D start,Vector3D finish,long self,long planet)
        {
            var margin=new Vector3D(StageTube);
            for(int segment=0;segment<5;segment++)
            {
                var a=Vector3D.Lerp(start,finish,segment*.2);var b=Vector3D.Lerp(start,finish,(segment+1)*.2);
                var area=new BoundingBoxD(Vector3D.Min(a,b)-margin,Vector3D.Max(a,b)+margin);
                npcLaunchColumn.Clear();
                MyAPIGateway.Entities.GetEntities(npcLaunchColumn,e=>!e.Closed&&!e.MarkedForClose&&
                    e.EntityId!=self&&e.EntityId!=planet&&(e is IMyCubeGrid||e is IMyCharacter||e is IMyVoxelBase)&&
                    e.WorldAABB.Intersects(area));
                if(npcLaunchColumn.Count!=0)return true;
            }
            return false;
        }
    }
}
