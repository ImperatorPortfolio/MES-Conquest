using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.Definitions;
using Sandbox.Common.ObjectBuilders;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.ModAPI;
using VRage.Game.Components;
using VRage.Game.Models;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    public sealed class GalaxyPhysicalAssetArchive
    {
        public long Seed;
        public List<GalaxyPhysicalAssetRecord> Assets=new List<GalaxyPhysicalAssetRecord>();
    }

    public sealed class GalaxyPhysicalAssetRecord
    {
        public long Operation,Grid,Faction,ScoutObserver,PendingPatrolCrew;
        public int SurveyAttempt,CrewLost,OriginalBlocks;
        public bool Surveyed,Closing,ScoutObserverLost,DedicatedScoutPilot,ScoutCruise;
        public string Snapshot;
        public double ScoutSimMetres;
        public int ScoutResupplyTicks;
        public Vector3D Position,ScoutServicePad;
        public List<long> Crew=new List<long>();
    }

    // Only paid campaign operations are eligible. No ambient spawn groups or
    // independent encounter generator; this archive keeps native damage and ownership.
    internal sealed partial class GalaxyPhysicalAssets
    {
        internal const double Start=3500,Stop=5000;
        private const double Around=700,FacilityStart=4500;
        private const string Key="MES_CONQUEST_GALAXY_ASSETS_V1";
        private readonly GalaxyCampaignRuntime runtime;
        private readonly Action<string> log;
        private readonly Dictionary<long,GalaxyPhysicalAssetRecord> byId=new Dictionary<long,GalaxyPhysicalAssetRecord>();
        private readonly Dictionary<long,GalaxyOperation> operations=new Dictionary<long,GalaxyOperation>();
        private readonly Dictionary<long,int> retry=new Dictionary<long,int>(),crewRetry=new Dictionary<long,int>();
        private readonly HashSet<IMyEntity> nearby=new HashSet<IMyEntity>();
        private readonly List<IMyCubeGrid> linked=new List<IMyCubeGrid>();
        private readonly List<IMyPlayer> onlinePatrolPlayers=new List<IMyPlayer>();
        private readonly Dictionary<long,int> patrolCrewDeadline=new Dictionary<long,int>();
        private readonly List<IMySlimBlock> facilityBlocks=new List<IMySlimBlock>();
        private GalaxyPhysicalAssetArchive archive;
        private int ticks;
        private readonly GalaxyFieldFlight flight=new GalaxyFieldFlight();
        private readonly GalaxyScoutField scoutField;
        private readonly GalaxyScoutAvionics scoutAvionics=new GalaxyScoutAvionics();
        private bool scoutAvionicsError,scoutPersonnelError;
        private readonly Dictionary<long,string> notices=new Dictionary<long,string>();
        private readonly Dictionary<long,int> localFoundationAttempts=new Dictionary<long,int>();
        private readonly Dictionary<long,int> apronReportTick=new Dictionary<long,int>();
        private bool missingBotServiceLogged;

        internal GalaxyPhysicalAssets(GalaxyCampaignRuntime runtime,Action<string> log)
        {this.runtime=runtime;this.log=log;scoutField=new GalaxyScoutField(runtime);}

        internal static string Prefab(int kind)
        {
            if(kind==GalaxyOperations.Scout)return CustomScoutPrefab;
            if(kind==GalaxyOperations.Prospector)return "DS_Miner_DrifterDrone";
            if(kind==GalaxyOperations.Troops)return "Salvage_Planetary_PatrolCraft";
            if(kind==GalaxyOperations.Escort)return "CQ_EscortDrone";
            if(kind==GalaxyOperations.LightAttack)return "CQ_LightAttackCraft";
            if(kind==GalaxyOperations.OrbitalEscort)return "CQ_OrbitalEscort";
            if(kind==GalaxyOperations.RecoveryCraft)return "CQ_RecoveryCraft";
            if(kind==GalaxyOperations.FleetTender)return "CQ_FleetTender";
            if(kind==GalaxyOperations.Interceptor)return "CQ_InterceptorDrone";
            if(kind==GalaxyOperations.HeavyAssault)return "CQ_HeavyAssaultCraft";
            if(kind==GalaxyOperations.SiegeBomber)return "CQ_SiegeBomber";
            return AssetCatalogue.PrefabAt((InstallationKind)kind,1);
        }

        private static string UnitPrefab(GalaxyOperation op)
        {
            var recipe=string.IsNullOrEmpty(op.ProductionRole)?null:GalaxyProduction.Find(op.ProductionRole);
            return recipe!=null&&recipe.Kind==op.Kind?recipe.Prefab:Prefab(op.Kind);
        }

        internal static bool LaunchComplexAvailable()
        {
            var def=MyDefinitionManager.Static.GetPrefabDefinition(AssetCatalogue.PrefabAt(InstallationKind.OrbitalPort,1));
            return def!=null&&def.CubeGrids!=null&&def.CubeGrids.Length==1&&def.CubeGrids[0].IsStatic;
        }

        internal static bool Eligible(GalaxyCampaignSave s,GalaxyOperation a)
        {return a.Paid>0&&!a.OrePending&&!GalaxyExpeditions.HoldsCargo(s,a.Id)&&a.Ready<=s.Turn&&a.Owner>=0&&a.Owner<s.Factions.Count&&!s.Factions[a.Owner].Defeated&&(!s.Factions[a.Owner].Player||s.GroundRules&&(GalaxyOperations.Facility(a)||a.Kind==GalaxyOperations.Scout||PlayerTroopOrder(s,a)||PlayerEscortOrder(s,a)||PlayerOrbitalOrder(s,a)||PlayerRecoveryOrder(s,a)));}

        private static bool PlayerTroopOrder(GalaxyCampaignSave s,GalaxyOperation a)
        {return s.GroundRules&&a.PlayerCommissioned&&a.Kind==GalaxyOperations.Troops&&s.Factions[a.Owner].Player;}

        internal static string PlayerTroopDeploymentBlocker(long nativeFaction,string prefab=null)
        {
            var session=MyAPIGateway.Session;
            var faction=session==null||session.Factions==null?null:session.Factions.TryGetFactionById(nativeFaction);
            if(faction==null||faction.IsEveryoneNpc()||faction.FounderId==0)return "This requires your player faction.";
            IMyNPCSpawnerSessionComponent service;
            if(!session.TryGetComponentByInterfaceType<IMyNPCSpawnerSessionComponent>(out service)||service==null)
                return "Native squad deployment is unavailable.";
            var template=MyDefinitionManager.Static.GetPrefabDefinition(prefab??Prefab(GalaxyOperations.Troops));
            return template!=null&&template.CubeGrids!=null&&template.CubeGrids.Length==1&&
                template.CubeGrids[0].CubeBlocks!=null&&template.CubeGrids[0].CubeBlocks.Count>0?
                null:"Line infantry deployment prefab is not available.";
        }

        internal static Vector3D LogicalDirection(GalaxyOperation a,GalaxyWorld w,int turn,double fraction)
        {
            var current=GalaxyOperations.Direction(a,w,turn);
            if(GalaxyOperations.Facility(a)||a.Target<0||turn<a.Ready||fraction<=0)return current;
            var next=GalaxyOperations.Direction(a,w,turn+1);
            return Vector3D.Normalize(Vector3D.Lerp(current,next,Math.Min(1,fraction)));
        }

        internal Vector3D Direction(GalaxyOperation a,GalaxyWorld w,int turn,double fraction)
        {
            GalaxyPhysicalAssetRecord r;
            if(byId.TryGetValue(a.Id,out r)&&(r.Grid!=0||r.ScoutCruise||(GalaxyOperations.Facility(a)||GalaxyOperations.FixedDetachment(a))&&r.Surveyed))
                return Vector3D.Normalize(r.Position-w.Centre);
            return LogicalDirection(a,w,turn,fraction);
        }

        internal string Status(GalaxyOperation a,int turn)
        {
            if(a.OrePending)return "Native ore survey in progress";
            if(a.Ready>turn)return "Not deployed yet";
            GalaxyPhysicalAssetRecord r;
            string details;
            if(byId.TryGetValue(a.Id,out r)&&r.Grid!=0)
            {
                if(a.Kind==GalaxyOperations.Troops)
                    return (notices.TryGetValue(a.Id,out details)?details:"Physical patrol")+" / "+r.Crew.Count+" deployed / "+a.Strength+" surviving";
                return notices.TryGetValue(a.Id,out details)?details:"Physical asset nearby";
            }
            if(notices.TryGetValue(a.Id,out details))return details;
            if(r!=null&&r.ScoutCruise)return "In flight / outside local range";
            Vector3D confirmed;
            if(GalaxyOperations.Facility(a))return TryFixedPosition(a.Id,out confirmed)?"Verified site / streams in within 4.5 km":
                "Planned site / click to request verified GPS";
            return "Streams in within 3.5 km of contact";
        }

        internal bool TryFixedPosition(long id,out Vector3D position)
        {
            position=Vector3D.Zero;
            GalaxyPhysicalAssetRecord r;
            if(!byId.TryGetValue(id,out r)||!r.Surveyed)return false;
            var grid=Grid(r);
            if(grid==null&&string.IsNullOrEmpty(r.Snapshot))return false;
            position=grid!=null?grid.GetPosition():r.Position;return true;
        }

        internal bool TryLiveOperationPosition(long id,out Vector3D position)
        {
            position=Vector3D.Zero;
            GalaxyPhysicalAssetRecord record;
            if(!byId.TryGetValue(id,out record))return false;
            var grid=Grid(record);
            if(grid==null||grid.Closed||grid.MarkedForClose)return false;
            position=grid.GetPosition();return true;
        }

        internal bool TryProductionPower(long id,out bool powered)
        {
            powered=false;
            GalaxyPhysicalAssetRecord r;
            if(!byId.TryGetValue(id,out r))return false;
            var grid=Grid(r);
            if(grid==null||grid.Closed||grid.MarkedForClose||grid.ResourceDistributor==null)return false;
            var electricity=Sandbox.Game.EntityComponents.MyResourceDistributorComponent.ElectricityId;
            var resources=grid.ResourceDistributor;
            double capacity=resources.MaxAvailableResourceByType(electricity,grid);
            double required=resources.TotalRequiredInputByType(electricity,grid);
            if(double.IsNaN(capacity)||double.IsNaN(required))return false;
            powered=capacity>0&&capacity+0.0001>=required;
            return true;
        }

        internal bool IsMaterialized(long id)
        {
            GalaxyPhysicalAssetRecord r;return byId.TryGetValue(id,out r)&&r.Grid!=0&&Grid(r)!=null;
        }

        internal static bool ShouldStream(double distanceSquared)
        {return distanceSquared<=Start*Start;}

        internal static bool CanStreamOut(double observerDistance,double playerDistance,bool independentNpc)
        {return independentNpc&&observerDistance>Stop*Stop&&playerDistance>Stop*Stop;}

        private static string Token(long id){return "[CGA:"+id.ToString(CultureInfo.InvariantCulture)+"]";}

        private static IMyEntity Entity(long id)
        {
            IMyEntity e;
            return id!=0&&MyAPIGateway.Entities.TryGetEntityById(id,out e)&&e!=null&&!e.Closed&&!e.MarkedForClose?e:null;
        }

        private static IMyCubeGrid Grid(GalaxyPhysicalAssetRecord r)
        {
            var g=Entity(r.Grid) as IMyCubeGrid;
            return g!=null&&(g.DisplayName??"").EndsWith(Token(r.Operation),StringComparison.Ordinal)?g:null;
        }

        private static IMyCharacter Crew(GalaxyPhysicalAssetRecord r,long id)
        {
            var c=Entity(id) as IMyCharacter;
            return c!=null&&c.IsBot&&!c.IsPlayer&&(c.DisplayName??"").EndsWith(Token(r.Operation),StringComparison.Ordinal)?c:null;
        }

        private void Ensure(GalaxyCampaignSave s)
        {
            if(archive!=null)return;
            string xml;
            var loaded=MyAPIGateway.Utilities.GetVariable<string>(Key,out xml)?
                MyAPIGateway.Utilities.SerializeFromXML<GalaxyPhysicalAssetArchive>(xml):new GalaxyPhysicalAssetArchive{Seed=s.Seed};
            if(loaded==null||loaded.Seed!=s.Seed||loaded.Assets==null)throw new InvalidOperationException("Physical asset archive belongs to another campaign.");
            var gridIds=new HashSet<long>();var crewIds=new HashSet<long>();
            foreach(var r in loaded.Assets)
            {
                if(r==null||r.Operation<=0||r.Crew==null||r.CrewLost<0||byId.ContainsKey(r.Operation)||
                    r.Grid!=0&&!gridIds.Add(r.Grid))
                    throw new InvalidOperationException("Duplicate or corrupt physical campaign asset.");
                if(r.PendingPatrolCrew<0||r.PendingPatrolCrew!=0&&!crewIds.Add(r.PendingPatrolCrew))
                    throw new InvalidOperationException("Duplicate pending campaign crew.");
                foreach(long id in r.Crew)if(id<=0||!crewIds.Add(id))throw new InvalidOperationException("Duplicate campaign crew.");
                byId.Add(r.Operation,r);
            }
            archive=loaded;
        }

        private void Save()
        {MyAPIGateway.Utilities.SetVariable<string>(Key,MyAPIGateway.Utilities.SerializeToXML(archive));}

        private GalaxyPhysicalAssetRecord Register(GalaxyOperation op,long faction)
        {
            GalaxyPhysicalAssetRecord r;
            if(byId.TryGetValue(op.Id,out r))return r;
            r=new GalaxyPhysicalAssetRecord{Operation=op.Id,Faction=faction};
            byId.Add(op.Id,r);archive.Assets.Add(r);return r;
        }

        private void Forget(GalaxyPhysicalAssetRecord r)
        {
            byId.Remove(r.Operation);archive.Assets.Remove(r);retry.Remove(r.Operation);crewRetry.Remove(r.Operation);
            notices.Remove(r.Operation);patrolCrewDeadline.Remove(r.Operation);apronReportTick.Remove(r.Operation);scoutApronSearch.Remove(r.Operation);flight.Forget(r.Operation);scoutField.Forget(r.Operation);Save();
        }

        private bool SafeOwner(IMyCubeGrid grid,long faction,bool playerScout=false,bool allowDock=false)
        {
            if(grid.BigOwners.Count==0||MyAPIGateway.GridGroups==null)return false;
            linked.Clear();MyAPIGateway.GridGroups.GetGroup(grid,GridLinkTypeEnum.Physical,linked);
            if(linked.Count>1&&!allowDock)return false;
            foreach(long id in grid.BigOwners)if(!Belongs(id,faction,playerScout))return false;
            foreach(long id in grid.SmallOwners)if(id!=0&&!Belongs(id,faction,playerScout))return false;
            return true;
        }

        private static bool Belongs(long identity,long faction,bool playerScout=false)
        {
            var f=MyAPIGateway.Session.Factions.TryGetPlayerFaction(identity);
            return f!=null&&f.FactionId==faction&&(playerScout||f.IsEveryoneNpc());
        }

        internal void TickScoutDrops(){scoutField.TickDrops();}
        internal void StopScoutDrops(){scoutField.StopDrops();}
        internal void SuspendScoutDrops(){scoutField.SuspendDrops();}
        internal void RestartScoutDocking(long id){scoutField.Forget(id);}

        internal bool ScoutInVisualRange(long id,Vector3D observer)
        {
            GalaxyPhysicalAssetRecord r;
            return byId.TryGetValue(id,out r)&&r.Grid!=0&&Vector3D.DistanceSquared(observer,r.Position)<1200*1200;
        }

        private bool Blocked(Vector3D point,double radius,long skip=0,long skipActor=0)
        {
            var area=new BoundingSphereD(point,radius);nearby.Clear();
            MyAPIGateway.Entities.GetEntities(nearby,e=>e.EntityId!=skip&&e.EntityId!=skipActor&&!e.MarkedForClose&&
                (e is IMyCubeGrid||e is IMyCharacter)&&e.WorldAABB.Intersects(area));
            return nearby.Count>0;
        }

        internal bool Holds(GalaxyCampaignSave s,long world,int cell,long claimant)
        {
            foreach(var op in s.Operations)
            {
                if(op.World!=world||op.Home!=cell||!GalaxyOperations.Facility(op)||op.Ready>s.Turn)continue;
                GalaxyPhysicalAssetRecord r;
                if(!byId.TryGetValue(op.Id,out r))continue;
                var grid=Grid(r);
                if(grid==null||grid.BigOwners.Count==0)continue;
                bool taken=true;
                foreach(long identity in grid.BigOwners)
                {
                    var faction=MyAPIGateway.Session.Factions.TryGetPlayerFaction(identity);
                    if(faction==null||faction.FactionId!=claimant){taken=false;break;}
                }
                if(taken)return true;
            }
            return false;
        }

        private void ApplyCapture(GalaxyCampaignSave s,GalaxyOperation op,GalaxyPhysicalAssetRecord r,IMyCubeGrid grid,Vector3D player)
        {
            long owner=s.Factions[op.Owner].NativeId;
            if(owner==r.Faction)return;
            var f=MyAPIGateway.Session.Factions.TryGetFactionById(owner);
            if(f==null||f.FounderId==0)return;
            if(!f.IsEveryoneNpc())
            {
                // A captured installation is now a player asset, never stream it out.
                r.Faction=owner;Save();return;
            }
            if(Vector3D.DistanceSquared(player,grid.GetPosition())<Around*Around||!SafeOwner(grid,r.Faction))return;
            grid.ChangeGridOwnership(f.FounderId,MyOwnershipShareModeEnum.Faction);
            r.Faction=owner;Save();
        }

        private bool HumanNearPatrol(GalaxyPhysicalAssetRecord r,IMyCubeGrid grid)
        {
            if(MyAPIGateway.Players==null)return true;
            if(MyAPIGateway.Players.GetPlayerControllingEntity(grid)!=null)return true;
            facilityBlocks.Clear();
            grid.GetBlocks(facilityBlocks,b=>b.FatBlock is Sandbox.ModAPI.IMyShipController);
            foreach(var seat in facilityBlocks)
            {
                var control=(Sandbox.ModAPI.IMyShipController)seat.FatBlock;
                if(control.IsUnderControl)return true;
            }
            onlinePatrolPlayers.Clear();
            MyAPIGateway.Players.GetPlayers(onlinePatrolPlayers,p=>!p.IsBot);
            double distance=grid.WorldAABB.HalfExtents.Length()+Around;
            foreach(var p in onlinePatrolPlayers)
            {
                if(p.Character==null)continue;
                var position=p.Character.GetPosition();
                if(Vector3D.DistanceSquared(position,grid.GetPosition())<=distance*distance||CrewNear(r,position))return true;
            }
            return false;
        }

        private bool CrewNear(GalaxyPhysicalAssetRecord r,Vector3D player)
        {
            foreach(long id in r.Crew)
            {
                var c=Crew(r,id);
                if(c!=null&&!c.IsDead&&Vector3D.DistanceSquared(player,c.GetPosition())<Around*Around)return true;
            }
            return false;
        }

        private void RemoveCrew(GalaxyPhysicalAssetRecord r)
        {
            foreach(long id in r.Crew)
            {
                var c=Crew(r,id);
                if(c!=null&&!c.IsDead)c.Close();
            }
            r.Crew.Clear();
        }

        private void CheckCrew(GalaxyPhysicalAssetRecord r)
        {
            if(ticks<25)return;
            int lost=0;
            for(int i=r.Crew.Count-1;i>=0;i--)
            {
                var c=Crew(r,r.Crew[i]);
                if(c!=null&&!c.IsDead)continue;
                r.Crew.RemoveAt(i);lost++;
            }
            if(lost>0){r.CrewLost+=lost;Save();}
            if(r.CrewLost>0)runtime.RecordPhysicalCasualties(r.Operation,r.CrewLost);
        }

        private bool Pack(GalaxyPhysicalAssetRecord r,IMyCubeGrid grid,GalaxyOperation op)
        {
            if(r.PendingPatrolCrew!=0)return false;
            bool playerScout=op.Kind==GalaxyOperations.Scout&&op.ScoutPadEntity!=0;
            if(playerScout&&(GalaxyScout.Phase(op)!=GalaxyScout.Outbound&&GalaxyScout.Phase(op)!=GalaxyScout.Return||
                !scoutField.CanObserve(grid)||MyAPIGateway.Players==null||MyAPIGateway.Players.GetPlayerControllingEntity(grid)!=null||
                ScoutSeenByOtherPlayer(grid.GetPosition())||
                !ArchiveFlightCrew(op.Id,grid)))return false;
            if(!playerScout&&op.Kind==GalaxyOperations.Scout&&ActiveScoutCrew(op.Id))return false;
                        if(!playerScout&&op.Kind==GalaxyOperations.Scout&&!ReleaseScoutObserverForArchive(r,grid))return false;
            if(!playerScout&&Blocked(grid.GetPosition(),15,grid.EntityId)&&r.Crew.Count==0)return false;
            if(op.Kind==GalaxyOperations.Scout)scoutField.SuspendDrop(op.Id);
            var builder=grid.GetObjectBuilder() as MyObjectBuilder_CubeGrid;
            if(builder==null||builder.CubeBlocks==null||builder.CubeBlocks.Count==0)return false;
            var xml=MyAPIGateway.Utilities.SerializeToXML(builder);
            var verified=MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(xml);
            if(verified==null||verified.EntityId!=grid.EntityId||verified.CubeBlocks.Count!=builder.CubeBlocks.Count)return false;
                        if(op.Kind==GalaxyOperations.Scout&&!playerScout)
                runtime.StreamScoutOut(op.Id,grid.GetPosition(),!r.ScoutObserverLost&&scoutField.CanObserve(grid));
            CheckCrew(r);RemoveCrew(r);
            r.Snapshot=xml;r.Closing=true;r.Position=grid.GetPosition();r.ScoutCruise=playerScout;
            if(playerScout)
            {
                r.ScoutSimMetres=0;r.ScoutResupplyTicks=0;
                log("GALAXY SCOUT "+op.Id+" transferred to the campaign simulation");
            }
            notices.Remove(r.Operation);flight.Forget(r.Operation);scoutField.Forget(r.Operation);Save();
            grid.Close();return true;
        }

        internal void Tick(GalaxyCampaignSave s,Vector3D view,Vector3D player,double fraction)
        {
            if(MyAPIGateway.Multiplayer!=null&&!MyAPIGateway.Multiplayer.IsServer)return;
            Ensure(s);ticks++;
            if(!scoutPersonnelError)
                try{TickScoutPersonnel(s,player);}
                catch(Exception e){scoutPersonnelError=true;log("GALAXY SCOUT personnel suspended: "+e);}
            if(ticks%2==0&&!scoutAvionicsError)
                try{scoutAvionics.RefreshManual(player);}
                catch(Exception e){scoutAvionicsError=true;log("GALAXY SCOUT manual displays unavailable: "+e.Message);}
            operations.Clear();foreach(var op in s.Operations)operations[op.Id]=op;
            int infantryBudget=2;
            for(int i=archive.Assets.Count-1;i>=0;i--)
            {
                var r=archive.Assets[i];var grid=Grid(r);
                GalaxyOperation op;operations.TryGetValue(r.Operation,out op);
                // The native carrier owns the linked cargo's movement until
                // physical unloading; never start its own autopilot or archive it.
                if(HasLineTransport(r.Operation)||op!=null&&GalaxyExpeditions.HoldsCargo(s,op.Id))continue;
                if(r.PendingPatrolCrew!=0&&!ResolvePatrolCrew(r)&&grid==null)continue;
                if(r.Grid!=0&&grid==null)
                {
                    if(ticks<10)continue;
                    if(!r.Closing)
                    {
                        if(op!=null&&op.Kind==GalaxyOperations.Scout)ReleaseLostScout(r);
                        if(op!=null)runtime.LosePhysicalOperation(r.Operation);
                        // Preserve any survivors near a player until they leave.
                        if(CrewNear(r,player)){r.Grid=0;Save();return;}
                        RemoveCrew(r);Forget(r);return;
                    }
                    r.Closing=false;r.Grid=0;Save();
                }
                if(grid!=null&&r.Closing)
                {r.Closing=false;r.Snapshot=null;r.ScoutCruise=false;Save();}
                if(op==null)
                {
                    if(grid==null)
                    {
                        if(!CrewNear(r,player)){RemoveCrew(r);Forget(r);return;}
                        continue;
                    }
                    if(!CanStreamOut(Vector3D.DistanceSquared(view,grid.GetPosition()),
                        Vector3D.DistanceSquared(player,grid.GetPosition()),true)||CrewNear(r,player))continue;
                    // Retired or captured NPC sites become scenery until the player has left.
                    // Never close salvaged or player-linked grids.
                    if(SafeOwner(grid,r.Faction))grid.Close();
                    RemoveCrew(r);Forget(r);return;
                }
                if(grid==null)
                {
                    if(r.ScoutCruise&&TickArchivedScout(s,op,r,view,player))return;
                    continue;
                }
                r.Position=grid.GetPosition();
                // Commissioned manual orbital ships remain native property.
                // Never pack them away to the original surface yard.
                if(PlayerOrbitalOrder(s,op))
                {
                    if(ticks%5==(op.Id%5))ObserveOrbitalEscort(s,r,op,grid);
                    continue;
                }
                if(PlayerRecoveryOrder(s,op))continue;
                ApplyCapture(s,op,r,grid,player);
                bool commissionedPatrol=PlayerTroopOrder(s,op),commissionedEscort=PlayerEscortOrder(s,op);
                if(GalaxyOperations.Facility(op)&&(ticks+i)%5==0)
                {
                    if(CheckFacilityCondition(op,r,grid))return;
                    if(op.Kind==(int)InstallationKind.FrontierFort)RefreshScoutServicePad(r,grid);
                    bool powered;
                    if(GalaxyProduction.Producer((InstallationKind)op.Kind)&&TryProductionPower(op.Id,out powered)&&
                        op.NativeProductionPowerOff==powered)
                    {runtime.RecordProductionPower(op.Id,powered);return;}
                }
                CheckCrew(r);
                if(op.Kind==(int)InstallationKind.Mine&&(ticks+i)%5==0)UpdateMineDisplay(op,grid,s.Turn);
                if(GalaxyFieldFlight.IsAircraft(op)&&SafeOwner(grid,r.Faction,op.Kind==GalaxyOperations.Scout||commissionedEscort,op.Kind==GalaxyOperations.Scout)&&
                    (op.Kind==GalaxyOperations.Scout&&ActiveScoutCrew(op.Id)||
                     Vector3D.DistanceSquared(view,r.Position)<=Stop*Stop||Vector3D.DistanceSquared(player,r.Position)<=Stop*Stop))
                {
                    try{var detail=op.Kind==GalaxyOperations.Scout?scoutField.Follow(s,GalaxyCampaignRules.Find(s,op.World),op,grid,
                        runtime.Surface(op.World),flight,ticks,s.Factions[op.Owner].Player?PlayerScoutCrew(op,grid):TryScoutObserver(r,op,grid,false)):
                        GalaxyAirPatrol.AirWing(op)&&!EscortHasLift(grid)?"Aircraft held: insufficient verified lift":
                        flight.Follow(op,grid,runtime.Surface(op.World),ticks,EscortContact(s,op));if(detail!=null)notices[op.Id]=detail;}
                    catch(Exception e){notices[op.Id]="Flight route unavailable";log("GALAXY ASSET "+op.Id+" route failed: "+e.Message);}
                    if(op.Kind==GalaxyOperations.Scout&&!scoutAvionicsError&&Vector3D.DistanceSquared(player,r.Position)<250*250)
                    {
                        string status;notices.TryGetValue(op.Id,out status);
                        try{scoutAvionics.Refresh(grid,op.Id,status);}
                        catch(Exception e){scoutAvionicsError=true;log("GALAXY SCOUT displays unavailable: "+e.Message);}
                    }
                }
                if(CanStreamOut(Vector3D.DistanceSquared(view,r.Position),Vector3D.DistanceSquared(player,r.Position),SafeOwner(grid,r.Faction,op.Kind==GalaxyOperations.Scout||commissionedPatrol||commissionedEscort))
                    &&(!commissionedPatrol&&!commissionedEscort||!HumanNearPatrol(r,grid))&&!CrewNear(r,player)&&Pack(r,grid,op))return;
                if(op.Kind==GalaxyOperations.Troops&&infantryBudget>0&&
                    Vector3D.DistanceSquared(commissionedPatrol?player:view,r.Position)<Start*Start&&
                    SafeOwner(grid,r.Faction,commissionedPatrol))
                    try{infantryBudget-=TryCrew(r,op,grid,infantryBudget,commissionedPatrol);}
                    catch(Exception e){crewRetry[op.Id]=ticks+120;log("GALAXY ASSET "+op.Id+" infantry could not deploy: "+e.Message);}
            }
            if(ticks<3)return;
            if(ticks%2==0&&runtime.RefundUnsupportedMineSurveys())return;
            GalaxyOperation best=null;Vector3D position=Vector3D.Zero,bestObserver=view;double distance=double.MaxValue;
            int priority=0;
            foreach(var op in s.Operations)
            {
                if(!Eligible(s,op)||HasLineTransport(op.Id))continue;
                int after;if(retry.TryGetValue(op.Id,out after)&&ticks<after)continue;
                GalaxyPhysicalAssetRecord r;byId.TryGetValue(op.Id,out r);
                if(r!=null&&(r.Grid!=0||r.Closing))continue;
                var w=GalaxyCampaignRules.Find(s,op.World);if(w==null)continue;
                var p=runtime.Surface(w.Id);if(p==null)continue;
                bool fixedSite=GalaxyOperations.Facility(op);
                if(fixedSite&&w.Control[op.Home]!=op.Owner&&!GalaxyExpeditions.AwaitingFoundation(s,op.Id))continue;
                var dir=r!=null&&r.ScoutCruise?Vector3D.Normalize(r.Position-w.Centre):LogicalDirection(op,w,s.Turn,fraction);
                var rough=w.Centre+dir*w.Radius;
                bool requested=fixedSite&&ticks%3==0&&runtime.WantsFixedSiteSurvey(op.Id)&&
                    (r==null||string.IsNullOrEmpty(r.Snapshot));
                int priorityHere=!requested?0:runtime.WantsUserSiteGps(op.Id)?2:1;
                double start=fixedSite?FacilityStart:Start;
                double slack=start+(p.MaximumRadius-p.MinimumRadius)+1800;
                var observer=r!=null&&r.ScoutCruise&&Vector3D.DistanceSquared(rough,player)<Vector3D.DistanceSquared(rough,view)?player:view;
                if(!requested&&(r==null||!r.Surveyed||!fixedSite)&&Vector3D.DistanceSquared(rough,observer)>slack*slack)continue;
                var candidate=(fixedSite||GalaxyOperations.FixedDetachment(op))&&r!=null&&r.Surveyed?r.Position:p.ProjectSurface(rough);
                double d=Vector3D.DistanceSquared(candidate,observer);
                double reach=fixedSite&&(r==null||!r.Surveyed)?start+2400:start;
                if(!requested&&d>reach*reach||best!=null&&(priority>priorityHere||priorityHere==priority&&d>=distance))continue;
                best=op;distance=d;position=candidate;priority=priorityHere;bestObserver=observer;
            }
            if(best==null)return;
            retry[best.Id]=ticks+(GalaxyOperations.Facility(best)?2:4);
            try{Spawn(s,best,bestObserver,position,fraction);}
            catch(Exception e){retry[best.Id]=ticks+120;notices[best.Id]="Spawn failed; retry scheduled";log("GALAXY ASSET "+best.Id+" could not deploy: "+e.Message);}
        }

        private void RefreshScoutServicePad(GalaxyPhysicalAssetRecord r,IMyCubeGrid grid)
        {
            var pad=GalaxyScoutField.FindPad(grid.GetPosition(),160,r.Faction,0,grid.EntityId);
            bool supplied=false;
            if(pad!=null&&pad.CubeGrid.EntityId==grid.EntityId)
            {
                facilityBlocks.Clear();grid.GetBlocks(facilityBlocks);
                foreach(var part in facilityBlocks)
                {
                    var tank=part.FatBlock as Sandbox.ModAPI.Ingame.IMyGasTank;
                    if(tank!=null&&tank.IsWorking&&tank.FilledRatio>=.20&&
                        (tank.BlockDefinition.SubtypeName??"").IndexOf("Hydrogen",StringComparison.OrdinalIgnoreCase)>=0)
                    {supplied=true;break;}
                }
            }
            var position=supplied?pad.GetPosition():Vector3D.Zero;
            if(position!=r.ScoutServicePad){r.ScoutServicePad=position;Save();}
        }

        internal static bool ScoutFortActive(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation fort,int owner)
        {
            return fort!=null&&fort.World==w.Id&&fort.Owner==owner&&fort.Kind==(int)InstallationKind.FrontierFort&&(!fort.Occupation||fort.Fortified)&&
                GalaxyFacilityBalance.Active(s,w,fort)&&w.Control[fort.Home]==owner;
        }

        internal Sandbox.ModAPI.IMyShipConnector ScoutFortPad(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation scout)
        {
            var fort=s.Operations.Find(x=>x.Id==scout.ScoutSupplyFort);
            GalaxyPhysicalAssetRecord r;
            if(!ScoutFortActive(s,w,fort,scout.Owner)||!byId.TryGetValue(fort.Id,out r)||Grid(r)==null)return null;
            var pad=GalaxyScoutField.FindPad(scout.ScoutSupplyPad,4,r.Faction,0,r.Grid);
            return pad!=null&&pad.CubeGrid.EntityId==r.Grid?pad:null;
        }

        internal bool PlanScoutFort(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation scout,Vector3D objective,double range,
            out long fortId,out Vector3D point)
        {
            fortId=0;point=Vector3D.Zero;double best=double.MaxValue;
            foreach(var fort in s.Operations)
            {
                if(!ScoutFortActive(s,w,fort,scout.Owner))continue;
                GalaxyPhysicalAssetRecord r;
                if(!byId.TryGetValue(fort.Id,out r)||r.ScoutServicePad.LengthSquared()<1)continue;
                var dir=Vector3D.Normalize(r.ScoutServicePad-w.Centre);
                double first=ForecastFrontier.Distance(GalaxyScout.Home(scout),dir,w.Radius);
                double second=ForecastFrontier.Distance(dir,objective,w.Radius);
                if(first>range||second>range||first+second>=best)continue;
                best=first+second;fortId=fort.Id;point=r.ScoutServicePad;
            }
            return fortId!=0;
        }

        private bool ScoutSeenByOtherPlayer(Vector3D position)
        {
            if(MyAPIGateway.Players==null)return true;
            onlinePatrolPlayers.Clear();
            MyAPIGateway.Players.GetPlayers(onlinePatrolPlayers,p=>!p.IsBot);
            foreach(var p in onlinePatrolPlayers)
                if(p.Character!=null&&Vector3D.DistanceSquared(p.Character.GetPosition(),position)<=Stop*Stop)return true;
            return false;
        }

        private bool TickArchivedScout(GalaxyCampaignSave s,GalaxyOperation op,GalaxyPhysicalAssetRecord r,Vector3D view,Vector3D player)
        {
            var w=GalaxyCampaignRules.Find(s,op.World);
            var planet=runtime.Surface(op.World);
            if(w==null||planet==null)return false;
            var from=Vector3D.Normalize(r.Position-w.Centre);
            if(Vector3D.DistanceSquared(view,r.Position)<=Start*Start||Vector3D.DistanceSquared(player,r.Position)<=Start*Start)return false;
            bool returning=GalaxyScout.Phase(op)==GalaxyScout.Return;
            var target=GalaxyScout.FlightGoal(op,w.Centre);
            double remaining=ForecastFrontier.Distance(from,target,w.Radius);
            if(remaining<=20)
            {
                if(GalaxyScout.SupplyStop(op))
                {
                    GalaxyPhysicalAssetRecord fortRecord;
                    if(!ScoutFortActive(s,w,s.Operations.Find(x=>x.Id==op.ScoutSupplyFort),op.Owner)||
                        !byId.TryGetValue(op.ScoutSupplyFort,out fortRecord)||fortRecord.ScoutServicePad.LengthSquared()<1)
                    {
                        notices[op.Id]="Frontier Fort no longer supplies this route";
                        if(!returning)runtime.AssertScoutState(op.Id,GalaxyScout.Outbound,(state,world,scout)=>
                            GalaxyScout.Recall(scout,world,state.Turn,from,"Frontier Fort unavailable"));
                        return !returning;
                    }
                    if(!GalaxyScout.CanFund(s.Factions[op.Owner],op,GalaxyScout.ServiceCost))
                    {notices[op.Id]="At Frontier Fort / awaiting supply funds";return false;}
                    notices[op.Id]="At Frontier Fort / restocking off-screen";
                    if(++r.ScoutResupplyTicks<45){if(ticks%15==0)Save();return false;}
                    var builder=MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(r.Snapshot);
                    if(builder==null||builder.CubeBlocks==null)return false;
                    ApplyScoutCruiseSupplies(builder,0,true);
                    r.Snapshot=MyAPIGateway.Utilities.SerializeToXML(builder);
                    r.ScoutSimMetres=0;r.ScoutResupplyTicks=0;Save();
                    notices.Remove(op.Id);
                    runtime.CompleteArchivedRefuel(op.Id,from,returning);
                    return true;
                }
                if(!returning){Save();runtime.CompleteArchivedSurvey(op.Id,from);return true;}
                return false; // Keep the crew in holding; physically dock when a player returns.
            }
            double movement=Math.Min(16,remaining);
            var direction=ForecastFrontier.AtDistance(from,target,movement,w.Radius);
            r.Position=w.Centre+direction*w.Radius;r.ScoutSimMetres+=movement;
            if(ticks%15==0)Save();
            return false;
        }

        private static void ApplyScoutCruiseSupplies(MyObjectBuilder_CubeGrid builder,double distance,bool resupply)
        {
            foreach(var part in builder.CubeBlocks)
            {
                // Storage only. Never repair damage, replace missing parts, or refresh ammunition.
                var gas=part as MyObjectBuilder_GasTank;
                if(gas!=null&&part.SubtypeName.IndexOf("Hydrogen",StringComparison.OrdinalIgnoreCase)>=0)
                {
                    if(resupply&&part.BuildPercent>=.9f&&part.IntegrityPercent>=.9f)
                        gas.FilledRatio=Math.Max(gas.FilledRatio,.90f);
                    else if(!resupply)gas.FilledRatio=Math.Max(0,gas.FilledRatio-(float)(distance*.000014));
                    gas.IsStockpiling=false;
                }
                var battery=part as MyObjectBuilder_BatteryBlock;
                if(battery!=null)
                {
                    MyCubeBlockDefinition definition;
                    if(MyDefinitionManager.Static.TryGetCubeBlockDefinition(new MyDefinitionId(part.TypeId,part.SubtypeName),out definition))
                    {
                        var batteryDefinition=definition as MyBatteryBlockDefinition;
                        if(batteryDefinition!=null)
                        {
                            float capacity=batteryDefinition.MaxStoredPower;
                            if(resupply&&part.BuildPercent>=.9f&&part.IntegrityPercent>=.9f)
                                battery.CurrentStoredPower=Math.Max(battery.CurrentStoredPower,capacity*.80f);
                            else if(!resupply)battery.CurrentStoredPower=Math.Max(0,battery.CurrentStoredPower-capacity*(float)(distance*.000005));
                        }
                    }
                    battery.ChargeMode=0;
                }
                var rc=part as MyObjectBuilder_RemoteControl;
                if(rc!=null){rc.AutoPilotEnabled=false;rc.CurrentWaypointIndex=0;}
            }
        }

        private void UpdateMineDisplay(GalaxyOperation op,IMyCubeGrid grid,int turn)
        {
            facilityBlocks.Clear();grid.GetBlocks(facilityBlocks);
            foreach(var block in facilityBlocks)
            {
                var panel=block.FatBlock as Sandbox.ModAPI.IMyTextPanel;
                if(panel==null||panel.CustomName!="CQ Mine | Shift display"||!panel.IsWorking)continue;
                string state=op.Disabled?"OUT OF SERVICE":op.Standby?"STANDBY":op.StoredOre>=36?"AWAITING PICKUP":
                    op.Stock<=0?"DEPOSIT EXHAUSTED":"PRODUCTION ON";
                string text="CONQUEST MINING\n"+state+"\n"+
                    (string.IsNullOrEmpty(op.OreType)?"Ore type: legacy record":op.OreType+" at "+op.OreDepth+" m")+
                    "\nOre in reserve: "+op.Stock+"\nCampaign ore buffer: "+op.StoredOre+"/36"+
                    (op.Distress?"\nDISTRESS ACTIVE":"")+"\nRound "+turn;
                panel.ContentType=VRage.Game.GUI.TextPanel.ContentType.TEXT_AND_IMAGE;
                if(panel.GetText()!=text)panel.WriteText(text);
                return;
            }
        }

        private bool CheckFacilityCondition(GalaxyOperation op,GalaxyPhysicalAssetRecord r,IMyCubeGrid grid)
        {
            if(r.OriginalBlocks<=0)
            {
                var definition=MyDefinitionManager.Static.GetPrefabDefinition(Prefab(op.Kind));
                if(definition==null||definition.CubeGrids==null||definition.CubeGrids.Length!=1)return false;
                r.OriginalBlocks=definition.CubeGrids[0].CubeBlocks.Count;Save();
            }
            facilityBlocks.Clear();grid.GetBlocks(facilityBlocks);
            int intact=0;
            foreach(var block in facilityBlocks)if(block.IsFullIntegrity)intact++;
            // Hysteresis avoids repeatedly halting and restarting at one threshold.
            bool disabled=intact*100<r.OriginalBlocks*(op.Disabled?65:50);
            bool distress=disabled,radio=false;
            if(op.Kind==(int)InstallationKind.Mine)
            foreach(var block in facilityBlocks)
            {
                var terminal=block.FatBlock as Sandbox.ModAPI.IMyTerminalBlock;
                if(terminal==null)continue;
                var antenna=terminal as Sandbox.ModAPI.IMyRadioAntenna;
                if(antenna!=null&&antenna.IsWorking&&antenna.EnableBroadcasting)radio=true;
                string name=terminal.CustomName;
                if((name=="CQ Mine | Ore loading dock"||name=="CQ Mine | Main ore buffer"||
                    name=="CQ Mine | Blast furnace"||name=="CQ Mine | Reserve battery"||antenna!=null)&&
                    block.BuildIntegrity-block.CurrentDamage<block.MaxIntegrity*.9f)distress=true;
            }
            if(disabled==op.Disabled&&distress==op.Distress)return false;
            runtime.SetPhysicalFacilityCondition(op.Id,disabled,distress,radio);return true;
        }

        private void Spawn(GalaxyCampaignSave s,GalaxyOperation op,Vector3D observer,Vector3D planned,double fraction)
        {
            var w=GalaxyCampaignRules.Find(s,op.World);var planet=runtime.Surface(op.World);
            var f=MyAPIGateway.Session.Factions.TryGetFactionById(s.Factions[op.Owner].NativeId);
            bool commissionedPatrol=PlayerTroopOrder(s,op),commissionedEscort=PlayerEscortOrder(s,op),commissionedOrbital=PlayerOrbitalOrder(s,op)||PlayerRecoveryOrder(s,op);
            if(w==null||planet==null||f==null||f.FounderId==0||
                !f.IsEveryoneNpc()&&!GalaxyOperations.Facility(op)&&op.Kind!=GalaxyOperations.Scout&&!commissionedPatrol&&!commissionedEscort&&!commissionedOrbital)return;
            if(commissionedPatrol)
            {
                string blocked=PlayerTroopDeploymentBlocker(f.FactionId,UnitPrefab(op));
                if(blocked!=null){notices[op.Id]=blocked;retry[op.Id]=ticks+120;return;}
            }
            if((GalaxyAirPatrol.AirWing(op)||GalaxyRecovery.Is(op))&&(!w.AtmosphericWings||planet.Entity.GetAirDensity(planned)<.60))
            {notices[op.Id]="Aircraft held: insufficient atmosphere";retry[op.Id]=ticks+120;return;}
            var r=Register(op,f.FactionId);
            bool fixedSite=GalaxyOperations.Facility(op),garrison=GalaxyOperations.FixedDetachment(op),
                restore=!string.IsNullOrEmpty(r.Snapshot);
            string prefab=UnitPrefab(op);
            var definition=MyDefinitionManager.Static.GetPrefabDefinition(prefab);
            if(definition==null||definition.CubeGrids==null||definition.CubeGrids.Length!=1)
            {retry[op.Id]=ticks+120;notices[op.Id]="No compatible prefab: "+prefab;log("GALAXY ASSET "+op.Id+" has no compatible prefab: "+prefab);return;}
            var source=definition.CubeGrids[0];
            if(op.Kind==GalaxyOperations.Scout&&!CustomScoutDefinition(source))
            {retry[op.Id]=ticks+120;notices[op.Id]="Custom Scout Mk I prefab is missing its cockpit, flight controller, or landing gear";log("GALAXY ASSET "+op.Id+" "+notices[op.Id]);return;}
            if(fixedSite&&r.OriginalBlocks==0)r.OriginalBlocks=source.CubeBlocks.Count;
            var builder=restore?MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(r.Snapshot):
                MyAPIGateway.Utilities.SerializeFromXML<MyObjectBuilder_CubeGrid>(MyAPIGateway.Utilities.SerializeToXML(source));
            if(builder==null||builder.CubeBlocks==null||builder.CubeBlocks.Count==0)return;
            if(restore&&r.ScoutCruise)ApplyScoutCruiseSupplies(builder,r.ScoutSimMetres,false);
            if(!restore&&op.Kind==GalaxyOperations.Scout)GalaxyScoutLivery.Apply(builder,f);
            if(GalaxyFieldFlight.IsAircraft(op))GalaxyFieldFlight.Prepare(builder);
            bool padDelivery=!restore&&op.Kind==GalaxyOperations.Scout&&s.Factions[op.Owner].Player&&
                GalaxyScout.Phase(op)==GalaxyScout.Ready&&op.ScoutPad.LengthSquared()>1;
            MatrixD pose;
            if((fixedSite||garrison)&&r.Surveyed)
            {
                var up=Vector3D.Normalize(r.Position-w.Centre);
                pose=MatrixD.CreateWorld(r.Position,SurfaceSiteSurvey.Forward(up),up);
            }
            else if(fixedSite)
            {
                int before=r.SurveyAttempt;
                if(!TrySite(s,op,r,w,planet,source,prefab,out pose))
                {
                    notices[op.Id]="Placement waiting: no clear, supported footprint";
                    if(GalaxyExpeditions.AwaitingFoundation(s,op.Id)&&
                        (Vector3D.DistanceSquared(observer,planned)<FacilityStart*FacilityStart||
                         Vector3D.DistanceSquared(runtime.PlayerPosition,planned)<FacilityStart*FacilityStart))
                    {
                        int done;localFoundationAttempts.TryGetValue(op.Id,out done);
                        done+=Math.Max(0,r.SurveyAttempt-before);
                        if(done>=SurfaceSiteSurvey.Count)
                        {
                            localFoundationAttempts.Remove(op.Id);runtime.ReportUnsuitableNpcFoundation(op.Id);
                        }
                        else localFoundationAttempts[op.Id]=done;
                    }
                    return;
                }
                localFoundationAttempts.Remove(op.Id);
                r.Position=pose.Translation;
            }
            else if(garrison)
            {
                if(!TryDetachmentSite(w,planet,op,r,out pose))
                {notices[op.Id]="Deployment waiting: no supported camp apron in this sector";retry[op.Id]=ticks+12;return;}
            }
            else if(padDelivery)
            {
                string waiting;
                if(!TryScoutPadDelivery(w,planet,op,builder,f.FactionId,out pose,out waiting))
                {
                    notices[op.Id]=waiting;retry[op.Id]=ticks+4;return;
                }
            }
            else
            {
                string reason;int ticksAtLastApronReport;
                if(!TryMobile(w,planet,op,builder,planned,observer,s.Turn,fraction,out pose,out reason))
                {
                    string old;
                    bool pending=reason.StartsWith("Surveying boarding sites",StringComparison.Ordinal);
                    if(op.Kind==GalaxyOperations.Scout&&!pending&&(!notices.TryGetValue(op.Id,out old)||old!=reason)&&
                        (!apronReportTick.TryGetValue(op.Id,out ticksAtLastApronReport)||ticks-ticksAtLastApronReport>=60))
                    {
                        log("GALAXY ASSET "+op.Id+" "+reason);
                        apronReportTick[op.Id]=ticks;
                    }
                    notices[op.Id]=reason;
                    retry[op.Id]=ticks+(pending?2:12);return;
                }
                apronReportTick.Remove(op.Id);
            }

            double clearance=fixedSite?55:op.Kind==GalaxyOperations.Scout?7:15;
            double reach=fixedSite?FacilityStart:Start;
            bool far=Vector3D.DistanceSquared(pose.Translation,observer)>reach*reach&&
                (!fixedSite||Vector3D.DistanceSquared(pose.Translation,runtime.PlayerPosition)>Stop*Stop);
            bool foundation=GalaxyExpeditions.AwaitingFoundation(s,op.Id);
            bool commissionOffscreen=far&&fixedSite&&!restore&&runtime.WantsFixedSiteSurvey(op.Id);
            if(far&&!commissionOffscreen){notices[op.Id]=fixedSite?"Approach within 4.5 km of the site":"Approach within 3.5 km of contact";return;}
            if(commissionedPatrol&&op.Target<0&&TerritorialControl.Region(Vector3D.Normalize(pose.Translation-w.Centre))!=op.Home)
            {notices[op.Id]="Deployment blocked: no space in the producing facility's sector";return;}
            // Pad delivery already checked the swept hull; a generic grid AABB sphere
            // also sees the assigned station even when its connector column is empty.
            if(!padDelivery&&Blocked(pose.Translation,clearance)){notices[op.Id]="Placement obstructed by a grid or character";return;}
            if(!restore||!fixedSite&&!garrison)builder.PositionAndOrientation=new VRage.MyPositionAndOrientation(pose.Translation,(Vector3)pose.Forward,(Vector3)pose.Up);
            builder.IsStatic=fixedSite||garrison;
            builder.LinearVelocity=Vector3.Zero;builder.AngularVelocity=Vector3.Zero;
            builder.DisplayName="Conquest "+f.Tag+" "+(op.Kind==GalaxyOperations.Scout?CustomScoutDefinition(builder)?"Scout Mk I":CrewedScoutDefinition(builder)?"Scout Mk II":GalaxyOperations.Name(op):GalaxyOperations.Name(op))+" "+Token(op.Id);
            if(!restore||r.Faction!=f.FactionId)
                foreach(var block in builder.CubeBlocks){block.Owner=f.FounderId;block.BuiltBy=f.FounderId;block.ShareMode=MyOwnershipShareModeEnum.Faction;}
            MyAPIGateway.Entities.RemapObjectBuilder(builder);
            var grid=MyAPIGateway.Entities.CreateFromObjectBuilderAndAdd(builder) as IMyCubeGrid;
            if(grid==null)return;
            if(padDelivery||restore&&r.ScoutCruise)
            {
                facilityBlocks.Clear();grid.GetBlocks(facilityBlocks);
                foreach(var block in facilityBlocks)
                {
                    var remote=block.FatBlock as Sandbox.ModAPI.IMyRemoteControl;
                    if(remote!=null)remote.DampenersOverride=true;
                }
            }
            if(fixedSite&&!restore)
            {
                facilityBlocks.Clear();grid.GetBlocks(facilityBlocks);
            }
            if(fixedSite&&!restore&&(!grid.IsStatic||facilityBlocks.Count!=builder.CubeBlocks.Count||
                Vector3D.DistanceSquared(grid.GetPosition(),pose.Translation)>6.25))
            {
                grid.Close();notices[op.Id]="Native grid did not pass placement verification";
                log("GALAXY ASSET "+op.Id+" native grid failed placement verification");return;
            }
            if(foundation&&!runtime.ConfirmNpcLanding(op.Id,grid.GetPosition()))
            {
                grid.Close();notices[op.Id]="Foundation placement could not be registered";return;
            }
            notices.Remove(op.Id);
            grid.Save=true;r.Grid=grid.EntityId;r.Faction=f.FactionId;r.Position=grid.GetPosition();r.Snapshot=null;r.Closing=false;r.ScoutCruise=false;
            if(fixedSite||garrison)r.Surveyed=true;
            Save();
            if(commissionOffscreen&&Pack(r,grid,op))
            {
                log("GALAXY ASSET "+op.Id+" commissioned and archived "+prefab+" at "+r.Position);
                return;
            }
            log("GALAXY ASSET "+op.Id+" "+(restore?"restored":"spawned")+" "+(restore&&op.Kind==GalaxyOperations.Scout&&!CustomScoutDefinition(builder)?"legacy scout snapshot":prefab)+" grid="+r.Grid+((fixedSite||op.Kind==GalaxyOperations.Scout)?" at "+r.Position:""));
            if(op.Kind==GalaxyOperations.Scout)
            {
                if(!restore&&s.Factions[op.Owner].Player)runtime.NotifyScoutDeployed(op);
                log("GALAXY SCOUT "+op.Id+" airframe pilot="+(ScoutSeat(grid,ScoutPilotSeat)!=null||ScoutSeat(grid,ScoutSingleSeat)!=null)+
                    " crewSeat="+(ScoutCrewSeat(grid)!=null)+" hull="+(CustomScoutDefinition(builder)?"custom Mk I":"legacy"));
            }
        }

        // Pads from CQ_GarrisonSquad: X +/-1.50m, grid-local Z -1.75m or +1.25m.
        // Centre of the floor is 0.75m above the underside; the ramp must also
        // clear terrain, but it does not count as a load-bearing pad.
        private bool TryDetachmentSite(GalaxyWorld w,EarthPlanet planet,GalaxyOperation op,GalaxyPhysicalAssetRecord r,out MatrixD pose)
        {
            pose=MatrixD.Identity;
            bool special=GalaxySpecialOperations.Is(op),signals=GalaxySpecialOperations.Signals(op),heavy=GalaxyOperations.HeavyInfantry(op);
            double footX=heavy?2.25:special?1:1.5;
            var root=GalaxyOperations.Direction(op,w,0);
            var east=SurfaceSiteSurvey.Forward(root);var north=Vector3D.Cross(root,east);
            int voxelCandidates=0;
            for(int i=0;i<24&&voxelCandidates<3;i++)
            {
                int n=(r.SurveyAttempt+++(int)(op.Id%12))%96;
                double angle=n*Math.PI/6+(n/12%2)*Math.PI/12;
                double distance=37+24*(n/12);
                var up=Vector3D.Normalize(root+(east*Math.Cos(angle)+north*Math.Sin(angle))*distance/w.Radius);
                if(TerritorialControl.Region(up)!=op.Home)continue;
                Vector3D ground;
                if(!SurfaceSiteSurvey.Fit(up,w.Radius,planet.Surface,heavy?3.7:3.3,heavy?4.1:3.3,out ground))continue;
                ground=planet.ProjectSurface(ground);
                if(Blocked(ground+up*2,17))continue;
                var forward=Vector3D.Normalize(root-up*Vector3D.Dot(root,up));
                pose=MatrixD.CreateWorld(ground,forward,up);
                voxelCandidates++;
                double low=double.MaxValue,high=double.MinValue;
                bool support=true;
                for(int sx=-1;sx<=1;sx+=2)for(int row=0;row<2;row++)
                {
                    var terrain=Voxel(planet,ground+pose.Right*(footX*sx)-pose.Forward*(heavy?(row==0?-1.75:1.75):signals?(row==0?-.75:.75):row==0?(special?-1.25:-1.75):1.25),up);
                    if(!terrain.HasValue){support=false;continue;}
                    double h=Vector3D.Dot(terrain.Value-ground,up);
                    low=Math.Min(low,h);high=Math.Max(high,h);
                }
                if(!support||high-low>.38||Math.Abs(high)>4.5)continue;
                for(int x=heavy?-3:-2;x<=(heavy?3:2)&&support;x++)
                    for(int z=heavy?-4:-3;z<=(heavy?3:2);z++)
                    {
                        var terrain=Voxel(planet,ground+pose.Right*x-pose.Forward*z,up);
                        if(!terrain.HasValue||Vector3D.Dot(terrain.Value-ground,up)>high+.25)
                        {support=false;break;}
                    }
                if(!support)continue;
                pose.Translation=ground+up*((special&&!signals?1.36:.86)+high);return true;
            }
            return false;
        }

        private bool TrySite(GalaxyCampaignSave s,GalaxyOperation op,GalaxyPhysicalAssetRecord r,GalaxyWorld w,EarthPlanet planet,
            MyObjectBuilder_CubeGrid source,string prefab,out MatrixD pose)
        {
            pose=MatrixD.Identity;double x,z;
            if(!LiveSiteStreamer.Footprint(source,out x,out z))return false;
            var root=GalaxyOperations.Direction(op,w,s.Turn);
            double spacing=GalaxyOperations.FacilitySpacing(w);
            bool plannedSpacing=GalaxyOperations.FacilityLocationAllowed(s,w,w.Centre+root*w.Radius,op.Id);
            bool exactMine=!string.IsNullOrEmpty(op.OreType);
            int voxelChecks=0;
            for(int i=0;i<(exactMine?1:24)&&voxelChecks<4;i++)
            {
                int trial=exactMine?0:r.SurveyAttempt++%SurfaceSiteSurvey.Count;
                var d=SurfaceSiteSurvey.Direction(root,trial,w.Radius);
                if(TerritorialControl.Region(d)!=op.Home)continue;
                Vector3D ground;
                if(!SurfaceSiteSurvey.Fit(d,w.Radius,planet.Surface,x,z,out ground))continue;
                ground=planet.ProjectSurface(ground);
                var frame=SurfaceSiteSurvey.Placement(ground,w.Centre,prefab);
                double clear=Math.Max(90,Math.Sqrt(x*x+z*z)+35);
                if(GalaxyMarketCatalog.Overlaps(s,frame.Translation,800)||Blocked(frame.Translation,clear))continue;
                bool preferSpacing=exactMine||plannedSpacing&&trial<128;
                if(preferSpacing&&!GalaxyOperations.FacilityLocationAllowed(s,w,frame.Translation,op.Id))continue;
                double gap=preferSpacing?spacing:900;
                bool conflict=false;
                foreach(var existing in archive.Assets)
                    if(existing!=r&&existing.Surveyed&&Vector3D.DistanceSquared(existing.Position,frame.Translation)<gap*gap){conflict=true;break;}
                if(conflict)continue;
                voxelChecks++;
                if(!SurfaceSiteSurvey.ClearFootprint(ground,frame.Up,frame.Forward,x,z,(a,b)=>Voxel(planet,a,b))||
                    !SurfaceSiteSurvey.FitAuthoredFoundation(ground,prefab,ref frame,(a,b)=>Voxel(planet,a,b)))continue;
                pose=frame;return true;
            }
            return false;
        }

        private bool TryMobile(GalaxyWorld w,EarthPlanet planet,GalaxyOperation op,MyObjectBuilder_CubeGrid built,
            Vector3D planned,Vector3D observer,int turn,double fraction,out MatrixD pose,out string detail)
        {
            pose=MatrixD.Identity;detail="Deployment waiting: no clear site";
            if(GalaxyRecovery.Is(op))
            {detail="Deployment waiting: no supported recovery tug apron";return TryEscortApron(w,planet,op,planned,out pose);}
            if(GalaxyOrbitalGuard.OrbitalCraft(op))
            {detail="Deployment waiting: no supported orbital ship apron";return TryOrbitalEscortApron(w,planet,op,out pose);}
            var d=Vector3D.Normalize(planned-w.Centre);
            if(GalaxyFieldFlight.IsAircraft(op))
            {
                if(GalaxyAirPatrol.AirWing(op))
                {detail="Deployment waiting: no clear flight apron";return TryEscortApron(w,planet,op,planned,out pose);}
                if(op.Kind==GalaxyOperations.Scout&&GalaxyScout.Phase(op)==GalaxyScout.Ready)
                    return ScoutApron(w,planet,op,built,observer,out pose,out detail);
                var p=planet.Surface(d)+d*65;
                if(Blocked(p,24))return false;
                var heading=op.Target<0?SurfaceSiteSurvey.Forward(d):op.Kind==GalaxyOperations.Scout?GalaxyScout.FlightGoal(op,w.Centre):TerritorialControl.Centre(op.Returning?op.Home:op.Target);
                heading-=d*Vector3D.Dot(heading,d);
                if(heading.LengthSquared()<1e-8)heading=SurfaceSiteSurvey.Forward(d);
                pose=GalaxyFieldFlight.Orient(built,MatrixD.CreateWorld(p,Vector3D.Normalize(heading),d));
                return true;
            }
            var tangent=SurfaceSiteSurvey.Forward(d);var right=Vector3D.Cross(tangent,d);
            double cell=built.GridSizeEnum==MyCubeSize.Small?.5:2.5;
            int lowest=0;foreach(var b in built.CubeBlocks)lowest=Math.Min(lowest,b.Min.Y);
            double drop=(-lowest+.65)*cell+.4;
            for(int i=0;i<24;i++)
            {
                int slot=(int)((op.Id+i)%12);double angle=slot*Math.PI/6;
                double spacing=i==0?0:40+28*i;
                var sample=Vector3D.Normalize(d+(tangent*Math.Cos(angle)+right*Math.Sin(angle))*spacing/w.Radius);
                Vector3D p;
                if(op.PlayerCommissioned&&op.Target<0&&TerritorialControl.Region(sample)!=op.Home)continue;
                if(!SurfaceSiteSurvey.Fit(sample,w.Radius,planet.Surface,10,10,out p))continue;
                p=planet.ProjectSurface(p);var point=p+sample*drop;
                if(Blocked(point,17))continue;
                var ahead=LogicalDirection(op,w,turn+1,fraction);
                var heading=ahead-sample*Vector3D.Dot(ahead,sample);
                if(heading.LengthSquared()<1e-8)heading=SurfaceSiteSurvey.Forward(sample);
                pose=MatrixD.CreateWorld(point,Vector3D.Normalize(heading),sample);return true;
            }
            return false;
        }

        private bool ResolvePatrolCrew(GalaxyPhysicalAssetRecord r)
        {
            long id=r.PendingPatrolCrew;
            var bot=Crew(r,id);
            var controller=bot==null?null:bot.ControllerInfo;
            var faction=controller==null||controller.ControllingIdentityId==0?null:
                MyAPIGateway.Session.Factions.TryGetPlayerFaction(controller.ControllingIdentityId);
            if(bot!=null&&!bot.IsDead&&faction!=null&&faction.FactionId==r.Faction)
            {
                if(!r.Crew.Contains(id))r.Crew.Add(id);
                r.PendingPatrolCrew=0;patrolCrewDeadline.Remove(r.Operation);notices.Remove(r.Operation);Save();
                return true;
            }
            int until;
            if(!patrolCrewDeadline.TryGetValue(r.Operation,out until))
            {patrolCrewDeadline[r.Operation]=ticks+24;return false;}
            if(ticks<until)return false;
            // Crew() recognizes only a bot carrying this operation's exact token.
            if(bot!=null&&!bot.IsDead)bot.Close();
            r.PendingPatrolCrew=0;patrolCrewDeadline.Remove(r.Operation);
            notices[r.Operation]="Native squad membership could not be verified";
            crewRetry[r.Operation]=ticks+120;Save();log("GALAXY ASSET "+r.Operation+" "+notices[r.Operation]);
            return true;
        }

        private int TryCrew(GalaxyPhysicalAssetRecord r,GalaxyOperation op,IMyCubeGrid grid,int budget,bool commissionedPatrol)
        {
            if(commissionedPatrol&&r.PendingPatrolCrew!=0)return 0;
            int need=Math.Max(0,op.Strength-Math.Max(0,r.CrewLost-op.PhysicalLosses))-r.Crew.Count;
            if(need<=0)return 0;
            int after;if(crewRetry.TryGetValue(op.Id,out after)&&ticks<after)return 0;
            crewRetry[op.Id]=ticks+2;
            IMyNPCSpawnerSessionComponent service;
            if(!MyAPIGateway.Session.TryGetComponentByInterfaceType<IMyNPCSpawnerSessionComponent>(out service)||service==null)
            {
                if(!missingBotServiceLogged){missingBotServiceLogged=true;log("GALAXY ASSET native infantry service not available");}
                return 0;
            }
            var p=runtime.Surface(op.World);var f=MyAPIGateway.Session.Factions.TryGetFactionById(r.Faction);
            if(p==null||f==null)return 0;
            var up=Vector3D.Normalize(grid.GetPosition()-p.Centre);
            var fwd=SurfaceSiteSurvey.Forward(up);var right=Vector3D.Cross(fwd,up);
            int count=0,max=Math.Min(budget,need);
            for(int i=0;i<32&&count<max;i++)
            {
                int slot=(i+r.CrewLost+r.Crew.Count+ticks)%32;
                double angle=slot*Math.PI/16,ring=grid.WorldAABB.HalfExtents.Length()+10+6*(slot%3);
                var d=Vector3D.Normalize(up+(fwd*Math.Cos(angle)+right*Math.Sin(angle))*ring/p.Radius);
                var ground=p.ProjectSurface(p.Centre+d*p.Radius);
                if(commissionedPatrol)
                {
                    var hit=Voxel(p,ground,d);
                    if(!hit.HasValue||Math.Abs(Vector3D.Dot(hit.Value-ground,d))>4.5)continue;
                    ground=hit.Value;
                }
                var point=ground+d*1.5;
                if(Blocked(point,2.1,grid.EntityId))continue;
                long id=service.SpawnBot(MyDefinitionId.Parse("MyObjectBuilder_HumanoidBot/CombatAstronaut"),point,SurfaceSiteSurvey.Forward(d),d,
                    "CQ "+f.Tag+" infantry "+op.Id+" "+Token(op.Id),f.Tag,null,null,null,grid.EntityId);
                if(id<=0||r.Crew.Contains(id))continue;
                if(commissionedPatrol)
                {
                    r.PendingPatrolCrew=id;patrolCrewDeadline[r.Operation]=ticks+24;
                    notices[op.Id]="Waiting for native squad registration";Save();
                    return 1;
                }
                r.Crew.Add(id);count++;
            }
            if(count>0){Save();log("GALAXY ASSET "+op.Id+" deployed "+count+" infantry");}
            return count;
        }

        private static Vector3D? Voxel(EarthPlanet planet,Vector3D sample,Vector3D up)
        {
            var ray=new LineD(sample+up*22,sample-up*22);
            MyIntersectionResultLineTriangleEx? hit;
            var voxel=(IMyEntity)planet.Entity;
            return voxel.GetIntersectionWithLine(ref ray,out hit,IntersectionFlags.DIRECT_TRIANGLES)&&hit.HasValue?
                (Vector3D?)hit.Value.IntersectionPointInWorldSpace:null;
        }
    }
}
