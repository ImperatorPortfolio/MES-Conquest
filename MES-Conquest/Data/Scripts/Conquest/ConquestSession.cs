using System;
using System.Collections.Generic;
using System.Globalization;
using VRage.Game.ModAPI;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Input;
using VRage.Utils;
using VRageMath;

namespace Conquest
{
    [MySessionComponentDescriptor(MyUpdateOrder.AfterSimulation)]
    public sealed class ConquestSession : MySessionComponentBase
    {
        private const string Sender = "MES: Conquest";
        private const string HqMarkerPrefix = "MES-Conquest HQ survey waypoint / region ";
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private CampaignData data;
        private EarthPlanet planet;
        private SphericalTerritories geometry;
        private readonly FactionRegistry factions = new FactionRegistry();
        private HeadquartersPlanner planner;
        private HeadquartersStreamer headquarters;
        private HeadquartersCapture capture;
        private bool captureFailed;
        private bool hqStreamingFailed;
        private BorderRenderer renderer,liveRenderer;
        private PoliticalSimulation liveCampaign;
        private SystemCampaign systemCampaign;
        private GalaxyCampaignRuntime galaxy;
        private ConquestSpawnPolicy spawnPolicy;
        private LiveSiteStreamer siteStreamer;
        private int liveBorderRevision=-1;
        private CampaignState renderedLiveState;
        private bool liveStreamFailed,showLiveMap;
        private long pendingLiveWaypoint;
        private ConquestWindow window;
        private PlanetGeography geography;
        private CampaignVictory victory;
        private VictoryWindow victoryWindow;
        private bool requestedVictory;
        private string state = "Waiting";
        private bool loaded, failed, ready, chatAttached, requestedMap, firstUpdate;
        private bool rendererFailed, mapFailed;
        private int frame, mapWait, current = -2;
        private long identity;
        private bool borderEnabled = true;
        private string inventory="";
        private void RefreshStarterInventory()
        {
            string next=factions.StarterInventory(data.Territories);
            if(next==inventory)return;inventory=next;Log("STARTER FACTION INVENTORY\n"+next);
        }

        public override void LoadData()
        {
            Log("LOAD DATA / Stage 01");
            spawnPolicy=new ConquestSpawnPolicy(Log);
            GalaxyScoutCrewApi.Register();
        }

        private readonly ConquestConnectorPurpose connectorPurpose=new ConquestConnectorPurpose();

        public override void BeforeStart()
        {
            Log("BEFORE START");
            try{connectorPurpose.Register();}
            catch(Exception e){Log("CONNECTOR PURPOSE CONTROL FAILED "+e);}
            if (!MyAPIGateway.Utilities.IsDedicated)
            {
                MyAPIGateway.Utilities.MessageEntered += Chat;
                chatAttached = true;
            }
        }

