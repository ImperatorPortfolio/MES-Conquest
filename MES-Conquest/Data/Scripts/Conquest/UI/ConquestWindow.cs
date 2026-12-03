using System;
using Sandbox.ModAPI;
using VRage.Utils;
using VRageMath;

namespace Conquest
{
    // Shell owns screen focus, tabs and lifetime. Views own their respective scope.
    internal sealed class ConquestWindow : MyModScreen, IDisposable
    {
        private enum Scope { Planetary,System }
        private Scope scope;
        private readonly CampaignData data;
        private readonly PlanetGeography geography;
        private readonly PlanetaryConquestView planetary;
        private readonly SystemConquestView system;
        private readonly ConquestCanvas canvas=new ConquestCanvas();
        private static readonly ConquestRect PlanetTab=new ConquestRect(.045f,.116f,.205f,.045f),
            SystemTab=new ConquestRect(.26f,.116f,.205f,.045f),
            CloseTab=new ConquestRect(.865f,.116f,.085f,.045f);
        public bool HasDrawn {get;private set;}
        public ConquestWindow(CampaignData data,SphericalTerritories geometry,FactionRegistry factions,
            PlanetGeography geography,CampaignVictory victory,HeadquartersStreamer headquarters,
            Func<Vector3D> playerDirection,Func<TerritoryRecord,bool> markHQ,Action showVictory):base("Conquest.StrategicWorkspace")
        {
            this.data=data;this.geography=geography;
            EnabledBackgroundFade=true;CloseOnEscape=true;DrawMouseCursor=true;PausesGameInSinglePlayer=true;
            planetary=new PlanetaryConquestView(data,geometry,factions,geography,victory,headquarters,
                playerDirection,markHQ,()=>{Close();showVictory();});
            system=new SystemConquestView(data,victory,()=>Switch(Scope.Planetary));
        }
        private void Switch(Scope next)
        {
            if(scope==next)return;scope=next;
            if(scope==Scope.Planetary)planetary.Open();else system.Open();
        }
        protected override void OnOpened()
        {
            HasDrawn=false;
            if(scope==Scope.Planetary)planetary.Open();else system.Open();
            MyLog.Default.WriteLineAndConsole("[MES-Conquest] STRATEGIC WORKSPACE OPENED");
        }
        protected override void OnLayoutChanged(){planetary.Layout();}
        protected override void OnUpdate(bool hasFocus)
        {
            if(!hasFocus)return;
            // While the native screen pauses simulation its update still runs; use one producer.
            geography.Step(128);
            if(scope==Scope.Planetary)planetary.Update();
        }
        protected override void OnHandleInput()
        {
            Vector2 cursor;
            if(MyAPIGateway.Input==null||!MyScreenSpace.TryGetCursorPosition(out cursor))return;
            if(MyAPIGateway.Input.IsNewLeftMousePressed())
            {
                if(CloseTab.Contains(cursor)){Close();return;}
                if(PlanetTab.Contains(cursor)){Switch(Scope.Planetary);return;}
                if(SystemTab.Contains(cursor)){Switch(Scope.System);return;}
            }
            if(scope==Scope.Planetary)planetary.Input(cursor);else system.Input(cursor);
        }
        protected override void OnDraw(float transitionAlpha)
        {
            HasDrawn=true;canvas.Alpha=transitionAlpha;
            Vector2 cursor=Vector2.Zero;canvas.HasCursor=HasFocus&&MyScreenSpace.TryGetCursorPosition(out cursor);
            // Definite assignment even if HasFocus is false.
            if(canvas.HasCursor)canvas.Cursor=cursor;
            canvas.Rect(new ConquestRect(.025f,.045f,.95f,.91f),ConquestCanvas.Background);
            canvas.Text("CONQUEST  /  STRATEGIC COMMAND",.045f,.058f,.68f,1.08f,Color.White);
            canvas.Text(data.VictoryAchieved?"EARTHLIKE VICTORY":"CAMPAIGN ACTIVE",.72f,.069f,.23f,.72f,data.VictoryAchieved?ConquestCanvas.Gold:ConquestCanvas.Muted);
            canvas.Button(PlanetTab,"Planetary conquest",scope==Scope.Planetary);
            canvas.Button(SystemTab,"System conquest",scope==Scope.System);
            canvas.Button(CloseTab,"Close");
            if(scope==Scope.Planetary)planetary.Draw(canvas);else system.Draw(canvas);
            canvas.Text("MES: CONQUEST   /   ESC to close",.045f,.929f,.9f,.60f,ConquestCanvas.Muted);
        }
        public void Dispose(){planetary.Dispose();}
    }
}
