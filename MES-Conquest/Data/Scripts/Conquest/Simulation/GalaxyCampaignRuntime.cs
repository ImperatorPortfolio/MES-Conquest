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
    internal sealed partial class GalaxyCampaignRuntime : IDisposable
    {
        private const string Key="MES_CONQUEST_GALAXY_V1";
        private const int AutoPeriod=60*60*60,DiscoveryPeriod=300,SurveyBudget=4,SurveyLimit=1600;
        private readonly SystemConquestCatalog universe=new SystemConquestCatalog();
        private readonly FactionRegistry factions;
        private readonly Action<string> log,say;
        private readonly Func<bool> isAdmin;
        private readonly Func<string> spawnStatus;
        private readonly Func<string,string,Vector3D,bool> mark,refreshMarker;
        private readonly HashSet<long> fixedSiteGps=new HashSet<long>();
        private readonly Dictionary<long,EarthPlanet> surfaces=new Dictionary<long,EarthPlanet>();
        private readonly List<GalaxyWorld> startWorlds=new List<GalaxyWorld>();
        private sealed class SurveyJob {public int Owner,Attempt;public long World;public bool Primary;}
        private readonly Queue<SurveyJob> jobs=new Queue<SurveyJob>();
        private readonly HashSet<long> deferredWorlds=new HashSet<long>();
        private readonly HashSet<string> attemptedCharters=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private GalaxyCampaignSave draft;
        private int frame,elapsedClockTicks,discovery,preservedCount,nextFixedSiteGpsAttempt;
        private bool regionalQueued;
        private bool failed,openRequested,locateRequested;
        private GalaxyCampaignScreen screen;
        private readonly GalaxyCoreObserver cores;
        private readonly GalaxyCorePlacement placements;
        private readonly GalaxySiteStreamer streamer;
        private readonly GalaxyPhysicalAssets physicalAssets;
        private bool streamingFailed,physicalAssetsFailed,bordersFailed;
        private readonly GalaxySurfaceBorders surfaceBorders;
        internal string CoreStatusText{get{return cores.Detail;}}
        internal GalaxyCampaignSave State {get;private set;}
        internal string Status {get;private set;}
        internal int Surveyed {get{return draft!=null?draft.Sites.Count:State==null?0:State.Sites.Count;}}
        internal bool CanAdmin {get{return isAdmin();}}
        internal Relation PlayerRelation(GalaxyFaction f)
        {
            var player=MyAPIGateway.Session.Player;
            if(f.Player&&player!=null)
            {
                var mine=MyAPIGateway.Session.Factions.TryGetPlayerFaction(player.IdentityId);
                if(mine!=null&&mine.FactionId==f.NativeId)return Relation.Player;
            }
            return factions.PlayerRelation(f);
        }
        internal int PlayerEnemies {get {return State==null?0:State.Factions.FindAll(f=>PlayerRelation(f)==Relation.Hostile).Count;}}
        internal PlanetGeography Terrain(long world)
        {
            var planet=FindSurface(world);
            return planet==null?null:new PlanetGeography(planet,log,false);
        }
        internal IReadOnlyList<SystemConquestCatalog.Body> Bodies {get{return universe.Bodies;}}
        internal long PreferredBody {get;private set;}
        internal Vector3D PlayerPosition {get;private set;}
        internal double ExpeditionRoundFraction{get{return elapsedClockTicks/(double)AutoPeriod;}}
        internal GalaxyWorld PlayerWorld {get{return State==null?null:GalaxyCampaignRules.Find(State,PreferredBody);}}
        internal string LocationText {get{return State==null?"Surveying":GalaxyPlayerNavigation.SectorLabel(State,PlayerWorld,PlayerPosition);}}

        internal GalaxyCampaignRuntime(FactionRegistry factions,Func<bool> isAdmin,Action<string> log,Action<string> say,Func<string,string,Vector3D,bool> mark,Func<string,string,Vector3D,bool> refreshMarker,Func<string> spawnStatus)
        {
            this.factions=factions;this.isAdmin=isAdmin;this.log=log;this.say=message=>{if(capturingFactionAction)factionActionResult=message;else say(message);};this.mark=mark;this.refreshMarker=refreshMarker;this.spawnStatus=spawnStatus;
            cores=new GalaxyCoreObserver(this);placements=new GalaxyCorePlacement(this);streamer=new GalaxySiteStreamer(this,log);physicalAssets=new GalaxyPhysicalAssets(this,log);
            surfaceBorders=new GalaxySurfaceBorders(this,log);
            Status="Discovering planets and factions";
            try
            {
                string xml;
                if(MyAPIGateway.Utilities.GetVariable<string>(Key,out xml))
                {
                    State=MyAPIGateway.Utilities.SerializeFromXML<GalaxyCampaignSave>(xml);
                    GalaxyCampaignRules.Upgrade(State);
                    GalaxyCampaignRules.Validate(State);
                    elapsedClockTicks=Math.Max(0,Math.Min(AutoPeriod-1,State.ClockTicks));
                    if(!State.SpawnPolicyMigrated){GalaxyProcurement.Authorize(State,true);State.SpawnPolicyMigrated=true;}
                    State.PlayEnabled=true;
                    bool groundsChanged=GalaxyGroundControl.Initialize(State);
                    if(groundsChanged){GalaxyFronts.Relays(State);State.Space=null;State.Space=GalaxySpaceControl.Update(State,false);}
                    if(!State.OpeningRivalriesPlanned)GalaxyOpeningDiplomacy.Establish(State,State.Factions.Count);
                    if(!GalaxySpaceControl.Valid(State.Space))State.Space=GalaxySpaceControl.Update(State,false);
                    bool operationsWereInitialized=State.OperationsInitialized;
                    GalaxyOperations.Initialize(State);
                    if(groundsChanged||!operationsWereInitialized&&State.OperationsInitialized){GalaxyCampaignRules.Validate(State);Persist(State);}
                    Status="Live";
                    log("GALAXY RESTORED turn="+State.Turn+" factions="+State.Factions.Count+" worlds="+State.Worlds.Count+" operations="+State.Operations.Count);
                }
            }
            catch(Exception e){State=null;Fail("The galaxy save could not be read; it was not overwritten.",e);}
        }

        private void Fail(string status,Exception error)
        {failed=true;Status=status;log("GALAXY FAILED "+status+" "+error);say(status);}

        private void Persist(GalaxyCampaignSave save)
        {save.ClockTicks=elapsedClockTicks;MyAPIGateway.Utilities.SetVariable<string>(Key,MyAPIGateway.Utilities.SerializeToXML(save));}

        internal void SaveClock()
        {if(!failed&&State!=null&&State.ClockTicks!=elapsedClockTicks)Persist(State);FlushFog();}

        private const string DebugFreeShipFlag="MES-Conquest.debug-free-ships.txt";
        private bool OfflineShipDebugAllowed
        {
            get
            {
                var m=MyAPIGateway.Multiplayer;
                return m!=null&&m.IsServer&&!m.MultiplayerActive&&MyAPIGateway.Session!=null&&
                    MyAPIGateway.Session.Player!=null&&MyAPIGateway.Utilities!=null;
            }
        }
        internal bool DebugFreeShipOrders
        {get{return OfflineShipDebugAllowed&&MyAPIGateway.Utilities.FileExistsInGlobalStorage(DebugFreeShipFlag);}}

        private void DebugShipsChat(string[] args)
        {
            if(!OfflineShipDebugAllowed){say("Free ship debugging is available to the offline host only.");return;}
            string mode=args.Length==3?args[2].ToLowerInvariant():"status";
            try
            {
                if(mode=="on")
                {
                    using(var file=MyAPIGateway.Utilities.WriteFileInGlobalStorage(DebugFreeShipFlag))
                        file.WriteLine("Local offline ship-order debug mode");
                }
                else if(mode=="off"&&DebugFreeShipOrders)
                    MyAPIGateway.Utilities.DeleteFileInGlobalStorage(DebugFreeShipFlag);
                else if(mode!="off"&&mode!="status")
                {say("Use /cq debugships on | off | status.");return;}
                say("Free ship orders: "+(DebugFreeShipOrders?"ON":"OFF")+".");
            }
            catch(Exception e){log("GALAXY DEBUG SHIPS "+e.Message);say("Could not change the local free-ship setting.");}
        }

        public void RequestMap(){openRequested=true;}
        internal void Chat(string[] args)
        {
            string cmd=args.Length>1?args[1].ToLowerInvariant():"map";
            if(cmd=="map"||cmd=="live"||cmd=="system"){RequestMap();return;}
            if(cmd=="debugships"){DebugShipsChat(args);return;}
            if(cmd=="help")
            {
                say("Map: /cq | /cq me | /cq sector | /cq walls | /cq border");
                say("Sites: /cq build TYPE | /cq upgrade SITE-ID | /cq recruit SITE-ID [ROLE] | /cq field SITE-ID");
                say("Orders: /cq scout | /cq escort ESCORT-ID SCOUT-ID | /cq intercept DRONE-ID SECTOR");
                say("Support: /cq airpatrol AIRCRAFT-ID SECTOR | /cq watchsector TEAM-ID SECTOR | /cq recovery MULE-ID");
                say("Space: Pick a ship at a launch complex or use /cq voyage list. Diplomacy: /cq diplomacy TAG | /cq ceasefire TAG status.");
                return;
            }
            if(cmd=="status"||cmd=="diag")
            {
                var s=State;
                say(s==null?Status+" | "+Surveyed+" sites surveyed":Status+" | System turn "+s.Turn+" | "+s.Factions.Count+" factions, "+s.Worlds.Count+" worlds | "+PlayerEnemies+" hostile to you");
                return;
            }
            if(cmd=="walls")
            {
                if(bordersFailed){say("Border display unavailable until the world is reloaded.");return;}
                surfaceBorders.Enabled=!surfaceBorders.Enabled;
                if(!surfaceBorders.Enabled)surfaceBorders.Clear();
                say("Border walls "+(surfaceBorders.Enabled?"enabled":"disabled"));return;
            }
            if(cmd=="border")
            {
                try
                {
                    var view=MyAPIGateway.Session.Camera;
                    Vector3D point;string world;
                    if(view==null||bordersFailed||!surfaceBorders.Nearest(view.Position,out point,out world))
                    {say("No claimed border on the nearby planet. Move closer to its surface.");return;}
                    mark("CQ Nearest border / "+world,"MES-Conquest galaxy border",point);
                }
                catch(Exception e){log("GALAXY BORDER GPS FAILED "+e);say("No border GPS available at this location.");}
                return;
            }
            if(cmd=="spawns"){say(spawnStatus());return;}
            if(cmd=="market")
            {
                if(State==null){say(Status);return;}
                var position=MyAPIGateway.Session.Player.GetPosition();GalaxyMarket choice=null;double best=double.MaxValue;
                long match=0;
                if(args.Length>2)
                {
                    var faction=MyAPIGateway.Session.Factions.TryGetFactionByTag(args[2].ToUpperInvariant());
                    if(faction==null){say("No faction with this tag.");return;}match=faction.FactionId;
                }
                foreach(var site in State.Markets)
                {
                    if(match!=0&&site.Faction!=match)continue;
                    double d=Vector3D.DistanceSquared(position,site.Position);
                    if(d<best){best=d;choice=site;}
                }
                if(choice==null){say("No native trade stations in the catalogue.");return;}
                MarketWaypoint(choice);return;
            }
            if(cmd=="build")
            {
                var session=MyAPIGateway.Session;
                if(State==null||draft!=null||session==null||session.Player==null||MyAPIGateway.Multiplayer!=null&&!MyAPIGateway.Multiplayer.IsServer)
                {say("Facility orders require the active campaign host.");return;}
                var def=args.Length==3?Array.Find(AssetCatalogue.Entries,x=>GalaxyFacilityBalance.Managed(x.Kind)&&x.Symbol.Equals(args[2],StringComparison.OrdinalIgnoreCase)):null;
                if(def==null||def.Kind==InstallationKind.FrontierFort){say("Stand in your sector. Use /cq build M|R|I|T|B|BR|L|IC|SC|CR|VF|DF|SO|RG|SP|Y|OP.");return;}
                var faction=session.Factions.TryGetPlayerFaction(session.Player.IdentityId);
                int owner=faction==null?-1:GalaxyFronts.Slot(State,faction.FactionId);
                if(owner<0||!State.Factions[owner].Player||State.Winner>=0){say("You need an active player faction.");return;}
                var world=GalaxyCampaignRules.Find(State,PreferredBody);
                if(world==null){say("No planet here.");return;}
                var offset=session.Player.GetPosition()-world.Centre;
                if(Math.Abs(offset.Length()-world.Radius)>world.Radius*.14){say("You must be on the surface.");return;}
                int cell=TerritorialControl.Region(Vector3D.Normalize(offset));
                var copy=GalaxyCampaignRules.Copy(State);
                string failure=GalaxyOperations.PlayerBuild(copy,GalaxyCampaignRules.Find(copy,world.Id),owner,cell,def.Kind,
                    def.Kind==InstallationKind.OrbitalPort&&GalaxyPhysicalAssets.ColonyLanderAvailable());
                if(failure!=null){say(failure);return;}
                GalaxyCampaignRules.Validate(copy);Persist(copy);State=copy;
                say(def.Kind==InstallationKind.Mine?"Ore survey requested in sector "+(cell+1)+". Construction waits for real ore.":
                    def.Name+" ordered for sector "+(cell+1)+". Check the map for construction progress.");return;
            }
            if(cmd=="upgrade")
            {
                long id=0;var session=MyAPIGateway.Session;
                bool headquarters=args.Length==3&&args[2].Equals("hq",StringComparison.OrdinalIgnoreCase);
                if(!headquarters&&(args.Length!=3||!long.TryParse(args[2],out id))){say("Use /cq upgrade SITE-ID or /cq upgrade hq.");return;}
                if(headquarters)id=0;
                if(State==null||draft!=null||session==null||session.Player==null||MyAPIGateway.Multiplayer!=null&&!MyAPIGateway.Multiplayer.IsServer)
                {say("Facility orders require the active campaign host.");return;}
                var faction=session.Factions.TryGetPlayerFaction(session.Player.IdentityId);
                int owner=faction==null?-1:GalaxyFronts.Slot(State,faction.FactionId);
                if(headquarters)
                {
                    say("Player HQ tiers come from your Core station. Open Conquest > Faction to see what to build next.");return;
                }
                var site=State.Operations.Find(x=>x.Id==id&&x.Owner==owner&&GalaxyOperations.Facility(x));
                if(site==null||owner<0||!State.Factions[owner].Player){say("That site is not owned by your faction.");return;}
                var copy=GalaxyCampaignRules.Copy(State);
                var target=copy.Operations.Find(x=>x.Id==id);
                var world=GalaxyCampaignRules.Find(copy,target.World);
                if(copy.Winner>=0||!GalaxyFacilityBalance.TryUpgrade(copy,world,target))
                {say("Upgrade unavailable: check site condition, level, treasury and a connected component stockpile.");return;}
                GalaxyCampaignRules.Validate(copy);Persist(copy);State=copy;
                say(GalaxyOperations.Name(target)+" upgrade ordered. Ready in "+(target.UpgradeReady-copy.Turn)+" rounds.");
                return;
            }
            if(cmd=="recruit"){RecruitmentChat(args);return;}
            if(cmd=="voyage"){VoyageChat(args);return;}
            if(cmd=="escort"){EscortChat(args);return;}
            if(cmd=="intercept"){InterceptChat(args);return;}
            if(cmd=="airpatrol"){AirPatrolChat(args);return;}
            if(cmd=="watchsector"){DetachmentChat(args);return;}
            if(cmd=="recovery"){RecoveryChat(args);return;}
            if(cmd=="diplomacy"){DiplomacyOrders(args);return;}
            if(cmd=="ceasefire"){CeasefireOrders(args);return;}
            if(cmd=="native-launch")
            {
                if(!CanAdmin||State==null||draft!=null){say("Native NPC launch controls require the active campaign admin.");return;}
                bool on=args.Length==3&&args[2].Equals("on",StringComparison.OrdinalIgnoreCase);
                bool off=args.Length==3&&args[2].Equals("off",StringComparison.OrdinalIgnoreCase);
                if(!on&&!off){say("Experimental native climb is "+(State.NativeNpcLaunch?"on":"off")+". Use /cq native-launch on|off.");return;}
                var updated=GalaxyCampaignRules.Copy(State);updated.NativeNpcLaunch=on;CommitRecon(updated);
                say(on?"Experimental native NPC climbs enabled. Unobserved travel remains strategic.":
                    "New native NPC climbs disabled. Existing staged ships keep their physical state.");
                return;
            }
            if(cmd=="scout"){ScoutChat(args);return;}
            if(cmd=="field")
            {
                long id;if(State==null||args.Length!=3||!long.TryParse(args[2],out id)){say("Use /cq field SITE-ID from the map.");return;}
                var op=State.Operations.Find(x=>x.Id==id);
                if(op!=null&&op.Owner==ReconOwner()&&GalaxyExpeditions.HoldsCargo(State,id))
                {say("Asset #"+id+" is aboard an active expedition.");return;}
                if(op==null||op.Kind==GalaxyOperations.Scout&&!CanSeeScout(op)&&!CanAdmin){say("No visible field asset with that ID.");return;}
                say(GalaxyOperations.Name(op)+" #"+op.Id+" | "+GalaxyOperations.Status(op,State.Turn)+" | "+physicalAssets.Status(op,State.Turn));return;
            }
            if(cmd=="core"){say(CoreStatusText);return;}
            if(cmd=="me"){if(screen!=null&&screen.IsOpen)screen.FindMe();else{openRequested=true;locateRequested=true;}return;}
            if(cmd=="commission")
            {
                var response=State==null||draft!=null?"Wait for the campaign survey to finish.":cores.Activate(MyAPIGateway.Session.Player.IdentityId);
                say(response??"Conquest Core registered. Check the map.");return;
            }
            if(cmd=="sector")
            {
                if(State==null){say(Status);return;}
                var position=MyAPIGateway.Session.Player.GetPosition();
                var w=GalaxyCampaignRules.Find(State,PreferredBody);
                if(w==null){say("No planet here.");return;}
                int cell=TerritorialControl.Region(Vector3D.Normalize(position-w.Centre));int slot=w.Control[cell];
                say(w.Name+" sector "+(cell+1)+" | "+(slot<0?"Unclaimed":State.Factions[slot].Name));return;
            }
            if(cmd=="population")
            {
                if(State==null){say(Status);return;}
                var results=new List<string>();
                foreach(var w in State.Worlds)results.Add(w.Name+" "+GalaxyOpeningPopulation.Count(w)+"/"+GalaxyOpeningPopulation.Target(w));
                say("Factions per world | "+string.Join(" | ",results));return;
            }
            if(cmd=="hq")
            {
                if(State==null){say("Opening headquarters are still being surveyed.");return;}
                if(args.Length<3){say("Use /cq hq TAG [world].");return;}
                int owner=State.Factions.FindIndex(f=>string.Equals(f.Tag,args[2],StringComparison.OrdinalIgnoreCase));
                if(owner<0){say("No campaign faction with that tag.");return;}
                string filter=args.Length>3?string.Join(" ",args,3,args.Length-3):"";
                GalaxyHeadquarters chosen=null;double distance=double.MaxValue;
                var observer=MyAPIGateway.Session.Player.GetPosition();
                foreach(var h in State.Sites)
                {
                    if(h.Owner!=owner)continue;var w=GalaxyCampaignRules.Find(State,h.World);
                    if(w==null||FindSurface(h.World)==null||filter.Length>0&&!string.Equals(filter,w.Name,StringComparison.OrdinalIgnoreCase)||
                        owner!=ReconOwner()&&!SurfaceIntel(w.Id).IsLive(streamer.Position(h)-w.Centre))continue;
                    double d=Vector3D.DistanceSquared(observer,h.Position);
                    if(d<distance){chosen=h;distance=d;}
                }
                if(chosen==null){say("No HQ for that faction is currently visible on a matching world.");return;}
                Waypoint(chosen);return;
            }
            say("Use /cq for the System Map, or /cq hq TAG [world] for a surveyed site.");
        }

        public void Update(Vector3D player,long identity)
        {
            PlayerPosition=player;frame++;
            if(!failed)
            {
                try
                {
                    if(frame>=discovery)
                    {
                        discovery=frame+DiscoveryPeriod;
                        Refresh(player);
                        if(draft==null&&frame>=180&&universe.Bodies.Count>0)Prepare(identity);
                        if(draft==null&&State!=null){UpdateAtmosphericWings();ApplyPlayerOpening(identity);}
                    }
                    if(draft!=null)Survey(identity);
                    if(draft==null&&State!=null&&(frame==301||frame%900==0))RefreshMarkets();
                    if(frame%6==0&&!physicalAssetsFailed)physicalAssets.TickScoutDrops();
                    placements.Start();
                    if(State!=null&&draft==null&&frame%6==0)placements.Check();
                    if(draft==null&&State!=null&&frame%60==0)
                    {
                        var session=MyAPIGateway.Session;
                        var view=session.IsCameraUserControlledSpectator&&session.Camera!=null?session.Camera.Position:player;
                        if(!streamingFailed)try{streamer.Tick(State,view,player);}
                        catch(Exception e){streamingFailed=true;log("GALAXY SITE STREAM FAILED "+e);say("Conquest site streaming stopped; see game log.");}
                        if(State.Operations.Exists(x=>GalaxyProduction.PlayerOrderCanFinish(State,x))||
                            State.Expeditions.Exists(x=>GalaxyExpeditions.PlayerOrderCanFinish(State,x)))
                        {
                            var copy=GalaxyCampaignRules.Copy(State);
                            GalaxyProduction.CompletePlayerOrders(copy);
                            GalaxyExpeditions.CompletePlayerOrders(copy);
                            CommitRecon(copy);
                        }
                        if(!physicalAssetsFailed)try{physicalAssets.Tick(State,view,player,elapsedClockTicks/(double)AutoPeriod);}
                        catch(Exception e){physicalAssetsFailed=true;physicalAssets.StopScoutDrops();log("GALAXY ASSET STREAM FAILED "+e);say("Conquest field asset streaming stopped; see game log.");}
                        if(!physicalAssetsFailed&&frame%300==0&&frame>=nextFixedSiteGpsAttempt)
                        {
                            try{SyncFixedSiteGps();}
                            catch(Exception e)
                            {
                                nextFixedSiteGpsAttempt=frame+1800;
                                log("GALAXY GPS REFRESH DEFERRED "+e);
                            }
                        }
                        if(!npcCarrierFailed)try
                        {
                            physicalAssets.TickNpcLaunchStages(State,view,player);
                            RecordCompletedNpcLaunch();
                            physicalAssets.TickNpcCarriers(State,view,player,elapsedClockTicks/(double)AutoPeriod);
                        }
                        catch(Exception e){npcCarrierFailed=true;log("GALAXY NPC CARRIER STREAM FAILED "+e);}
                    }
                    // Construction and power are live events, not campaign turns.
                    if(draft==null&&State!=null&&frame%60==0)cores.Scan(State,player,identity);
                    if(draft==null&&State!=null&&frame%180==0)
                        try{RefreshPlayerHq();}
                        catch(Exception e){log("GALAXY PLAYER HQ SURVEY DEFERRED "+e.Message);}
                    if(draft==null&&State!=null&&frame%120==0)
                        try{UpdateSurfaceIntel();}catch(Exception e){if(frame%1800==0)log("GALAXY INTEL refresh deferred: "+e.Message);}
                    if(draft==null&&State!=null&&frame%1800==0)FlushFog();
                    if(draft==null&&State!=null&&State.AutoAdvance&&State.Winner<0&&++elapsedClockTicks>=AutoPeriod)CommitTurn();
                }
                catch(Exception e){Fail("Conquest initialization or advance failed; see game log.",e);}
            }
            var camera=MyAPIGateway.Session.Camera;
            if(!failed&&!bordersFailed&&surfaceBorders.Enabled&&camera!=null&&frame%3==0)
            {
                try
                {
                    if(frame%30==0)surfaceBorders.Refresh(camera.Position);
                    surfaceBorders.Update(camera.Position);
                }
                catch(Exception e){bordersFailed=true;surfaceBorders.Clear();log("GALAXY BORDER UPDATE FAILED "+e);}
            }
            if(openRequested&&MyAPIGateway.Gui!=null&&!MyAPIGateway.Gui.ChatEntryVisible&&!MyAPIGateway.Gui.IsCursorVisible)
            {
                openRequested=false;
                try{if(screen==null)screen=new GalaxyCampaignScreen(this);if(!screen.IsOpen)screen.Open();if(locateRequested){locateRequested=false;screen.FindMe();}}
                catch(Exception e){log("GALAXY MAP FAILED "+e);say("The system map could not open; see game log.");}
            }
        }

        internal void DrawBorders()
        {
            var session=MyAPIGateway.Session;
            if(failed||bordersFailed||session==null||session.Camera==null||screen!=null&&screen.IsOpen)return;
            try{surfaceBorders.Draw(session.Camera,MyAPIGateway.Gui!=null&&!MyAPIGateway.Gui.IsCursorVisible);}
            catch(Exception e){bordersFailed=true;surfaceBorders.Clear();log("GALAXY BORDER DRAW FAILED "+e);}
        }

        private void Refresh(Vector3D player)
        {
            universe.Refresh();surfaces.Clear();
            double closest=double.MaxValue;
            foreach(var b in universe.Bodies)
            {
                if(!(b.Radius>0)||b.Id==0)continue;
                double surface=Math.Abs(Vector3D.Distance(player,b.Centre)-b.Radius);
                if(surface<closest){closest=surface;PreferredBody=b.Id;}
            }
        }

        private void Prepare(long identity)
        {
            factions.Refresh(identity);
            var registered=new Dictionary<string,SystemCampaign.Actor>(StringComparer.OrdinalIgnoreCase);
            factions.AddSystemActors(registered);
            if(State==null&&registered.Count==0)return;
            if(factions.EnsureConquestFactions(attemptedCharters,log))return;
            var state=State==null?new GalaxyCampaignSave{Seed=DateTime.UtcNow.Ticks,PlayEnabled=true,SpawnPolicyMigrated=true}:GalaxyCampaignRules.Copy(State);
            int before=state.Factions.Count;
            foreach(var actor in GalaxyCampaignRules.Roster(new List<SystemCampaign.Actor>(registered.Values),state.Seed))
                if(!state.Factions.Exists(f=>f.NativeId==actor.NativeId&&actor.NativeId!=0||
                    string.Equals(f.Tag,actor.Tag,StringComparison.OrdinalIgnoreCase)))state.Factions.Add(actor);
            bool changed=before!=state.Factions.Count;
            startWorlds.Clear();
            foreach(var b in universe.Bodies)
            {
                if(b.Id==0||!(b.Radius>0))continue;
                var w=GalaxyCampaignRules.Find(state,b.Id);
                if(w==null){w=GalaxyCampaignRules.MakeWorld(b.Id,b.Name,b.Centre,b.Radius);state.Worlds.Add(w);changed=true;}
                startWorlds.Add(w);
            }
            if(startWorlds.Count==0)return;
            if(State==null||changed)foreach(var site in GalaxyMarketCatalog.ReadNative(true))GalaxyMarketCatalog.Merge(state,site);
            bool uncovered=false,population=false;
            foreach(var world in startWorlds)
            {
                if(!deferredWorlds.Contains(world.Id)&&!state.Sites.Exists(h=>h.World==world.Id))uncovered=true;
                if(!world.OpeningPopulationSeeded)population=true;
            }
            if(!changed&&!uncovered&&!population&&state.RegionalOpeningPlanned)return;
            startWorlds.Sort((a,b)=>
            {
                int n=GalaxyCampaignRules.RandomKey(state.Seed,a.Id,17).CompareTo(GalaxyCampaignRules.RandomKey(state.Seed,b.Id,17));
                return n!=0?n:a.Id.CompareTo(b.Id);
            });
            GalaxyOpeningPower.Assign(state,before);
            draft=state;preservedCount=before;regionalQueued=false;jobs.Clear();
            for(int i=before;i<state.Factions.Count;i++)jobs.Enqueue(new SurveyJob{Owner=i,Primary=true});
            Status=State==null?"Surveying opening headquarters":"Surveying regional headquarters";
            log("GALAXY HQ PLANNING worlds="+state.Worlds.Count+" factions="+state.Factions.Count+
                " preserved="+before+" seeded="+state.RegionalOpeningPlanned);
        }

        private void QueueRegional()
        {
            foreach(var world in startWorlds)
            {
                bool empty=!draft.Sites.Exists(s=>s.World==world.Id);
                if(deferredWorlds.Contains(world.Id)||!empty&&(draft.RegionalOpeningPlanned||world.Radius<23500))continue;
                int chosen=-1,count=int.MaxValue;uint rank=0;
                for(int i=0;i<draft.Factions.Count;i++)
                {
                    var f=draft.Factions[i];if(f.Home==0||f.Player||f.Defeated)continue;
                    int sites=0;bool onWorld=false;
                    foreach(var h in draft.Sites)if(h.Owner==i){sites++;if(h.World==world.Id)onWorld=true;}
                    if(onWorld)sites+=3;
                    uint r=GalaxyCampaignRules.RandomKey(draft.Seed,world.Id,i,307);
                    if(sites<count||sites==count&&r>rank){chosen=i;count=sites;rank=r;}
                }
                if(chosen>=0)jobs.Enqueue(new SurveyJob{Owner=chosen,World=world.Id});
                else deferredWorlds.Add(world.Id);
            }
            regionalQueued=true;
        }

        internal EarthPlanet Surface(long id){return FindSurface(id);}
        private EarthPlanet FindSurface(long id)
        {
            EarthPlanet planet;
            if(surfaces.TryGetValue(id,out planet))return planet;
            foreach(var body in universe.Bodies)
                if(body.Id==id&&body.Entity!=null&&!body.Entity.MarkedForClose)
                {planet=new EarthPlanet(body.Entity);surfaces[id]=planet;return planet;}
            return null;
        }

        private void Survey(long identity)
        {
            for(int budget=0;budget<SurveyBudget;budget++)
            {
                if(jobs.Count==0)
                {
                    if(!regionalQueued){QueueRegional();continue;}
                    bool first=State==null;
                    draft.RegionalOpeningPlanned=true;
                    GalaxyOpeningPopulation.Seed(draft,startWorlds);
                    GalaxyOpeningPopulation.SeedEntrants(draft,startWorlds,preservedCount);
                    GalaxyProcurement.Authorize(draft,false);
                    GalaxyGroundControl.Initialize(draft);
                    if(first)GalaxyGroundControl.FoundingOutposts(draft);
                    GalaxyFronts.Relays(draft);
                    GalaxyCampaignRules.Establish(draft,preservedCount);
                    GalaxyOperations.Initialize(draft);
                    Persist(draft);State=draft;draft=null;Status="Live";
                    factions.Refresh(identity);ApplyPlayerOpening(identity,preservedCount);
                    foreach(var world in startWorlds)log("GALAXY POPULATION "+world.Name+" factions="+
                        GalaxyOpeningPopulation.Count(world)+" target="+GalaxyOpeningPopulation.Target(world)+
                        " HQ-gap="+GalaxyCampaignRules.HeadquartersGap(world).ToString("F0",CultureInfo.InvariantCulture));
                    log("GALAXY "+(first?"LIVE":"HQ NETWORK UPDATED")+" turn="+State.Turn+" factions="+State.Factions.Count+
                        " worlds="+State.Worlds.Count+" HQs="+State.Sites.Count+" seed="+State.Seed);
                    if(first)
                        MyAPIGateway.Utilities.ShowNotification("CONQUEST LIVE | "+State.Factions.Count+" factions | /cq for System Map",8000,"Green");
                    return;
                }
                var job=jobs.Peek();
                int attempt=job.Attempt++;
                if(attempt>=SurveyLimit)
                {
                    jobs.Dequeue();
                    if(job.World!=0)deferredWorlds.Add(job.World);
                    log("GALAXY HQ deferred "+draft.Factions[job.Owner].Tag+" world="+job.World+" | no surveyed site meeting local HQ clearance");
                    continue;
                }
                var w=job.World==0?PreferredStart(startWorlds,job.Owner,attempt*2,startWorlds.Count):
                    GalaxyCampaignRules.Find(draft,job.World);
                if(!GalaxyOpeningPopulation.SurveyCandidate(draft,w,job.Owner))
                {if(job.World==0)job.Attempt=Math.Min(SurveyLimit,((attempt/16)+1)*16);continue;}
                var planet=FindSurface(w.Id);
                if(planet==null)continue;
                var dir=Direction(draft.Seed^w.Id,job.Owner,attempt);
                int cell=TerritorialControl.Region(dir);
                if(w.Control[cell]>=0&&w.Control[cell]!=job.Owner||
                    !GalaxyCampaignRules.Separated(draft,w,w.Centre+dir*w.Radius)||
                    GalaxyMarketCatalog.Overlaps(draft,w.Centre+dir*w.Radius,1200))continue;
                Vector3D position;
                double half=attempt<256?52:32;
                try{if(!SurfaceSiteSurvey.Fit(dir,planet.Radius,planet.Surface,half,half,out position))continue;}
                catch(InvalidOperationException){continue;}
                if(!GalaxyMarketCatalog.Overlaps(draft,position,1000)&&GalaxyCampaignRules.Place(draft,job.Owner,w,cell,position,job.Primary))
                {
                    jobs.Dequeue();
                    log("GALAXY HQ "+draft.Factions[job.Owner].Tag+" "+w.Name+" sector="+(cell+1)+" "+(job.Primary?"primary":"regional"));
                }
            }
        }

        private void ApplyPlayerOpening(long identity,int preserved=-1)
        {
            if(identity==0)return;
            int first=0;
            if(State.OpeningPlayerIdentity==identity)
            {
                first=State.OpeningPlayerRoster==0?(preserved<0?State.Factions.Count:preserved):State.OpeningPlayerRoster;
                if(first>=State.Factions.Count)return;
            }
            var roster=State.Factions;
            int present=0;
            foreach(var f in roster)if(PlayerRelation(f)!=Relation.Missing)present++;
            if(present==0)return;
            var chosen=GalaxyOpeningDiplomacy.PlayerTargets(State,PreferredBody,factions.PlayerRelation,factions.PlayerReputation,first);
            var added=new List<string>();
            foreach(int i in chosen)
            {
                var faction=roster[i];
                try
                {
                    if(factions.SeedPlayerHostility(faction,identity))added.Add(faction.Tag);
                    else log("GALAXY OPENING RELATION NOT CHANGED "+faction.Tag);
                }
                catch(Exception e){log("GALAXY OPENING RELATION FAILED "+faction.Tag+" "+e.Message);}
            }
            factions.Refresh(identity);
            var next=GalaxyCampaignRules.Copy(State);
            next.OpeningPlayerIdentity=identity;next.OpeningPlayerRoster=roster.Count;
            Persist(next);State=next;
            log("GALAXY DIPLOMACY hostile-to-player="+PlayerEnemies+"/"+present+" newly-hostile="+string.Join(",",added));
        }

        internal static GalaxyWorld PreferredStart(List<GalaxyWorld> worlds,int slot,int attempt,int preferred)
        {
            int span=attempt<256?preferred:worlds.Count;
            return worlds[(slot+attempt/32)%span];
        }

        internal static Vector3D Direction(long seed,int slot,int attempt)
        {
            double u=(GalaxyCampaignRules.RandomKey(seed,slot,attempt,11)+.5)/4294967296.0;
            double y=1-2*(GalaxyCampaignRules.RandomKey(seed,slot,attempt,19)+.5)/4294967296.0;
            double v=(Math.PI*.5-Math.Asin(y))/Math.PI;
            return PlanetMapProjection.Direction(u,v);
        }

        private void CommitTurn()
        {
            if(failed||State==null||draft!=null||State.Winner>=0)return;
            SynchronizePlayerRelations();
            var next=GalaxyCampaignRules.Advance(State,HoldsObjective,(world,cell,slot)=>streamer.Near(world,cell),physicalAssets.IsMaterialized,log,physicalAssets.NpcVoyageObserved);
            GalaxyCampaignRules.Validate(next);
            foreach(var w in next.Worlds)
            {
                var old=GalaxyCampaignRules.Find(State,w.Id);
                for(int i=0;i<w.Control.Length;i++)
                if(w.Control[i]!=old.Control[i])
                {
                    RecordSurfaceChange(next,w,i);
                    if(old.Control[i]<0)continue;
                    if(w.Control[i]<0)
                    {
                        log("GALAXY CONTROL LOST "+w.Name+" sector="+(i+1)+" former="+State.Factions[old.Control[i]].Tag);
                        if(State.Factions[old.Control[i]].Player)say(w.Name+" sector "+(i+1)+" is now unclaimed.");
                        continue;
                    }
                    log("GALAXY CAPTURE "+w.Name+" sector="+(i+1)+" owner="+next.Factions[w.Control[i]].Tag);
                    if(next.Factions[w.Control[i]].Player||State.Factions[old.Control[i]].Player)
                        say(w.Name+" sector "+(i+1)+" captured by "+next.Factions[w.Control[i]].Name+".");
                }
            }
            if(next.Winner>=0)say("Conquest campaign complete: "+next.Factions[next.Winner].Name+" controls the system.");
            elapsedClockTicks=0;Persist(next);State=next;
            int claims=0;foreach(var w in next.Worlds)foreach(int c in w.Control)if(c>=0)claims++;
            log("GALAXY TURN "+next.Turn+" claimed="+claims+" factions="+next.Factions.Count+" operations="+next.Operations.Count);
        }

        private void RefreshMarkets()
        {
            var next=GalaxyCampaignRules.Copy(State);bool changed=false;int before=next.Markets.Count;
            foreach(var site in GalaxyMarketCatalog.ReadNative(true))changed=GalaxyMarketCatalog.Merge(next,site)||changed;
            if(!changed)return;
            GalaxyCampaignRules.Validate(next);
            Persist(next);State=next;
            if(before!=next.Markets.Count)log("GALAXY MARKET registered "+next.Markets.Count+" native trade locations");
        }

        internal bool MarketWaypoint(GalaxyMarket market)
        {
            return mark(market.Name+" / Trade","MES-Conquest native market "+market.Id,market.Position);
        }

        internal bool Waypoint(GalaxyHeadquarters h)
        {
            if(State==null)return false;
            var world=GalaxyCampaignRules.Find(State,h.World);
            if(world==null||h.Owner!=ReconOwner()&&!SurfaceIntel(h.World).IsLive(streamer.Position(h)-world.Centre))return false;
            return mark(State.Factions[h.Owner].Tag+" HQ / "+world.Name,
                "MES-Conquest galaxy objective "+h.World+"/"+h.Cell,streamer.Position(h));
        }

        internal Vector3D PhysicalDirection(GalaxyOperation a,GalaxyWorld world,int turn)
        {return physicalAssets.Direction(a,world,turn,elapsedClockTicks/(double)AutoPeriod);}

        internal string PhysicalStatus(GalaxyOperation a,int turn)
        {return physicalAssets.Status(a,turn);}

        internal bool OperationWaypoint(GalaxyOperation op)
        {
            if(State==null||op.OrePending||op.Ready>State.Turn||GalaxyExpeditions.HoldsCargo(State,op.Id)||!CanObserveAsset(op))return false;
            var world=GalaxyCampaignRules.Find(State,op.World);var surface=FindSurface(op.World);
            if(world==null||surface==null)return false;
            if(GalaxyOperations.Facility(op))
            {
                Vector3D confirmed;
                if(physicalAssets.TryFixedPosition(op.Id,out confirmed))
                    return mark(OperationName(op),OperationGpsKey(op.Id),confirmed);
                if(!GalaxyPhysicalAssets.Eligible(State,op)||physicalAssetsFailed)
                {say("This site is not available for a physical GPS.");return false;}
                if(fixedSiteGps.Add(op.Id))say("Confirming the outpost footprint. GPS will appear after the grid is verified.");
                else say("Still checking for a viable site. No GPS has been placed yet.");
                return false;
            }
            if(GalaxyOrbitalGuard.OrbitalCraft(op)||GalaxyRecovery.Is(op))
            {
                Vector3D actual;
                if(op.Owner==ReconOwner()&&physicalAssets.TryOrbitalEscortPosition(op,out actual))
                    return mark(OperationName(op),OperationGpsKey(op.Id),actual);
                say("Visit the facility to see the physical ship. No unverified GPS was placed.");return false;
            }
            if(GalaxyOperations.FixedDetachment(op))
            {
                Vector3D confirmed;
                if(physicalAssets.TryFixedPosition(op.Id,out confirmed))
                    return mark(OperationName(op),OperationGpsKey(op.Id),confirmed);
                say("This detachment has no confirmed site yet. Visit its sector to deploy it.");return false;
            }
            Vector3D live;
            if(physicalAssets.TryLiveOperationPosition(op.Id,out live))
                return mark(OperationName(op),OperationGpsKey(op.Id),live);
            var position=surface.ProjectSurface(world.Centre+PhysicalDirection(op,world,State.Turn)*world.Radius);
            return mark(OperationName(op)+" / estimated contact",OperationGpsKey(op.Id),position);
        }

        private string OperationName(GalaxyOperation op)
        {return State.Factions[op.Owner].Tag+" "+GalaxyOperations.Name(op)+" #"+op.Id;}

        private string OperationGpsKey(long id)
        {return "Conquest operation "+State.Seed+"/"+id;}

        internal void RecordProductionPower(long id,bool powered)
        {
            if(State==null||draft!=null)return;
            var copy=GalaxyCampaignRules.Copy(State);
            var site=copy.Operations.Find(x=>x.Id==id&&GalaxyOperations.Facility(x));
            if(site==null||site.NativeProductionPowerOff!=powered)return;
            site.NativeProductionPowerOff=!powered;CommitRecon(copy);
            log("GALAXY PRODUCTION site #"+id+(powered?" power restored":" native grid unpowered; queue paused"));
        }

        internal bool WantsUserSiteGps(long id){return fixedSiteGps.Contains(id);}
        internal bool WantsFixedSiteSurvey(long id)
        {return fixedSiteGps.Contains(id)||GalaxyExpeditions.AwaitingFoundation(State,id);}

        private bool npcCarrierFailed;
        internal bool TryNpcVoyagePosition(long voyage,out Vector3D point)
        {return physicalAssets.TryNpcVoyagePosition(voyage,out point);}

        private void RecordCompletedNpcLaunch()
        {
            foreach(var route in State.Expeditions)
            {
                Vector3D position;
                if(!GalaxyExpeditions.AwaitingNpcLaunch(route)||!physicalAssets.TryNpcLaunchProof(route.Id,out position))continue;
                var copy=GalaxyCampaignRules.Copy(State);
                if(!GalaxyExpeditions.ConfirmNpcDeparture(copy,route.Id))continue;
                CommitRecon(copy);
                log("GALAXY EXPEDITION "+route.Id+" completed a native launch climb at "+position);
                return;
            }
        }

        internal void RecordNpcCruiseLoss(long voyage)
        {
            if(State==null||draft!=null)return;
            var copy=GalaxyCampaignRules.Copy(State);
            if(!GalaxyExpeditions.RecordNpcCruiseLoss(copy,voyage))return;
            CommitRecon(copy);
            log("GALAXY EXPEDITION "+voyage+" lost its materialized NPC carrier");
        }

        internal void ReportUnsuitableNpcFoundation(long operation)
        {
            if(State==null||draft!=null)return;
            var copy=GalaxyCampaignRules.Copy(State);
            if(!GalaxyExpeditions.CancelUnsuitableFoundation(copy,operation))return;
            CommitRecon(copy);
            log("GALAXY EXPEDITION foundation #"+operation+" exhausted its local native footprint survey; no territory granted");
        }

        internal bool ConfirmNpcLanding(long operation,Vector3D point)
        {
            if(!GalaxyExpeditions.AwaitingFoundation(State,operation))return false;
            var copy=GalaxyCampaignRules.Copy(State);
            if(!GalaxyExpeditions.ConfirmFoundation(copy,operation,point))return false;
            CommitRecon(copy);
            var site=copy.Operations.Find(x=>x.Id==operation);
            log("GALAXY EXPEDITION "+copy.Factions[site.Owner].Tag+" established physical outpost #"+site.Id+" on "+site.World);
            return true;
        }

        private void SyncFixedSiteGps()
        {
            var session=MyAPIGateway.Session;
            if(session==null||session.Player==null||session.GPS==null)return;
            string prefix="Conquest operation "+State.Seed+"/";
            long identity=session.Player.IdentityId;
            // Native GetGpsList may reuse its result list on nested queries.
            // Refresh and removal below must never mutate our enumeration.
            var snapshot=new List<IMyGps>();
            session.GPS.GetGpsList(identity,snapshot);
            foreach(var gps in snapshot)
            {
                long id;
                if(gps.Description==null||!gps.Description.StartsWith(prefix,StringComparison.Ordinal)||
                    !long.TryParse(gps.Description.Substring(prefix.Length),out id))continue;
                var op=State.Operations.Find(x=>x.Id==id);
                if(op==null)
                {
                    // This marker was generated for this campaign, not entered by the player.
                    session.GPS.RemoveGps(identity,gps.Hash);
                    continue;
                }
                if(GalaxyExpeditions.HoldsCargo(State,id))
                {
                    if(op.Owner==ReconOwner())session.GPS.RemoveGps(identity,gps.Hash);
                    continue;
                }
                Vector3D confirmed;
                if(!GalaxyOperations.Facility(op))
                {
                    if(CanObserveAsset(op)&&
                        physicalAssets.TryLiveOperationPosition(id,out confirmed)&&
                        (Vector3D.DistanceSquared(gps.Coords,confirmed)>.01||gps.Name!=OperationName(op)))
                        refreshMarker(OperationName(op),OperationGpsKey(id),confirmed);
                    continue;
                }
                if(!CanObserveAsset(op))continue; // Leave the last-known waypoint in place.
                if(physicalAssets.TryFixedPosition(id,out confirmed))
                {
                    if(Vector3D.DistanceSquared(gps.Coords,confirmed)>.01)
                        refreshMarker(OperationName(op),OperationGpsKey(id),confirmed);
                }
                else
                {
                    // Only remove outdated generated facility markers, never personal GPS.
                    if(gps.ShowOnHud&&GalaxyPhysicalAssets.Eligible(State,op))fixedSiteGps.Add(id);
                    session.GPS.RemoveGps(identity,gps.Hash);
                }
            }
            fixedSiteGps.RemoveWhere(id=>!State.Operations.Exists(x=>x.Id==id&&GalaxyOperations.Facility(x)&&GalaxyPhysicalAssets.Eligible(State,x)));
            foreach(var op in State.Operations)
            {
                Vector3D confirmed;
                if(fixedSiteGps.Contains(op.Id)&&CanObserveAsset(op)&&physicalAssets.TryFixedPosition(op.Id,out confirmed)&&
                    mark(OperationName(op),OperationGpsKey(op.Id),confirmed))fixedSiteGps.Remove(op.Id);
            }
        }

        // Native voxel storage is not whitelisted for session mods. Preserve
        // commissioned mines, and release unverified orders without treating
        // an unavailable survey as evidence that the sector has no ore.
        internal bool RefundUnsupportedMineSurveys()
        {
            if(State==null||!State.Operations.Exists(x=>x.Kind==(int)InstallationKind.Mine&&x.OrePending))return false;
            var copy=GalaxyCampaignRules.Copy(State);
            int refunded=0;
            for(int i=copy.Operations.Count-1;i>=0;i--)
            {
                var op=copy.Operations[i];
                if(op.Kind!=(int)InstallationKind.Mine||!op.OrePending)continue;
                copy.Factions[op.Owner].Credits+=op.Paid;
                copy.Operations.RemoveAt(i);
                refunded++;
            }
            GalaxyCampaignRules.Validate(copy);Persist(copy);State=copy;
            log("GALAXY MINE SURVEY unavailable; refunded pending orders="+refunded);
            return true;
        }

        internal void SetPhysicalFacilityCondition(long id,bool disabled,bool distress,bool radio)
        {
            if(State==null)return;
            var site=State.Operations.Find(x=>x.Id==id&&GalaxyOperations.Facility(x));
            if(site==null||site.Disabled==disabled&&site.Distress==distress)return;
            var copy=GalaxyCampaignRules.Copy(State);var changed=copy.Operations.Find(x=>x.Id==id);
            changed.Disabled=disabled;changed.Distress=distress;if(!disabled)changed.Standby=false;
            GalaxyOperation guard=null;
            if(distress&&!site.Distress&&radio)
                guard=GalaxyOperations.RequestMineGuard(copy,GalaxyCampaignRules.Find(copy,changed.World),changed,physicalAssets.IsMaterialized);
            GalaxyCampaignRules.Validate(copy);Persist(copy);State=copy;
            if(guard!=null)log("GALAXY ASSET "+guard.Id+" assigned to distress at "+id+" eta turn "+guard.Arrival);
            if(site.Disabled!=disabled)log("GALAXY ASSET "+id+(disabled?" disabled by damage":" restored to service"));
            if(site.Distress!=distress)log("GALAXY ASSET "+id+(distress?(radio?" distress recorded":" local alarm, radio unavailable"):" all clear"));
        }

        internal void RecordPhysicalCasualties(long id,int total)
        {
            if(State==null)return;
            var op=State.Operations.Find(x=>x.Id==id&&x.Kind==GalaxyOperations.Troops);
            if(op==null||total<=op.PhysicalLosses)return;
            var copy=GalaxyCampaignRules.Copy(State);
            var active=copy.Operations.Find(x=>x.Id==id);
            int loss=total-active.PhysicalLosses;active.PhysicalLosses=total;
            active.Strength=Math.Max(0,active.Strength-loss);
            GalaxyCampaignRules.Validate(copy);Persist(copy);State=copy;
            log("GALAXY ASSET "+id+" lost "+loss+" infantry, formation strength "+active.Strength);
        }

        internal void LosePhysicalOperation(long id)
        {
            if(State==null)return;
            var copy=GalaxyCampaignRules.Copy(State);
            int i=copy.Operations.FindIndex(x=>x.Id==id);
            if(i<0)return;
            var op=copy.Operations[i];
            if(op.Kind==(int)InstallationKind.Mine&&!op.DepositLinked)
                GalaxyFacilityBalance.BindDeposit(copy,GalaxyCampaignRules.Find(copy,op.World),op,false);
            copy.Operations.RemoveAt(i);
            if(GalaxyGroundControl.Reconcile(copy))copy.Space=GalaxySpaceControl.Update(copy,false);
            GalaxyCampaignRules.Validate(copy);Persist(copy);State=copy;
            log("GALAXY ASSET "+id+" lost: "+GalaxyOperations.Name(op));
        }

        internal void LosePhysicalHeadquarters(long world,int cell,long nativeOwner)
        {
            if(State==null||!State.GroundRules)return;
            var copy=GalaxyCampaignRules.Copy(State);
            var h=GalaxyFronts.Site(copy,world,cell);
            if(h==null||copy.Factions[h.Owner].NativeId!=nativeOwner||copy.Factions[h.Owner].Player)return;
            var owner=copy.Factions[h.Owner];copy.Sites.Remove(h);
            if(h.Primary)
            {
                owner.Home=0;owner.Capital=-1;owner.Headquarters=Vector3D.Zero;
                var backup=copy.Sites.Find(x=>x.Owner==h.Owner);
                if(backup!=null){backup.Primary=true;owner.Home=backup.World;owner.Capital=backup.Cell;owner.Headquarters=backup.Position;}
            }
            GalaxyGroundControl.Reconcile(copy);
            copy.Space=GalaxySpaceControl.Update(copy,false);
            GalaxyCampaignRules.Validate(copy);Persist(copy);State=copy;
            log("GALAXY HQ LOST "+world+"/"+cell);
        }

        private bool HoldsObjective(long world,int cell,int holder)
        {
            if(streamingFailed)return false;
            var at=GalaxyFronts.Site(State,world,cell);
            if(at==null)return State.GroundRules&&physicalAssets.Holds(State,world,cell,State.Factions[holder].NativeId);
            var anchor=GalaxyFronts.Anchor(State,holder,world,cell);
            if(streamer.Destroyed(world,cell))return anchor!=null&&anchor.Online&&Vector3D.DistanceSquared(anchor.Position,streamer.Position(at))<500*500;
            return streamer.Near(world,cell)&&streamer.Holds(at,State.Factions[holder].NativeId);
        }

        internal void CoreStatus(long id,bool online)
        {
            var next=GalaxyCampaignRules.Copy(State);
            var anchor=next.Anchors.Find(a=>a.Core==id);
            if(anchor==null||anchor.Online==online)return;
            GalaxyFronts.SetOnline(anchor,online,next.Turn);
            Persist(next);State=next;
        }

        private int NativeRelation(GalaxyFaction faction,long identity)
        {
            if(GalaxyCampaignRules.SpecialEnemy(faction))return -1;
            var factionsNative=MyAPIGateway.Session.Factions;
            var native=factionsNative.TryGetFactionById(faction.NativeId);
            if(native==null)return 0;
            var playerFaction=factionsNative.TryGetPlayerFaction(identity);
            if(!faction.Player&&playerFaction!=null&&playerFaction.FactionId!=native.FactionId&&
                (factionsNative.GetRelationBetweenFactions(playerFaction.FactionId,native.FactionId)==MyRelationsBetweenFactions.Enemies||
                 HostileCeasefireMembers(playerFaction,native)>0))return -1;
            return native.IsEnemy(identity)?-1:native.IsFriendly(identity)?1:0;
        }

        private void SynchronizePlayerRelations()
        {
            var player=MyAPIGateway.Session.Player;
            var faction=MyAPIGateway.Session.Factions.TryGetPlayerFaction(player.IdentityId);
            if(faction==null)return;
            int slot=GalaxyFronts.Slot(State,faction.FactionId);if(slot<0||!State.Factions[slot].Player)return;
            var next=GalaxyCampaignRules.Copy(State);int n=next.Factions.Count;
            for(int i=0;i<n;i++)
                if(i!=slot)next.Diplomacy[i*n+slot]=next.Diplomacy[slot*n+i]=NativeRelation(next.Factions[i],player.IdentityId);
            State=next;
        }

        internal string Commission(long factionId,long core,Vector3D point)
        {
            if(State==null||draft!=null)return "Wait for the current HQ survey.";
            var player=MyAPIGateway.Session.Player;
            var faction=MyAPIGateway.Session.Factions.TryGetPlayerFaction(player.IdentityId);
            if(faction==null||faction.IsEveryoneNpc()||faction.FactionId!=factionId)return "This requires your player faction.";
            GalaxyWorld w=null;EarthPlanet planet=null;double near=double.MaxValue;
            foreach(var body in State.Worlds)
            {
                var surface=FindSurface(body.Id);if(surface==null)continue;
                double d=Vector3D.Distance(point,body.Centre)-body.Radius;
                if(Math.Abs(d)<near){near=Math.Abs(d);w=body;planet=surface;}
            }
            if(w==null)return "No loaded body to anchor this Core.";
            var direction=Vector3D.Normalize(point-w.Centre);
            var ground=planet.Surface(direction);
            double above=Vector3D.Dot(point-ground,direction);
            bool orbit=above>=Math.Max(10000,w.Radius*.55);
            if(!orbit&&(above< -20||above>200))return "Build within 200 m of the surface, or outside the planet's orbital limit.";
            int cell=orbit?-1:TerritorialControl.Region(direction);
            string foreign=PlacementBlocker(point,factionId);
            if(foreign!=null)return foreign;
            if(cell>=0&&GalaxyFronts.Slot(State,factionId)<0)
            {
                string blocked=GalaxyPlayerNavigation.FirstCoreBlocker(State,w,cell,point);
                if(blocked!=null)return blocked;
            }
            SynchronizePlayerRelations();
            var next=GalaxyCampaignRules.Copy(State);
            string reason=GalaxyFronts.Commission(next,factionId,faction.Tag,faction.Name,core,w.Id,cell,point,
                f=>NativeRelation(f,player.IdentityId),streamer.Destroyed(w.Id,cell));
            if(reason!=null)return reason;
            GalaxyCampaignRules.Validate(next);
            if(orbit)next.Space=GalaxySpaceControl.Update(next,false);
            Persist(next);State=next;
            log("GALAXY CORE "+faction.Tag+" "+w.Name+" sector="+(cell+1)+" core="+core);
            if(cell>=0&&next.Factions[GalaxyFronts.Slot(next,factionId)].Capital==cell)
                say("Conquest HQ online: "+w.Name+" sector "+(cell+1)+".");
            return null;
        }

        internal string PlacementBlocker(Vector3D point,long factionId)
        {
            if(State==null)return null;
            GalaxyWorld w=null;double best=double.MaxValue;
            foreach(var body in State.Worlds)
            {
                double d=Math.Abs(Vector3D.Distance(point,body.Centre)-body.Radius);
                if(d<best){best=d;w=body;}
            }
            return GalaxyPlayerNavigation.ForeignSector(State,w,point,factionId);
        }

        internal void ShowCoreRejected(string detail)
        {
            log("GALAXY CORE BLOCKED "+detail);
            say(detail);
            MyAPIGateway.Utilities.ShowNotification(detail,7000,"Red");
        }

        internal void ReportCoreBlocker(string detail){log("GALAXY CORE BLOCKED "+detail);}

        internal void StepAdmin(){if(CanAdmin)CommitTurn();}
        internal void ToggleClock()
        {
            if(!CanAdmin||State==null||failed)return;
            if(draft!=null)return;
            var next=GalaxyCampaignRules.Copy(State);next.AutoAdvance=!State.AutoAdvance;
            Persist(next);State=next;
        }
        internal void SuspendScoutDrops(){physicalAssets.SuspendScoutDrops();}
        public void Dispose(){FlushFog();physicalAssets.StopScoutDrops();surfaceBorders.Clear();placements.Dispose();if(screen!=null){if(screen.IsOpen)screen.CloseNow();screen.ClearTerrain();}screen=null;}
    }
}