        public override void UpdateAfterSimulation()
        {
            if (!firstUpdate) { firstUpdate = true; Log("FIRST UPDATE"); }
            if (failed || MyAPIGateway.Session == null || MyAPIGateway.Multiplayer == null) return;
            if (!MyAPIGateway.Multiplayer.IsServer || MyAPIGateway.Multiplayer.MultiplayerActive)
            {
                state = "Offline single-player required";
                return;
            }
            var player = MyAPIGateway.Session.Player;
            if (player == null) { state = "Waiting for local player"; return; }
            frame++;
            try
            {
                if(!loaded)
                {
                    data=CampaignStorage.Load();loaded=true;
                    if(data==null)
                    {
                        galaxy=new GalaxyCampaignRuntime(factions,CanAdmin,Log,Say,(name,desc,point)=>SetSurveyWaypoint(name,desc,point,ConquestCanvas.Gold),(name,desc,point)=>SetSurveyWaypoint(name,desc,point,ConquestCanvas.Gold,false,true),()=>spawnPolicy==null?"Unavailable":spawnPolicy.Summary);
                        if(requestedMap){requestedMap=false;galaxy.RequestMap();}
                    }
                }
                if(galaxy!=null)
                {
                    if(spawnPolicy!=null)spawnPolicy.Tick(player);
                    galaxy.Update(player.GetPosition(),player.IdentityId);return;
                }
                if (!ready)
                {
                    if (frame % 120 == 1)
                    {
                        planet = EarthPlanet.Discover(data == null ? 0 : data.PlanetId,player.GetPosition());
                        if (planet == null) { state = "Waiting for a campaign world"; return; }
                        identity = player.IdentityId;
                        factions.Refresh(identity);
                        Log("LEGACY HOME DETECTED id=" + planet.Entity.EntityId + " radius=" + planet.Radius.ToString("F1", Inv));
                        geometry = new SphericalTerritories(data.Territories,data.Starter?planet.Radius:0);
                        if(data.Starter){factions.AssignStarter(data.Territories,Log);RefreshStarterInventory();}
                        CampaignStorage.Validate(data, planet, geometry);
                        CampaignStorage.Save(data);
                        Finish();
                    }
                    return;
                }
                if (identity != player.IdentityId || frame % 300 == 0)
                {
                    identity=player.IdentityId;factions.Refresh(identity);
                    if(data.Starter)
                    {
                        if(factions.AssignStarter(data.Territories,Log))
                        {
                            planner=new HeadquartersPlanner(planet,geometry,data.Territories,Log,Say);
                            CampaignStorage.Validate(data,planet,geometry);CampaignStorage.Save(data);
                        }
                        RefreshStarterInventory();
                    }
                }
                if (planner != null)
                {
                    if (planner.Step(2))
                    {
                        if(!data.Starter)HeadquartersPlanner.DesignateStrategicHeadquarters(data.Territories, factions);
                        CampaignStorage.Validate(data, planet, geometry);
                        CampaignStorage.Save(data); // Commit new site before streaming can act on it.
                    }
                    if (planner.Complete)
                    {
                        planner = null;
                        Log("HQ survey complete for all eligible assigned territories.");
                        Say("Eligible HQ surveys complete. /cq hqs for GPS and any recovery blockers.");
                    }
                }
                if (frame % 10 == 0 || current == -2)
                {
                    Vector3D p = player.GetPosition();
                    int region = planet.Contains(p)?(LiveActive?ForecastBorderAtlas.At(liveCampaign.Committed,p-planet.Centre):geometry.Classify(p-planet.Centre)):-1;
                    if (region != current)
                    {
                        current = region;
                        string message = region < 0 ? (planet.Contains(p)?"Unclaimed Earth territory":"Outside Earth territory") :
                            "ENTERED EARTH " + data.Territories[region].Id.ToString("00") + " | " +
                            factions.Label(data.Territories[region]) + " | " + factions.Relationship(data.Territories[region]);
                        Log(message);
                        MyAPIGateway.Utilities.ShowNotification(message, 4500, "White");
                    }
                }
            }
            catch (Exception ex) { Fail(ex); return; }
            if (geography != null && (window == null || !window.IsOpen)) geography.Step(128);
            if (requestedVictory) OpenVictoryWhenPossible();
            else if (requestedMap) OpenMapWhenPossible();
            if (capture != null && !captureFailed && frame % 60 == 0)
            {
                try { capture.Update(player.GetPosition(),
                    MyAPIGateway.Session.IsCameraUserControlledSpectator && MyAPIGateway.Session.Camera != null
                        ? MyAPIGateway.Session.Camera.Position : player.GetPosition(), player.IdentityId); }
                catch (Exception ex) { captureFailed = true; Log("CAPTURE FAILED " + ex); Say("HQ capture stopped; see log."); }
            }
            if (frame % 60 == 0)
            {
                try { EvaluateVictory(); }
                catch (Exception ex) { Fail(ex); return; }
                try
                {
                    foreach (var record in data.Territories)
                        if (record.CapturedBy != 0 && record.HasHeadquarters) SetHeadquartersWaypoint(record, false, true);
                }
                catch (Exception ex) { Log("HQ GPS REFRESH FAILED " + ex); }
            }
            if (headquarters != null && !hqStreamingFailed && frame % 60 == 0)
            {
                try { headquarters.Update(player.GetPosition(),
                    MyAPIGateway.Session.IsCameraUserControlledSpectator && MyAPIGateway.Session.Camera != null
                        ? MyAPIGateway.Session.Camera.Position : player.GetPosition()); }
                catch (Exception ex) { hqStreamingFailed = true; Log("HQ STREAM FAILED " + ex); Say("HQ streaming stopped. See log."); }
            }
            if(data.Starter&&geometry.Refresh())
            {
                if(renderer!=null)renderer.Clear();
                renderer=new BorderRenderer(planet,geometry,data.Territories,factions);renderer.Enabled=borderEnabled;
                current=-2;
            }
            if(liveCampaign!=null)
            {
                if(liveCampaign.Restoring)liveCampaign.RestoreStep();
                else if(frame%60==0&&liveCampaign.TryStartLive())
                    Say("Conquest is live. The system clock runs automatically; admins can advance or review turns from the Planet Map.");
            }
            if(systemCampaign!=null)
            {
                try{systemCampaign.Step(frame);}
                catch(Exception e){Log("SYSTEM CLOCK FAILED "+e);systemCampaign=null;}
            }
            if(LiveActive&&frame%5==0&&!liveStreamFailed)
            {
                try{siteStreamer.SurveyStep(liveCampaign.Committed);RefreshLiveWaypoint();}
                catch(Exception e){liveStreamFailed=true;Log("LIVE SITE SURVEY FAILED "+e);Say("Live site survey paused safely. See log.");}
            }
            if(LiveActive&&frame%60==0&&!liveStreamFailed)
            {
                try
                {
                    var controlled=player.GetPosition();
                    var body=player.Character==null?controlled:player.Character.GetPosition();
                    var view=MyAPIGateway.Session.IsCameraUserControlledSpectator&&MyAPIGateway.Session.Camera!=null
                        ?MyAPIGateway.Session.Camera.Position:controlled;
                    siteStreamer.Update(liveCampaign.Committed,view,controlled,body);
                }
                catch(Exception e){liveStreamFailed=true;Log("LIVE SITE STREAM FAILED "+e);Say("Live site streaming paused safely. See log.");}
            }
            if(LiveActive&&liveBorderRevision!=liveCampaign.Latest&&!rendererFailed&&(liveRenderer==null||frame%20==0))
            {
                try
                {
                    var sample=liveCampaign.Committed;
                    if(LiveBorderContours.Changed(renderedLiveState,sample))
                    {
                        if(liveRenderer!=null)liveRenderer.Clear();
                        liveRenderer=new BorderRenderer(planet,geometry,data.Territories,factions,LiveBorderContours.Build(sample));
                        liveRenderer.Enabled=borderEnabled;renderedLiveState=sample;current=-2;
                    }
                    liveBorderRevision=liveCampaign.Latest;
                }
                catch(Exception e){DisableRenderer(e);}
            }
            var activeRenderer=LiveActive?liveRenderer:renderer;
            if (activeRenderer != null && !rendererFailed && MyAPIGateway.Session.Camera != null)
            {
                try { activeRenderer.Update(MyAPIGateway.Session.Camera.Position, frame % 30 == 0); }
                catch (Exception ex) { DisableRenderer(ex); }
            }
        }

