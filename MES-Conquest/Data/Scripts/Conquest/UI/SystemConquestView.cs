using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed class SystemConquestView
    {
        private readonly CampaignData data;
        private readonly SystemConquestCatalog catalog=new SystemConquestCatalog();
        private readonly Action<SystemConquestCatalog.Body> openPlanet;
        private readonly PoliticalSimulation campaign;
        private Color[] factionTints=new Color[0];
        private readonly FactionRegistry factions;
        private readonly SystemCampaign universe;
        private CampaignData atlasData;
        private int refreshFrame;
        private readonly SystemMapCamera camera=new SystemMapCamera();
        private readonly SystemGlobe globe=new SystemGlobe();
        private readonly List<int> leaders=new List<int>();
        private CampaignState atlasState;
        private int unclaimed;
        private bool farSide;
        private readonly Vector2[] stars=new Vector2[82];
        private long lastClick,lastClickTicks,selected;
        private int page;
        private bool dragging,fitted;
        private Vector2 dragOrigin;
        private Vector2D dragCentre;
        private const int PageSize=5;
        private static readonly ConquestRect Chart=new ConquestRect(.046f,.226f,.622f,.575f),
            Prev=new ConquestRect(.704f,.452f,.115f,.033f),
            Next=new ConquestRect(.829f,.452f,.120f,.033f),
            OpenPlanet=new ConquestRect(.704f,.858f,.246f,.043f),
            Reset=new ConquestRect(.047f,.821f,.130f,.038f),
            Centre=new ConquestRect(.185f,.821f,.168f,.038f),
            Hemisphere=new ConquestRect(.363f,.821f,.153f,.038f);
        private static ConquestRect Row(int i){return new ConquestRect(.704f,.234f+i*.042f,.246f,.037f);}
        public SystemConquestView(CampaignData data,FactionRegistry factions,PoliticalSimulation campaign,Action<SystemConquestCatalog.Body> openPlanet,SystemCampaign universe=null)
        {
            this.data=data;this.openPlanet=openPlanet;this.campaign=campaign;this.factions=factions;this.universe=universe;selected=data.PlanetId;
            var random=new Random(731);
            for(int i=0;i<stars.Length;i++)stars[i]=new Vector2((float)random.NextDouble(),(float)random.NextDouble());
        }
        public void Open()
        {
            catalog.Refresh();dragging=false;lastClickTicks=0;lastClick=0;
            if(Selected()==null)selected=data.PlanetId;
            for(int i=0;i<catalog.Bodies.Count;i++)if(catalog.Bodies[i].Id==selected)page=i/PageSize;
            if(!fitted)Fit();
        }
        private void Fit()
        {
            Vector2D lo=new Vector2D(double.MaxValue),hi=new Vector2D(double.MinValue);
            foreach(var body in catalog.Bodies)
            {
                var point=Coordinates(body);
                lo=Vector2D.Min(lo,point);hi=Vector2D.Max(hi,point);
            }
            if(catalog.Bodies.Count==0){lo=Vector2D.Zero;hi=Vector2D.Zero;}
            var r=Chart.Pixels;camera.Fit(lo,hi,new Vector2(r.Width,r.Height));fitted=catalog.Bodies.Count>0;
        }
        private SystemConquestCatalog.Body Selected(){foreach(var b in catalog.Bodies)if(b.Id==selected)return b;return null;}
        private int LastPage {get{return Math.Max(0,(catalog.Bodies.Count-1)/PageSize);}}
        private static Vector2D Coordinates(SystemConquestCatalog.Body b){return new Vector2D(b.Centre.X,b.Centre.Z);}
        private static Vector2 PixelCentre(Rectangle r){return new Vector2(r.X+r.Width*.5f,r.Y+r.Height*.5f);}
        private Vector2 Position(SystemConquestCatalog.Body b,Rectangle r){return camera.Project(Coordinates(b),PixelCentre(r));}
        private int Radius(SystemConquestCatalog.Body b)
        {
            // Locations are to scale. The displayed discs have a minimum size
            // so that a moon remains visible and selectable at system scale.
            if(b.Id==selected)return (int)Math.Min(146,45*Math.Pow(camera.Zoom,.36));
            double visual=b.Radius<23000?5:9;
            return (int)Math.Min(28,visual*Math.Pow(camera.Zoom,.36));
        }
        private static bool InFrame(Vector2 point,int radius,Rectangle r)
        {return point.X+radius>=r.Left&&point.X-radius<r.Right&&point.Y+radius>=r.Top&&point.Y-radius<r.Bottom;}
        public void Input(Vector2 cursor)
        {
            var input=MyAPIGateway.Input;if(input==null)return;
            var pixels=MyScreenSpace.NormalizedToPixels(cursor);
            bool inside=Chart.Contains(cursor);
            if(inside&&input.IsNewRightMousePressed())
            {dragging=true;dragCentre=camera.Centre;dragOrigin=pixels;lastClick=0;}
            if(!input.IsRightMousePressed())dragging=false;
            if(dragging)camera.Drag(dragCentre,pixels-dragOrigin);
            int wheel=input.DeltaMouseScrollWheelValue();
            if(inside&&!dragging&&wheel!=0)
            {camera.ChangeZoom(Math.Sign(wheel),pixels,PixelCentre(Chart.Pixels));lastClick=0;}
            if(!input.IsNewLeftMousePressed()||dragging)return;
            if(Reset.Contains(cursor)){Fit();lastClick=0;return;}
            if(Centre.Contains(cursor)){var b=Selected();if(b!=null)camera.Focus(Coordinates(b));lastClick=0;return;}
            if(Hemisphere.Contains(cursor)){farSide=!farSide;lastClick=0;return;}
            if(Prev.Contains(cursor)){page=Math.Max(0,page-1);lastClick=0;return;}
            if(Next.Contains(cursor)){page=Math.Min(LastPage,page+1);lastClick=0;return;}
            if(OpenPlanet.Contains(cursor)){var body=Selected();if(body!=null)openPlanet(body);return;}
            for(int i=0;i<PageSize&&page*PageSize+i<catalog.Bodies.Count;i++)
                if(Row(i).Contains(cursor)){Select(page*PageSize+i);return;}
            if(!inside){lastClick=0;return;}
            float nearest=float.MaxValue;int hit=-1;
            var bounds=Chart.Pixels;
            for(int i=0;i<catalog.Bodies.Count;i++)
            {
                var body=catalog.Bodies[i];var projected=Position(body,bounds);int radius=Math.Max(11,Radius(body)+6);
                float squared=Vector2.DistanceSquared(projected,pixels);
                if(squared<=radius*radius&&squared<=nearest){nearest=squared;hit=i;}
            }
            if(hit>=0)Select(hit);else lastClick=0;
        }
        private void Select(int index)
        {
            var body=catalog.Bodies[index];selected=body.Id;page=index/PageSize;
            long now=DateTime.UtcNow.Ticks;
            if(IsDoubleClick(lastClick,lastClickTicks,body.Id,now))
            {lastClick=0;lastClickTicks=0;openPlanet(body);return;}
            lastClick=body.Id;lastClickTicks=now;
        }
        internal static bool IsDoubleClick(long last,long lastAt,long current,long now)
        {return current!=0&&last==current&&now>=lastAt&&now-lastAt<=4200000;}

        private PoliticalSimulation Simulation(long body)
        {return universe==null?(body==data.PlanetId?campaign:null):universe.Simulation(body);}

        public void Update()
        {
            if(++refreshFrame>=300){refreshFrame=0;catalog.Refresh();if(Selected()==null){selected=data.PlanetId;page=0;}}
            var simulation=Simulation(selected);
            var viewData=universe==null?(selected==data.PlanetId?data:null):universe.Data(selected);
            if(viewData!=atlasData)
            {
                atlasData=viewData;
                factionTints=viewData==null?new Color[0]:new Color[viewData.Territories.Count];
                for(int i=0;i<factionTints.Length;i++)factionTints[i]=factions.StarterColor(viewData.Territories[i]);
            }
            var state=simulation==null||simulation.Restoring?null:simulation.Committed;
            globe.Update(state,farSide,factionTints);
            if(atlasState==state)return;
            atlasState=state;leaders.Clear();unclaimed=0;
            if(state==null)return;
            var count=new int[state.Colonies.Count];
            foreach(int slot in state.Control)
                if(slot<0||slot>=count.Length)unclaimed++;else count[slot]++;
            for(int i=0;i<count.Length;i++)if(count[i]>0)leaders.Add(i);
            leaders.Sort((left,right)=>{int n=count[right].CompareTo(count[left]);return n!=0?n:left.CompareTo(right);});
            regionCounts=count;
        }
        private int[] regionCounts;

        private void Grid(ConquestCanvas c,Rectangle r)
        {
            double metresPerPixel=1/camera.Scale;
            double target=metresPerPixel*93;
            double baseStep=Math.Pow(10,Math.Floor(Math.Log10(target)));
            double multiple=target/baseStep;
            double step=(multiple>5?10:multiple>2?5:multiple>1?2:1)*baseStep;
            var middle=PixelCentre(r);
            Vector2D a=camera.Unproject(new Vector2(r.Left,r.Top),middle);
            Vector2D b=camera.Unproject(new Vector2(r.Right,r.Bottom),middle);
            var fine=new Color(45,64,76,108);
            for(double x=Math.Ceiling(a.X/step)*step;x<b.X;x+=step)
            {
                int px=(int)Math.Round(camera.Project(new Vector2D(x,0),middle).X);
                c.FillPixels(new Rectangle(px,r.Top,1,r.Height),fine);
            }
            for(double z=Math.Ceiling(a.Y/step)*step;z<b.Y;z+=step)
            {
                int py=(int)Math.Round(camera.Project(new Vector2D(0,z),middle).Y);
                c.FillPixels(new Rectangle(r.Left,py,r.Width,1),fine);
            }
            int bar=(int)Math.Round(step*camera.Scale);
            c.FillPixels(new Rectangle(r.Left+17,r.Bottom-24,bar,2),ConquestCanvas.Accent);
            c.FillPixels(new Rectangle(r.Left+17,r.Bottom-27,1,7),ConquestCanvas.Accent);
            c.FillPixels(new Rectangle(r.Left+17+bar,r.Bottom-27,1,7),ConquestCanvas.Accent);
            c.Text((step/1000).ToString("N0",CultureInfo.InvariantCulture)+" km",Chart.X+.014f,Chart.Y+Chart.H-.059f,.14f,.62f,ConquestCanvas.Muted);
        }

        private void DrawBody(ConquestCanvas c,SystemConquestCatalog.Body body,Rectangle frame)
        {
            int radius=Radius(body);Vector2 px=Position(body,frame);
            if(!InFrame(px,radius+8,frame))return;
            Vector2 uv=MyScreenSpace.PixelsToNormalized(px);
            bool active=body.Id==selected;
            Color color=active?ConquestCanvas.Gold:body.Id==data.PlanetId?ConquestCanvas.Accent:ConquestCanvas.Muted;
            if(active)
            {
                c.Marker(uv,radius+2,new Color(48,66,79),active);
                globe.Draw(c,px,radius);
                globe.DrawLabels(c,px,radius,atlasState);
            }
            else c.Marker(uv,radius,color,active);
            var front=Simulation(body.Id);
            int orbit=front==null?-1:SystemCampaign.OrbitalController(front.Committed);
            if(orbit!=-1&&front!=null&&front.Available)
            {
                var world=universe==null?data:universe.Data(body.Id);
                Color orbital=orbit<0||world==null?ConquestCanvas.Gold:factions.StarterColor(world.Territories[orbit]);
                c.Marker(MyScreenSpace.PixelsToNormalized(px+new Vector2(0,-radius-10)),4,orbital,false);
            }
            float width=.108f;
            Vector2 label=MyScreenSpace.PixelsToNormalized(px+new Vector2(radius+7,-7));
            if(label.X+width>Chart.X+Chart.W)label=MyScreenSpace.PixelsToNormalized(px-new Vector2(radius+8,7))-new Vector2(width,0);
            if(label.X>=Chart.X&&label.Y>Chart.Y+.065f)
                c.MapLabel(body.Name,label,width,color);
        }
        public void Draw(ConquestCanvas c)
        {
            c.Section("STAR SYSTEM / POLITICAL ATLAS",.045f,.177f,.38f,ConquestCanvas.Gold);
            c.Text("X/Z chart   /   "+camera.Zoom.ToString("0.#",CultureInfo.InvariantCulture)+"x",
                .439f,.186f,.217f,.67f,ConquestCanvas.Muted);
            c.Rect(new ConquestRect(.039f,.218f,.636f,.687f),ConquestCanvas.Panel);
            c.Rect(Chart,new Color(10,16,24));
            var frame=Chart.Pixels;
            using(MyScreenSpace.UsingScissorRectangle(Chart.Bounds,MyScreenSpaceLayer.BelowHud))
            {
                for(int i=0;i<stars.Length;i++)
                {
                    var s=stars[i];int size=i%11==0?2:1;
                    c.FillPixels(new Rectangle(frame.X+(int)(s.X*frame.Width),frame.Y+(int)(s.Y*frame.Height),size,size),
                        i%5==0?new Color(112,143,173,140):new Color(73,98,129,120));
                }
                Grid(c,frame);
                c.Text("SYSTEM CHART  /  X-Z PROJECTION",.058f,.245f,.265f,.63f,ConquestCanvas.Gold);
                c.Text("Body markers not to scale",.058f,.269f,.26f,.58f,ConquestCanvas.Muted);
                foreach(var body in catalog.Bodies)if(body.Id!=selected)DrawBody(c,body,frame);
                var highlight=Selected();if(highlight!=null)DrawBody(c,highlight,frame);
            }
            c.Button(Reset,"Fit system");
            c.Button(Centre,"Centre selected",false,Selected()!=null);
            c.Button(Hemisphere,farSide?"Show near side":"Show far side",farSide,atlasState!=null);
            c.Text("Wheel zoom  /  RMB pan  /  Double-click to open",.047f,.873f,.615f,.63f,ConquestCanvas.Muted);
            c.Rect(new ConquestRect(.689f,.174f,.272f,.732f),ConquestCanvas.Panel);
            c.Text("PLANETS / MOONS",.704f,.195f,.246f,.84f,Color.White);
            for(int i=0;i<PageSize&&page*PageSize+i<catalog.Bodies.Count;i++)
            {
                var b=catalog.Bodies[page*PageSize+i];var sim=Simulation(b.Id);
                c.ListRow(Row(i),b.Name+(sim!=null&&sim.Available?"  /  LIVE":""),sim!=null&&sim.Available?ConquestCanvas.Accent:ConquestCanvas.Muted,selected==b.Id);
            }
            if(LastPage>0){c.Button(Prev,"Previous",false,page>0);c.Button(Next,"Next",false,page<LastPage);}
            c.Rect(new ConquestRect(.704f,.498f,.246f,.001f),ConquestCanvas.Hairline);
            var detail=Selected();
            c.Text((detail==null?"TERRITORIAL CONTROL":detail.Name.ToUpperInvariant()+" / TERRITORIAL CONTROL"),.704f,.515f,.246f,.73f,ConquestCanvas.Gold);
            var state=atlasState;
            if(state==null)
                c.Text("Awaiting live campaign",.704f,.554f,.246f,.63f,ConquestCanvas.Muted);
            else
            {
                c.Text("SYSTEM TURN "+(universe==null?campaign.Latest:universe.Turn)+"  /  Top holdings",.704f,.551f,.246f,.62f,ConquestCanvas.Muted);
                for(int row=0;row<Math.Min(6,leaders.Count);row++)
                {
                    int slot=leaders[row];float y=.581f+row*.028f;
                    var tint=slot<factionTints.Length?factionTints[slot]:ConquestCanvas.Accent;
                    c.Rect(new ConquestRect(.705f,y+.005f,.008f,.013f),tint);
                    c.Text(state.Colonies[slot].Tag,.720f,y,.087f,.64f,Color.White);
                    c.Rect(new ConquestRect(.800f,y+.007f,.085f,.006f),ConquestCanvas.Surface);
                    c.Rect(new ConquestRect(.800f,y+.007f,.085f*regionCounts[slot]/state.Control.Length,.006f),tint);
                    c.Text(regionCounts[slot]+"/"+state.Control.Length,.896f,y,.054f,.60f,ConquestCanvas.Muted);
                }
                c.Text("Unclaimed "+unclaimed+"/"+state.Control.Length+
                    (leaders.Count>6?"  /  +"+(leaders.Count-6)+" factions":""),.704f,.758f,.245f,.62f,ConquestCanvas.Muted);
            }
            int orbit=SystemCampaign.OrbitalController(state);
            string orbital=orbit==-1?"Orbital approach: unclaimed":orbit==-2?"Orbital approach: contested":"Orbital approach: "+state.Colonies.Find(colony=>colony.Slot==orbit).Tag;
            c.Text(orbital,.704f,.794f,.246f,.58f,ConquestCanvas.Muted);
            if(detail!=null)
            {
                c.Text("Selected: "+detail.Name,.704f,.827f,.246f,.62f,ConquestCanvas.Muted);
                c.Button(OpenPlanet,"Open Planet Map");
            }
        }
    }

    internal sealed class SystemMapCamera
    {
        private double fitScale=.001;
        public double Zoom {get;private set;}=1;
        public double Scale {get{return fitScale*Zoom;}}
        public Vector2D Centre {get;private set;}
        public void Fit(Vector2D lo,Vector2D hi,Vector2 viewport)
        {
            Zoom=1;Centre=(lo+hi)*.5;
            var span=hi-lo;
            fitScale=.78*Math.Min(Math.Max(1,viewport.X)/Math.Max(150000,span.X),Math.Max(1,viewport.Y)/Math.Max(150000,span.Y));
        }
        public Vector2 Project(Vector2D world,Vector2 pixelCentre)
        {return pixelCentre+(Vector2)((world-Centre)*Scale);}
        public Vector2D Unproject(Vector2 p,Vector2 pixelCentre)
        {return Centre+(Vector2D)(p-pixelCentre)/Scale;}
        public void Drag(Vector2D from,Vector2 displacement){Centre=from-(Vector2D)displacement/Scale;}
        public void Focus(Vector2D point){Centre=point;}
        public void ChangeZoom(int step,Vector2 pointer,Vector2 pixelCentre)
        {
            var anchor=Unproject(pointer,pixelCentre);
            Zoom=Math.Max(1,Math.Min(64,Zoom*(step>0?1.32:1/1.32)));
            Centre=anchor-(Vector2D)(pointer-pixelCentre)/Scale;
        }
    }

    // Native sprite runs only. The system chart does not allocate or upload a texture.
    internal sealed class SystemGlobe
    {
        private const int Size=80, Outside=-2, Unclaimed=-1;
        private readonly int[] owners=new int[Size*Size];
        private readonly byte[] shade=new byte[Size*Size];
        private readonly byte[] interior=new byte[Size*Size];
        private int[] tagCells=new int[0];
        private readonly List<Run> runs=new List<Run>();
        private CampaignState snapshot;
        private bool far,initialized;
        private struct Run { public int X,Y,Length; public Color Tint; }

        internal static bool DiscDirection(double x,double y,out Vector3D direction,out double coverage,int width)
        {
            double r=x*x+y*y;
            direction=Vector3D.Zero;coverage=Math.Min(1,Math.Max(0,(1-Math.Sqrt(r))*width/2+.5));
            if(coverage<=0)return false;
            double depth=Math.Sqrt(Math.Max(0,1-r));
            direction=Vector3D.Normalize(new Vector3D(x,-y*.88+depth*.475,depth*.88+y*.475));
            return true;
        }

        public void Update(CampaignState state,bool farSide,Color[] factionTints)
        {
            if(initialized&&snapshot==state&&far==farSide)return;
            initialized=true;snapshot=state;far=farSide;
            for(int y=0;y<Size;y++)for(int x=0;x<Size;x++)
            {
                int i=y*Size+x;double sx=(x+.5)*2/Size-1,sy=(y+.5)*2/Size-1,coverage;Vector3D d;
                if(!DiscDirection(sx,sy,out d,out coverage,Size)||coverage<.45){owners[i]=Outside;continue;}
                if(farSide){d.X=-d.X;d.Z=-d.Z;}
                owners[i]=state==null?Unclaimed:ForecastBorderAtlas.At(state,d);
                double l=.58+.42*Math.Max(0,-.32*sx-.35*sy+.86*Math.Sqrt(Math.Max(0,1-sx*sx-sy*sy)));
                shade[i]=(byte)(l*5);
            }
            PositionTags(factionTints.Length);
            runs.Clear();
            for(int y=0;y<Size;y++)
            {
                int x=0;
                while(x<Size)
                {
                    if(owners[y*Size+x]==Outside){x++;continue;}
                    var c=Tint(x,y,factionTints);int end=x+1;
                    while(end<Size&&owners[y*Size+end]!=Outside&&Tint(end,y,factionTints)==c)end++;
                    runs.Add(new Run{X=x,Y=y,Length=end-x,Tint=c});x=end;
                }
            }
        }

        private void PositionTags(int slots)
        {
            // Maximise distance to an edge so tags land inside their own holding.
            tagCells=new int[slots];
            for(int i=0;i<slots;i++)tagCells[i]=-1;
            for(int y=0;y<Size;y++)for(int x=0;x<Size;x++)
            {
                int i=y*Size+x,owner=owners[i];
                interior[i]=owner<0||x==0||y==0||x==Size-1||y==Size-1||
                    owners[i-1]!=owner||owners[i-Size]!=owner? (byte)0 :
                    (byte)(1+Math.Min(interior[i-1],interior[i-Size]));
            }
            for(int y=Size-2;y>0;y--)for(int x=Size-2;x>0;x--)
            {
                int i=y*Size+x,owner=owners[i];
                if(owner<0||owner>=slots)continue;
                int edge=owners[i+1]!=owner||owners[i+Size]!=owner?0:1+Math.Min(interior[i+1],interior[i+Size]);
                interior[i]=(byte)Math.Min(interior[i],edge);
                if(tagCells[owner]<0||interior[i]>interior[tagCells[owner]])tagCells[owner]=i;
            }
        }

        internal int LabelCell(int slot){return slot>=0&&slot<tagCells.Length?tagCells[slot]:-1;}
        internal int OwnerAt(int x,int y){return owners[y*Size+x];}
        internal int RunCount {get{return runs.Count;}}
        public void DrawLabels(ConquestCanvas c,Vector2 point,int radius,CampaignState state)
        {
            if(state==null||radius<36)return;
            for(int slot=0;slot<state.Colonies.Count;slot++)
            {
                int i=LabelCell(slot);if(i<0)continue;
                string tag=state.Colonies[slot].Tag;if(string.IsNullOrEmpty(tag))continue;
                int space=interior[i]*2*radius/Size;
                if(space<Math.Max(12,tag.Length*3))continue;
                var px=point+new Vector2((i%Size+.5f)*2*radius/Size-radius,(i/Size+.5f)*2*radius/Size-radius);
                float scale=.49f;
                Vector2 line=MyScreenSpaceText.Measure("White",tag,scale);
                var location=MyScreenSpace.PixelsToNormalized(px)-line*.5f;
                var smidge=MyScreenSpace.PixelSizeToNormalized(new Vector2(1,1));
                c.Text(tag,location.X+smidge.X,location.Y+smidge.Y,.065f,scale,Color.Black);
                c.Text(tag,location.X,location.Y,.065f,scale,new Color(246,242,222));
            }
        }

        private Color Tint(int x,int y,Color[] colors)
        {
            int i=y*Size+x,owner=owners[i];
            bool rim=x==0||x==Size-1||y==0||y==Size-1||
                owners[i-1]==Outside||owners[i+1]==Outside||owners[i-Size]==Outside||owners[i+Size]==Outside;
            if(rim)return new Color(125,155,174);
            if(owner<0||owner>=colors.Length)
            {
                if(owners[i+1]>=0||owners[i+Size]>=0)return new Color(82,104,121);
                return new Color(25+shade[i]*2,35+shade[i]*2,45+shade[i]*3);
            }
            var tint=colors[owner];
            if(owners[i+1]!=owner||owners[i+Size]!=owner)return tint;
            float light=.59f;
            return new Color(12+(int)(tint.R*light),15+(int)(tint.G*light),20+(int)(tint.B*light));
        }

        public void Draw(ConquestCanvas c,Vector2 point,int radius)
        {
            int left=(int)Math.Round(point.X)-radius,top=(int)Math.Round(point.Y)-radius,d=2*radius;
            foreach(var run in runs)
            {
                int x0=left+run.X*d/Size,x1=left+(run.X+run.Length)*d/Size;
                int y0=top+run.Y*d/Size,y1=top+(run.Y+1)*d/Size;
                if(x1>x0&&y1>y0)c.FillPixels(new Rectangle(x0,y0,x1-x0,y1-y0),run.Tint);
            }
        }
    }
}
