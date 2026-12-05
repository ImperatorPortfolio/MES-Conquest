using System;
using Sandbox.ModAPI;
using VRage.Utils;
using VRageMath;

namespace Conquest
{
    // One workspace: chart navigation, the selected planet and settings.
    internal sealed class ConquestWindow : MyModScreen, IDisposable
    {
        private enum Scope { System, Planet, Settings }
        private Scope scope=Scope.System;
        private readonly CampaignData data;
        private readonly PlanetGeography geography;
        private readonly PlanetaryConquestView legacy;
        private readonly SystemConquestView system;
        private readonly ConquestControlsView settings;
        private readonly PoliticalSimulationView planetMap;
        private readonly PoliticalSimulation campaign;
        private readonly BodyTerrainView terrain;
        private readonly SystemCampaign universe;
        private readonly FactionRegistry factions;
        private readonly string homeName;
        private PoliticalSimulationView secondary;
        private string secondaryName;
        private bool earthSelected;
        private static readonly ConquestRect SystemTab=new ConquestRect(.575f,.072f,.104f,.029f),
            PlanetTab=new ConquestRect(.685f,.072f,.115f,.029f),
            SettingsTab=new ConquestRect(.805f,.072f,.089f,.029f);
        private readonly ConquestCanvas canvas=new ConquestCanvas();
        public bool HasDrawn {get;private set;}

        public ConquestWindow(CampaignData data,SphericalTerritories geometry,FactionRegistry factions,
            PlanetGeography geography,CampaignVictory victory,HeadquartersStreamer headquarters,
            Func<Vector3D> playerDirection,Func<TerritoryRecord,bool> markHQ,Action showVictory,
            ConquestControlsView settings,PoliticalSimulation campaign,Func<Installation,bool> siteGps,
            Action<string> log,SystemCampaign universe=null,string homeName="EarthLike"):base("Conquest.StrategicWorkspace",new Vector2(.5f,.5f),new Vector2(.995f,.945f),Vector4.One)
        {
            this.data=data;this.geography=geography;this.settings=settings;this.campaign=campaign;this.factions=factions;this.universe=universe;this.homeName=homeName;
            EnabledBackgroundFade=true;CloseOnEscape=true;CloseButtonEnabled=true;DrawMouseCursor=true;
            PausesGameInSinglePlayer=!data.Starter;
            if(campaign==null)
                legacy=new PlanetaryConquestView(data,geometry,factions,geography,victory,headquarters,
                    playerDirection,markHQ,()=>{Close();showVictory();});
            else planetMap=new PoliticalSimulationView(data,geometry,factions,geography,campaign,siteGps,homeName);
            system=new SystemConquestView(data,factions,campaign,OpenBody,universe);
            terrain=new BodyTerrainView(log);
        }

        public void OpenEarth()
        {
            earthSelected=true;ClearSecondary();terrain.Clear();Switch(Scope.Planet);
        }

        private void OpenBody(SystemConquestCatalog.Body body)
        {
            if(body.Id==data.PlanetId){OpenEarth();return;}
            earthSelected=false;ClearSecondary();terrain.Clear();
            var front=universe==null?null:universe.Find(body.Id);
            if(front==null)terrain.Open(body);
            else
            {
                secondaryName=body.Name;
                front.Simulation.ReturnToLive();
                secondary=new PoliticalSimulationView(front.Data,front.Geometry,factions,null,front.Simulation,null,body.Name);
                secondary.Open();
            }
            Switch(Scope.Planet);
        }

        private void ClearSecondary(){if(secondary!=null){secondary.Dispose();secondary=null;}secondaryName=null;}

        private void Switch(Scope next)
        {
            if(scope==next)return;
            if(planetMap!=null)planetMap.StopAdvancing();
            if(secondary!=null)secondary.StopAdvancing();
            scope=next;
            if(next==Scope.System)system.Open();
            else if(next==Scope.Settings)settings.Open();
            else if(earthSelected)
            {
                if(planetMap!=null)planetMap.Open();else legacy.Open();
            }
            else if(secondary!=null)secondary.Open();else terrain.Layout();
        }