        private bool LiveActive {get{return liveCampaign!=null&&liveCampaign.Available;}}

        private void Finish()
        {
            renderer = new BorderRenderer(planet, geometry, data.Territories, factions);
            renderer.Enabled = borderEnabled;
            headquarters = new HeadquartersStreamer(data, planet, Log, Say);
            if(!data.Starter)capture = new HeadquartersCapture(data, factions, Log, Say);
            planner = new HeadquartersPlanner(planet, geometry, data.Territories, Log, Say);
            if (planner.Complete) planner = null;
            geography = new PlanetGeography(planet, Log);
            if(!data.Starter)victory = new CampaignVictory(data, factions);
            else
            {
                liveCampaign=new PoliticalSimulation(data,geometry,factions,CanAdmin,Log,true);
                siteStreamer=new LiveSiteStreamer(planet,Log);liveCampaign.BeginRestore();
                systemCampaign=new SystemCampaign(data,liveCampaign,factions,CanAdmin,Log);
            }
            ready = true; state = "Ready";
            if (planner != null) Log("HQ survey started/resumed for missing assigned territories.");
            Log("READY territories=" + data.Territories.Count + " arcs=" + geometry.Borders.Count);
            foreach (var r in data.Territories)
                Log("REGION " + r.Id + " | " + factions.Label(r) + " | " + factions.Relationship(r) +
                    " | HQ=" + r.HasHeadquarters + " | PRIMARY=" + r.PrimaryEnemy + " | STRATEGIC=" + r.StrategicHeadquarters);
            MyAPIGateway.Utilities.ShowNotification("CONQUEST READY | Ctrl+Shift+Q | Settings", 8000, "Green");
            Say(data.Starter?"Starter campaign ready. HQs commission progressively; Ctrl+Shift+Q for faction details.":"Earth ready. "+factions.Shortfall()+". Open the conquest window for controls.");
            EvaluateVictory();
        }

        private void EvaluateVictory()
        {
            if (victory == null || !victory.Evaluate()) return;
            const string message = "EARTHLIKE CONQUEST COMPLETE";
            Log(message + " | " + data.VictoryWinner + " | objectives=" + data.VictoryObjectiveCount);
            Say(message + " | " + data.VictoryWinner);
            MyAPIGateway.Utilities.ShowNotification(message, 15000, "Green");
            requestedVictory = true;
        }

        private void OpenVictoryWhenPossible()
        {
            if (MyAPIGateway.Gui == null || MyAPIGateway.Gui.ChatEntryVisible ||
                MyAPIGateway.Gui.IsCursorVisible || (window != null && window.IsOpen)) return;
            requestedVictory = false;
            try
            {
                if (victoryWindow == null) victoryWindow = new VictoryWindow(data);
                if (!victoryWindow.IsOpen) victoryWindow.Open();
                if (!victoryWindow.IsOpen) Say("Victory screen unavailable; use /cq victory to review.");
            }
            catch (Exception ex) { Log("VICTORY SCREEN FAILED " + ex); Say("Victory recorded. /cq victory to review."); }
        }

        public override void HandleInput()
        {
            if (MyAPIGateway.Input == null || MyAPIGateway.Gui == null ||
                MyAPIGateway.Gui.ChatEntryVisible || MyAPIGateway.Gui.IsCursorVisible ||
                MyAPIGateway.Session == null || MyAPIGateway.Session.Player == null) return;
            if (!MyAPIGateway.Input.IsAnyCtrlKeyPressed() || !MyAPIGateway.Input.IsAnyShiftKeyPressed()) return;
            if (MyAPIGateway.Input.IsNewKeyPressed(MyKeys.Q)) RequestMap();
        }

