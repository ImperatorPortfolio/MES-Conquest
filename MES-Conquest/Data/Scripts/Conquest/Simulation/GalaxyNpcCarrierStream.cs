using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    public sealed class GalaxyNpcCarrierArchive
    {
        public int Version=1;
        public long Seed;
        public List<GalaxyNpcCarrierRecord> Carriers=new List<GalaxyNpcCarrierRecord>();
    }

    public sealed class GalaxyNpcCarrierRecord
    {
        public long Route,Grid,Faction;
        public int OriginalBlocks;
        public bool Issued,Closing,Detached,VerifiedLoss;
        public string Snapshot;
        public Vector3D Position;
    }

    internal sealed partial class GalaxyPhysicalAssets
    {
        private const string NpcCruiseArchiveKey="MES_CONQUEST_GALAXY_NPC_CARRIERS_V1";
        private const double NpcCruiseStart=3500,NpcCruiseStop=6500,NpcCoast=16;
        private const int NpcCruiseGridLimit=4;
        private GalaxyNpcCarrierArchive npcCruiseArchive;
        private bool npcCruiseArchiveFailed;
        private int npcCruiseTicks;
        private readonly Dictionary<long,GalaxyNpcCarrierRecord> npcVoyages=new Dictionary<long,GalaxyNpcCarrierRecord>();
        private readonly Dictionary<long,int> npcCruiseRetry=new Dictionary<long,int>();
        private readonly Dictionary<long,int> npcCruiseMissingSince=new Dictionary<long,int>();
        private readonly HashSet<IMyEntity> npcCruiseClearance=new HashSet<IMyEntity>();
        private readonly List<IMyPlayer> npcCruisePeople=new List<IMyPlayer>();
        private readonly List<IMySlimBlock> npcCruiseBlocks=new List<IMySlimBlock>();

        private void EnsureNpcCruise(GalaxyCampaignSave s)
        {
            if(npcCruiseArchiveFailed||npcCruiseArchive!=null&&npcCruiseArchive.Seed==s.Seed)return;
            npcVoyages.Clear();npcCruiseRetry.Clear();npcCruiseMissingSince.Clear();npcCruiseTicks=0;
            try
            {
                string xml;
                npcCruiseArchive=MyAPIGateway.Utilities.GetVariable<string>(NpcCruiseArchiveKey,out xml)?
                    MyAPIGateway.Utilities.SerializeFromXML<GalaxyNpcCarrierArchive>(xml):
                    new GalaxyNpcCarrierArchive{Seed=s.Seed};
                if(npcCruiseArchive==null||npcCruiseArchive.Version!=1||npcCruiseArchive.Carriers==null)
                    throw new InvalidOperationException("Invalid native NPC carrier archive.");
                if(npcCruiseArchive.Seed!=s.Seed)
                {
                    npcCruiseArchive=new GalaxyNpcCarrierArchive{Seed=s.Seed};
                    return;
                }
                var entityIds=new HashSet<long>();
                foreach(var r in npcCruiseArchive.Carriers)
                {
                    if(r==null||r.Route<=0||r.Route>=s.NextOperation||r.Faction==0||
                        r.Grid!=0&&!entityIds.Add(r.Grid)||npcVoyages.ContainsKey(r.Route))
                        throw new InvalidOperationException("Invalid or duplicate native NPC carrier identity.");
                    npcVoyages.Add(r.Route,r);
                }
            }
            catch(Exception e)
            {
                npcVoyages.Clear();npcCruiseArchive=null;npcCruiseArchiveFailed=true;
                log("GALAXY NPC CARRIER ARCHIVE FAILED; existing voyages held "+e.Message);
            }
        }
        private void SaveNpcCruise()
        {
            MyAPIGateway.Utilities.SetVariable<string>(NpcCruiseArchiveKey,
                MyAPIGateway.Utilities.SerializeToXML(npcCruiseArchive));
        }
        private static string NpcCruiseName(GalaxyCampaignSave s,GalaxyExpedition r)
        {
            return "Conquest "+s.Factions[r.Owner].Tag+" Kestrel [CQXN:"+
                s.Seed.ToString("X16",CultureInfo.InvariantCulture)+":"+r.Id.ToString(CultureInfo.InvariantCulture)+"]";
        }
        private static bool NpcCruiseRoute(GalaxyCampaignSave s,GalaxyExpedition route,double fraction,out Vector3D point)
        {
            point=Vector3D.Zero;
            return route!=null&&route.NpcManaged&&route.Kind==GalaxyExpeditions.Lander&&route.Paid>0&&
                route.ColonyKit&&route.Foundation==0&&route.Owner>=0&&route.Owner<s.Factions.Count&&
                !s.Factions[route.Owner].Player&&!s.Factions[route.Owner].Defeated&&
                GalaxyExpeditions.Track(s,route,fraction,out point)&&FiniteCruisePoint(point);
        }
        private static bool FiniteCruisePoint(Vector3D pos)
        {
            return !double.IsNaN(pos.X)&&!double.IsNaN(pos.Y)&&!double.IsNaN(pos.Z)&&
                !double.IsInfinity(pos.X)&&!double.IsInfinity(pos.Y)&&!double.IsInfinity(pos.Z);
        }
        private static bool HasView(Vector3D p)
        {return FiniteCruisePoint(p)&&p!=Vector3D.Zero;}

        internal bool NpcVoyageObserved(long id)
        {
            var s=runtime.State;
            if(s==null)return false;
            EnsureNpcCruise(s);
            if(npcCruiseArchiveFailed)return s.Expeditions.Exists(r=>r.Id==id&&r.NpcManaged&&GalaxyExpeditions.Open(r));
            GalaxyNpcCarrierRecord r0;
            if(!npcVoyages.TryGetValue(id,out r0)||r0.Detached)return false;
            // Keep the strategic leg pinned until safe packing or verified loss.
            // A temporarily missing native entity cannot generate a duplicate,
            // nor can it progress to an offscreen landing as if nothing happened.
            return r0.Grid!=0||r0.VerifiedLoss;
        }
        internal bool TryNpcVoyagePosition(long id,out Vector3D position)
        {
            position=Vector3D.Zero;
            var s=runtime.State;
            if(s==null)return false;
            EnsureNpcCruise(s);
            GalaxyNpcCarrierRecord r;
            if(!npcVoyages.TryGetValue(id,out r)||r.Detached||r.Grid==0)return false;
            var grid=Entity(r.Grid) as IMyCubeGrid;
            if(grid==null)return false;
            position=grid.GetPosition();return FiniteCruisePoint(position);
        }

        private void ReadNpcCruisePeople()
        {
            npcCruisePeople.Clear();
            if(MyAPIGateway.Players!=null)MyAPIGateway.Players.GetPlayers(npcCruisePeople,p=>!p.IsBot);
        }
        private double CruiseDistance(Vector3D p,Vector3D view,Vector3D player)
        {
            double distance=double.MaxValue;
            if(HasView(view))distance=Vector3D.DistanceSquared(p,view);
            if(HasView(player))distance=Math.Min(distance,Vector3D.DistanceSquared(p,player));
            foreach(var user in npcCruisePeople)
            {
                var character=user.Character;
                if(character!=null&&!character.IsDead&&!character.Closed)
                {
                    var eye=character.GetPosition();
                    if(HasView(eye))distance=Math.Min(distance,Vector3D.DistanceSquared(p,eye));
                }
            }
            return distance;
        }
        private bool NpcCruiseOccupied(IMyCubeGrid grid)
        {
            npcCruiseBlocks.Clear();
            grid.GetBlocks(npcCruiseBlocks,b=>b.FatBlock is Sandbox.ModAPI.IMyCockpit);
            foreach(var b in npcCruiseBlocks)
            {
                var seat=b.FatBlock as Sandbox.ModAPI.IMyCockpit;
                if(seat!=null&&seat.Pilot!=null)return true;
            }
            return false;
        }
        private bool NpcCruiseOpenSpace(GalaxyCampaignSave s,Vector3D point,Vector3D direction)
        {
            if(MyAPIGateway.Physics==null||MyAPIGateway.Entities==null)return false;
            var end=point+direction*350;
            foreach(var w in s.Worlds)
            {
                var local=runtime.Surface(w.Id);
                double outer=local==null?w.Radius:Math.Max(w.Radius,local.MaximumRadius);
                double safe=outer+Math.Max(20000,outer*.8);
                if(Vector3D.DistanceSquared(w.Centre,point)<safe*safe||Vector3D.DistanceSquared(w.Centre,end)<safe*safe)
                    return false;
            }
            float interference;
            if(MyAPIGateway.Physics.CalculateNaturalGravityAt(point,out interference).LengthSquared()>.0001f||
                MyAPIGateway.Physics.CalculateNaturalGravityAt(end,out interference).LengthSquared()>.0001f)
                return false;
            // Swept volume for the initial coast. Do not materialize through a
            // station, a character, a grid or a voxel map including asteroids.
            var clearance=new BoundingSphereD(point+direction*175,270);
            npcCruiseClearance.Clear();
            MyAPIGateway.Entities.GetEntities(npcCruiseClearance,e=>!e.Closed&&!e.MarkedForClose&&
                (e is IMyCubeGrid||e is IMyCharacter||e is IMyVoxelBase)&&e.WorldAABB.Intersects(clearance));
            return npcCruiseClearance.Count==0;
        }
        private static bool NpcCruiseKnownHull(IMyCubeGrid grid)
        {
            return ColonyTerminal(grid,-1,2,-11,ColonyPilotSeat,"SmallBlockCockpit") is Sandbox.ModAPI.IMyCockpit&&
                ColonyTerminal(grid,-2,2,-10,ColonyControl,"SmallBlockRemoteControl") is Sandbox.ModAPI.IMyRemoteControl;
        }
        private bool NpcCruiseWreck(IMyCubeGrid grid,GalaxyNpcCarrierRecord r)
        {
            if(r.OriginalBlocks<1||NpcCruiseOccupied(grid))return false;
            // Require simultaneous loss of both control stations AND most of the
            // structure on an actually present native grid. Missing IDs, damage
            // to a single subsystem, capture, or despawn do not prove wrecking.
            if(ColonyTerminal(grid,-1,2,-11,ColonyPilotSeat,"SmallBlockCockpit")!=null||
                ColonyTerminal(grid,-2,2,-10,ColonyControl,"SmallBlockRemoteControl")!=null)return false;
            npcCruiseBlocks.Clear();grid.GetBlocks(npcCruiseBlocks);
            return npcCruiseBlocks.Count*2<r.OriginalBlocks;
        }

        private bool PackNpcCruise(GalaxyNpcCarrierRecord r,IMyCubeGrid grid)
        {
            if(!SafeOwner(grid,r.Faction)||NpcCruiseOccupied(grid)||Blocked(grid.GetPosition(),30,grid.EntityId))return false;
            var b=grid.GetObjectBuilder() as MyObjectBuilder_CubeGrid;
            if(b==null||b.CubeBlocks==null||b.CubeBlocks.Count==0)return false;
            string xml=MyAPIGateway.Utilities.SerializeToXML(b);
            var verified=MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(xml);
            if(verified==null||verified.EntityId!=grid.EntityId||verified.CubeBlocks==null||
                verified.CubeBlocks.Count!=b.CubeBlocks.Count||verified.DisplayName!=grid.DisplayName)return false;
            r.Snapshot=xml;r.Closing=true;r.Position=grid.GetPosition();
            SaveNpcCruise();
            grid.Close();
            return true;
        }

        internal void TickNpcCarriers(GalaxyCampaignSave s,Vector3D view,Vector3D player,double fraction)
        {
            if(s==null||!s.NpcExpeditionsEnabled||MyAPIGateway.Multiplayer!=null&&!MyAPIGateway.Multiplayer.IsServer)return;
            EnsureNpcCruise(s);
            if(npcCruiseArchiveFailed)return;
            npcCruiseTicks++;ReadNpcCruisePeople();
            int active=0;
            for(int i=npcCruiseArchive.Carriers.Count-1;i>=0;i--)
            {
                var record=npcCruiseArchive.Carriers[i];
                var route=s.Expeditions.Find(x=>x.Id==record.Route);
                if(route==null||!GalaxyExpeditions.Open(route)||!route.NpcManaged)
                {
                    // A completed record has no right to close a native ship.
                    // Salvage, attachments, and surviving live grids stay.
                    npcVoyages.Remove(record.Route);npcCruiseRetry.Remove(record.Route);npcCruiseMissingSince.Remove(record.Route);
                    npcCruiseArchive.Carriers.RemoveAt(i);SaveNpcCruise();continue;
                }
                if(record.Detached)continue;
                if(record.VerifiedLoss)
                {
                    runtime.RecordNpcCruiseLoss(record.Route);
                    continue;
                }
                if(record.Grid==0)continue;
                active++;
                var grid=Entity(record.Grid) as IMyCubeGrid;
                if(grid==null)
                {
                    if(record.Closing&&record.Snapshot!=null)
                    {record.Grid=0;record.Closing=false;active--;SaveNpcCruise();continue;}
                    int since;
                    if(!npcCruiseMissingSince.TryGetValue(record.Route,out since))npcCruiseMissingSince[record.Route]=npcCruiseTicks;
                    else if(npcCruiseTicks-since==20)log("GALAXY NPC CARRIER "+record.Route+" missing native grid; voyage held, no replacement or presumed loss");
                    continue;
                }
                npcCruiseMissingSince.Remove(record.Route);
                if(record.Closing)
                {
                    // The save may have preserved the original native grid.
                    // Live entity wins over a partially completed archive.
                    record.Closing=false;record.Snapshot=null;SaveNpcCruise();
                }
                var pos=grid.GetPosition();record.Position=pos;
                // Do not touch a renamed, captured or player-linked ship while
                // its native authority differs. Retain the identity and pin.
                if(grid.DisplayName!=NpcCruiseName(s,route))continue;
                if(CruiseDistance(pos,view,player)<=NpcCruiseStop*NpcCruiseStop&&NpcCruiseWreck(grid,record))
                {
                    record.VerifiedLoss=true;SaveNpcCruise();
                    log("GALAXY NPC CARRIER "+record.Route+" confirmed native wreck grid="+grid.EntityId);
                    runtime.RecordNpcCruiseLoss(record.Route);
                    return;
                }
                if(npcCruiseTicks>10&&SafeOwner(grid,record.Faction)&&!NpcCruiseOccupied(grid)&&
                    NpcCruiseKnownHull(grid)&&!ColonyKitOnBoard(grid))
                {
                    record.VerifiedLoss=true;SaveNpcCruise();
                    log("GALAXY NPC CARRIER "+record.Route+" lost its paid colony kit");
                    runtime.RecordNpcCruiseLoss(record.Route);
                    return;
                }
                if(!NpcLaunchMustRemainNative(route.Id)&&CruiseDistance(pos,view,player)>NpcCruiseStop*NpcCruiseStop&&PackNpcCruise(record,grid))
                {
                    log("GALAXY NPC CARRIER "+record.Route+" archived native hull with condition and cargo");
                    return; // At most one creation or close per tick.
                }
            }
            if(active>=NpcCruiseGridLimit)return;

            GalaxyExpedition selected=null;Vector3D point=Vector3D.Zero;
            double best=NpcCruiseStart*NpcCruiseStart;
            foreach(var route in s.Expeditions)
            {
                GalaxyNpcCarrierRecord record;int after;Vector3D planned;
                if(!NpcCruiseRoute(s,route,fraction,out planned)||
                    npcCruiseRetry.TryGetValue(route.Id,out after)&&npcCruiseTicks<after)continue;
                if(npcVoyages.TryGetValue(route.Id,out record)&&(record.Grid!=0||record.Detached||
                    record.VerifiedLoss||record.Issued&&string.IsNullOrEmpty(record.Snapshot)))continue;
                double d=CruiseDistance(planned,view,player);
                if(d>best)continue;
                selected=route;point=planned;best=d;
            }
            if(selected==null)return;
            npcCruiseRetry[selected.Id]=npcCruiseTicks+15;
            try{MaterializeNpcCruise(s,selected,point);}
            catch(Exception e){log("GALAXY NPC CARRIER "+selected.Id+" native cruise placement failed "+e.Message);}
        }

        private void MaterializeNpcCruise(GalaxyCampaignSave s,GalaxyExpedition route,Vector3D point)
        {
            var target=GalaxyCampaignRules.Find(s,route.Destination);
            if(target==null)return;
            var direction=target.Centre+TerritorialControl.Centre(route.DestinationCell)*target.Radius-point;
            if(direction.LengthSquared()<1||!FiniteCruisePoint(direction))return;
            direction=Vector3D.Normalize(direction);
            var faction=MyAPIGateway.Session.Factions.TryGetFactionById(s.Factions[route.Owner].NativeId);
            if(faction==null||!faction.IsEveryoneNpc()||faction.FounderId==0)return;
            GalaxyNpcCarrierRecord record;npcVoyages.TryGetValue(route.Id,out record);
            if(record!=null&&record.Faction!=faction.FactionId)return;
            string name=NpcCruiseName(s,route);
            var duplicates=new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(duplicates,e=>e is IMyCubeGrid&&!e.MarkedForClose&&((IMyCubeGrid)e).DisplayName==name);
            if(duplicates.Count!=0)
            {
                // A native save might have completed grid registration before
                // the archive transaction. Recover the exact prior ship once.
                if(duplicates.Count!=1)return;
                foreach(var found in duplicates)
                {
                    var old=found as IMyCubeGrid;
                    if(old==null||!SafeOwner(old,faction.FactionId,false,true)||!NpcCruiseKnownHull(old))return;
                    if(record==null)
                    {
                        npcCruiseBlocks.Clear();old.GetBlocks(npcCruiseBlocks);
                        record=new GalaxyNpcCarrierRecord{Route=route.Id,Faction=faction.FactionId,OriginalBlocks=npcCruiseBlocks.Count};
                        npcVoyages.Add(record.Route,record);npcCruiseArchive.Carriers.Add(record);
                    }
                    record.Issued=true;record.Grid=old.EntityId;record.Snapshot=null;record.Closing=false;record.Position=old.GetPosition();
                    SaveNpcCruise();
                }
                return;
            }

            if(!NpcCruiseOpenSpace(s,point,direction))return;
            bool restore=record!=null&&record.Issued;
            MyObjectBuilder_CubeGrid builder;
            if(restore)
            {
                if(string.IsNullOrEmpty(record.Snapshot))return;
                builder=MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(record.Snapshot);
                if(builder==null||builder.DisplayName!=name||builder.CubeBlocks==null||builder.CubeBlocks.Count==0)return;
            }
            else
            {
                var source=ColonyDefinition();
                if(source==null||!ColonyLanderAvailable())return;
                builder=MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(
                    MyAPIGateway.Utilities.SerializeToXML(source));
                if(!ColonyTemplate(builder))return;
                foreach(var b in builder.CubeBlocks)
                {b.Owner=faction.FounderId;b.BuiltBy=faction.FounderId;b.ShareMode=MyOwnershipShareModeEnum.Faction;}
            }

            var up=SurfaceSiteSurvey.Forward(direction);
            var pose=MatrixD.CreateWorld(point,direction,up);
            builder.DisplayName=name;builder.IsStatic=false;
            builder.PositionAndOrientation=new VRage.MyPositionAndOrientation(pose.Translation,(Vector3)pose.Forward,(Vector3)pose.Up);
            // Repositioning is only an offscreen streaming operation. Once
            // native, the grid is never teleported or steered by this bridge.
            double speed=restore?Math.Min(NpcCoast,new Vector3(builder.LinearVelocity.X,builder.LinearVelocity.Y,builder.LinearVelocity.Z).Length()):NpcCoast;
            builder.LinearVelocity=(Vector3)(direction*speed);builder.AngularVelocity=Vector3.Zero;
            int expected=builder.CubeBlocks.Count;
            MyAPIGateway.Entities.RemapObjectBuilder(builder);
            var grid=MyAPIGateway.Entities.CreateFromObjectBuilderAndAdd(builder) as IMyCubeGrid;
            if(grid==null)return;
            grid.Save=false;
            bool createdRecord=false,wroteRecord=false;
            string previousSnapshot=record==null?null:record.Snapshot;
            Vector3D previousPosition=record==null?Vector3D.Zero:record.Position;
            try
            {
                npcCruiseBlocks.Clear();grid.GetBlocks(npcCruiseBlocks);
                if(grid.IsStatic||grid.DisplayName!=name||npcCruiseBlocks.Count!=expected||
                    !SafeOwner(grid,faction.FactionId)||Vector3D.DistanceSquared(grid.GetPosition(),point)>6.25||
                    !restore&&(!NpcCruiseKnownHull(grid)||!StockNewColonyKit(grid)))
                {grid.Close();return;}
                var remote=ColonyTerminal(grid,-2,2,-10,ColonyControl,"SmallBlockRemoteControl") as Sandbox.ModAPI.IMyRemoteControl;
                if(remote!=null)
                {
                    if(remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);
                    remote.ClearWaypoints();remote.DampenersOverride=false;
                }
                if(record==null)
                {
                    record=new GalaxyNpcCarrierRecord{Route=route.Id,Faction=faction.FactionId,OriginalBlocks=expected};
                    npcVoyages.Add(record.Route,record);npcCruiseArchive.Carriers.Add(record);createdRecord=true;
                }
                wroteRecord=true;
                record.Issued=true;record.Grid=grid.EntityId;record.Closing=false;record.Snapshot=null;record.Position=grid.GetPosition();
                SaveNpcCruise();grid.Save=true;
            }
            catch
            {
                if(createdRecord){npcVoyages.Remove(route.Id);npcCruiseArchive.Carriers.Remove(record);}
                else if(wroteRecord)
                {
                    record.Issued=restore;record.Grid=0;record.Closing=false;
                    record.Snapshot=previousSnapshot;record.Position=previousPosition;
                }
                grid.Close();throw;
            }
            log("GALAXY NPC CARRIER "+route.Id+(restore?" restored ":" commissioned ")+ColonyPrefab+" grid="+grid.EntityId+
                " at "+record.Position);
        }
    }
}
