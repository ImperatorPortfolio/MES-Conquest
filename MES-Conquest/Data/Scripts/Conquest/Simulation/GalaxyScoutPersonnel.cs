using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.Definitions;
using VRage.Game;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Ingame;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    public sealed class GalaxyScoutRoster
    {
        public long Seed,Next=1;
        public List<GalaxyScoutPerson> People=new List<GalaxyScoutPerson>();
    }

    public sealed class GalaxyScoutPerson
    {
        public long Id,Faction,Identity,World,Bed,Pad,Ship,Bot;
        public bool Lost,Delivered,ArrivalComplete,InTransit,ConfirmedDead;
    }

    internal sealed partial class GalaxyPhysicalAssets
    {
        private const string ScoutRosterKey="MES_CONQUEST_SCOUT_PERSONNEL_V1";
        private GalaxyScoutRoster roster;
        private sealed class CrewVisit
        {
            public bool Awaiting;
            public Vector3D WalkGoal,WalkOrigin;
            public int WalkProgressAt;
            public bool HasWalkGoal;
            public long AccessPad;
            public int AccessIndex,AccessGroundCount,NextAccessSearch;
            public bool FlightRequested;
            public Vector3D AccessAnchor;
            public readonly List<Vector3D> AccessPoints=new List<Vector3D>();
            public int MissingSince=-1,NextSpawn,NextWalk,SeatedSince=-1,TravelSince=-1,CabinStarted=-1,CabinAttempts;
            public string Status;
            public int ExitStarted=-1;
            public long ExitPad;
            public Vector3D ExitOrigin;
            public bool ExitWalking;
        }
        private readonly Dictionary<long,CrewVisit> crewVisits=new Dictionary<long,CrewVisit>();
        private readonly List<IMySlimBlock> bedBlocks=new List<IMySlimBlock>();
        private readonly List<IMyCubeGrid> crewBaseGrids=new List<IMyCubeGrid>();

        private void CrewBaseGrids(IMyCubeGrid grid)
        {
            crewBaseGrids.Clear();
            if(grid==null)return;
            if(MyAPIGateway.GridGroups!=null)
                MyAPIGateway.GridGroups.GetGroup(grid,GridLinkTypeEnum.Physical,crewBaseGrids);
            if(!crewBaseGrids.Contains(grid))crewBaseGrids.Add(grid);
        }

        private const double ScoutBaseWalkRadius=125;
        private bool CrewBaseAccess(Sandbox.ModAPI.IMyShipConnector pad,Sandbox.ModAPI.IMyCryoChamber bed,long faction)
        {
            return pad!=null&&bed!=null&&CrewOwns(pad,faction)&&CrewOwnsBed(bed,faction)&&
                (SameCrewBase(pad.CubeGrid,bed.CubeGrid)||bed.CubeGrid.IsStatic&&
                 Vector3D.DistanceSquared(pad.GetPosition(),bed.GetPosition())<=ScoutBaseWalkRadius*ScoutBaseWalkRadius);
        }

        private bool SameCrewBase(IMyCubeGrid a,IMyCubeGrid b)
        {
            if(a==null||b==null)return false;
            if(a.EntityId==b.EntityId)return true;
            CrewBaseGrids(a);
            return crewBaseGrids.Exists(g=>g.EntityId==b.EntityId);
        }
        private readonly HashSet<IMyEntity> namedCrew=new HashSet<IMyEntity>();

        private void LoadRoster(GalaxyCampaignSave s)
        {
            if(roster!=null&&roster.Seed==s.Seed)return;
            string xml;
            roster=MyAPIGateway.Utilities.GetVariable<string>(ScoutRosterKey,out xml)?
                MyAPIGateway.Utilities.SerializeFromXML<GalaxyScoutRoster>(xml):null;
            if(roster==null||roster.Seed!=s.Seed)roster=new GalaxyScoutRoster{Seed=s.Seed};
            crewVisits.Clear();
        }
        private void SaveRoster(){MyAPIGateway.Utilities.SetVariable(ScoutRosterKey,MyAPIGateway.Utilities.SerializeToXML(roster));}
        private CrewVisit Visit(GalaxyScoutPerson p)
        {
            CrewVisit visit;
            if(!crewVisits.TryGetValue(p.Id,out visit)){visit=new CrewVisit();crewVisits[p.Id]=visit;}
            return visit;
        }
        private static bool CrewOwns(Sandbox.ModAPI.IMyTerminalBlock block,long faction)
        {
            var owner=block==null?null:MyAPIGateway.Session.Factions.TryGetPlayerFaction(block.OwnerId);
            return owner!=null&&owner.FactionId==faction;
        }
        private static bool CrewOwnsBed(Sandbox.ModAPI.IMyCryoChamber bed,long faction,IMySlimBlock slim=null)
        {
            if(bed==null)return false;
            if(bed.OwnerId!=0)return CrewOwns(bed,faction);

            // Beds can have a builder but no terminal owner. Count those only on an owned faction station.
            bool owned=false;
            foreach(long id in bed.CubeGrid.BigOwners)
            {
                var stationOwner=MyAPIGateway.Session.Factions.TryGetPlayerFaction(id);
                if(stationOwner==null||stationOwner.FactionId!=faction)return false;
                owned=true;
            }
            if(!owned)return false;
            if(slim==null)slim=bed.CubeGrid.GetCubeBlock(bed.Position);
            var native=slim==null?null:slim.GetObjectBuilder();
            if(native==null||native.BuiltBy==0)return false;
            var builder=MyAPIGateway.Session.Factions.TryGetPlayerFaction(native.BuiltBy);
            return builder!=null&&builder.FactionId==faction;
        }
        private static readonly string[] ScoutSurnames=
            {"Davies","Ward","Navarro","Okafor","Sato","Costa","Reyes","Singh","Keller","Haddad",
             "Ndlovu","Larsen","Park","Mercer","Dubois","Alvarez","Mori","Bennett","Shaw","Novak"};

        private static string CrewName(GalaxyScoutPerson p)
        {
            long index=Math.Max(0L,p.Id-1), batch=index/ScoutSurnames.Length;
            string initial="";
            while(batch>0)
            {
                batch--;
                initial=(char)('A'+batch%26)+initial;
                batch/=26;
            }
            return "Lt. "+(initial.Length==0?"":initial+". ")+ScoutSurnames[(int)(index%ScoutSurnames.Length)];
        }
        private static bool LegacyCrewNameMatches(GalaxyScoutPerson p,IMyCharacter bot)
        {
            string label="CQ Scout Crew "+p.Faction.ToString(CultureInfo.InvariantCulture)+"/"+p.Id;
            return MatchesCrewLabel(bot.DisplayName,label);
        }
        private static bool MatchesCrewLabel(string name,string label)
        {return name!=null&&(name==label||name.StartsWith(label+" ",StringComparison.Ordinal));}
        private static bool CrewNameMatches(GalaxyScoutPerson p,IMyCharacter bot)
        {return MatchesCrewLabel(bot.DisplayName,CrewName(p))||LegacyCrewNameMatches(p,bot);}
        private IMyCharacter CrewEntity(GalaxyScoutPerson p)
        {
            var bot=Entity(p.Bot) as IMyCharacter;
            if(bot!=null&&!bot.Closed&&!bot.MarkedForClose&&GalaxyScoutCrewApi.Owns(bot,p.Identity))return bot;
            bot=null;
            namedCrew.Clear();
            MyAPIGateway.Entities.GetEntities(namedCrew,e=>e is IMyCharacter&&!e.MarkedForClose&&CrewNameMatches(p,(IMyCharacter)e));
            foreach(var e in namedCrew)
            {
                var found=e as IMyCharacter;
                if(!GalaxyScoutCrewApi.Owns(found,p.Identity))continue;
                if(bot!=null&&GalaxyScoutCrewApi.Owns(bot,p.Identity))return null;
                bot=found;
            }
            if(bot!=null&&GalaxyScoutCrewApi.Owns(bot,p.Identity)&&CrewNameMatches(p,bot))
            {if(p.Bot!=bot.EntityId){p.Bot=bot.EntityId;SaveRoster();}return bot;}
            return null;
        }
        private Sandbox.ModAPI.IMyCryoChamber Berth(GalaxyScoutPerson p)
        {
            var bed=Entity(p.Bed) as Sandbox.ModAPI.IMyCryoChamber;
            return bed!=null&&bed.IsFunctional&&bed.IsWorking&&ConquestConnectorPurpose.IsScoutBed(bed)&&CrewOwnsBed(bed,p.Faction)?bed:null;
        }

        internal bool HasScoutPerson(GalaxyCampaignSave s,long world,long faction,long ship)
        {
            LoadRoster(s);
            return roster.People.Exists(x=>!x.Lost&&x.World==world&&x.Faction==faction&&x.Ship==ship&&Berth(x)!=null);
        }

        internal string PrepareScoutPair(GalaxyCampaignSave s,long faction,
            Sandbox.ModAPI.IMyShipConnector pad,long ship,out Sandbox.ModAPI.IMyCryoChamber berth,out Vector3D position)
        {
            LoadRoster(s);berth=null;position=Vector3D.Zero;
            if(!GalaxyScoutCrewApi.Available)return "Spawning a scout needs the loaded AiEnabled crew API.";
            if(ship==0)
            {
                try
                {
                    var prefab=MyDefinitionManager.Static.GetPrefabDefinition(CustomScoutPrefab);
                    if(prefab==null||prefab.CubeGrids==null||prefab.CubeGrids.Length!=1||
                        !CustomScoutDefinition(prefab.CubeGrids[0]))
                        return "The installed Scout Mk I prefab is missing or incomplete.";
                }
                catch(Exception e)
                {
                    log("GALAXY SCOUT prefab rejected before order: "+e.Message);
                    return "Space Engineers could not load the Scout Mk I prefab.";
                }
            }
            if(pad==null||!pad.CubeGrid.IsStatic||!pad.IsWorking||!CrewOwns(pad,faction))
                return "Set an owned, powered connector to Scout Pad first.";
            var existing=roster.People.Find(x=>!x.Lost&&x.Pad==pad.EntityId);
            if(existing!=null)
            {
                if(existing.Ship!=0&&existing.Ship!=ship&&s.Operations.Exists(x=>x.Id==existing.Ship))
                    return "This Scout Pad already has a scout assigned.";
                berth=Berth(existing);
                return berth==null?"Restore the crew's Scout Bed before spawning.":null;
            }
            CrewBaseGrids(pad.CubeGrid);
            var candidates=new List<IMyCubeGrid>(crewBaseGrids);
            var nearbyBase=new BoundingSphereD(pad.GetPosition(),ScoutBaseWalkRadius);
            nearby.Clear();
            MyAPIGateway.Entities.GetEntities(nearby,e=>e is IMyCubeGrid&&!e.MarkedForClose&&e.WorldAABB.Intersects(nearbyBase));
            foreach(var entity in nearby)
            {
                var other=entity as IMyCubeGrid;
                if(other!=null&&other.IsStatic&&!candidates.Contains(other))candidates.Add(other);
            }

            var stationBeds=new List<IMySlimBlock>();
            foreach(var grid in candidates)
            {
                bedBlocks.Clear();grid.GetBlocks(bedBlocks,x=>x.FatBlock is Sandbox.ModAPI.IMyCryoChamber);
                stationBeds.AddRange(bedBlocks);
            }
            double near=double.MaxValue;
            int reason=0;
            foreach(var x in stationBeds)
            {
                var bed=x.FatBlock as Sandbox.ModAPI.IMyCryoChamber;
                if(!ConquestConnectorPurpose.IsBed(bed))continue;
                reason=Math.Max(reason,1);
                if(!ConquestConnectorPurpose.IsScoutBed(bed))continue;
                reason=Math.Max(reason,2);
                if(!CrewOwnsBed(bed,faction,x)||!CrewBaseAccess(pad,bed,faction))continue;
                reason=Math.Max(reason,3);
                if(!bed.IsFunctional||!bed.IsWorking)continue;
                reason=Math.Max(reason,4);
                if(roster.People.Exists(a=>!a.Lost&&a.Bed==bed.EntityId))continue;
                double d=Vector3D.DistanceSquared(pad.GetPosition(),bed.GetPosition());
                if(d<near){berth=bed;near=d;}
            }
            if(berth==null)
            {
                switch(reason)
                {
                    case 1:return "On the bed's terminal, set Conquest Purpose to Scout Bed.";
                    case 2:return "The Scout Bed must belong to your faction or be built by your faction on its station.";
                    case 3:return "The Scout Bed is off, unpowered, or unfinished.";
                    case 4:return "The Scout Bed is already assigned to a scout.";
                    default:return "No Scout Bed found on the connected base or within 125 m of this pad.";
                }
            }
            if(!Bedside(berth,out position))return "Clear a walkable floor space next to the Scout Bed.";
            return null;
        }

        internal void CompleteScoutPair(long world,long faction,long identity,Sandbox.ModAPI.IMyShipConnector pad,long ship,
            Sandbox.ModAPI.IMyCryoChamber berth)
        {
            var existing=roster.People.Find(x=>!x.Lost&&x.Pad==pad.EntityId);
            if(existing!=null){existing.Ship=ship;SaveRoster();return;}
            var person=new GalaxyScoutPerson{Id=roster.Next++,Faction=faction,Identity=identity,World=world,
                Bed=berth.EntityId,Pad=pad.EntityId,Ship=ship};
            roster.People.Add(person);SaveRoster();
            log("GALAXY SCOUT "+ship+" paired with crew #"+person.Id+" at Scout Bed "+person.Bed);
        }

        internal string MoveScoutCrewPad(GalaxyCampaignSave s,long ship,Sandbox.ModAPI.IMyShipConnector pad)
        {
            LoadRoster(s);
            var p=roster.People.Find(x=>x.Ship==ship&&!x.Lost);
            if(p==null)return null;
            var berth=Berth(p);
            if(!CrewBaseAccess(pad,berth,p.Faction))
                return "This Scout Pad must be on or near the crew's base.";
            if(roster.People.Exists(x=>x!=p&&!x.Lost&&x.Pad==pad.EntityId))
                return "This Scout Pad already has a scout assigned.";
            if(p.Pad!=pad.EntityId){p.Pad=pad.EntityId;SaveRoster();}
            return null;
        }

        internal string ScoutPersonStatus(GalaxyCampaignSave s,long world,long faction,long ship)
        {
            LoadRoster(s);
            var p=roster.People.Find(x=>x.Faction==faction&&x.World==world&&x.Ship==ship&&!x.Lost);
            if(p==null)p=roster.People.Find(x=>x.Faction==faction&&x.World==world&&!x.Lost);
            return p==null?"No scout crew recruited":CrewName(p)+" / "+(Visit(p).Status??(p.ArrivalComplete?"At base":"Waiting for crewed Mk I delivery"));
        }

        internal string AuthorizeScoutPerson(GalaxyCampaignSave s,GalaxyOperation op)
        {
            LoadRoster(s);
            if(!GalaxyScoutCrewApi.Available)return "Scout dispatch needs the loaded AiEnabled crew API.";
            var crew=roster.People.Find(x=>!x.Lost&&x.Faction==s.Factions[op.Owner].NativeId&&x.World==op.World&&x.Pad==op.ScoutPadEntity);
            if(crew==null||Berth(crew)==null)return "Use Spawn Scout with a working Scout Bed and Scout Pad on the same base.";
            GalaxyPhysicalAssetRecord r;
            var grid=byId.TryGetValue(op.Id,out r)?Entity(r.Grid) as IMyCubeGrid:null;
            if(grid==null)return "Wait for the Mk I to reach its assigned Scout Pad.";
            var seat=ScoutSeat(grid,ScoutSingleSeat);
            if(seat==null||!seat.IsWorking)return "Repair the Mk I cockpit before sending a scout.";
            if(seat.Pilot!=null&&seat.Pilot.EntityId!=crew.Bot)return "The Mk I cockpit is occupied.";
            if(!CrewDocked(grid,crew.Pad)&&!CrewDocked(grid,op.ScoutAlternatePad))return "Dock the Mk I at the crew's Scout Pad before dispatch.";
            if(!crew.ArrivalComplete)return "Wait for the pilot to arrive at the Scout Pad.";
            Vector3D bedside;
            if(crew.Bot==0&&!Bedside(Berth(crew),out bedside))
                return "Clear a walkable floor space next to the Scout Bed before sending the pilot.";
            var readiness=ScoutPreflight(grid);
            if(readiness!=null)return readiness;
            if(crew.Ship!=0&&crew.Ship!=op.Id&&s.Operations.Exists(x=>x.Id==crew.Ship))
                return "This scout is already assigned to another ship.";
            crew.Ship=op.Id;
            var visit=Visit(crew);visit.SeatedSince=-1;visit.ExitStarted=-1;visit.NextWalk=0;visit.TravelSince=-1;visit.HasWalkGoal=false;visit.CabinAttempts=0;visit.FlightRequested=false;visit.AccessPad=0;visit.AccessPoints.Clear();visit.Status="Preparing to board";
            SaveRoster();return null;
        }

        private string ScoutPreflight(IMyCubeGrid grid)
        {
            scoutSeats.Clear();grid.GetBlocks(scoutSeats);
            Sandbox.ModAPI.IMyRemoteControl control=null;
            bool camera=false,radio=false,gyro=false;
            double battery=0,batteryCap=0,hydrogen=0,hydrogenCap=0;
            foreach(var part in scoutSeats)
            {
                var block=part.FatBlock as Sandbox.ModAPI.IMyTerminalBlock;
                if(block==null)continue;
                if(block.CustomName=="CQ / Flight controller")control=block as Sandbox.ModAPI.IMyRemoteControl;
                if(block.CustomName=="CQ Scout | Survey Camera")camera=block.IsWorking;
                if(block.CustomName=="CQ Scout | Uplink")
                {
                    var antenna=block as Sandbox.ModAPI.IMyRadioAntenna;
                    radio=antenna!=null&&antenna.IsWorking&&antenna.EnableBroadcasting;
                }
                var largeBattery=block as Sandbox.ModAPI.Ingame.IMyBatteryBlock;
                if(largeBattery!=null&&largeBattery.IsWorking)
                {battery+=largeBattery.CurrentStoredPower;batteryCap+=largeBattery.MaxStoredPower;}
                var tank=block as Sandbox.ModAPI.Ingame.IMyGasTank;
                if(tank!=null&&tank.IsWorking){hydrogen+=tank.FilledRatio*tank.Capacity;hydrogenCap+=tank.Capacity;}
                gyro|=block is Sandbox.ModAPI.Ingame.IMyGyro&&block.IsWorking;
            }
            if(control==null||!control.IsWorking)return "Repair the Mk I flight controller.";
            if(!gyro)return "At least one working Mk I gyro is required.";
            if(!camera||!radio)return "Power the survey camera and broadcasting uplink before dispatch.";
            if(batteryCap<=0||battery/batteryCap<.25)return "Recharge the Mk I batteries to at least 25%.";
            if(hydrogenCap<=0||hydrogen/hydrogenCap<.25)return "Refill the Mk I hydrogen tanks to at least 25%.";
            var gravity=control.GetNaturalGravity();
            if(gravity.LengthSquared()>.01)
            {
                var up=-Vector3D.Normalize((Vector3D)gravity);
                double lift=0;
                foreach(var part in scoutSeats)
                {
                    var jet=part.FatBlock as Sandbox.ModAPI.Ingame.IMyThrust;
                    if(jet!=null&&jet.IsWorking)lift+=Math.Max(0,Vector3D.Dot(jet.WorldMatrix.Backward,up))*jet.MaxEffectiveThrust;
                }
                if(lift<control.CalculateShipMass().PhysicalMass*gravity.Length()*1.18)return "The Mk I lacks a safe lift margin here.";
            }
            return null;
        }

        private bool CrewDocked(IMyCubeGrid grid,long padId)
        {
            if(padId==0)return false;
            scoutSeats.Clear();grid.GetBlocks(scoutSeats,b=>b.FatBlock is Sandbox.ModAPI.IMyShipConnector);
            foreach(var part in scoutSeats)
            {
                var dock=part.FatBlock as Sandbox.ModAPI.IMyShipConnector;
                if(dock!=null&&dock.CustomName=="CQ Scout | Dock"&&dock.Status==MyShipConnectorStatus.Connected&&
                    dock.OtherConnector!=null&&dock.OtherConnector.EntityId==padId&&ConquestConnectorPurpose.IsScoutPad(dock.OtherConnector))
                    return true;
            }
            return false;
        }

        private static Vector3D CrewUp(Sandbox.ModAPI.IMyCryoChamber bed,EarthPlanet planet)
        {return planet==null?bed.CubeGrid.WorldMatrix.Up:Vector3D.Normalize(bed.GetPosition()-planet.Centre);}

        private bool Bedside(Sandbox.ModAPI.IMyCryoChamber bed,out Vector3D point,long skipActor=0)
        {
            var up=bed.CubeGrid.WorldMatrix.Up;
            var frame=bed.WorldMatrix;
            var p=bed.GetPosition();
            double cell=bed.CubeGrid.GridSize;
            var hits=new List<IHitInfo>();
            foreach(var dir in new[]{frame.Right,-frame.Right,frame.Forward,-frame.Forward})
            {
                var flat=dir-up*Vector3D.Dot(dir,up);
                if(flat.LengthSquared()<.1)continue;
                for(int distance=1;distance<=2;distance++)
                {
                    var q=p+Vector3D.Normalize(flat)*cell*distance;hits.Clear();
                    MyAPIGateway.Physics.CastRay(q+up*.7,q-up*(cell+1),hits,0);
                    foreach(var hit in hits)
                    {
                        if(skipActor!=0&&hit.HitEntity!=null&&hit.HitEntity.EntityId==skipActor)continue;
                        if(hit.HitEntity==null||hit.HitEntity.EntityId!=bed.CubeGrid.EntityId||
                            Vector3D.Dot(hit.Normal,up)<.6)break;
                        var feet=hit.Position+up*.12;
                        var body=new List<IHitInfo>();
                        MyAPIGateway.Physics.CastRay(feet,feet+up*1.95,body,0);
                        if(skipActor!=0)body.RemoveAll(h=>h.HitEntity!=null&&h.HitEntity.EntityId==skipActor);
                        if(body.Count==0&&!Blocked(feet+up*.9,.55,bed.CubeGrid.EntityId,skipActor)){point=feet;return true;}
                        break;
                    }
                }
            }
            point=Vector3D.Zero;return false;
        }

        private void QueueCrew(GalaxyScoutPerson person,Sandbox.ModAPI.IMyCryoChamber bed,Vector3D point)
        {
            if(person.Bot!=0||person.Lost||bed==null||!GalaxyScoutCrewApi.Available)return;
            var visit=Visit(person);
            if(visit.Awaiting||ticks<visit.NextSpawn)return;
            visit.NextSpawn=ticks+8;visit.Status="Waiting at Scout Bed";
            var up=CrewUp(bed,runtime.Surface(person.World));
            var face=SurfaceSiteSurvey.Forward(up);
            var pose=new VRage.MyPositionAndOrientation(point,(Vector3)face,(Vector3)up);
            visit.Awaiting=true;
            long request=GalaxyScoutCrewApi.Spawn(CrewName(person),pose,bed.CubeGrid,person.Identity,(bot,token)=>
            {
                visit.Awaiting=false;
                if(bot==null){visit.Status="AiEnabled could not spawn the scout at the bed";return;}
                if(person.Bot!=0||person.Lost){GalaxyScoutCrewApi.Hide(bot.EntityId);return;}
                if(!GalaxyScoutCrewApi.Owns(bot,person.Identity))
                {GalaxyScoutCrewApi.Hide(bot.EntityId);visit.Status="AiEnabled did not assign the scout to this player";return;}
                person.Bot=bot.EntityId;visit.MissingSince=-1;visit.Status="At base";SaveRoster();
                log("GALAXY SCOUT "+person.Ship+" "+CrewName(person)+" reported at the Scout Bed");
                GalaxyScoutCrewApi.DisableTools(bot.EntityId);
            });
            if(request<0){visit.Awaiting=false;visit.Status="Waiting for AiEnabled crew spawner";}
        }

        private bool RequestScoutSeat(GalaxyScoutPerson p,IMyCharacter bot,Sandbox.ModAPI.IMyCockpit seat,bool direct)
        {
            if(seat==null||seat.Closed||!seat.IsFunctional||seat.Pilot!=null||bot.Parent!=null||
                !GalaxyScoutCrewApi.Owns(bot,p.Identity)||!CrewOwns(seat,p.Faction))return false;
            if(!direct&&GalaxyScoutCrewApi.Board(bot.EntityId,seat))return true;

            // AiEnabled helpers use a companion faction. Preserve the cockpit's
            // original share mode, granting access only for the native attach
            // call on a local game, never changing the ship or block owner.
            var multiplayer=MyAPIGateway.Multiplayer;
            var native=seat as Sandbox.Game.Entities.MyCubeBlock;
            if(multiplayer==null||!multiplayer.IsServer||multiplayer.MultiplayerActive||
                native==null||native.IDModule==null)return false;
            var mode=native.IDModule.ShareMode;
            try
            {
                native.IDModule.ShareMode=MyOwnershipShareModeEnum.All;
                seat.AttachPilot(bot);
            }
            finally{native.IDModule.ShareMode=mode;}
            return true;
        }

        private void QueueScoutArrival(GalaxyScoutPerson p,IMyCubeGrid grid,Sandbox.ModAPI.IMyCockpit cockpit,IMyCubeGrid station,bool restoring=false)
        {
            var visit=Visit(p);
            if(visit.Awaiting||ticks<visit.NextSpawn)return;
            visit.NextSpawn=ticks+8;
            if(cockpit==null||!cockpit.IsFunctional){visit.Status="Delivery waiting: cockpit offline";return;}
            if(cockpit.Pilot!=null){visit.Status="Delivery waiting: cockpit occupied";return;}

            // Spawn above the hull, then let the native cockpit attach settle
            // on a later update before accepting or removing the helper.
            var up=grid.WorldMatrix.Up;
            var bounds=grid.WorldAABB;
            var extent=bounds.HalfExtents;
            double top=Vector3D.Dot(extent,new Vector3D(Math.Abs(up.X),Math.Abs(up.Y),Math.Abs(up.Z)));
            var point=cockpit.GetPosition()+up*(top-Vector3D.Dot(cockpit.GetPosition()-bounds.Center,up)+1.2);
            var pose=new VRage.MyPositionAndOrientation(point,(Vector3)grid.WorldMatrix.Forward,(Vector3)up);
            visit.Awaiting=true;
            visit.Status="Boarding Mk I for delivery";
            long request=GalaxyScoutCrewApi.Spawn(CrewName(p),pose,station,p.Identity,(bot,token)=>
            {
                visit.Awaiting=false;
                if(bot==null)
                {visit.Status="AiEnabled did not create the delivery pilot; retrying";log("GALAXY SCOUT "+p.Ship+" "+visit.Status);return;}
                if(!GalaxyScoutCrewApi.Owns(bot,p.Identity))
                {
                    GalaxyScoutCrewApi.Hide(bot.EntityId);
                    visit.Status="AiEnabled did not assign the pilot to the ordering player";
                    log("GALAXY SCOUT "+p.Ship+" "+visit.Status);return;
                }
                if(p.Bot!=0||p.Lost||(restoring?!p.InTransit:p.ArrivalComplete)||grid.Closed||grid.MarkedForClose||
                    cockpit.Closed||cockpit.MarkedForClose||!cockpit.IsFunctional||cockpit.Pilot!=null)
                {GalaxyScoutCrewApi.Hide(bot.EntityId);visit.Status="Delivery cockpit became unavailable; retrying";return;}
                p.Bot=bot.EntityId;visit.MissingSince=-1;visit.SeatedSince=-1;
                visit.CabinStarted=ticks;visit.CabinAttempts=0;
                visit.Status="Pilot created / waiting for cockpit";SaveRoster();
                GalaxyScoutCrewApi.DisableTools(bot.EntityId);
                log("GALAXY SCOUT "+p.Ship+" "+CrewName(p)+" created for cockpit handoff");
            });
            if(request<0){visit.Awaiting=false;visit.Status="Waiting for AiEnabled crew spawner";}
        }

        private void TickScoutPersonnel(GalaxyCampaignSave s,Vector3D player)
        {
            LoadRoster(s);
            if(!GalaxyScoutCrewApi.Available)return;
            foreach(var p in roster.People)
            {
                if(p.ConfirmedDead)continue;
                var visit=Visit(p);
                GalaxyPhysicalAssetRecord inFlight;
                if(p.InTransit&&p.Bot==0&&(!byId.TryGetValue(p.Ship,out inFlight)||inFlight.Grid==0||inFlight.Closing))continue;
                var bot=CrewEntity(p);
                var recorded=Entity(p.Bot) as IMyCharacter;
                if(bot!=null&&bot.IsDead||recorded!=null&&recorded.IsDead&&CrewNameMatches(p,recorded))
                {p.Lost=p.ConfirmedDead=true;visit.Status="Lost";SaveRoster();continue;}
                if(p.Lost)
                {
                    if(bot==null)continue; // Never replace a pilot recorded as lost with an unverified character.
                    p.Lost=false;visit.MissingSince=-1;visit.Status="Recovered live crew";SaveRoster();
                    log("GALAXY SCOUT "+p.Ship+" reattached live "+CrewName(p)+" after AiEnabled registration");
                }
                if(bot==null&&p.Bot!=0)
                {
                    // A loaded character can exist before AiEnabled has registered it.
                    // A failed lookup isn't a casualty, and must not cancel a docked sortie.
                    visit.Status="Waiting for AiEnabled to restore crew";
                    if(recorded!=null||!GalaxyScoutCrewApi.ReadyToSpawn){visit.MissingSince=-1;continue;}
                    if(visit.MissingSince<0)visit.MissingSince=ticks;
                    if(ticks-visit.MissingSince>=60)
                    {
                        GalaxyPhysicalAssetRecord missingRecord;
                        var hull=byId.TryGetValue(p.Ship,out missingRecord)?Grid(missingRecord):null;
                        if(p.InTransit||!p.ArrivalComplete||hull!=null&&CrewDocked(hull,p.Pad))
                        {
                            p.Bot=0;visit.SeatedSince=-1;visit.Status="Crew entity not restored; retrying at base";
                            SaveRoster();
                        }
                        else visit.Status="Crew missing in flight";
                    }
                    continue;
                }
                visit.MissingSince=-1;
                var op=p.Ship==0?null:s.Operations.Find(x=>x.Id==p.Ship);
                if(p.InTransit)
                {
                    if(op!=null)RestoreFlightCrew(p,visit,bot);
                    continue;
                }
                var bed=Berth(p);
                if(bed==null){visit.Status="Scout Bed unavailable";continue;}
                int phase=op==null?GalaxyScout.Ready:GalaxyScout.Phase(op);
                bool dispatch=phase==GalaxyScout.Outbound||phase==GalaxyScout.Observe;
                bool flying=dispatch||phase==GalaxyScout.Return;
                bool near=Vector3D.DistanceSquared(player,bed.GetPosition())<120*120;
                if(!p.ArrivalComplete&&op!=null&&GalaxyScout.Phase(op)==GalaxyScout.Ready)
                {
                    GalaxyPhysicalAssetRecord record;
                    var hull=byId.TryGetValue(op.Id,out record)?Entity(record.Grid) as IMyCubeGrid:null;
                    if(hull==null)
                    {
                        string why;
                        visit.Status=notices.TryGetValue(op.Id,out why)?why:"Waiting for Mk I delivery";
                        continue;
                    }
                    var seat=ScoutSeat(hull,ScoutSingleSeat);
                    bool docked=CrewDocked(hull,p.Pad)||CrewDocked(hull,op.ScoutAlternatePad);
                    if(bot==null)
                    {
                        if(near)QueueScoutArrival(p,hull,seat,bed.CubeGrid);
                        continue;
                    }
                    if(seat!=null&&seat.Pilot!=null&&seat.Pilot.EntityId==bot.EntityId)
                    {
                        if(visit.SeatedSince<0)
                        {
                            visit.SeatedSince=ticks;
                            visit.Status="Pilot seated for delivery";
                            log("GALAXY SCOUT "+p.Ship+" confirmed "+CrewName(p)+" in the delivery cockpit");
                        }
                        if(!docked||ticks<=visit.SeatedSince)continue;
                        p.Delivered=p.ArrivalComplete=true;
                        visit.NextWalk=ticks+4;
                        visit.Status="Arrived aboard Mk I";
                        SaveRoster();
                        log("GALAXY SCOUT "+p.Ship+" arrived with "+CrewName(p)+" aboard");
                        continue;
                    }
                    visit.SeatedSince=-1;
                    if(!p.Delivered&&!LegacyCrewNameMatches(p,bot))
                    {
                        if(visit.CabinStarted<0){visit.CabinStarted=ticks;visit.CabinAttempts=0;}
                        int elapsed=ticks-visit.CabinStarted;
                        if(elapsed>=8)
                        {
                            if(bot.Parent==null&&GalaxyScoutCrewApi.Hide(bot.EntityId))
                            {
                                p.Bot=0;visit.CabinStarted=-1;visit.NextSpawn=ticks+6;SaveRoster();
                                visit.Status="Cockpit did not confirm seating; retrying";
                                log("GALAXY SCOUT "+p.Ship+" "+visit.Status);
                            }
                        }
                        else if(elapsed>=1&&ticks>=visit.NextWalk)
                        {
                            visit.NextWalk=ticks+2;
                            bool requested=RequestScoutSeat(p,bot,seat,visit.CabinAttempts++>0);
                            visit.Status=requested?"Checking delivery cockpit":"Delivery cockpit refused boarding";
                            log("GALAXY SCOUT "+p.Ship+" "+visit.Status+" attempt "+visit.CabinAttempts);
                        }
                        continue;
                    }
                    if(p.Delivered&&docked&&!LegacyCrewNameMatches(p,bot))
                    {
                        // A pilot from an older save who already lives at base.
                        p.ArrivalComplete=true;SaveRoster();
                    }
                    else if(bot.Parent==null&&Vector3D.DistanceSquared(bot.GetPosition(),bed.GetPosition())<8*8&&
                        GalaxyScoutCrewApi.Hide(bot.EntityId))
                    {p.Bot=0;SaveRoster();continue;}
                    else continue;
                }
                if(!flying&&bot!=null&&bot.Parent==null&&LegacyCrewNameMatches(p,bot)&&
                    Vector3D.DistanceSquared(bot.GetPosition(),bed.GetPosition())<8*8&&GalaxyScoutCrewApi.Hide(bot.EntityId))
                {p.Bot=0;bot=null;SaveRoster();}

                if(!flying&&bot!=null&&Vector3D.DistanceSquared(bot.GetPosition(),bed.GetPosition())>160*160)
                {visit.Status="Away from base";continue;}
                Vector3D at;
                if(bot==null)
                {
                    if(!dispatch){if(!flying)visit.Status="Off duty at Scout Bed";continue;}
                    if(Bedside(bed,out at))QueueCrew(p,bed,at);
                    else visit.Status="Scout Bed needs a clear walkway";
                }
                else if(!flying&&bot.Parent==null)
                {
                    if(visit.ExitStarted>=0&&FinishScoutExit(p,visit,bot,bed))continue;
                    if(!Bedside(bed,out at,bot.EntityId))
                    {visit.Status="Clear the walkway to the Scout Bed";continue;}
                    if(Vector3D.DistanceSquared(bot.GetPosition(),at)>4)
                    {
                        visit.Status="Walking back to Scout Bed";
                        WalkCrew(p,bot,bed.CubeGrid,at,CrewUp(bed,runtime.Surface(p.World)));
                    }
                    else if(GalaxyScoutCrewApi.Hide(bot.EntityId))
                    {
                        p.Bot=0;visit.SeatedSince=-1;visit.TravelSince=-1;visit.NextSpawn=ticks;
                        visit.Status="Off duty at Scout Bed";SaveRoster();
                        log("GALAXY SCOUT "+p.Ship+" "+CrewName(p)+" returned to Scout Bed and went off duty");
                    }
                }
            }
        }

        private bool CrewClearRay(Vector3D from,Vector3D to,long bot,long dockedHull=0)
        {
            var hits=new List<IHitInfo>();
            MyAPIGateway.Physics.CastRay(from,to,hits,0);
            foreach(var hit in hits)
            {
                var e=hit.HitEntity;
                if(e!=null&&e.EntityId==bot)continue;
                return e!=null&&dockedHull!=0&&e.EntityId==dockedHull&&
                    Vector3D.DistanceSquared(hit.Position,to)<=1.8*1.8;
            }
            return true;
        }

        private bool CrewWalkClear(Vector3D from,Vector3D to,Vector3D up,long bot)
        {return CrewClearRay(from+up*.6,to+up*.6,bot)&&CrewClearRay(from+up*1.5,to+up*1.5,bot);}

        private bool CrewCanReachSeat(Vector3D feet,Vector3D up,long bot,Sandbox.ModAPI.IMyCockpit seat)
        {
            var entry=seat.GetPosition()+up*.6;
            return Vector3D.DistanceSquared(feet,entry)<=8*8&&
                CrewClearRay(feet+up*1.4,entry,bot,seat.CubeGrid.EntityId);
        }

        private bool CrewFooting(Vector3D probe,Vector3D up,Vector3D side,long bot,out Vector3D feet)
        {
            feet=Vector3D.Zero;var hits=new List<IHitInfo>();
            MyAPIGateway.Physics.CastRay(probe+up*.8,probe-up*6,hits,0);
            foreach(var hit in hits)
            {
                var e=hit.HitEntity;
                if(e!=null&&e.EntityId==bot)continue;
                if(e==null||!(e is IMyCubeGrid)&&!(e is IMyVoxelBase)||Vector3D.Dot(hit.Normal,up)<.65)return false;
                var floor=hit.Position+up*.18;
                for(int i=-1;i<=1;i++)
                {
                    var q=floor+side*(i*.3);
                    if(!CrewClearRay(q,q+up*1.85,bot))return false;
                }
                feet=floor;return true;
            }
            return false;
        }

        private int BuildScoutAccess(List<Vector3D> points,GalaxyScoutPerson p,IMyCharacter bot,
            Sandbox.ModAPI.IMyShipConnector pad,Sandbox.ModAPI.IMyCockpit seat,Sandbox.ModAPI.IMyCryoChamber bed,bool airborne)
        {
            points.Clear();
            if(seat==null)return 0;
            var centre=seat.GetPosition();var up=CrewUp(bed,runtime.Surface(p.World));
            var face=seat.WorldMatrix.Forward;face-=up*Vector3D.Dot(face,up);
            face=face.LengthSquared()<.01?SurfaceSiteSurvey.Forward(up):Vector3D.Normalize(face);
            var right=Vector3D.Cross(up,face);
            long id=bot.EntityId;
            for(int ring=0;ring<3;ring++)
            for(int i=0;i<8;i++)
            {
                double angle=i*Math.PI/4;
                var side=face*Math.Cos(angle)+right*Math.Sin(angle);
                var probe=centre+side*(2.5+ring*1.7);
                Vector3D feet;
                var node=GalaxyScoutCrewApi.GroundNode(id,pad.CubeGrid,probe,null);
                if(node.HasValue&&Vector3D.DistanceSquared(node.Value,probe)<3*3&&
                    CrewFooting(node.Value,up,side,id,out feet)&&CrewCanReachSeat(feet,up,id,seat)&&
                    !points.Exists(x=>Vector3D.DistanceSquared(x,feet)<1))points.Add(feet);
                if(CrewFooting(probe,up,side,id,out feet)&&CrewCanReachSeat(feet,up,id,seat)&&
                    !points.Exists(x=>Vector3D.DistanceSquared(x,feet)<1))points.Add(feet);
            }
            var home=bed.GetPosition();
            points.Sort((x,y)=>(Vector3D.Distance(x,centre)+.25*Vector3D.Distance(x,home)).CompareTo(
                Vector3D.Distance(y,centre)+.25*Vector3D.Distance(y,home)));
            int ground=points.Count;
            if(airborne&&GalaxyScoutCrewApi.JetpacksAllowed)
                for(int i=0;i<8;i++)
                {
                    double angle=i*Math.PI/4;
                    var q=centre+(face*Math.Cos(angle)+right*Math.Sin(angle))*3+up*.35;
                    if(CrewCanReachSeat(q,up,id,seat)&&CrewClearRay(q,q+up*1.8,id)&&
                        CrewClearRay(q-right*.4,q+right*.4,id))points.Add(q);
                }
            return ground;
        }

        private bool ScoutCrewExitPoint(GalaxyScoutPerson p,IMyCharacter bot,Sandbox.ModAPI.IMyShipConnector pad,
            Sandbox.ModAPI.IMyCockpit seat,Sandbox.ModAPI.IMyCryoChamber bed,out Vector3D point)
        {
            var options=new List<Vector3D>();
            BuildScoutAccess(options,p,bot,pad,seat,bed,false);
            var here=bot.GetPosition();
            foreach(var candidate in options)
            {
                if(Vector3D.DistanceSquared(here,candidate)<1.5*1.5)continue;
                point=candidate;return true;
            }
            point=Vector3D.Zero;return false;
        }

        private bool FinishScoutExit(GalaxyScoutPerson p,CrewVisit visit,IMyCharacter bot,Sandbox.ModAPI.IMyCryoChamber bed)
        {
            GalaxyPhysicalAssetRecord record;
            var hull=byId.TryGetValue(p.Ship,out record)?Entity(record.Grid) as IMyCubeGrid:null;
            var pad=Entity(visit.ExitPad) as Sandbox.ModAPI.IMyShipConnector;
            if(hull==null||!CrewBaseAccess(pad,bed,p.Faction)||!CrewDocked(hull,pad.EntityId)||
                Vector3D.DistanceSquared(bot.GetPosition(),pad.GetPosition())>12*12)
            {visit.ExitStarted=-1;visit.NextWalk=ticks;return false;}
            if(visit.ExitWalking&&ticks-visit.ExitStarted<4)return true;
            Vector3D deck;
            if(!ScoutCrewExitPoint(p,bot,pad,ScoutSeat(hull,ScoutSingleSeat),bed,out deck))
            {visit.ExitStarted=-1;visit.NextWalk=ticks;return false;}

            var up=CrewUp(bed,runtime.Surface(p.World));
            var from=bot.GetPosition();
            if(Vector3D.DistanceSquared(from,deck)<=2.25)
            {visit.ExitStarted=-1;visit.NextWalk=ticks;return false;}
            if(!visit.ExitWalking)
            {
                visit.ExitWalking=true;visit.ExitOrigin=from;visit.ExitStarted=ticks;
                visit.Status="Walking clear of the Scout Pad";
                GalaxyScoutCrewApi.Walk(bot.EntityId,deck);
                return true;
            }
            var movement=from-visit.ExitOrigin;
            movement-=up*Vector3D.Dot(movement,up);
            if(movement.LengthSquared()<.75*.75&&Vector3D.DistanceSquared(from,deck)<=5*5&&
                CrewWalkClear(from,deck,up,bot.EntityId)&&GalaxyScoutCrewApi.Owns(bot,p.Identity))
            {
                // Same live character, exact locked pad and freshly checked deck.
                // Only recover a stalled native exit; never move a seated pilot.
                bot.SetPosition(deck);
                log("GALAXY SCOUT "+p.Ship+" "+CrewName(p)+" stepped clear after a blocked cockpit exit");
            }
            visit.ExitStarted=-1;visit.NextWalk=ticks;visit.TravelSince=-1;
            return false;
        }

        private void WalkCrew(GalaxyScoutPerson p,IMyCharacter bot,IMyCubeGrid grid,Vector3D at,Vector3D up)
        {
            var visit=Visit(p);
            var here=bot.GetPosition();
            bool changed=!visit.HasWalkGoal||Vector3D.DistanceSquared(visit.WalkGoal,at)>1;
            if(!changed&&Vector3D.DistanceSquared(here,visit.WalkOrigin)>.8*.8)
            {visit.WalkOrigin=here;visit.WalkProgressAt=ticks;}
            // AiEnabled clears its path whenever it receives a new override.
            if(ticks<visit.NextWalk||!changed&&ticks-visit.WalkProgressAt<12)return;
            visit.NextWalk=ticks+4;
            if(visit.TravelSince<0)visit.TravelSince=ticks;
            var target=GalaxyScoutCrewApi.GroundNode(bot.EntityId,grid,at,up)??at;
            if(Vector3D.DistanceSquared(target,at)>1.5*1.5)target=at;
            visit.HasWalkGoal=GalaxyScoutCrewApi.Walk(bot.EntityId,target);
            visit.WalkGoal=at;visit.WalkOrigin=here;visit.WalkProgressAt=ticks;
            if(!visit.HasWalkGoal||ticks-visit.TravelSince>40)
                visit.Status="No clear walking route";
            if(changed)log("GALAXY SCOUT "+p.Ship+" "+CrewName(p)+" walking order accepted="+visit.HasWalkGoal);
        }

        private int PlayerScoutCrew(GalaxyOperation op,IMyCubeGrid grid)
        {
            if(roster==null)return GalaxyScoutField.Uncrewed;
            var crew=roster.People.Find(x=>x.Ship==op.Id&&x.Pad==op.ScoutPadEntity);
            int phase=GalaxyScout.Phase(op);
            bool dispatch=phase==GalaxyScout.Outbound||phase==GalaxyScout.Observe;
            if(crew==null||crew.Lost)return dispatch?-1:GalaxyScoutField.Uncrewed;
            var visit=Visit(crew);var bot=CrewEntity(crew);var seat=ScoutSeat(grid,ScoutSingleSeat);
            if(crew.InTransit)return 0;
            if(seat==null){visit.Status="Cockpit unavailable";return 0;}
            bool seated=bot!=null&&seat.Pilot!=null&&seat.Pilot.EntityId==bot.EntityId;
            if(phase==GalaxyScout.Ready&&!crew.ArrivalComplete)
            {
                if(!seated)return 0;
                if(visit.SeatedSince<0)visit.SeatedSince=ticks;
                return ticks>visit.SeatedSince?1:0;
            }
            if(!dispatch&&phase!=GalaxyScout.Return)
            {
                if(seated&&ticks>=visit.NextWalk)
                {
                    long padId=CrewDocked(grid,crew.Pad)?crew.Pad:
                        CrewDocked(grid,op.ScoutAlternatePad)?op.ScoutAlternatePad:0;
                    if(padId!=0&&GalaxyScoutCrewApi.Disembark(bot.EntityId))
                    {
                        visit.NextWalk=ticks+2;visit.TravelSince=-1;visit.Status="Leaving docked scout";
                        visit.ExitPad=padId;visit.ExitStarted=ticks;visit.ExitWalking=false;
                        log("GALAXY SCOUT "+crew.Ship+" "+CrewName(crew)+" disembarked from the locked Scout");
                    }
                }
                return GalaxyScoutField.Uncrewed;
            }
            if(seated)
            {
                if(visit.SeatedSince<0)visit.SeatedSince=ticks;
                if(visit.Status!="Seated")log("GALAXY SCOUT "+op.Id+" confirmed "+CrewName(crew)+" in the sortie cockpit");
                visit.Status="Seated";visit.HasWalkGoal=false;
                return ticks>visit.SeatedSince?1:0;
            }
            visit.SeatedSince=-1;
            if(!dispatch||!CrewDocked(grid,crew.Pad)&&!CrewDocked(grid,op.ScoutAlternatePad))return bot==null&&crew.Bot!=0?0:-1;
            if(bot==null){if(crew.Bot==0)visit.Status="Waiting for crew at bed";return 0;}
            if(seat.Pilot!=null||bot.Parent!=null){visit.Status="Seat or crew occupied";return 0;}
            var bed=Berth(crew);
            if(bed==null){visit.Status="Scout Bed unavailable";return 0;}
            var up=CrewUp(bed,runtime.Surface(crew.World));
            long boardingPad=CrewDocked(grid,crew.Pad)?crew.Pad:op.ScoutAlternatePad;
            var pad=Entity(boardingPad) as Sandbox.ModAPI.IMyShipConnector;
            if(!CrewBaseAccess(pad,bed,crew.Faction))
            {visit.Status="Scout Pad is outside the crew's base";return 0;}
            var here=bot.GetPosition();
            var entry=seat.GetPosition();
            if(visit.AccessPad!=pad.EntityId||Vector3D.DistanceSquared(visit.AccessAnchor,entry)>1||
                visit.AccessIndex>=visit.AccessPoints.Count&&ticks>=visit.NextAccessSearch)
            {
                visit.AccessGroundCount=BuildScoutAccess(visit.AccessPoints,crew,bot,pad,seat,bed,true);
                visit.AccessPad=pad.EntityId;visit.AccessAnchor=entry;visit.AccessIndex=0;
                visit.NextAccessSearch=ticks+18;visit.HasWalkGoal=false;
            }
            bool atApproach=visit.AccessIndex<visit.AccessPoints.Count&&
                Vector3D.DistanceSquared(here,visit.AccessPoints[visit.AccessIndex])<=1.85*1.85;
            if((atApproach||Vector3D.DistanceSquared(here,entry)<=3*3)&&CrewCanReachSeat(here,up,bot.EntityId,seat))
            {
                if(ticks>=visit.NextWalk)
                {
                    visit.NextWalk=ticks+3;
                    bool requested=RequestScoutSeat(crew,bot,seat,visit.CabinAttempts++>0);
                    visit.Status=requested?"Checking cockpit seat":"Cockpit refused boarding";
                    log("GALAXY SCOUT "+op.Id+" "+visit.Status+" attempt "+visit.CabinAttempts);
                }
                return 0;
            }
            if(visit.AccessIndex>=visit.AccessPoints.Count)
            {visit.Status="No reachable cockpit approach";return 0;}
            if(visit.HasWalkGoal&&Vector3D.DistanceSquared(here,visit.WalkOrigin)>.8*.8)
            {visit.WalkOrigin=here;visit.WalkProgressAt=ticks;}
            if(visit.HasWalkGoal&&ticks-visit.WalkProgressAt>=10)
            {
                visit.AccessIndex++;
                // Try another ground route, then a short jetpack approach.
                if(visit.AccessIndex==2&&visit.AccessGroundCount>2&&visit.AccessGroundCount<visit.AccessPoints.Count)
                    visit.AccessIndex=visit.AccessGroundCount;
                visit.HasWalkGoal=false;
                if(visit.AccessIndex>=visit.AccessPoints.Count)
                {visit.NextAccessSearch=ticks+15;visit.Status="Cockpit approach blocked";return 0;}
            }
            if(!visit.HasWalkGoal&&ticks>=visit.NextWalk)
            {
                var target=visit.AccessPoints[visit.AccessIndex];
                bool fly=visit.AccessIndex>=visit.AccessGroundCount;
                if(fly&&!visit.FlightRequested)
                {
                    GalaxyScoutCrewApi.AllowCrewFlight(bot.EntityId,CrewName(crew));
                    visit.FlightRequested=true;
                }
                visit.HasWalkGoal=GalaxyScoutCrewApi.Walk(bot.EntityId,target);
                visit.Status=!visit.HasWalkGoal?"AiEnabled could not route to cockpit":fly?"Jetpack approach to cockpit":"Walking to cockpit";
                visit.WalkOrigin=here;visit.WalkProgressAt=ticks;visit.NextWalk=ticks+2;
                if(!visit.HasWalkGoal)visit.AccessIndex++;
                log("GALAXY SCOUT "+op.Id+" "+CrewName(crew)+" "+visit.Status);
            }
            return 0;
        }

        private bool ArchiveFlightCrew(long ship,IMyCubeGrid grid)
        {
            var p=roster==null?null:roster.People.Find(x=>x.Ship==ship&&!x.Lost&&x.ArrivalComplete&&!x.InTransit);
            var bot=p==null?null:CrewEntity(p);
            var seat=ScoutSeat(grid,ScoutSingleSeat);
            if(bot==null||bot.IsDead||seat==null||seat.Pilot==null||seat.Pilot.EntityId!=bot.EntityId||
                MyAPIGateway.Players==null)return false;
            if(ScoutSeenByOtherPlayer(grid.GetPosition(),bot.EntityId))return false;
            var controller=MyAPIGateway.Players.GetPlayerControllingEntity(grid);
            if(controller!=null&&(controller.Character==null||controller.Character.EntityId!=bot.EntityId))return false;
            if(!GalaxyScoutCrewApi.Disembark(bot.EntityId))return false;
            if(!GalaxyScoutCrewApi.Hide(bot.EntityId))
            {
                RequestScoutSeat(p,bot,seat,true);
                return false;
            }
            p.Bot=0;p.InTransit=true;
            var visit=Visit(p);visit.SeatedSince=-1;visit.NextSpawn=ticks;visit.Status="Flying beyond local range";
            SaveRoster();
            return seat.Pilot==null;
        }

        private void RestoreFlightCrew(GalaxyScoutPerson p,CrewVisit visit,IMyCharacter bot)
        {
            GalaxyPhysicalAssetRecord r;
            var grid=byId.TryGetValue(p.Ship,out r)?Grid(r):null;
            if(grid==null||r.Closing)return;
            var seat=ScoutSeat(grid,ScoutSingleSeat);
            if(bot==null){QueueScoutArrival(p,grid,seat,grid,true);return;}
            if(seat!=null&&seat.Pilot!=null&&seat.Pilot.EntityId==bot.EntityId)
            {
                p.InTransit=false;visit.Status="Seated";visit.SeatedSince=ticks;SaveRoster();
                log("GALAXY SCOUT "+p.Ship+" "+CrewName(p)+" restored aboard Mk I");
                return;
            }
            if(ticks<visit.NextWalk)return;
            visit.NextWalk=ticks+2;
            if(ticks-visit.CabinStarted>=14&&bot.Parent==null&&GalaxyScoutCrewApi.Hide(bot.EntityId))
            {p.Bot=0;visit.NextSpawn=ticks+6;SaveRoster();return;}
            RequestScoutSeat(p,bot,seat,visit.CabinAttempts++>0);
        }

        private bool ActiveScoutCrew(long ship)
        {return roster!=null&&roster.People.Exists(x=>x.Ship==ship&&!x.Lost&&x.Bot!=0);}
    }
}
