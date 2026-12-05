using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Ingame;
using VRage.Game;
using VRage.Game.Components;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyPhysicalAssets
    {
        internal const string CustomScoutPrefab="CQ_ScoutMkI_Custom";
        internal const string ScoutSingleSeat="CQ Scout | Mk I Cockpit";
        private const string ScoutObserverSeat="CQ Scout | Observer";
        private const string ScoutPilotSeat="CQ Scout | Pilot";
        private readonly List<IMySlimBlock> scoutSeats=new List<IMySlimBlock>();
        private readonly Dictionary<long,int> observerRequested=new Dictionary<long,int>();

        private Sandbox.ModAPI.IMyCockpit ScoutSeat(IMyCubeGrid grid,string name)
        {
            scoutSeats.Clear();
            grid.GetBlocks(scoutSeats,b=>b.FatBlock is Sandbox.ModAPI.IMyCockpit);
            foreach(var b in scoutSeats)
            {
                var chair=b.FatBlock as Sandbox.ModAPI.IMyCockpit;
                if(chair!=null&&chair.CustomName==name)return chair;
            }
            return null;
        }

        private Sandbox.ModAPI.IMyCockpit ScoutCrewSeat(IMyCubeGrid grid)
        {return ScoutSeat(grid,ScoutSingleSeat)??ScoutSeat(grid,ScoutObserverSeat);}

        private readonly List<IMyPlayer> scoutPlayers=new List<IMyPlayer>();
        private readonly HashSet<IMyEntity> scoutCandidates=new HashSet<IMyEntity>();
        private readonly HashSet<long> scoutBoardingLogged=new HashSet<long>();

        private readonly HashSet<long> scoutSeatSeen=new HashSet<long>();
        private readonly Dictionary<long,int> scoutNextBoard=new Dictionary<long,int>();

        private static bool ScoutPilotName(GalaxyPhysicalAssetRecord r,IMyCharacter bot)
        {return ScoutRoleName(r,bot," pilot ");}

        private static bool ScoutRoleName(GalaxyPhysicalAssetRecord r,IMyCharacter bot,string role)
        {
            string name=bot.DisplayName??"";
            if(!name.StartsWith("CQ ",StringComparison.Ordinal))return false;
            string marker=role+r.Operation+" "+Token(r.Operation);
            int at=name.IndexOf(marker,StringComparison.Ordinal);
            if(at<3)return false;
            int end=at+marker.Length;
            if(end==name.Length)return true;
            if(name[end++]!=' '||end==name.Length)return false;
            for(int i=end;i<name.Length;i++)if(name[i]<'0'||name[i]>'9')return false;
            return true;
        }
        private bool ScoutCharacter(GalaxyPhysicalAssetRecord r,IMyCharacter bot,bool knownId)
        {
            if(bot==null||bot.Closed||bot.MarkedForClose)return false;
            if(knownId&&bot.IsBot&&!bot.IsPlayer)return true;
            // Native spawns can append a serial to the requested name. Match the
            // complete operation token and role, not the end of the display name.
            if(!ScoutPilotName(r,bot)&&!ScoutRoleName(r,bot," scout "))return false;
            // Never use the marker to take over a real player's character.
            scoutPlayers.Clear();
            MyAPIGateway.Players.GetPlayers(scoutPlayers,p=>!p.IsBot);
            foreach(var p in scoutPlayers)
                if(p.Character!=null&&p.Character.EntityId==bot.EntityId)return false;
            return true;
        }

        private IMyCharacter SpawnedScout(GalaxyPhysicalAssetRecord r)
        {
            var bot=Entity(r.ScoutObserver) as IMyCharacter;
            return ScoutCharacter(r,bot,true)?bot:null;
        }

        private IMyCharacter FindScoutForSeat(GalaxyPhysicalAssetRecord r,Sandbox.ModAPI.IMyCockpit seat,out bool ambiguous)
        {
            ambiguous=false;
            var bot=SpawnedScout(r);
            if(bot!=null)return bot;
            var point=seat.GetPosition();
            scoutCandidates.Clear();
            MyAPIGateway.Entities.GetEntities(scoutCandidates,e=>e is IMyCharacter&&
                Vector3D.DistanceSquared(e.GetPosition(),point)<=18*18);
            foreach(var candidate in scoutCandidates)
            {
                var c=candidate as IMyCharacter;
                if(!ScoutCharacter(r,c,false))continue;
                if(bot!=null){ambiguous=true;return null;} // Never pick a duplicate arbitrarily.
                bot=c;
            }
            return bot;
        }

        private static bool ParkedScoutForPilotSwap(GalaxyOperation op,IMyCubeGrid grid)
        {
            int phase=GalaxyScout.Phase(op);
            return (phase==GalaxyScout.Ready||phase==GalaxyScout.Service)&&
                ((VRage.Game.ModAPI.Ingame.IMyCubeGrid)grid).LinearVelocity.LengthSquared()<=4;
        }

        // +1 = actual faction pilot stayed seated across updates, 0 = pending, -1 = observer lost.
        private int TryScoutObserver(GalaxyPhysicalAssetRecord r,GalaxyOperation op,IMyCubeGrid grid,bool player)
        {
            var seat=ScoutCrewSeat(grid);
            bool custom=seat!=null&&seat.CustomName==ScoutSingleSeat;
            bool noNewPilot=player&&custom;
            if(noNewPilot&&(r.ScoutObserver==0||r.ScoutObserverLost))return GalaxyScoutField.Uncrewed;
            if(seat==null||!seat.IsFunctional)return r.ScoutObserverLost?-1:0;
            var seated=seat.Pilot as IMyCharacter;
            if(seated!=null)
            {
                if(r.ScoutObserver==0||seated.IsDead||!ScoutCharacter(r,seated,r.ScoutObserver==seated.EntityId))
                    return 0; // Never eject a player or commandeer an unrelated character.
                if(r.ScoutObserver!=seated.EntityId||r.ScoutObserverLost)
                {r.ScoutObserver=seated.EntityId;r.ScoutObserverLost=false;Save();}
                observerRequested.Remove(op.Id);
                if(!scoutSeatSeen.Add(op.Id))return 1;
                log("GALAXY SCOUT "+op.Id+" found native pilot in cockpit "+seated.EntityId);
                return 0;
            }
            scoutSeatSeen.Remove(op.Id);
            IMyCharacter walkingObserver=null;
            bool recoverMissing=false;
            if(r.ScoutObserver!=0)
            {
                bool ambiguous;
                var bot=FindScoutForSeat(r,seat,out ambiguous);
                if(ambiguous)return 0;
                if(bot!=null&&!bot.IsDead)
                {
                    if(r.ScoutObserver!=bot.EntityId||r.ScoutObserverLost)
                    {r.ScoutObserver=bot.EntityId;r.ScoutObserverLost=false;Save();}
                    if(bot.Parent!=null||Vector3D.DistanceSquared(bot.GetPosition(),seat.GetPosition())>18*18||
                        !seat.IsWorking)return 0;
                    if(custom&&!ScoutPilotName(r,bot))
                    {
                        // Only migrate a parked Mk I on the ground. Keep the existing
                        // observer until the replacement request succeeds.
                        if(!ParkedScoutForPilotSwap(op,grid))return 0;
                        if(noNewPilot)return GalaxyScoutField.Uncrewed;
                        walkingObserver=bot;
                    }
                    else
                    {
                        int after;
                        if(scoutNextBoard.TryGetValue(op.Id,out after)&&ticks<after)return 0;
                        scoutNextBoard[op.Id]=ticks+10;
                        seat.AttachPilot(bot);
                        var pilot=seat.Pilot as IMyCharacter;
                        if(pilot==null||pilot.EntityId!=bot.EntityId)
                        {
                            if(scoutBoardingLogged.Add(op.Id))
                                log("GALAXY SCOUT "+op.Id+" cockpit did not accept pilot "+bot.EntityId);
                            return 0;
                        }
                        observerRequested.Remove(op.Id);scoutBoardingLogged.Remove(op.Id);
                        log("GALAXY SCOUT "+op.Id+" attached pilot "+bot.EntityId+"; checking that he stays seated");
                        return 0;
                    }
                }
                else
                {
                    // A legacy pilot can be absent after a reload without any death.
                    // During ship debugging, recover that case once on a parked Mk I.
                    // Never replace a known casualty or a dedicated pilot previously issued.
                    if(!r.ScoutObserverLost)
                    {
                        int at;
                        if(!observerRequested.TryGetValue(op.Id,out at)){observerRequested[op.Id]=ticks;return 0;}
                        if(bot==null&&ticks-at<45)return 0;
                        r.ScoutObserverLost=true;Save();
                        log("GALAXY SCOUT "+op.Id+(bot==null?" could not resolve native scout ":" native scout died ")+r.ScoutObserver);
                    }
                    recoverMissing=custom&&bot==null&&Entity(r.ScoutObserver)==null&&!r.DedicatedScoutPilot&&
                        op.DebugFreeShip&&runtime.DebugFreeShipOrders&&ticks>=12&&seat.IsWorking&&ParkedScoutForPilotSwap(op,grid);
                    if(!recoverMissing)return noNewPilot?GalaxyScoutField.Uncrewed:-1;
                }
            }
            if(noNewPilot)return GalaxyScoutField.Uncrewed;
            if(r.ScoutObserverLost&&!recoverMissing)return -1;
            int next;
            if(observerRequested.TryGetValue(op.Id,out next)&&ticks<next)return 0;
            observerRequested[op.Id]=ticks+10;
            IMyNPCSpawnerSessionComponent service;
            if(!MyAPIGateway.Session.TryGetComponentByInterfaceType<IMyNPCSpawnerSessionComponent>(out service)||service==null)return 0;
            var f=MyAPIGateway.Session.Factions.TryGetFactionById(r.Faction);
            if(f==null)return 0;
            var p=custom?
                seat.GetPosition()+seat.WorldMatrix.Up*2.2+seat.WorldMatrix.Right*1.7:
                seat.GetPosition()+seat.WorldMatrix.Up*1.1+seat.WorldMatrix.Right*1.3;
            if(Blocked(p,.65,grid.EntityId))return 0;
            var definition=custom?"CQ_ScoutPilot":"CombatAstronaut";
            var role=custom?" pilot ":" scout ";
            long id=service.SpawnBot(MyDefinitionId.Parse("MyObjectBuilder_HumanoidBot/"+definition),p,seat.WorldMatrix.Forward,seat.WorldMatrix.Up,
                "CQ "+f.Tag+role+op.Id+" "+Token(op.Id),f.Tag,null,null,null,custom?0:grid.EntityId);
            if(id<=0)
            {
                if(scoutBoardingLogged.Add(op.Id))log("GALAXY SCOUT "+op.Id+" native spawner rejected "+definition);
                return 0;
            }
            r.ScoutObserver=id;r.ScoutObserverLost=false;r.DedicatedScoutPilot=custom;
            observerRequested[op.Id]=ticks;Save();
            if(walkingObserver!=null)walkingObserver.Close();
            log("GALAXY SCOUT "+op.Id+" registered "+definition+" "+id+"; waiting for cockpit boarding");
            return 0;
        }

        private bool ReleaseScoutObserverForArchive(GalaxyPhysicalAssetRecord r,IMyCubeGrid grid)
        {
            var pilot=ScoutSeat(grid,ScoutPilotSeat);
            if(pilot!=null&&pilot.Pilot!=null)return false;
            var observer=ScoutCrewSeat(grid);
            var attached=observer==null?null:observer.Pilot as IMyCharacter;
            if(attached!=null)
            {
                if(attached.EntityId!=r.ScoutObserver||!ScoutCharacter(r,attached,true))return false;
                observer.RemovePilot();
            }
            var bot=SpawnedScout(r);
            if(bot!=null&&!bot.IsDead)bot.Close();
            r.ScoutObserver=0;observerRequested.Remove(r.Operation);scoutBoardingLogged.Remove(r.Operation);scoutSeatSeen.Remove(r.Operation);scoutNextBoard.Remove(r.Operation);Save();
            return true;
        }

        private void ReleaseLostScout(GalaxyPhysicalAssetRecord r)
        {
            // An ejected surviving trooper stays in the scene. The airframe
            // mission ends, but a crash does not silently delete the character.
            r.ScoutObserver=0;observerRequested.Remove(r.Operation);scoutBoardingLogged.Remove(r.Operation);scoutSeatSeen.Remove(r.Operation);scoutNextBoard.Remove(r.Operation);
        }

        internal string ReleasePlayerScout(GalaxyCampaignSave s,GalaxyOperation op,Vector3D player)
        {
            Ensure(s);
            GalaxyPhysicalAssetRecord r;
            if(!byId.TryGetValue(op.Id,out r)||Grid(r)==null)return "This scout must be deployed before it can be released.";
            var grid=Grid(r);
            if(grid==null||Vector3D.DistanceSquared(player,grid.GetPosition())>120*120)
                return "Move within 120 m of your scout.";
            if(!SafeOwner(grid,r.Faction,true,true))return "This scout no longer belongs to your faction.";
            if(((VRage.Game.ModAPI.Ingame.IMyCubeGrid)grid).LinearVelocity.LengthSquared()>4)
                return "Stop the scout before releasing it.";

            // A release drops Conquest tracking, not the physical grid, pilot,
            // cargo, or player-authored Recorder routes.
            var parts=new List<IMySlimBlock>();
            grid.GetBlocks(parts);
            Sandbox.ModAPI.IMyFlightMovementBlock move=null;
            bool stopMove=false;
            foreach(var part in parts)
            {
                var flightBlock=part.FatBlock as Sandbox.ModAPI.IMyFlightMovementBlock;
                if(flightBlock!=null&&flightBlock.CustomName=="CQ Scout | Flight / gravity and obstacle avoidance")move=flightBlock;
                var rc=part.FatBlock as Sandbox.ModAPI.IMyRemoteControl;
                if(rc!=null&&rc.IsAutoPilotEnabled&&rc.CurrentWaypoint.Name=="CQ Pad / Remote capture")rc.SetAutoPilotEnabled(false);
                var recorder=part.FatBlock as Sandbox.ModAPI.IMyPathRecorderBlock;
                Sandbox.ModAPI.IMyPathRecorderComponent path;
                if(recorder==null||!recorder.GetComponent(out path)||!path.IsPlaying)continue;
                var points=new List<IMyAutopilotWaypoint>();
                path.GetWaypoints(points);
                if(!points.Exists(w=>w.Name!=null&&w.Name.StartsWith("CQ Pad / ",StringComparison.Ordinal)))continue;
                path.StopPlay();stopMove=true;
            }
            if(stopMove&&move!=null)
            {
                var active=move.GetProperty("ActivateBehavior") as Sandbox.ModAPI.Interfaces.ITerminalProperty<bool>;
                if(active!=null&&active.GetValue(move))active.SetValue(move,false);
            }
            grid.DisplayName="Released Conquest Scout "+op.Id;
            ReleaseLostScout(r);
            r.Grid=0;r.Snapshot=null;r.Closing=false;
            retry.Remove(op.Id);notices.Remove(op.Id);flight.Forget(op.Id);scoutField.Forget(op.Id);Save();
            log("GALAXY SCOUT "+op.Id+" released physical hull "+grid.EntityId);
            return null;
        }

        internal string RetireLegacyScout(GalaxyCampaignSave s,GalaxyOperation op,Vector3D player)
        {
            Ensure(s);
            GalaxyPhysicalAssetRecord r;
            if(!byId.TryGetValue(op.Id,out r))return "No old airframe to retrofit; the next deployment uses the custom Mk I.";
            var grid=Grid(r);
            if(grid==null)return "No deployed old airframe to retrofit.";
            if(Vector3D.DistanceSquared(player,grid.GetPosition())>120*120)return "Move within 120 m of your old scout.";
            if(!SafeOwner(grid,r.Faction,true))return "The old scout is attached to another grid or no longer yours.";
            if(ScoutSeat(grid,ScoutSingleSeat)!=null)
                return "This scout already has the custom Mk I airframe.";
            var pilot=ScoutSeat(grid,ScoutPilotSeat);var observer=ScoutSeat(grid,ScoutObserverSeat);
            if(pilot!=null&&pilot.Pilot!=null)
                return "Exit the pilot seat before retrofitting.";
            var seated=observer==null?null:observer.Pilot as IMyCharacter;
            if(seated!=null&&(seated.EntityId!=r.ScoutObserver||!ScoutCharacter(r,seated,true)))
                return "Leave the observer seat empty before retrofitting.";
            if(((VRage.Game.ModAPI.Ingame.IMyCubeGrid)grid).LinearVelocity.LengthSquared()>4)
                return "Stop the old scout before retrofitting.";
            if(!ReleaseScoutObserverForArchive(r,grid))return "The old scout is still occupied.";
            grid.DisplayName="Retired Conquest Scout "+op.Id+" (salvage)";
            r.Grid=0;r.Snapshot=null;r.Closing=false;r.ScoutObserver=0;r.ScoutObserverLost=false;
            retry.Remove(op.Id);notices.Remove(op.Id);flight.Forget(op.Id);scoutField.Forget(op.Id);Save();
            log("GALAXY SCOUT "+op.Id+" retired legacy hull "+grid.EntityId);
            return null;
        }

        private static bool CustomScoutDefinition(MyObjectBuilder_CubeGrid builder)
        {
            return builder!=null&&builder.GridSizeEnum==MyCubeSize.Small&&builder.CubeBlocks!=null&&
                builder.CubeBlocks.Exists(b=>b.SubtypeName=="DBSmallBlockFighterCockpit")&&
                builder.CubeBlocks.Exists(b=>b.SubtypeName=="SmallBlockRemoteControl")&&
                builder.CubeBlocks.Exists(b=>b.SubtypeName=="SmallBlockLandingGearReskin");
        }

        private static bool CrewedScoutDefinition(MyObjectBuilder_CubeGrid builder)
        {
            return builder!=null&&builder.CubeBlocks!=null&&
                builder.CubeBlocks.Exists(b=>b.SubtypeName=="SmallBlockCockpit")&&
                builder.CubeBlocks.Exists(b=>b.SubtypeName=="PassengerSeatSmallNew")&&
                builder.CubeBlocks.Exists(b=>b.SubtypeName=="SmallBlockArmorBlock"&&b.Min.X==2&&b.Min.Y==-4&&b.Min.Z==3);
        }

        private sealed class ScoutApronSearch
        {
            public int Next, Outside, Occupied, NoSurface, Uneven, Hull, TooFar;
        }

        private static readonly double[] ScoutApronRings={28,45,68,100,145,205,290,400,540,710,920,1200};
        private const int ApronSpokes=12, ApronBudget=24, ApronVoxelBudget=3;
        private readonly Dictionary<long,ScoutApronSearch> scoutApronSearch=new Dictionary<long,ScoutApronSearch>();

        private bool ScoutApron(GalaxyWorld w,EarthPlanet planet,GalaxyOperation op,
            MyObjectBuilder_CubeGrid builder,Vector3D observer,out MatrixD pose,out string detail)
        {
            pose=MatrixD.Identity;
            detail="Deployment unavailable: invalid scout hull";
            if(builder.GridSizeEnum!=MyCubeSize.Small||builder.CubeBlocks==null||builder.CubeBlocks.Count==0)return false;

            var root=GalaxyScout.Home(op);
            var east=SurfaceSiteSurvey.Forward(root);var north=Vector3D.Cross(root,east);
            bool custom=CustomScoutDefinition(builder),crewed=CrewedScoutDefinition(builder);
            const double cell=.5;
            int xMax=1,zMax=1,bottom=0;
            foreach(var b in builder.CubeBlocks)
            {
                xMax=Math.Max(xMax,Math.Max(Math.Abs(b.Min.X),Math.Abs(b.Min.X+2)));
                zMax=Math.Max(zMax,Math.Max(Math.Abs(b.Min.Z),Math.Abs(b.Min.Z+2)));
                bottom=Math.Min(bottom,b.Min.Y);
            }
            double halfX=(xMax+.5)*cell,halfZ=(zMax+.5)*cell;
            double radius=Math.Max(4,Math.Sqrt(halfX*halfX+halfZ*halfZ));
            double avoid=Math.Max(9,radius+4);
            ScoutApronSearch search;
            if(!scoutApronSearch.TryGetValue(op.Id,out search))
            {search=new ScoutApronSearch();scoutApronSearch[op.Id]=search;}
            int count=ScoutApronRings.Length*ApronSpokes,voxelChecks=0;
            for(int i=0;i<ApronBudget&&search.Next<count&&voxelChecks<ApronVoxelBudget;i++)
            {
                int candidate=search.Next++,ring=candidate/ApronSpokes;
                double az=(candidate%ApronSpokes+op.Id%ApronSpokes+ring*.5)*2*Math.PI/ApronSpokes;
                var offset=east*Math.Cos(az)+north*Math.Sin(az);
                double arc=ScoutApronRings[ring]/w.Radius;
                var up=Vector3D.Normalize(root*Math.Cos(arc)+offset*Math.Sin(arc));
                if(TerritorialControl.Region(up)!=op.Home){search.Outside++;continue;}
                var forward=Vector3D.Normalize(offset-up*Vector3D.Dot(offset,up));
                if(custom)
                {
                    var ground=planet.ProjectSurface(w.Centre+up*w.Radius);
                    if(Vector3D.DistanceSquared(ground,observer)>Start*Start){search.TooFar++;continue;}
                    var level=GalaxyFieldFlight.Orient(builder,MatrixD.CreateWorld(ground,forward,up));
                    var footprint=ground-level.Forward*3.75;
                    if(Blocked(footprint+up*2,9)){search.Occupied++;continue;}
                    voxelChecks++;
                    double lo=double.MaxValue,hi=double.MinValue;
                    bool supported=true;
                    // Authored small-grid hull extends from Z=-3 to Z=18.
                    // Check its full footprint around the authored landing gear.
                    for(int x=-1;x<=1&&supported;x++)for(int z=0;z<=4;z++)
                    {
                        var hit=Voxel(planet,ground+level.Right*(x*4.25)-level.Forward*(-2+z*2.875),up);
                        if(!hit.HasValue){supported=false;break;}
                        double h=Vector3D.Dot(hit.Value-ground,up);
                        if(double.IsNaN(h)||Math.Abs(h)>4.5){supported=false;break;}
                        lo=Math.Min(lo,h);hi=Math.Max(hi,h);
                    }
                    if(!supported){search.NoSurface++;continue;}
                    if(hi-lo>.65){search.Uneven++;continue;}
                    // The hull floor sits above grid origin in this blueprint.
                    // Start with a small clearance; never embed the craft in voxels.
                    level.Translation=ground+up*(hi-.95);
                    pose=level;detail=null;scoutApronSearch.Remove(op.Id);return true;
                }
                if(crewed)
                {
                    // The procedural height is only a ray origin, not physical support.
                    // Do not reject a valid edited or locally flat apron because the
                    // wider, factory-height preview does not match the real voxels.
                    var ground=planet.ProjectSurface(w.Centre+up*w.Radius);
                    if(Vector3D.DistanceSquared(ground,observer)>Start*Start){search.TooFar++;continue;}
                    var level=GalaxyFieldFlight.Orient(builder,MatrixD.CreateWorld(ground,forward,up));
                    if(Blocked(ground+up*2.5,avoid)){search.Occupied++;continue;}
                    voxelChecks++;
                    double lo=double.MaxValue,hi=double.MinValue;
                    bool supported=true;
                    // Sample the twelve authored Mk II skid tiles individually.
                    for(int sx=-1;sx<=1&&supported;sx+=2)for(int z=-2;z<=4;z++)
                    {
                        if(z==1)continue;
                        var hit=Voxel(planet,ground+level.Right*sx-level.Forward*(z*.5),up);
                        if(!hit.HasValue){supported=false;break;}
                        double h=Vector3D.Dot(hit.Value-ground,up);
                        if(double.IsNaN(h)||Math.Abs(h)>4.5){supported=false;break;}
                        lo=Math.Min(lo,h);hi=Math.Max(hi,h);
                    }
                    if(!supported){search.NoSurface++;continue;}
                    if(hi-lo>.40){search.Uneven++;continue;}
                    double above=hi;
                    for(int x=-2;x<=2&&supported;x++)for(int z=-2;z<=2;z++)
                    {
                        var hit=Voxel(planet,ground+level.Right*(x*halfX*.5)-level.Forward*(z*halfZ*.5),up);
                        if(!hit.HasValue){supported=false;break;}
                        double h=Vector3D.Dot(hit.Value-ground,up);
                        if(double.IsNaN(h)||Math.Abs(h)>4.5){supported=false;break;}
                        above=Math.Max(above,h);
                    }
                    if(!supported){search.NoSurface++;continue;}
                    if(above-hi>.37){search.Hull++;continue;}
                    level.Translation=ground+up*(2.25+hi+.14);
                    if(Blocked(level.Translation,avoid)){search.Occupied++;continue;}
                    pose=level;detail=null;scoutApronSearch.Remove(op.Id);return true;
                }
                // Compatibility path for deliberately retained legacy snapshots.
                Vector3D oldGround;
                if(!SurfaceSiteSurvey.Fit(up,w.Radius,planet.Surface,radius,radius,out oldGround))
                {search.Uneven++;continue;}
                if(Vector3D.DistanceSquared(oldGround,observer)>Start*Start){search.TooFar++;continue;}
                var right=Vector3D.Cross(forward,up);
                double rise=0;
                for(int x=-1;x<=1;x++)for(int z=-1;z<=1;z++)
                {
                    var d=Vector3D.Normalize(up+(right*x*radius+forward*z*radius)/w.Radius);
                    rise=Math.Max(rise,Vector3D.Dot(planet.Surface(d)-oldGround,up));
                }
                if(rise>1.3){search.Hull++;continue;}
                var point=oldGround+up*(Math.Max(1.75,(-bottom+.5)*.5)+rise+.22);
                if(Blocked(point,avoid)){search.Occupied++;continue;}
                pose=GalaxyFieldFlight.Orient(builder,MatrixD.CreateWorld(point,forward,up));
                detail=null;scoutApronSearch.Remove(op.Id);return true;
            }
            if(search.Next<count)
            {detail="Surveying boarding sites ("+search.Next+"/"+count+")";return false;}
            detail="No clear boarding site: "+search.NoSurface+" unverified terrain, "+search.Uneven+" uneven, "+
                search.Hull+" hull clearance, "+search.Occupied+" blocked, "+search.Outside+" outside home sector, "+
                search.TooFar+" beyond streaming range";
            scoutApronSearch.Remove(op.Id);return false;
        }
    }
}