        private void Chat(string message, ref bool send)
        {
            string[] args = message.Trim().Split(new[] {' '}, StringSplitOptions.RemoveEmptyEntries);
            if (args.Length == 0 || (!args[0].Equals("/cq", StringComparison.OrdinalIgnoreCase) &&
                !args[0].Equals("!cq", StringComparison.OrdinalIgnoreCase))) return;
            send = false;
            if(galaxy!=null){galaxy.Chat(args);return;}
            string cmd = args.Length > 1 ? args[1].ToLowerInvariant() : "map";
            try
            {
                Log("COMMAND " + cmd);
                switch (cmd)
                {
                    case "map": RequestMap(); break;
                    case "live": showLiveMap=true;RequestMap();break;
                    case "site": MarkLiveSite(args.Length>2?args[2]:"mine"); break;
                    case "sites": ListLiveSites(); break;
                    case "victory":
                        if (!ready) { Diagnostics(); break; }
                        if(data.Starter){Say("Victory rules are not active in the starter campaign.");break;}
                        if (data.VictoryAchieved) requestedVictory = true;
                        else Say("Campaign in progress: " + victory.Secured + "/" + victory.Objectives +
                            " objectives captured | hostile=" + victory.Hostile + " | missing=" + victory.Missing);
                        break;
                    case "diag": case "status": Diagnostics(); break;
                    case "walls": ToggleBorders(); break;
                    case "border": MarkNearestBorder(); break;
                    case "hq":
                        if (args.Length > 3) { Say("Usage: /cq hq [01-12|clear]"); break; }
                        if (args.Length == 3 && args[2].Equals("clear", StringComparison.OrdinalIgnoreCase))
                            ClearHeadquartersWaypoints();
                        else MarkHeadquarters(args.Length == 3 ? args[2] : null);
                        break;
                    case "hqs":
                        if (args.Length != 2) { Say("Usage: /cq hqs"); break; }
                        ListHeadquarters(); break;
                    case "resurvey":
                        if (args.Length != 2) { Say("Usage: /cq resurvey"); break; }
                        ResurveyHeadquarters(); break;
                    default: Say("Ctrl+Shift+Q: conquest window, Settings. /cq map | walls | border | hq [01-12|clear] | hqs | victory" +
                        (CanAdmin() ? " | diag | resurvey (admin)." : ".")); break;
                }
            }
            catch (Exception ex) { Log("COMMAND FAILED " + ex); Say("Command failed: " + ex.Message); }
        }

        private void RequestMap()
        {
            if (failed) { Say(state); return; }
            if(galaxy!=null){galaxy.RequestMap();return;}
            // Retain requests made during faction discovery; open once initialization completes.
            requestedMap = true; mapWait = 0; mapFailed = false; Log("MAP REQUEST");
            if(!ready)Say("Conquest initializing; map will open when the roster is ready.");
        }

        private void OpenMapWhenPossible()
        {
            if (MyAPIGateway.Gui == null || MyAPIGateway.Gui.ChatEntryVisible || MyAPIGateway.Gui.IsCursorVisible)
            {
                if (++mapWait >= 300) { requestedMap = false; Say("Map blocked by another screen."); }
                return;
            }
            requestedMap = false;
            try
            {
                if (window == null) window = new ConquestWindow(data, geometry, factions, geography, victory,
                    headquarters, PlayerDirection, r => SetHeadquartersWaypoint(r, false), () => requestedVictory = true,
                    new ConquestControlsView(CanAdmin, () => borderEnabled, ExecuteControl, AdminDiagnostics),
                    liveCampaign,SetLiveSiteWaypoint,Log,systemCampaign,planet.Entity.Generator.Id.SubtypeName);
                // The focused screen advances the same map producer even while the world is paused.
                window.PausesGameInSinglePlayer = !data.Starter; // Commissioning continues while the starter map is open.
                window.Open();
                if(showLiveMap){showLiveMap=false;window.OpenEarth();}
                if (!window.IsOpen) { mapFailed = true; Say("Native map open rejected. See log."); Log("MAP REJECTED"); }
            }
            catch (Exception ex) { mapFailed = true; Log("MAP FAILED " + ex); Say("Map failed: " + ex.Message); }
        }

        private bool SetLiveSiteWaypoint(Installation site)
        {
            if(!CanAdmin()||!LiveActive||site==null)return false;
            if(LiveSiteStreamer.IsOriginalHeadquarters(liveCampaign.Committed,site.Id))return PublishLiveWaypoint(site,site.Position);
            if(liveStreamFailed){Say("Live site survey is unavailable; see game log.");return false;}
            Vector3D point;string reason;
            var result=siteStreamer.Waypoint(liveCampaign.Committed,site,true,out point,out reason);
            if(result==SiteSurveyResult.Ready){pendingLiveWaypoint=0;return PublishLiveWaypoint(site,point);}
            ClearStaleLiveWaypoint(site.Id);
            if(result==SiteSurveyResult.Unavailable){pendingLiveWaypoint=0;Say(reason);return false;}
            pendingLiveWaypoint=site.Id;Say("Surveying terrain for site #"+site.Id+". A GPS marker will appear once a suitable footprint is found.");
            return false;
        }

