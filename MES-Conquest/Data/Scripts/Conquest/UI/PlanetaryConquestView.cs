using System;
using System.Globalization;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed class PlanetaryConquestView : IDisposable
    {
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
        private int selected=-1, page;
        private const int PageSize=6;
        private static readonly ConquestRect Previous=new ConquestRect(.755f,.480f,.095f,.035f),Next=new ConquestRect(.86f,.480f,.095f,.035f);
        private readonly System.Collections.Generic.List<int> visible=new System.Collections.Generic.List<int>();
        private void RefreshList()
        {
            visible.Clear();
            for(int i=0;i<data.Territories.Count;i++)if(!data.Starter||data.Territories[i].FactionId!=0)visible.Add(i);
            page=Math.Max(0,Math.Min(page,(visible.Count-1)/PageSize));
            if(!selectionInitialized&&selected<0&&visible.Count>0)selected=visible[0];
        }
        private Color OwnerColor(TerritoryRecord r){return data.Starter?factions.StarterColor(r):FactionRegistry.PoliticalColor(factions.Relationship(r));}
        private void Select(int index)
        {
            selected=index;feedback="";
            int row=visible.IndexOf(index);if(row>=0)page=row/PageSize;
        }
        private bool dragging,selectionInitialized,showIntel=true;
        private Vector2 dragStart,dragOrigin;
        private string feedback="";
        private ConquestRect map=new ConquestRect(.045f,.219f,.68f,.45f);
        private static readonly ConquestRect ResetButton=new ConquestRect(.045f,.775f,.12f,.037f),
            CentreButton=new ConquestRect(.17f,.775f,.16f,.037f),GpsButton=new ConquestRect(.755f,.814f,.20f,.037f),
            VictoryButton=new ConquestRect(.755f,.864f,.20f,.037f),
            IntelButton=new ConquestRect(.755f,.165f,.20f,.039f);
        private static ConquestRect RegionRow(int i){return new ConquestRect(.755f,.249f+i*.037f,.20f,.034f);}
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
            Layout();dragging=false;feedback="";RefreshList();
            if(!selectionInitialized)
            {
                Vector3D d=playerDirection();if(d.LengthSquared()>0&&geometry.Classify(d)>=0)Select(geometry.Classify(d));
                selectionInitialized=true;
            }
        }
        public void Layout()
        {
            float width=showIntel ? .68f : .91f;
            Vector2 unit=MyScreenSpace.NormalizedSizeToPixels(new Vector2(1,1));
            const float maxHeight=.515f;
            // Preserve a physical 2:1 atlas without stretching at other aspect ratios.
            width=Math.Min(width,2*maxHeight*unit.Y/Math.Max(1,unit.X));
            float height=width*unit.X/(2*Math.Max(1,unit.Y));
            float available=showIntel ? .68f : .91f;
            map=new ConquestRect(.045f+(available-width)/2,.219f,width,height);
        }
        public void Update(){RefreshList();political.Step();}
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
            if(IntelButton.Contains(cursor)){showIntel=!showIntel;dragging=false;Layout();return;}
            if(showIntel)
            {
                if(Previous.Contains(cursor)){page=Math.Max(0,page-1);return;}
                if(Next.Contains(cursor)){page=Math.Min(Math.Max(0,(visible.Count-1)/PageSize),page+1);return;}
                for(int i=0;i<PageSize&&page*PageSize+i<visible.Count;i++)
                    if(RegionRow(i).Contains(cursor)){Select(visible[page*PageSize+i]);return;}
            }
            if(ResetButton.Contains(cursor)){viewport.Reset();return;}
            if(CentreButton.Contains(cursor))
            {
                Vector3D d=playerDirection();
                if(d.LengthSquared()>0){viewport.Centre(PlanetMapProjection.Coordinates(d));Select(geometry.Classify(d));}
                else feedback="Player is outside EarthLike.";
                return;
            }
            if(showIntel&&selected>=0&&GpsButton.Contains(cursor))
            {
                var r=data.Territories[selected];
                if(r.HasHeadquarters)feedback=markHQ(r)?"HQ GPS created / updated.":"GPS rejected; check log.";
                return;
            }
            if(showIntel&&VictoryButton.Contains(cursor))
            {
                if(data.Starter&&selected>=0)
                {
                    Vector2 uv=PlanetMapProjection.Coordinates(geometry.Centre(selected));
                    if(viewport.Zoom<4){viewport.Reset();viewport.ChangeZoom(1,new Vector2(.5f,.5f));viewport.ChangeZoom(1,new Vector2(.5f,.5f));}
                    viewport.Centre(uv);return;
                }
                if(!data.Starter&&data.VictoryAchieved){showVictory();return;}
            }
            if(map.Contains(cursor)&&!dragging)
            {
                if(data.Starter)
                {
                    // Click the visible HQ symbol, including a pending site, or classify the surface.
                    Vector2 pixel=MyScreenSpace.NormalizedToPixels(cursor);
                    int hit=-1;float best=64;
                    foreach(int i in visible)
                    {
                        Vector2 pos;
                        if(!viewport.Project(PlanetMapProjection.Coordinates(geometry.Centre(i)),map,out pos))continue;
                        Vector2 delta=MyScreenSpace.NormalizedToPixels(pos)-pixel;
                        float distance=delta.LengthSquared();
                        if(distance<best){best=distance;hit=i;}
                    }
                    if(hit>=0){Select(hit);return;}
                }
                Select(geometry.Classify(viewport.Direction(Local(cursor))));
            }
        }
        public void Draw(ConquestCanvas c)
        {
            c.Text("EARTHLIKE  /  TERRITORIAL CONTROL",.045f,.176f,.68f,.84f,Color.White);
            c.Button(IntelButton,showIntel?"Hide intelligence":"Show intelligence",showIntel);
            c.Rect(map,ConquestCanvas.Ink);
            if(geography.Ready)
            {
                var texture=geography.Texture;
                c.Texture(texture.MaterialId,map,viewport.Crop(texture.Size.X,texture.Size.Y));
            }
            political.Draw(c,map,viewport);
            using(MyScreenSpace.UsingScissorRectangle(map.Bounds,MyScreenSpaceLayer.BelowHud))
            {
                DrawGrid(c);
                for(int i=0;i<data.Territories.Count;i++)
                {
                    var r=data.Territories[i];Vector2 p;
                    if(data.Starter)
                    {
                        if(r.FactionId==0)continue;
                        // Planned locations are visibly distinct, never a claimed political fill.
                        Vector3D centre=r.HasHeadquarters?geometry.Centre(i):geometry.Seed(i);
                        if(viewport.Project(PlanetMapProjection.Coordinates(centre),map,out p))
                        {
                            Color color=geometry.Claimed(i)?OwnerColor(r):ConquestCanvas.Muted;
                            c.Marker(p,5,color,i==selected);
                            c.MapLabel(r.AssignedTag+(geometry.Claimed(i)?"":r.HqBlocked?" / blocked":" / pending"),
                                new Vector2(p.X+.008f,p.Y-.010f),.14f,i==selected?ConquestCanvas.Gold:color);
                        }
                        continue;
                    }
                    if(viewport.Project(PlanetMapProjection.Coordinates(geometry.Seed(i)),map,out p))
                        c.MapLabel(r.Id.ToString("00")+" "+(r.CapturedBy!=0?r.CapturedTag:r.FactionId==0?"Unassigned":r.AssignedTag),
                            p,.14f,i==selected?ConquestCanvas.Gold:Color.White);
                    if(r.HasHeadquarters)
                    {
                        Vector3D d=r.Headquarters()-new Vector3D(data.CentreX,data.CentreY,data.CentreZ);
                        if(viewport.Project(PlanetMapProjection.Coordinates(d),map,out p))
                        {
                            Color color=FactionRegistry.PoliticalColor(factions.Relationship(r));
                            c.Marker(p,5,color,i==selected);
                            c.MapLabel("HQ "+r.Id.ToString("00"),new Vector2(p.X+.008f,p.Y-.009f),.10f,i==selected?ConquestCanvas.Gold:Color.White);
                        }
                    }
                }
                Vector3D player=playerDirection();Vector2 pos;
                if(player.LengthSquared()>0&&viewport.Project(PlanetMapProjection.Coordinates(player),map,out pos))
                {
                    c.Marker(pos,4,Color.White,false);
                    c.MapLabel("YOU",new Vector2(pos.X+.008f,pos.Y),.08f,Color.White);
                }
            }
            // Keep the map and its quiet caption together; no separate dashboard cards.
            float footerWidth=showIntel ? .68f : .91f;
            float captionY=map.Y+map.H+.006f;
            c.Text(geography.Status,map.X,captionY,map.W*.54f,.60f,ConquestCanvas.Muted);
            c.Text(political.Status,map.X+map.W*.56f,captionY,map.W*.44f,.60f,ConquestCanvas.Muted);
            c.Button(ResetButton,"Reset map");c.Button(CentreButton,"Centre on player",false,playerDirection().LengthSquared()>0);
            c.Text(viewport.Zoom+"x   /   Wheel zoom   /   RMB pan",.35f,.785f,footerWidth-.305f,.61f,ConquestCanvas.Muted);
            c.Rect(new ConquestRect(.045f,.821f,footerWidth,.001f),ConquestCanvas.Hairline);
            if(data.Starter)
            {
                int commissioned=0;foreach(int i in visible)if(geometry.Claimed(i))commissioned++;
                c.Text("FACTIONS  /  "+visible.Count+" of 12 participants",.045f,.833f,footerWidth,.76f,Color.White);
                c.Text("HQs commissioned "+commissioned+" / "+visible.Count+"   |   Starter radius 5 km   |   Unclaimed "+(100*(1-commissioned*geometry.StarterAreaFraction)).ToString("F1",Inv)+"%",.045f,.866f,footerWidth,.67f,ConquestCanvas.Muted);
            }
            else
            {
                c.Text("CAMPAIGN  /  "+victory.Secured+" of "+victory.Objectives+" objectives",.045f,.833f,footerWidth,.76f,data.VictoryAchieved?ConquestCanvas.Gold:Color.White);
                c.Text("Controlled "+victory.Controlled+" / "+data.Territories.Count+"   |   Hostile "+victory.Hostile+"   |   Unassigned "+victory.Unassigned,.045f,.866f,footerWidth,.69f,ConquestCanvas.Muted);
            }
            if(showIntel)DrawSidebar(c);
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
            c.Rect(new ConquestRect(.740f,.215f,.001f,.687f),ConquestCanvas.Hairline);
            c.Text(data.Starter?"FACTIONS":"TERRITORIES",.755f,.219f,.20f,.83f,Color.White);
            for(int i=0;i<PageSize&&page*PageSize+i<visible.Count;i++)
            {
                int index=visible[page*PageSize+i];var r=data.Territories[index];var row=RegionRow(i);
                c.ListRow(row,r.Id.ToString("00")+"  "+(r.CapturedBy!=0?r.CapturedTag:r.FactionId==0?"Unassigned":r.AssignedTag)+(data.Starter&&!geometry.Claimed(index)?r.HqBlocked?" / blocked":" / pending":""),
                    OwnerColor(r),selected==index);
            }
            c.Button(Previous,"Previous",false,page>0);c.Button(Next,"Next",false,(page+1)*PageSize<visible.Count);
            c.Text((page+1)+" / "+Math.Max(1,(visible.Count+PageSize-1)/PageSize),.755f,.522f,.20f,.57f,ConquestCanvas.Muted);
            c.Rect(new ConquestRect(.755f,.552f,.20f,.001f),ConquestCanvas.Hairline);
            if(selected<0){c.Text(visible.Count==0?"No participating factions":"Unclaimed / no faction selected",.755f,.568f,.20f,.72f,Color.White);return;}
            var record=data.Territories[selected];Relation relation=factions.Relationship(record);
            if(data.Starter)
            {
                c.Text(record.AssignedTag+" / "+relation,.755f,.568f,.20f,.78f,OwnerColor(record));
                c.Text(factions.Label(record),.755f,.603f,.20f,.68f,Color.White);
                c.Text(factions.Details(record),.755f,.638f,.20f,.60f,ConquestCanvas.Muted);
                c.Text("HQ Level I / "+(geometry.Claimed(selected)?"commissioned":"pending"),.755f,.671f,.20f,.66f,Color.White);
                c.Text(headquarters.Status(record),.755f,.706f,.20f,.60f,ConquestCanvas.Muted);
                double area=political.AreaFraction(selected)*4*Math.PI*data.Radius*data.Radius/1000000;
                c.Text(area.ToString("N1",Inv)+" km² / "+(geometry.Claimed(selected)?"5 km radius":"unclaimed"),.755f,.741f,.20f,.65f,Color.White);
                c.Text(feedback,.755f,.775f,.20f,.56f,ConquestCanvas.Gold);
                c.Button(GpsButton,"Set HQ GPS",false,record.HasHeadquarters);
                c.Button(VictoryButton,"Focus HQ on map");
                return;
            }
            c.Text("REGION "+record.Id.ToString("00")+"  /  "+relation,.755f,.568f,.20f,.78f,FactionRegistry.PoliticalColor(relation));
            c.Text(factions.Label(record),.755f,.603f,.20f,.68f,Color.White);
            c.Text(record.CapturedBy!=0?"Captured HQ":record.StrategicHeadquarters?"Strategic headquarters":"Territorial headquarters",.755f,.638f,.20f,.63f,ConquestCanvas.Muted);
            c.Text(headquarters.Status(record),.755f,.670f,.20f,.60f,Color.White);
            if(political.AreasReady)
            {
                double share=political.AreaFraction(selected),area=share*4*Math.PI*data.Radius*data.Radius/1000000;
                c.Text(area.ToString("N0",Inv)+" km²  /  "+(share*100).ToString("F1",Inv)+"%",.755f,.707f,.20f,.65f,Color.White);
            }
            else c.Text("Calculating region area",.755f,.707f,.20f,.62f,ConquestCanvas.Muted);
            if(record.HasHeadquarters)
            {
                Vector2 uv=PlanetMapProjection.Coordinates(record.Headquarters()-new Vector3D(data.CentreX,data.CentreY,data.CentreZ));
                c.Text("HQ "+(90-uv.Y*180).ToString("F1",Inv)+"° lat / "+(uv.X*360-180).ToString("F1",Inv)+"° lon",.755f,.742f,.20f,.60f,ConquestCanvas.Muted);
            }
            c.Text(feedback,.755f,.775f,.20f,.56f,ConquestCanvas.Gold);
            c.Button(GpsButton,"Set selected HQ GPS",false,record.HasHeadquarters);
            c.Button(VictoryButton,"Review campaign victory",false,data.VictoryAchieved);
        }
        public void Dispose(){political.Dispose();}
    }
}
