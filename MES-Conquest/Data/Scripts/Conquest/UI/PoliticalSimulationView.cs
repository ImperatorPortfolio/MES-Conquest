using System;
using System.Globalization;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    // One admin tab: the real planet image with isolated forecast ownership and an event log.
    internal sealed class PoliticalSimulationView : IDisposable
    {
        private readonly PoliticalSimulation simulation;
        private readonly CampaignData data;
        private readonly FactionRegistry factions;
        private readonly PlanetGeography geography;
        private readonly PoliticalMapTexture political;
        private readonly PlanetMapViewport viewport=new PlanetMapViewport();
        private int selected,logPage;
        private bool showDecisions;
        private string exportFeedback="";
        private static readonly ConquestRect AuditToggle=new ConquestRect(.70f,.217f,.12f,.032f),ExportAudit=new ConquestRect(.83f,.217f,.12f,.032f);
        private bool dragging;
        private Vector2 dragStart,dragOrigin;
        private string feedback="";
        private ConquestRect map=new ConquestRect(.045f,.242f,.62f,.42f);
        private const int LogPageSize=12;
        private static readonly ConquestRect Back=new ConquestRect(.045f,.164f,.12f,.045f),
            Forward=new ConquestRect(.17f,.164f,.145f,.045f),AdvanceTen=new ConquestRect(.32f,.164f,.085f,.045f),Reset=new ConquestRect(.53f,.164f,.135f,.045f),
            PrevLog=new ConquestRect(.70f,.79f,.12f,.04f),NextLog=new ConquestRect(.83f,.79f,.12f,.04f),
            PrevFaction=new ConquestRect(.045f,.704f,.12f,.04f),NextFaction=new ConquestRect(.17f,.704f,.12f,.04f),
            Focus=new ConquestRect(.49f,.704f,.175f,.04f);
        public PoliticalSimulationView(CampaignData data,SphericalTerritories geometry,FactionRegistry factions,
            PlanetGeography geography,PoliticalSimulation simulation)
        {
            this.data=data;this.factions=factions;this.geography=geography;this.simulation=simulation;
            political=new PoliticalMapTexture(data,geometry,factions,simulation);
        }
        public void Open()
        {
            if(!simulation.Authorized)return;
            dragging=false;feedback="";Layout();
            if(!simulation.Started&&!simulation.Reset())feedback="Waiting for commissioned HQs.";
        }
        public void Layout()
        {
            Vector2 unit=MyScreenSpace.NormalizedSizeToPixels(new Vector2(1,1));
            float width=Math.Min(.62f,.84f*unit.Y/Math.Max(1,unit.X));
            map=new ConquestRect(.045f+(.62f-width)/2,.242f,width,width*unit.X/(2*Math.Max(1,unit.Y)));
        }
        public void Update(){if(simulation.Authorized&&simulation.Started)political.Step();}
        private Vector2 Local(Vector2 p){return new Vector2((p.X-map.X)/map.W,(p.Y-map.Y)/map.H);}
        private System.Collections.Generic.List<string> LogLines {get{return showDecisions?simulation.Current.Decisions:simulation.Current.Events;}}
        private int LastLogPage {get{return !simulation.Started?0:Math.Max(0,(LogLines.Count-1)/LogPageSize);}}
        public void Input(Vector2 cursor)
        {
            if(!simulation.Authorized)return;
            var input=MyAPIGateway.Input;if(input==null)return;
            if(input.IsNewRightMousePressed()&&map.Contains(cursor)){dragging=true;dragStart=Local(cursor);dragOrigin=viewport.Origin;}
            if(!input.IsRightMousePressed())dragging=false;
            if(dragging)viewport.Pan(dragOrigin,Local(cursor)-dragStart);
            int wheel=input.DeltaMouseScrollWheelValue();
            if(wheel!=0&&map.Contains(cursor)&&!dragging)viewport.ChangeZoom(Math.Sign(wheel),Local(cursor));
            if(!input.IsNewLeftMousePressed())return;
            if(Reset.Contains(cursor))
            {
                if(simulation.Reset()){selected=logPage=0;viewport.Reset();feedback="New forecast from current live HQs.";}
                else feedback="No commissioned HQs available.";
                return;
            }
            if(!simulation.Started)return;
            if(Back.Contains(cursor)){if(simulation.Back()){logPage=0;feedback="Reviewing stored round.";}return;}
            if(Forward.Contains(cursor))
            {
                bool replay=simulation.Round<simulation.Latest;
                if(simulation.Forward())
                {
                    logPage=0;feedback=replay?"Reviewing stored round.":"Forecast round "+simulation.Round+" completed.";
                    if(!replay)
                    {
                        string message=simulation.Current.Events.Count>0?simulation.Current.Events[0]:feedback;
                        MyAPIGateway.Utilities.ShowNotification("Forecast "+simulation.Round+" | "+message,3500,"White");
                    }
                }
                return;
            }
            if(AdvanceTen.Contains(cursor))
            {
                int advanced=0;
                while(advanced<10&&simulation.CanAdvance&&simulation.Forward())advanced++;
                if(advanced>0){logPage=0;feedback="Advanced "+advanced+" rounds; now "+simulation.Round;}
                return;
            }
            if(AuditToggle.Contains(cursor)){showDecisions=!showDecisions;logPage=0;return;}
            if(ExportAudit.Contains(cursor)){exportFeedback=simulation.ExportAudit();return;}
            if(PrevLog.Contains(cursor)){logPage=Math.Max(0,logPage-1);return;}
            if(NextLog.Contains(cursor)){logPage=Math.Min(LastLogPage,logPage+1);return;}
            var state=simulation.Current;
            if(PrevFaction.Contains(cursor)){selected=Math.Max(0,selected-1);return;}
            if(NextFaction.Contains(cursor)){selected=Math.Min(state.Colonies.Count-1,selected+1);return;}
            if(Focus.Contains(cursor))
            {
                viewport.Reset();viewport.ChangeZoom(1,new Vector2(.5f,.5f));viewport.ChangeZoom(1,new Vector2(.5f,.5f));
                viewport.Centre(PlanetMapProjection.Coordinates(state.Colonies[selected].Centre));return;
            }
            if(map.Contains(cursor)&&!dragging)
            {
                int slot=simulation.Classify(viewport.Direction(Local(cursor)));
                for(int i=0;i<state.Colonies.Count;i++)if(state.Colonies[i].Slot==slot){selected=i;break;}
            }
        }
        public void Draw(ConquestCanvas c)
        {
            if(!simulation.Authorized)return;
            c.Button(Back,"< Previous round",false,simulation.CanBack);
            c.Button(Forward,simulation.Round<simulation.Latest?"Next stored round >":"Simulate +1 round >",false,simulation.CanAdvance);
            c.Button(AdvanceTen,"+10 rounds",false,simulation.CanAdvance);
            c.Text("ROUND "+simulation.Round+" / "+Math.Max(0,simulation.Latest),.41f,.175f,.115f,.78f,ConquestCanvas.Gold);
            c.Button(Reset,"Restart forecast");
            c.Text("ADMIN FORECAST ONLY — LIVE WORLD UNCHANGED",.045f,.215f,.62f,.64f,ConquestCanvas.Gold);
            c.Rect(map,ConquestCanvas.Ink);
            if(geography.Ready)
            {var texture=geography.Texture;c.Texture(texture.MaterialId,map,viewport.Crop(texture.Size.X,texture.Size.Y));}
            if(!simulation.Started)
            {c.Text("No commissioned HQs. Restart once ready.",.05f,.69f,.62f,.75f,Color.White);return;}
            political.Draw(c,map,viewport);
            var state=simulation.Current;
            using(MyScreenSpace.UsingScissorRectangle(map.Bounds,MyScreenSpaceLayer.BelowHud))
            {
                for(int i=0;i<state.Colonies.Count;i++)
                {
                    var colony=state.Colonies[i];Vector2 pos;
                    Color color=factions.StarterColor(data.Territories[colony.Slot]);
                    if(i==selected||viewport.Zoom>=2)
                        foreach(var point in colony.Holding.Points)
                            if(viewport.Project(PlanetMapProjection.Coordinates(point),map,out pos))
                                c.Marker(pos,2,color,false);
                    if(viewport.Project(PlanetMapProjection.Coordinates(colony.Centre),map,out pos))
                    {
                        c.Marker(pos,4,color,i==selected);
                        c.MapLabel(colony.Tag,new Vector2(pos.X+.008f,pos.Y-.008f),.10f,color);
                    }
                }
            }
            c.Text("Wheel zoom / RMB pan / Select territory",map.X,map.Y+map.H+.006f,map.W,.60f,ConquestCanvas.Muted);
            c.Rect(new ConquestRect(.045f,.69f,.62f,.001f),ConquestCanvas.Hairline);
            c.Button(PrevFaction,"< Faction",false,selected>0);
            c.Button(NextFaction,"Faction >",false,selected+1<state.Colonies.Count);
            c.Button(Focus,"Focus selected HQ");
            var f=state.Colonies[selected];
            Color owner=factions.StarterColor(data.Territories[f.Slot]);
            c.Text(f.Name,.045f,.754f,.62f,.82f,owner);
            c.Text("Treasury "+PoliticalSimulation.Money(f.Credits)+"  |  Net income "+PoliticalSimulation.Money(f.Income-f.Upkeep)+"/round",.045f,.786f,.62f,.66f,Color.White);
            c.Text("Mines "+f.Mines+"/16  |  Forts "+f.Holding.Points.Length+"/12"+(f.RetiringForts>0?" (+1 retiring)":"")+"  |  Area "+simulation.Area(f).ToString("N1",CultureInfo.InvariantCulture)+" km²",.045f,.816f,.62f,.66f,Color.White);
            c.Text("Projects: "+(f.MineRemaining>0?"Mine "+f.MineRemaining+"r  ":"")+(f.FrontierRemaining>0?(f.PendingRetire>0?"Relocate fort ":f.TargetForts+" new forts ")+f.FrontierRemaining+"r  ":"")+(f.RetireRemaining>0?"Retire "+f.RetiringForts+" forts":"")+(f.MineRemaining+f.FrontierRemaining+f.RetireRemaining==0?f.FrontierStatus:""),.045f,.846f,.62f,.64f,ConquestCanvas.Muted);
            int enemies=0,friends=0;
            for(int i=0;i<state.Colonies.Count;i++){if(state.Relations[selected,i]<0)enemies++;else if(state.Relations[selected,i]>0)friends++;}
            c.Text("Diplomacy: "+enemies+" at war / "+friends+" friendly  |  "+feedback,.045f,.877f,.62f,.62f,ConquestCanvas.Muted);
            c.Rect(new ConquestRect(.682f,.18f,.001f,.72f),ConquestCanvas.Hairline);
            c.Text((showDecisions?"AI DECISIONS":"ROUND EVENTS")+" / "+LogLines.Count,.70f,.18f,.25f,.85f,Color.White);
            c.Button(AuditToggle,showDecisions?"Show events":"AI choices",showDecisions);
            c.Button(ExportAudit,"Export log");
            for(int i=0;i<LogPageSize&&logPage*LogPageSize+i<LogLines.Count;i++)
            {
                string message=LogLines[logPage*LogPageSize+i];
                float y=.255f+i*.042f;
                c.Text(message,.70f,y,.25f,.64f,Color.White);
                c.Rect(new ConquestRect(.70f,y+.034f,.25f,.0006f),ConquestCanvas.Hairline);
            }
            c.Button(PrevLog,"< Events",false,logPage>0);c.Button(NextLog,"Events >",false,logPage<LastLogPage);
            c.Text("Page "+(logPage+1)+"/"+(LastLogPage+1),.70f,.84f,.25f,.62f,ConquestCanvas.Muted);
            c.Text(string.IsNullOrEmpty(exportFeedback)?"Forecast only; combat not active.":exportFeedback,.70f,.877f,.25f,.58f,ConquestCanvas.Gold);
        }
        public void Dispose(){political.Dispose();}
    }
}