        private void RefreshLiveWaypoint()
        {
            if(pendingLiveWaypoint==0)return;
            Installation site=null;
            foreach(var c in liveCampaign.Committed.Colonies)if(!c.Defeated)
            {
                site=c.Assets.Find(a=>a.Id==pendingLiveWaypoint&&a.Serviceable);
                if(site!=null)break;
            }
            if(site==null){pendingLiveWaypoint=0;Say("The requested site is no longer operational.");return;}
            Vector3D point;string reason;
            var result=siteStreamer.Waypoint(liveCampaign.Committed,site,true,out point,out reason);
            if(result==SiteSurveyResult.Pending)return;
            pendingLiveWaypoint=0;
            if(result==SiteSurveyResult.Ready)PublishLiveWaypoint(site,point);
            else Say("Site #"+site.Id+": "+reason);
        }

        private string SiteGpsDescription(long id){return "MES-Conquest live site "+id+" / "+liveCampaign.Committed.DecisionSeed;}

        private void ClearStaleLiveWaypoint(long id)
        {
            var session=MyAPIGateway.Session;
            if(session.Player==null||session.GPS==null)return;
            long player=session.Player.IdentityId;
            foreach(var gps in session.GPS.GetGpsList(player))
                if(gps.Description==SiteGpsDescription(id))session.GPS.RemoveGps(player,gps.Hash);
        }

        private bool PublishLiveWaypoint(Installation site,Vector3D point)
        {
            return SetSurveyWaypoint("CQ "+site.Definition.Name+" #"+site.Id,SiteGpsDescription(site.Id),point,null);
        }

        private void MarkLiveSite(string requested)
        {
            if(!CanAdmin()||!LiveActive){Say("The planetary campaign is still initializing or administrator access is unavailable.");return;}
            long id;bool exact=long.TryParse(requested,out id);
            if(!exact&&!requested.Equals("mine",StringComparison.OrdinalIgnoreCase)){Say("Usage: /cq site [mine|site ID]");return;}
            Installation selected=null;
            double distance=double.MaxValue;
            var player=MyAPIGateway.Session.Player.GetPosition();
            foreach(var c in liveCampaign.Committed.Colonies)if(!c.Defeated)foreach(var a in c.Assets)
            {
                if(!a.Serviceable||(exact?a.Id!=id:a.Kind!=InstallationKind.Mine))continue;
                double d=Vector3D.DistanceSquared(player,a.Position);
                if(d<distance){distance=d;selected=a;}
            }
            if(selected==null){Say("No commissioned matching site yet. Advance the live campaign or use /cq sites.");return;}
            SetLiveSiteWaypoint(selected);
        }

        private void ListLiveSites()
        {
            if(!CanAdmin()||!LiveActive){Say("The planetary campaign is still initializing or administrator access is unavailable.");return;}
            var rows=new System.Collections.Generic.List<Installation>();
            foreach(var c in liveCampaign.Committed.Colonies)if(!c.Defeated)foreach(var a in c.Assets)if(a.Serviceable)rows.Add(a);
            var position=MyAPIGateway.Session.Player.GetPosition();
            rows.Sort((a,b)=>Vector3D.DistanceSquared(position,a.Position).CompareTo(Vector3D.DistanceSquared(position,b.Position)));
            for(int i=0;i<Math.Min(8,rows.Count);i++)
            {var a=rows[i];Say(a.Id+" | "+a.Definition.Name+" L"+a.Level+" | "+(Vector3D.Distance(position,a.Position)/1000).ToString("F1",Inv)+" km");}
            Say("Use /cq site <ID> to mark a site, or /cq site mine for the nearest mine.");
        }

        private Vector3D PlayerDirection()
        {
            if (planet == null || MyAPIGateway.Session == null || MyAPIGateway.Session.Player == null) return Vector3D.Zero;
            Vector3D p = MyAPIGateway.Session.Player.GetPosition();
            return planet.Contains(p) ? p - planet.Centre : Vector3D.Zero;
        }

        // Authoritative native permission check, not spectator mode or a UI checkbox.
        private bool CanAdmin()
        {
            var session = MyAPIGateway.Session;
            return session != null && session.Player != null && session.IsUserAdmin(session.Player.SteamUserId);
        }

