using System;
using System.Globalization;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed class PlanetaryConquestView : IDisposable
    {
        private enum Mode { Combined,Political,Terrain,Military }
        private static readonly string[] Modes={"Combined","Political","Terrain","Military"};
        private static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        private readonly CampaignData data;
        private readonly SphericalTerritories geometry;
        private readonly FactionRegistry factions;
        private readonly PlanetGeography geography;
        private readonly CampaignVictory victory;
        private readonly HeadquartersStreamer headquarters;
        private readonly Func<Vector3D> playerDirection;
        private readonly Func<TerritoryRecord,bool> markHQ;
        private readonly Action showVictory;
        private readonly PoliticalMapTexture political;
        private readonly PlanetMapViewport viewport=new PlanetMapViewport();
        private Mode mode;
        private int selected;
        private bool dragging,selectionInitialized;
        private Vector2 dragStart,dragOrigin;
        private string feedback="";
        private ConquestRect map=new ConquestRect(.045f,.235f,.62f,.415f);
        private static readonly ConquestRect ResetButton=new ConquestRect(.045f,.735f,.115f,.039f),
            CentreButton=new ConquestRect(.17f,.735f,.15f,.039f),GpsButton=new ConquestRect(.70f,.805f,.25f,.044f),
            VictoryButton=new ConquestRect(.70f,.86f,.25f,.043f);
        private static ConquestRect ModeButton(int i){return new ConquestRect(.045f+i*.155f,.18f,.148f,.043f);}
        private static ConquestRect RegionRow(int i){return new ConquestRect(.70f,.242f+i*.039f,.25f,.036f);}
        public PlanetaryConquestView(CampaignData data,SphericalTerritories geometry,FactionRegistry factions,
            PlanetGeography geography,CampaignVictory victory,HeadquartersStreamer headquarters,
            Func<Vector3D> playerDirection,Func<TerritoryRecord,bool> markHQ,Action showVictory)
        {
            this.data=data;this.geometry=geometry;this.factions=factions;this.geography=geography;
            this.victory=victory;this.headquarters=headquarters;this.playerDirection=playerDirection;
            this.markHQ=markHQ;this.showVictory=showVictory;
            political=new PoliticalMapTexture(data,geometry,factions);
        }
        public void Open()
        {
            Layout();dragging=false;feedback="";
            if(!selectionInitialized)
            {
                Vector3D d=playerDirection();if(d.LengthSquared()>0)selected=geometry.Classify(d);
                selectionInitialized=true;
            }
        }
        public void Layout()
        {
            Vector2 pixels=MyScreenSpace.NormalizedSizeToPixels(new Vector2(.62f,.46f));
            float height=Math.Min(.46f,.46f*pixels.X/(2*Math.Max(1,pixels.Y)));
            map=new ConquestRect(.045f,.235f,.62f,height);
        }
        public void Update(){political.Step();}
        private Vector2 Local(Vector2 p){return new Vector2((p.X-map.X)/map.W,(p.Y-map.Y)/map.H);}
        public void Input(Vector2 cursor)
        {
            var input=MyAPIGateway.Input;if(input==null)return;
            if(input.IsNewRightMousePressed()&&map.Contains(cursor)){dragging=true;dragStart=Local(cursor);dragOrigin=viewport.Origin;}
            if(!input.IsRightMousePressed())dragging=false;
            if(dragging)viewport.Pan(dragOrigin,Local(cursor)-dragStart);
            int wheel=input.DeltaMouseScrollWheelValue();
            if(wheel!=0&&map.Contains(cursor)&&!dragging)viewport.ChangeZoom(Math.Sign(wheel),Local(cursor));
            if(!input.IsNewLeftMousePressed())return;
            for(int i=0;i<Modes.Length;i++)if(ModeButton(i).Contains(cursor)){mode=(Mode)i;return;}
            for(int i=0;i<data.Territories.Count;i++)if(RegionRow(i).Contains(cursor)){selected=i;feedback="";return;}
            if(ResetButton.Contains(cursor)){viewport.Reset();return;}
            if(CentreButton.Contains(cursor))
            {
                Vector3D d=playerDirection();
                if(d.LengthSquared()>0){viewport.Centre(PlanetMapProjection.Coordinates(d));selected=geometry.Classify(d);}
                else feedback="Player is outside EarthLike.";
                return;
            }
            if(GpsButton.Contains(cursor))
            {
                var r=data.Territories[selected];
                if(r.HasHeadquarters)feedback=markHQ(r)?"HQ GPS created / updated.":"GPS rejected; check log.";
                return;
            }
            if(VictoryButton.Contains(cursor)&&data.VictoryAchieved){showVictory();return;}
            if(map.Contains(cursor)&&!dragging){selected=geometry.Classify(viewport.Direction(Local(cursor)));feedback="";}
        }
        public void Draw(ConquestCanvas c)
        {
            for(int i=0;i<Modes.Length;i++)c.Button(ModeButton(i),Modes[i],(int)mode==i);
            c.Rect(map,new Color(28,38,47));
            bool terrain=mode!=Mode.Political;
            if(terrain&&geography.Ready)
            {
                var texture=geography.Texture;
                c.Texture(texture.MaterialId,map,viewport.Crop(texture.Size.X,texture.Size.Y));
            }
            if(mode!=Mode.Terrain&&political.Ready)
                c.Texture(political.Texture.MaterialId,map,viewport.Crop(PoliticalMapTexture.Width,PoliticalMapTexture.Height));
            using(MyScreenSpace.UsingScissorRectangle(map.Bounds,MyScreenSpaceLayer.BelowHud))
            {
                DrawGrid(c);
                if(mode!=Mode.Terrain)
                {
                    for(int i=0;i<data.Territories.Count;i++)
                    {
                        var r=data.Territories[i];Vector2 p;
                        if(viewport.Project(PlanetMapProjection.Coordinates(geometry.Seed(i)),map,out p))
                            c.MapLabel(r.Id.ToString("00")+" "+(r.CapturedBy!=0?r.CapturedTag:r.AssignedTag),
                                p,.14f,i==selected?ConquestCanvas.Gold:Color.White);
                        if((mode==Mode.Military||mode==Mode.Combined||i==selected)&&r.HasHeadquarters)
                        {
                            Vector3D d=r.Headquarters()-new Vector3D(data.CentreX,data.CentreY,data.CentreZ);
                            if(viewport.Project(PlanetMapProjection.Coordinates(d),map,out p))
                            {
                                Color color=FactionRegistry.PoliticalColor(factions.Relationship(r));
                                c.Rect(new ConquestRect(p.X-.006f,p.Y-.008f,.012f,.016f),Color.Black);
                                c.Rect(new ConquestRect(p.X-.004f,p.Y-.005f,.008f,.010f),color);
                                c.MapLabel("HQ "+r.Id.ToString("00"),new Vector2(p.X+.008f,p.Y-.009f),.10f,i==selected?ConquestCanvas.Gold:Color.White);
                            }
                        }
                    }
                }
                Vector3D player=playerDirection();Vector2 pos;
                if(player.LengthSquared()>0&&viewport.Project(PlanetMapProjection.Coordinates(player),map,out pos))
                {
                    c.Rect(new ConquestRect(pos.X-.005f,pos.Y-.007f,.010f,.014f),Color.White);
                    c.MapLabel("YOU",new Vector2(pos.X+.008f,pos.Y),.08f,Color.White);
                }
            }
            c.Text(terrain?geography.Status:"Political ownership",.045f,.704f,.39f,.60f,ConquestCanvas.Muted);
            c.Text(mode==Mode.Terrain?"":political.Status,.435f,.704f,.23f,.58f,ConquestCanvas.Muted);
            c.Button(ResetButton,"Reset map");c.Button(CentreButton,"Centre on player",false,playerDirection().LengthSquared()>0);
            c.Text(viewport.Zoom+"x  |  Wheel zoom / RMB drag",.335f,.745f,.33f,.60f,ConquestCanvas.Muted);
            c.Rect(new ConquestRect(.045f,.80f,.62f,.102f),ConquestCanvas.Panel);
            c.Text("CAMPAIGN  /  "+victory.Secured+" of "+victory.Objectives+" objectives",.056f,.811f,.59f,.75f,Color.White);
            c.Text("Controlled "+victory.Controlled+" / "+data.Territories.Count+"   |   Hostile "+victory.Hostile+"   |   Unassigned "+victory.Unassigned,.056f,.846f,.59f,.68f,ConquestCanvas.Muted);
            c.Text("N at top  /  world longitude and latitude  /  square = HQ or player",.056f,.879f,.59f,.59f,ConquestCanvas.Muted);
            DrawSidebar(c);
        }
        private void DrawGrid(ConquestCanvas c)
        {
            for(int longitude=-150;longitude<=150;longitude+=30)
            {
                Vector2 p;if(!viewport.Project(new Vector2((longitude+180)/360f,viewport.Origin.Y),map,out p))continue;
                c.Rect(new ConquestRect(p.X,map.Y,.0007f,map.H),new Color(37,39,41,45));
                c.MapLabel(longitude.ToString(Inv)+"°",new Vector2(p.X+.002f,map.Y+.003f),.05f,ConquestCanvas.Muted);
            }
            for(int latitude=-60;latitude<=60;latitude+=30)
            {
                Vector2 p;if(!viewport.Project(new Vector2(viewport.Origin.X,(90-latitude)/180f),map,out p))continue;
                c.Rect(new ConquestRect(map.X,p.Y,map.W,.001f),new Color(37,39,41,45));
                c.MapLabel(latitude.ToString(Inv)+"°",new Vector2(map.X+.002f,p.Y+.002f),.05f,ConquestCanvas.Muted);
            }
        }
        private void DrawSidebar(ConquestCanvas c)
        {
            c.Rect(new ConquestRect(.685f,.18f,.28f,.737f),ConquestCanvas.Panel);
            c.Text("TERRITORIES",.70f,.195f,.25f,.84f,Color.White);
            for(int i=0;i<data.Territories.Count;i++)
            {
                var r=data.Territories[i];var row=RegionRow(i);
                c.Button(row,r.Id.ToString("00")+"  "+(r.CapturedBy!=0?r.CapturedTag:r.FactionId==0?"Unassigned":r.AssignedTag),selected==i);
                c.Rect(new ConquestRect(row.X+row.W-.014f,row.Y+.009f,.009f,.018f),FactionRegistry.PoliticalColor(factions.Relationship(r)));
            }
            var record=data.Territories[selected];Relation relation=factions.Relationship(record);
            c.Text("REGION "+record.Id.ToString("00")+"  /  "+relation,.70f,.568f,.25f,.78f,FactionRegistry.PoliticalColor(relation));
            c.Text(factions.Label(record),.70f,.603f,.25f,.68f,Color.White);
            c.Text(record.CapturedBy!=0?"Captured HQ":record.StrategicHeadquarters?"Strategic headquarters":"Territorial headquarters",.70f,.638f,.25f,.63f,ConquestCanvas.Muted);
            c.Text(headquarters.Status(record),.70f,.670f,.25f,.60f,Color.White);
            if(political.AreasReady)
            {
                double share=political.AreaFraction(selected),area=share*4*Math.PI*data.Radius*data.Radius/1000000;
                c.Text(area.ToString("N0",Inv)+" km²  /  "+(share*100).ToString("F1",Inv)+"%",.70f,.707f,.25f,.65f,Color.White);
            }
            else c.Text("Calculating region area",.70f,.707f,.25f,.62f,ConquestCanvas.Muted);
            if(record.HasHeadquarters)
            {
                Vector2 uv=PlanetMapProjection.Coordinates(record.Headquarters()-new Vector3D(data.CentreX,data.CentreY,data.CentreZ));
                c.Text("HQ "+(90-uv.Y*180).ToString("F1",Inv)+"° lat / "+(uv.X*360-180).ToString("F1",Inv)+"° lon",.70f,.742f,.25f,.60f,ConquestCanvas.Muted);
            }
            c.Text(feedback,.70f,.775f,.25f,.56f,ConquestCanvas.Gold);
            c.Button(GpsButton,"Set selected HQ GPS",false,record.HasHeadquarters);
            c.Button(VictoryButton,"Review campaign victory",false,data.VictoryAchieved);
        }
        public void Dispose(){political.Dispose();}
    }
}