        protected override void OnOpened()
        {
            HasDrawn=false;canvas.Prepare();scope=Scope.System;earthSelected=false;ClearSecondary();terrain.Clear();
            if(campaign!=null)campaign.ReturnToLive();if(planetMap!=null)planetMap.StopAdvancing();
            system.Open();MyLog.Default.WriteLineAndConsole("[MES-Conquest] SYSTEM MAP OPENED");
        }

        protected override void OnLayoutChanged()
        {
            if(legacy!=null)legacy.Layout();
            if(planetMap!=null)planetMap.Layout();
            if(secondary!=null)secondary.Layout();else terrain.Layout();
        }

        protected override void OnUpdate(bool hasFocus)
        {
            if(!hasFocus)return;

            if(scope==Scope.System){system.Update();return;}
            if(scope!=Scope.Planet)return;
            if(!earthSelected){if(secondary!=null)secondary.Update();else terrain.Update();return;}
            geography.Step(128);
            if(planetMap!=null)planetMap.Update();else legacy.Update();
        }

        protected override void OnHandleInput()
        {
            Vector2 cursor;
            if(MyAPIGateway.Input==null||!MyScreenSpace.TryGetCursorPosition(out cursor))return;
            if(MyAPIGateway.Input.IsNewLeftMousePressed())
            {
                if(SystemTab.Contains(cursor)){Switch(Scope.System);return;}
                if(PlanetTab.Contains(cursor)&&(earthSelected||secondary!=null||terrain.HasBody)){Switch(Scope.Planet);return;}
                if(SettingsTab.Contains(cursor)){Switch(Scope.Settings);return;}
            }
            if(scope==Scope.System)system.Input(cursor);
            else if(scope==Scope.Settings)settings.Input(cursor);
            else if(!earthSelected){if(secondary!=null)secondary.Input(cursor);else terrain.Input(cursor);}
            else if(planetMap!=null)planetMap.Input(cursor);
            else legacy.Input(cursor);
        }

        protected override void OnDraw(float transitionAlpha)
        {
            HasDrawn=true;canvas.Alpha=transitionAlpha;
            Vector2 cursor=Vector2.Zero;canvas.HasCursor=HasFocus&&MyScreenSpace.TryGetCursorPosition(out cursor);
            if(canvas.HasCursor)canvas.Cursor=cursor;
            canvas.WorkspaceShell();
            canvas.CommandPanel(new ConquestRect(.024f,.030f,.053f,.063f));
            canvas.Text("CQ",.040f,.045f,.036f,.87f,Color.White);
            canvas.Text("CONQUEST / "+(scope==Scope.System?"SYSTEM MAP":scope==Scope.Planet?"PLANET MAP":"SETTINGS"),
                .090f,.027f,.455f,1.00f,Color.White);
            canvas.Text(scope==Scope.Planet?(earthSelected?homeName:secondaryName??terrain.Name):"Strategic command",.091f,.066f,.349f,.66f,ConquestCanvas.Muted);
            canvas.Text(universe!=null&&universe.Turn>=0?"SYSTEM TURN "+universe.Turn+"  /  "+universe.FrontCount+" FRONTS":campaign!=null&&campaign.Available?homeName.ToUpperInvariant()+"  /  LIVE":data.VictoryAchieved?"EARTHLIKE  /  VICTORY":"STRATEGIC COMMAND",
                .563f,.043f,.350f,.64f,ConquestCanvas.Muted);
            canvas.Rect(new ConquestRect(.045f,.151f,.91f,.001f),ConquestCanvas.Hairline);
            canvas.Button(SystemTab,"System Map",scope==Scope.System);
            if(earthSelected||secondary!=null||terrain.HasBody)
                canvas.Button(PlanetTab,"Planet Map",scope==Scope.Planet);
            else canvas.Button(PlanetTab,"Planet Map",false,false);
            canvas.Button(SettingsTab,"Settings",scope==Scope.Settings);
            if(scope==Scope.System)system.Draw(canvas);
            else if(scope==Scope.Settings)settings.Draw(canvas);
            else if(!earthSelected){if(secondary!=null)secondary.Draw(canvas);else terrain.Draw(canvas);}
            else if(planetMap!=null)planetMap.Draw(canvas);
            else legacy.Draw(canvas);
            canvas.Rect(new ConquestRect(.045f,.918f,.91f,.001f),ConquestCanvas.Hairline);
            canvas.Text("MES: CONQUEST     |     Esc closes this window",.045f,.925f,.9f,.59f,ConquestCanvas.Muted);
        }