        private string ExecuteControl(ConquestControl action)
        {
            try
            {
                if (!ready) return "Campaign is not ready.";
                switch (action)
                {
                    case ConquestControl.CurrentHQ: return MarkHeadquarters(null);
                    case ConquestControl.AllHQs: return ListHeadquarters();
                    case ConquestControl.ClearHQs: return ClearHeadquartersWaypoints();
                    case ConquestControl.Borders: return ToggleBorders();
                    case ConquestControl.BorderGPS: return MarkNearestBorder();
                    case ConquestControl.ExportCampaign:
                        if (!CanAdmin()) return "Administrator permission required.";
                        return LiveActive ? liveCampaign.ExportAudit() : "The campaign is not ready.";
                    case ConquestControl.Diagnostics:
                        if (!CanAdmin()) return "Administrator permission required.";
                        Diagnostics(); return "Diagnostics written to chat and log.";
                    case ConquestControl.Resurvey: return ResurveyHeadquarters();
                    default: return "Unknown control.";
                }
            }
            catch (Exception ex) { Log("CONTROL FAILED " + ex); return "Action failed; see log."; }
        }

        private string ResurveyHeadquarters()
        {
            string message;
            if (!CanAdmin()) message = "Administrator permission required.";
            else if (!ready) message = "Campaign is not ready.";
            else
            {
                planner = new HeadquartersPlanner(planet, geometry, data.Territories, Log, Say);
                if (planner.Complete)
                { planner = null; message = "No eligible missing HQs to survey."; }
                else message = "HQ survey resumed. Existing HQs and captures are unchanged.";
            }
            Say(message); Log(message); return message;
        }

        private string ToggleBorders()
        {
            borderEnabled = !borderEnabled;
            if (renderer != null) { renderer.Enabled = borderEnabled; renderer.Clear(); }
            if (liveRenderer != null) { liveRenderer.Enabled=borderEnabled;liveRenderer.Clear(); }
            string message = "Border walls " + (borderEnabled ? "enabled" : "disabled");
            Say(message); return message;
        }

        private string MarkNearestBorder()
        {
            if (!ready) { Diagnostics(); return "Campaign is not ready."; }
            Vector3D d = PlayerDirection();
            if (d.LengthSquared() < 1) { Say("Enter Earth territory first."); return "Enter Earth territory first."; }
            Vector3D near = LiveActive&&liveRenderer!=null?liveRenderer.Nearest(Vector3D.Normalize(d)):geometry.NearestBorder(Vector3D.Normalize(d));
            if(near.LengthSquared()<.5)return "No commissioned frontier yet.";
            Vector3D point = planet.Surface(near) + near * 10;
            return SetSurveyWaypoint("CQ Nearest border", "MES-Conquest border survey waypoint", point, null)
                ? "Nearest border GPS requested." : "GPS rejected; check log.";
        }

        private string MarkHeadquarters(string region)
        {
            if (!ready) { Diagnostics(); return "Campaign is not ready."; }
            int index;
            if (region == null)
            {
                Vector3D direction = PlayerDirection();
                if (direction.LengthSquared() < 1)
                { const string message = "Enter Earth territory or select a region."; Say(message); return message; }
                index = LiveActive?ForecastBorderAtlas.At(liveCampaign.Committed,direction):geometry.Classify(direction);
            }
            else
            {
                int id;
                if (!int.TryParse(region, NumberStyles.None, Inv, out id) ||
                    id < 1 || id > data.Territories.Count)
                { const string message = "Usage: /cq hq [01-12|clear]"; Say(message); return message; }
                index = id - 1;
            }

            if(index<0)return "No faction controls this location.";
            var record = data.Territories[index];
            string idText = record.Id.ToString("00", Inv);
            if (!record.HasHeadquarters)
            {
                string message = "Region " + idText + " | " + factions.Label(record) +
                    (record.FactionId == 0 ? " | Unassigned; no HQ planned." :
                    HeadquartersPlanner.CanSurvey(record) ? " | HQ survey pending." :
                    " | HQ recovery blocked by existing state; see log.");
                Say(message); return message;
            }

            return SetHeadquartersWaypoint(record, true) ? "HQ " + idText + " GPS requested." : "GPS rejected; check log.";
        }

        private bool SetHeadquartersWaypoint(TerritoryRecord record, bool announce, bool existingOnly = false)
        {
            string idText = record.Id.ToString("00", Inv);
            string name = "CQ HQ " + idText + " [" + (record.CapturedBy != 0 ? record.CapturedTag : record.AssignedTag) + "]" +
                (record.CapturedBy != 0 ? " Captured" : record.StrategicHeadquarters ? " Strategic" : "");
            return SetSurveyWaypoint(name, HqMarkerPrefix + idText, record.Headquarters(),
                FactionRegistry.PoliticalColor(factions.Relationship(record)), announce, existingOnly);
        }

