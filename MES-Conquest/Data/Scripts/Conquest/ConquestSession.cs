using System;
using System.Globalization;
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
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private CampaignData data;
        private EarthPlanet planet;
        private SphericalTerritories geometry;
        private readonly FactionRegistry factions = new FactionRegistry();
        private HeadquartersPlanner planner;
        private BorderRenderer renderer;
        private PlanetMapWindow window;
        private string state = "Waiting";
        private bool loaded, failed, ready, chatAttached, requestedMap, firstUpdate;
        private bool rendererFailed, mapFailed;
        private int frame, mapWait, current = -2;
        private long identity;
        private bool borderEnabled = true;

        public override void LoadData()
        {
            Log("LOAD DATA / Stage 01");
        }

        public override void BeforeStart()
        {
            Log("BEFORE START");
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
                if (!ready)
                {
                    if (planner != null)
                    {
                        planner.Step(2);
                        if (!planner.Complete) return;
                        HeadquartersPlanner.DesignateStrategicHeadquarters(data.Territories, factions);
                        CampaignStorage.Validate(data, planet, geometry);
                        CampaignStorage.Save(data);
                        planner = null;
                        Finish();
                    }
                    else if (frame % 120 == 1)
                    {
                        if (!loaded) { data = CampaignStorage.Load(); loaded = true; }
                        planet = EarthPlanet.Discover(data == null ? 0 : data.PlanetId);
                        if (planet == null) { state = "Waiting for EarthLike"; return; }
                        identity = player.IdentityId;
                        factions.Refresh(identity);
                        // Let the game initialize economy factions before snapshotting assignments.
                        if (data == null && frame < 300) { state = "Discovering registered factions"; return; }
                        Log("EARTH DETECTED id=" + planet.Entity.EntityId + " radius=" + planet.Radius.ToString("F1", Inv));
                        if (data != null)
                        {
                            geometry = new SphericalTerritories(data.Territories);
                            CampaignStorage.Validate(data, planet, geometry);
                            Finish();
                        }
                        else
                        {
                            data = new CampaignData { PlanetId = planet.Entity.EntityId, Radius = planet.Radius,
                                CentreX = planet.Centre.X, CentreY = planet.Centre.Y, CentreZ = planet.Centre.Z,
                                Territories = SphericalTerritories.Generate() };
                            geometry = new SphericalTerritories(data.Territories);
                            factions.Assign(data.Territories, geometry);
                            planner = new HeadquartersPlanner(planet, geometry, data.Territories);
                            state = "Surveying headquarters";
                            Log("TERRITORIES GENERATED; " + factions.Shortfall());
                        }
                    }
                    return;
                }
                if (identity != player.IdentityId || frame % 300 == 0)
                { identity = player.IdentityId; factions.Refresh(identity); }
                if (frame % 10 == 0 || current == -2)
                {
                    Vector3D p = player.GetPosition();
                    int region = planet.Contains(p) ? geometry.Classify(p - planet.Centre) : -1;
                    if (region != current)
                    {
                        current = region;
                        string message = region < 0 ? "Outside Earth territory" :
                            "ENTERED EARTH " + data.Territories[region].Id.ToString("00") + " | " +
                            factions.Label(data.Territories[region]) + " | " + factions.Relationship(data.Territories[region]);
                        Log(message);
                        MyAPIGateway.Utilities.ShowNotification(message, 4500, "White");
                    }
                }
            }
            catch (Exception ex) { Fail(ex); return; }
            if (requestedMap) OpenMapWhenPossible();
            if (renderer != null && !rendererFailed && MyAPIGateway.Session.Camera != null)
            {
                try { renderer.Update(MyAPIGateway.Session.Camera.Position, frame % 30 == 0); }
                catch (Exception ex) { DisableRenderer(ex); }
            }
        }

        private void Finish()
        {
            renderer = new BorderRenderer(planet, geometry, data.Territories, factions);
            renderer.Enabled = borderEnabled;
            ready = true; state = "Ready";
            Log("READY territories=" + data.Territories.Count + " arcs=" + geometry.Borders.Count);
            foreach (var r in data.Territories)
                Log("REGION " + r.Id + " | " + factions.Label(r) + " | " + factions.Relationship(r) +
                    " | HQ=" + r.HasHeadquarters + " | PRIMARY=" + r.PrimaryEnemy + " | STRATEGIC=" + r.StrategicHeadquarters);
            MyAPIGateway.Utilities.ShowNotification("CONQUEST READY | Ctrl+Shift+F9 map | /cq border for test GPS", 8000, "Green");
            Say("Earth ready. " + factions.Shortfall() + ". /cq diag for health.");
        }

        public override void HandleInput()
        {
            if (MyAPIGateway.Input == null || MyAPIGateway.Gui == null ||
                MyAPIGateway.Gui.ChatEntryVisible || MyAPIGateway.Gui.IsCursorVisible ||
                MyAPIGateway.Session == null || MyAPIGateway.Session.Player == null) return;
            if (!MyAPIGateway.Input.IsAnyCtrlKeyPressed() || !MyAPIGateway.Input.IsAnyShiftKeyPressed()) return;
            if (MyAPIGateway.Input.IsNewKeyPressed(MyKeys.F9)) RequestMap();
            else if (MyAPIGateway.Input.IsNewKeyPressed(MyKeys.F10)) Diagnostics();
            else if (MyAPIGateway.Input.IsNewKeyPressed(MyKeys.F8)) ToggleBorders();
        }

        private void Chat(string message, ref bool send)
        {
            string[] args = message.Trim().Split(new[] {' '}, StringSplitOptions.RemoveEmptyEntries);
            if (args.Length == 0 || (!args[0].Equals("/cq", StringComparison.OrdinalIgnoreCase) &&
                !args[0].Equals("!cq", StringComparison.OrdinalIgnoreCase))) return;
            send = false;
            string cmd = args.Length > 1 ? args[1].ToLowerInvariant() : "map";
            try
            {
                Log("COMMAND " + cmd);
                switch (cmd)
                {
                    case "map": RequestMap(); break;
                    case "diag": case "status": Diagnostics(); break;
                    case "walls": ToggleBorders(); break;
                    case "border": MarkNearestBorder(); break;
                    default: Say("/cq map | diag | walls | border. Ctrl+Shift+F9 map, F10 diag, F8 walls."); break;
                }
            }
            catch (Exception ex) { Log("COMMAND FAILED " + ex); Say("Command failed: " + ex.Message); }
        }

        private void RequestMap()
        {
            if (!ready) { Diagnostics(); return; }
            requestedMap = true; mapWait = 0; mapFailed = false; Log("MAP REQUEST");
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
                if (window == null) window = new PlanetMapWindow(data, geometry, factions, PlayerDirection);
                window.Open();
                if (!window.IsOpen) { mapFailed = true; Say("Native map open rejected. See log."); Log("MAP REJECTED"); }
            }
            catch (Exception ex) { mapFailed = true; Log("MAP FAILED " + ex); Say("Map failed: " + ex.Message); }
        }

        private Vector3D PlayerDirection()
        {
            if (planet == null || MyAPIGateway.Session == null || MyAPIGateway.Session.Player == null) return Vector3D.Zero;
            Vector3D p = MyAPIGateway.Session.Player.GetPosition();
            return planet.Contains(p) ? p - planet.Centre : Vector3D.Zero;
        }

        private void ToggleBorders()
        {
            borderEnabled = !borderEnabled;
            if (renderer != null) { renderer.Enabled = borderEnabled; renderer.Clear(); }
            Say("Border walls " + (borderEnabled ? "enabled" : "disabled"));
        }

        private void MarkNearestBorder()
        {
            if (!ready) { Diagnostics(); return; }
            Vector3D d = PlayerDirection();
            if (d.LengthSquared() < 1) { Say("Enter Earth territory first."); return; }
            var player = MyAPIGateway.Session.Player;
            var collection = MyAPIGateway.Session.GPS;
            if (player == null || collection == null)
            { Say("GPS service unavailable."); return; }

            Vector3D near = geometry.NearestBorder(Vector3D.Normalize(d));
            Vector3D point = planet.Surface(near) + near * 10;
            const string name = "CQ Nearest border";
            const string description = "MES-Conquest border survey waypoint";
            long playerId = player.IdentityId;
            var existing = collection.GetGpsList(playerId);
            VRage.Game.ModAPI.IMyGps marker = null;
            foreach (var gps in existing)
            {
                if (gps.Name == name && gps.Description == description)
                {
                    if (marker == null) marker = gps;
                    else collection.RemoveGps(playerId, gps.Hash);
                }
            }

            if (marker == null)
            {
                marker = collection.Create(name, description, point, true, false);
                collection.AddGps(playerId, marker);
            }
            else
            {
                // ModifyGps requires the original hash; do not call UpdateHash.
                marker.Coords = point;
                marker.ShowOnHud = true;
                marker.DiscardAt = null;
                collection.ModifyGps(playerId, marker);
            }

            double distance = Vector3D.Distance(player.GetPosition(), point);
            string message = "Border GPS requested: " + name + " | " +
                (distance / 1000).ToString("F2", Inv) + " km. Check HUD or GPS tab.";
            Say(message);
            Log(message + " | " + marker.ToString());
            MyAPIGateway.Utilities.ShowNotification(message, 5000, "White");
        }

        private void Diagnostics()
        {
            int assigned = 0, hqs = 0, strategic = 0;
            if (data != null && data.Territories != null)
                foreach (var r in data.Territories)
                { if (r.FactionId != 0) assigned++; if (r.HasHeadquarters) hqs++; if (r.StrategicHeadquarters) strategic++; }
            string text = "State=" + state + " | regions=" + (geometry == null ? 0 : SphericalTerritories.Count) +
                " | assigned=" + assigned + " | HQ plans=" + hqs + " | strategic HQ=" + strategic +
                " | factions H/F/N=" + factions.HostileCount + "/" + factions.FriendlyCount + "/" + factions.NeutralCount;
            string render = "Current=" + (current >= 0 ? (current + 1).ToString("00") : "outside") +
                " | walls=" + borderEnabled + " | render failed=" + rendererFailed +
                " | cached=" + (renderer == null ? 0 : renderer.CachedSegments) +
                " | pending=" + (renderer == null ? 0 : renderer.PendingSegments) +
                " | quads=" + (renderer == null ? 0 : renderer.DrawnQuads) +
                " | border sign=" + (renderer != null && renderer.SignDrawn) +
                " | map failed=" + mapFailed + " | map drawn=" + (window != null && window.HasDrawn);
            Log("HEALTH " + text + " | " + render);
            Say(text); Say(render); Say(factions.Shortfall());
        }

        public override void Draw()
        {
            if (!ready || rendererFailed || renderer == null || MyAPIGateway.Session == null || MyAPIGateway.Session.Camera == null) return;
            try { renderer.Draw(MyAPIGateway.Session.Camera, current,
                (window == null || !window.IsOpen) && MyAPIGateway.Gui != null && !MyAPIGateway.Gui.IsCursorVisible); }
            catch (Exception ex) { DisableRenderer(ex); }
        }

        private void DisableRenderer(Exception ex)
        {
            rendererFailed = true; renderer.Clear();
            Log("BORDER RENDERER FAILED " + ex);
            Say("Border renderer failed; territory classification remains active. See log.");
        }

        public override void SaveData()
        {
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
            if (window != null && window.IsOpen) window.CloseNow();
            if (chatAttached) MyAPIGateway.Utilities.MessageEntered -= Chat;
            if (renderer != null) renderer.Clear();
            Log("UNLOAD");
        }
    }
}