        public void Dispose()
        {if(legacy!=null)legacy.Dispose();if(planetMap!=null)planetMap.Dispose();ClearSecondary();terrain.Clear();}
    }

    // Other planets show their own terrain. They do not inherit EarthLike's simulation.
    internal sealed class BodyTerrainView
    {
        private readonly Action<string> log;
        private readonly PlanetMapViewport viewport=new PlanetMapViewport();
        private SystemConquestCatalog.Body body;
        private PlanetGeography geography;
        private ConquestRect map;
        private bool dragging;
        private Vector2 start,origin;
        private static readonly ConquestRect Reset=new ConquestRect(.045f,.842f,.16f,.043f);
        public BodyTerrainView(Action<string> log){this.log=log;}
        public bool HasBody {get{return body!=null;}}
        public string Name {get{return body==null?"":body.Name;}}
        public void Open(SystemConquestCatalog.Body next)
        {
            if(body!=null&&body.Id==next.Id){dragging=false;return;}
            Clear();body=next;viewport.Reset();
            if(next.Entity!=null&&!next.Entity.MarkedForClose)
                try{geography=new PlanetGeography(new EarthPlanet(next.Entity),log,false);}catch(Exception e){log("PLANET TERRAIN PREVIEW FAILED "+next.Name+" "+e.Message);}
            Layout();
        }
        public void Clear()
        {
            if(geography!=null)geography.Dispose();
            geography=null;body=null;dragging=false;
        }
        public void Layout()
        {map=ConquestRect.FitMap(new ConquestRect(.045f,.225f,.91f,.59f),MyScreenSpace.NormalizedSizeToPixels(new Vector2(1,1)));}
        public void Update(){if(geography!=null&&body!=null&&!body.Entity.MarkedForClose)geography.Step(768);}
        private Vector2 Local(Vector2 point){return new Vector2((point.X-map.X)/map.W,(point.Y-map.Y)/map.H);}
        public void Input(Vector2 cursor)
        {
            var input=MyAPIGateway.Input;if(input==null)return;
            if(input.IsNewLeftMousePressed()&&Reset.Contains(cursor)){viewport.Reset();return;}
            if(input.IsNewRightMousePressed()&&map.Contains(cursor)){dragging=true;start=Local(cursor);origin=viewport.Origin;}
            if(!input.IsRightMousePressed())dragging=false;
            if(dragging)viewport.Pan(origin,Local(cursor)-start);
            int wheel=input.DeltaMouseScrollWheelValue();
            if(wheel!=0&&map.Contains(cursor)&&!dragging)viewport.ChangeZoom(Math.Sign(wheel),Local(cursor));
        }
        public void Draw(ConquestCanvas c)
        {
            if(body==null)return;
            c.CommandPanel(new ConquestRect(.023f,.164f,.954f,.741f));
            c.Section(body.Name+" / TERRAIN MAP",.045f,.176f,.91f,Color.White);
            c.Rect(map,ConquestCanvas.Ink);
            if(geography!=null&&geography.Ready)
            {var t=geography.Texture;c.Texture(t.MaterialId,map,viewport.Crop(t.Size.X,t.Size.Y));}
            else c.Text(geography==null?"Terrain is unavailable.":geography.Status,map.X+.02f,map.Y+.025f,map.W-.04f,.72f,ConquestCanvas.Muted);
            c.Button(Reset,"Reset map");
            c.Text("Wheel zoom  /  RMB pan  /  No conquest campaign on this body",.225f,.853f,.70f,.68f,ConquestCanvas.Muted);
        }
    }
}