        private string ListHeadquarters()
        {
            if (!ready) { Diagnostics(); return "Campaign is not ready."; }
            int requested = 0, unassigned = 0, pending = 0, blocked = 0, rejected = 0;
            foreach (var record in data.Territories)
            {
                string status = headquarters == null ? "Not initialized" : headquarters.Status(record);
                Log("HQ REGION " + record.Id.ToString("00", Inv) + " | " + factions.Label(record) + " | " + status);
                if (!record.HasHeadquarters)
                {
                    if (record.FactionId == 0) unassigned++;
                    else if (HeadquartersPlanner.CanSurvey(record)) pending++;
                    else blocked++;
                    continue;
                }
                if (SetHeadquartersWaypoint(record, false)) requested++;
                else rejected++;
            }
            string message = "HQ GPS requested: " + requested + " | surveying: " + pending +
                " | unassigned: " + unassigned + " | recovery blocked: " + blocked +
                " | GPS rejected: " + rejected + ". See GPS tab; /cq hq clear removes HQ markers.";
            Say(message); Log(message);
            MyAPIGateway.Utilities.ShowNotification(message, 6000, "White");
            return message;
        }

        private string ClearHeadquartersWaypoints()
        {
            var player = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.Player;
            var collection = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.GPS;
            if (player == null || collection == null)
            { Say("GPS service unavailable."); return "GPS service unavailable."; }

            int count = 0;
            foreach (var gps in collection.GetGpsList(player.IdentityId))
            {
                // Only remove markers bearing our exact region-specific ownership tag.
                if (gps.Description == null || !gps.Description.StartsWith(HqMarkerPrefix, StringComparison.Ordinal)) continue;
                string suffix = gps.Description.Substring(HqMarkerPrefix.Length);
                int id;
                if (!int.TryParse(suffix, NumberStyles.None, Inv, out id) ||
                    id < 1 || id > CampaignData.StarterSlots ||
                    suffix != id.ToString("00", Inv)) continue;
                collection.RemoveGps(player.IdentityId, gps.Hash);
                count++;
            }
            string message = "HQ GPS removal requested for " + count + " marker(s).";
            Say(message); Log(message); return message;
        }

        // Common owner-scoped GPS registration for both border and HQ surveys.
        private bool SetSurveyWaypoint(string name, string description, Vector3D point, Color? color, bool announce = true, bool existingOnly = false)
        {
            var player = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.Player;
            var collection = MyAPIGateway.Session == null ? null : MyAPIGateway.Session.GPS;
            if (player == null || collection == null)
            { Say("GPS service unavailable."); return false; }

            long playerId = player.IdentityId;
            var existing = new List<IMyGps>();
            collection.GetGpsList(playerId, existing);
            IMyGps proposed = collection.Create(name, description, point, true, false);
            IMyGps marker = null;
            // Do not overwrite another entry if the native name/position hash collides.
            foreach (var gps in existing)
            {
                if (gps.Description == description)
                {
                    if (marker == null || gps.Hash == proposed.Hash) marker = gps;
                }
                else if (gps.Hash == proposed.Hash)
                { Log("GPS name/position conflict: " + name); if (announce) Say("GPS name/position conflicts with an existing marker. It was left unchanged."); return false; }
            }

            if (marker == null)
            {
                if (existingOnly) return true; // Respect /cq hq clear and manual deletion.
                marker = proposed;
                if (color.HasValue) marker.GPSColor = color.Value;
                collection.AddGps(playerId, marker);
            }
            else
            {
                bool duplicate = false;
                foreach (var gps in existing)
                    if (gps.Description == description && gps.Hash != marker.Hash)
                    { collection.RemoveGps(playerId, gps.Hash); duplicate = true; }
                if (existingOnly && !duplicate && marker.Name == name && marker.Coords == point &&
                    (!color.HasValue || marker.GPSColor == color.Value)) return true;

                // ModifyGps requires the original hash; do not call UpdateHash.
                marker.Name = name;
                marker.Coords = point;
                if (!existingOnly)
                {
                    marker.ShowOnHud = true;
                    marker.DiscardAt = null;
                }
                if (color.HasValue) marker.GPSColor = color.Value;
                collection.ModifyGps(playerId, marker);
            }

            double distance = Vector3D.Distance(player.GetPosition(), point);
            string message = "GPS requested: " + name + " | " +
                (distance / 1000).ToString("F2", Inv) + " km. Check HUD or GPS tab.";
            Log(message + " | " + marker.ToString());
            if (announce)
            {
                Say(message);
                MyAPIGateway.Utilities.ShowNotification(message, 5000, "White");
            }
            return true;
        }

