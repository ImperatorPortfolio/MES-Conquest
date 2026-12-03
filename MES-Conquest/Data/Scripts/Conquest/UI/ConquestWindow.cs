using System;
using Sandbox.ModAPI;
using VRage.Utils;
using VRageMath;

namespace Conquest
{
    // Shell owns screen focus, tabs and lifetime. Views own their respective scope.
    internal sealed class ConquestWindow : MyModScreen, IDisposable
    {
        private enum Scope { Planetary,System,Controls,Simulation }
        private Scope scope;
        private readonly CampaignData data;
        private readonly PlanetGeography geography;
        private readonly PlanetaryConquestView planetary;
        private readonly SystemConquestView system;
        private readonly ConquestControlsView controls;
        private readonly PoliticalSimulation simulation;
        private readonly PoliticalSimulationView forecast;
        private static readonly ConquestRect SimulationTab=new ConquestRect(.635f,.109f,.22f,.041f);
        private readonly ConquestCanvas canvas=new ConquestCanvas();
        private static readonly ConquestRect PlanetTab=new ConquestRect(.045f,.109f,.205f,.041f),
            SystemTab=new ConquestRect(.255f,.109f,.205f,.041f),
            ControlsTab=new ConquestRect(.465f,.109f,.165f,.041f);
        public bool HasDrawn {get;private set;}
        public ConquestWindow(CampaignData data,SphericalTerritories geometry,FactionRegistry factions,
            PlanetGeography geography,CampaignVictory victory,HeadquartersStreamer headquarters,
            Func<Vector3D> playerDirection,Func<TerritoryRecord,bool> markHQ,Action showVictory,
            ConquestControlsView controls,PoliticalSimulation simulation):base("Conquest.StrategicWorkspace",new Vector2(.5f,.5f),new Vector2(.95f,.91f),Vector4.One)
        {
            this.data=data;this.geography=geography;this.controls=controls;
            EnabledBackgroundFade=true;CloseOnEscape=true;CloseButtonEnabled=true;
            DrawMouseCursor=true;PausesGameInSinglePlayer=true;
            planetary=new PlanetaryConquestView(data,geometry,factions,geography,victory,headquarters,
                playerDirection,markHQ,()=>{Close();showVictory();});
            system=new SystemConquestView(data,victory,()=>Switch(Scope.Planetary));
            this.simulation=simulation;
            if(simulation!=null)forecast=new PoliticalSimulationView(data,geometry,factions,geography,simulation);
        }
        private void Switch(Scope next)
        {
            if(next==Scope.Simulation&&(simulation==null||!simulation.Authorized))return;
            if(scope==next)return;scope=next;
            if(scope==Scope.Planetary)planetary.Open();else if(scope==Scope.System)system.Open();else if(scope==Scope.Simulation)forecast.Open();else controls.Open();
        }
        protected override void OnOpened()
        {
            if(scope==Scope.Simulation&&(simulation==null||!simulation.Authorized))scope=Scope.Planetary;
            HasDrawn=false;canvas.Prepare();
            if(scope==Scope.Planetary)planetary.Open();else if(scope==Scope.System)system.Open();else if(scope==Scope.Simulation)forecast.Open();else controls.Open();
            MyLog.Default.WriteLineAndConsole("[MES-Conquest] STRATEGIC WORKSPACE OPENED");
        }
        protected override void OnLayoutChanged(){planetary.Layout();if(forecast!=null)forecast.Layout();}
        protected override void OnUpdate(bool hasFocus)
        {
            if(!hasFocus)return;
            if(scope==Scope.Simulation&&!simulation.Authorized)Switch(Scope.Planetary);
            // While the native screen pauses simulation its update still runs; use one producer.
            geography.Step(128);
            if(scope==Scope.Planetary)planetary.Update();else if(scope==Scope.Simulation)forecast.Update();
        }
        protected override void OnHandleInput()
        {
            Vector2 cursor;
            if(MyAPIGateway.Input==null||!MyScreenSpace.TryGetCursorPosition(out cursor))return;
            if(MyAPIGateway.Input.IsNewLeftMousePressed())
            {
                if(PlanetTab.Contains(cursor)){Switch(Scope.Planetary);return;}
                if(SystemTab.Contains(cursor)){Switch(Scope.System);return;}
                if(ControlsTab.Contains(cursor)){Switch(Scope.Controls);return;}
                if(SimulationTab.Contains(cursor)&&simulation!=null&&simulation.Authorized){Switch(Scope.Simulation);return;}
            }
            if(scope==Scope.Planetary)planetary.Input(cursor);else if(scope==Scope.System)system.Input(cursor);else if(scope==Scope.Simulation)forecast.Input(cursor);else controls.Input(cursor);
        }
        protected override void OnDraw(float transitionAlpha)
        {
            HasDrawn=true;canvas.Alpha=transitionAlpha;
            Vector2 cursor=Vector2.Zero;canvas.HasCursor=HasFocus&&MyScreenSpace.TryGetCursorPosition(out cursor);
            // Definite assignment even if HasFocus is false.
            if(canvas.HasCursor)canvas.Cursor=cursor;
            // MyModScreen draws the game's own background and close button.
            canvas.Text("CONQUEST  /  STRATEGIC COMMAND",.045f,.062f,.65f,1.10f,Color.White);
            canvas.Text(data.Starter?"STARTER CAMPAIGN":data.VictoryAchieved?"EARTHLIKE VICTORY":"CAMPAIGN ACTIVE",.70f,.073f,.20f,.68f,data.VictoryAchieved?ConquestCanvas.Gold:ConquestCanvas.Muted);
            canvas.Rect(new ConquestRect(.045f,.151f,.91f,.001f),ConquestCanvas.Hairline);
            canvas.Button(PlanetTab,"Planetary conquest",scope==Scope.Planetary);
            canvas.Button(SystemTab,"System conquest",scope==Scope.System);
            canvas.Button(ControlsTab,"Controls",scope==Scope.Controls);
            if(simulation!=null&&simulation.Authorized)canvas.Button(SimulationTab,"Admin simulation",scope==Scope.Simulation);
            if(scope==Scope.Planetary)planetary.Draw(canvas);else if(scope==Scope.System)system.Draw(canvas);else if(scope==Scope.Simulation){if(simulation.Authorized)forecast.Draw(canvas);}else controls.Draw(canvas);
            canvas.Rect(new ConquestRect(.045f,.918f,.91f,.001f),ConquestCanvas.Hairline);
            canvas.Text("MES: CONQUEST   /   ESC to close",.045f,.925f,.9f,.59f,ConquestCanvas.Muted);
        }
        public void Dispose(){planetary.Dispose();if(forecast!=null)forecast.Dispose();}
    }
}