        private string[] AdminDiagnostics()
        {
            if (!CanAdmin()) return new string[0];
            int assigned = 0, hqs = 0, strategic = 0, captured = 0, cores = 0, coreErrors = 0, pendingCaptures = 0;
            if (data != null && data.Territories != null)
                foreach (var r in data.Territories)
                { if (r.FactionId != 0) assigned++; if (r.HasHeadquarters) hqs++; if (r.StrategicHeadquarters) strategic++; if (r.CapturedBy != 0) captured++; if (r.CoreInstalled) cores++; if (r.CoreInstallFailed) coreErrors++; if (r.CapturePendingBy != 0) pendingCaptures++; }
            string text = "State=" + state + " | regions=" + (geometry == null ? 0 : data.Territories.Count) +
                " | assigned=" + assigned + " | HQ plans=" + hqs + " | strategic HQ=" + strategic +
                " | HQ survey=" + (planner == null ? "idle" : "active") +
                " | captured=" + captured + " | cores=" + cores + " | core errors=" + coreErrors +
                " | capture pending=" + pendingCaptures + " | capture failed=" + captureFailed +
                " | HQ streaming=" + (headquarters == null ? "waiting" : hqStreamingFailed ? "failed" : headquarters.Summary()) +
                " | factions H/F/N=" + factions.HostileCount + "/" + factions.FriendlyCount + "/" + factions.NeutralCount;
            string render = "Current=" + (current >= 0 ? (current + 1).ToString("00") : "outside") +
                " | walls=" + borderEnabled + " | render failed=" + rendererFailed +
                " | cached=" + (renderer == null ? 0 : renderer.CachedSegments) +
                " | pending=" + (renderer == null ? 0 : renderer.PendingSegments) +
                " | quads=" + (renderer == null ? 0 : renderer.DrawnQuads) +
                " | border sign=" + (renderer != null && renderer.SignDrawn) +
                " | map failed=" + mapFailed + " | map drawn=" + (window != null && window.HasDrawn) +
                " | geography=" + (geography == null ? "waiting" : geography.Status) +
                " | victory=" + (data == null ? "waiting" : data.VictoryAchieved ? "COMPLETE" : "active");
            if(data!=null&&data.Starter)
            {
                int commissioned=0;foreach(var r in data.Territories)if(r.HqCommissioned&&!r.HqBlocked)commissioned++;
                return new[]{"Starter campaign | participating="+assigned+"/12 | commissioned="+commissioned+" | survey="+(planner==null?"idle":"active"),render,headquarters==null?"HQ streaming waiting":headquarters.Summary()};
            }
            return new[] { text, render, factions.Shortfall() };
        }

        private void Diagnostics()
        {
            if (!CanAdmin()) { Say("Campaign state: " + state + " | Full diagnostics require administrator permission."); return; }
            string[] lines = AdminDiagnostics();
            if (lines.Length == 0) return;
            Log("HEALTH " + lines[0] + " | " + lines[1]);
            if(data!=null&&data.Starter)Log("STARTER FACTION INVENTORY\n"+factions.StarterInventory(data.Territories));
            foreach (string line in lines) Say(line);
        }

        public override void Draw()
        {
            if(galaxy!=null){galaxy.DrawBorders();return;}
            var activeRenderer=LiveActive?liveRenderer:renderer;
            if (!ready || rendererFailed || activeRenderer == null || MyAPIGateway.Session == null || MyAPIGateway.Session.Camera == null) return;
            try { activeRenderer.Draw(MyAPIGateway.Session.Camera, current,
                (window == null || !window.IsOpen) && MyAPIGateway.Gui != null && !MyAPIGateway.Gui.IsCursorVisible); }
            catch (Exception ex) { DisableRenderer(ex); }
        }

        private void DisableRenderer(Exception ex)
        {
            rendererFailed = true;if(renderer!=null)renderer.Clear();if(liveRenderer!=null)liveRenderer.Clear();
            Log("BORDER RENDERER FAILED " + ex);
            Say("Border renderer failed; territory classification remains active. See log.");
        }

        public override void SaveData()
        {
            if(galaxy!=null)
            {
                try { galaxy.SuspendScoutDrops(); galaxy.SaveClock(); } catch(Exception ex) { Fail(ex); }
                return;
            }
            if (ready && !failed)
                try { CampaignStorage.Save(data); } catch (Exception ex) { Fail(ex); }
        }

        private void Fail(Exception ex)
        {
            failed = true; ready = false; state = "FAILED: " + ex.Message;
            Log(ex.ToString()); Say(state);
        }
        private static void Log(string text) { MyLog.Default.WriteLineAndConsole("[MES-Conquest] " + text); }
        private static void Say(string text) { MyAPIGateway.Utilities.ShowMessage(Sender, text); }

        protected override void UnloadData()
        {
            ready = false;
            connectorPurpose.Dispose();
            GalaxyScoutCrewApi.Dispose();
            if(galaxy!=null){galaxy.Dispose();galaxy=null;}
            if(spawnPolicy!=null){spawnPolicy.Dispose();spawnPolicy=null;}
            if (window != null)
            {
                if (window.IsOpen) window.CloseNow();
                window.Dispose(); window = null;
            }
            if (victoryWindow != null && victoryWindow.IsOpen) victoryWindow.CloseNow();
            if (geography != null) geography.Dispose();
            if (chatAttached) MyAPIGateway.Utilities.MessageEntered -= Chat;
            if (renderer != null) renderer.Clear();
            if (liveRenderer != null) liveRenderer.Clear();
            if (capture != null) capture.Stop();
            if (headquarters != null) headquarters.Stop();
            Log("UNLOAD");
        }
    }
}
