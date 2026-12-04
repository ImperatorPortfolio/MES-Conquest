using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    // Presentation only. Screen offsets separate close moon/planet symbols; the
    // leader lines and grid still point to their true X/Z positions.
    internal sealed class GalaxyAtlas
    {
        private const int Columns=16,Rows=16;
        private static readonly Color Ink=new Color(10,17,26),Grid=new Color(35,47,59);
        internal static readonly Color Contested=new Color(192,155,96);
        private readonly List<Run> runs=new List<Run>();
        private readonly List<Caption> captions=new List<Caption>();
        private readonly List<Symbol> symbols=new List<Symbol>();
        private readonly List<Rectangle> labels=new List<Rectangle>();
        private GalaxySpaceMap space;
        private struct Run{public int X,Y,Len,Owner,Fade,Rim;}
        private struct Caption{public int X,Y,Owner;}
        private struct Symbol{public SystemConquestCatalog.Body World;public Vector2 Anchor,Point;public int Radius;}

        private static string Column(long index)
        {
            bool negative=index<0;
            long n=negative?-(index+1):index;
            string result="";
            do
            {
                result=(char)('A'+n%26)+result;
                n=n/26-1;
            }while(n>=0);
            return negative?"-"+result:result;
        }

        private static string Row(long index)
        {
            return index<0?"-"+(-(index+1)+1).ToString("00",CultureInfo.InvariantCulture):
                (index+1).ToString("00",CultureInfo.InvariantCulture);
        }

        internal static string Sector(GalaxySpaceMap space,Vector2D point)
        {
            if(!GalaxySpaceControl.Valid(space))return "";
            long x=(long)Math.Floor((point.X-space.Left)/space.Span*Columns);
            long y=(long)Math.Floor((point.Y-space.Top)/space.Span*Rows);
            return Column(x)+Row(y);
        }

        // Presentation only: fade out the forecast at the limit of simulated
        // space, without reporting new territory or moving campaign cells.
        internal static int RimOpacity(int x,int y,int width,int height)
        {
            double u=(double)x/(width-1),v=(double)y/(height-1);
            double distance=Math.Min(Math.Min(u,1-u),Math.Min(v,1-v));
            double widthOfFade=.117+.020*Math.Sin((v*3+u*5)*Math.PI*2);
            double t=Math.Max(0,Math.Min(1,distance/widthOfFade));
            return (int)Math.Round(15*t*t*(3-2*t));
        }

        // Lattice indices are relative to the original chart origin, not the
        // viewport. Panning only changes which lines are drawn.
        internal static void GridWindow(double lo,double hi,double spacing,double minSpacing,
            out long first,out long last,out int stride)
        {
            stride=1;
            while(spacing*stride<minSpacing&&stride<65536)stride*=2;
            first=(long)Math.Floor(lo/(spacing*stride))*stride;
            last=(long)Math.Ceiling(hi/(spacing*stride))*stride;
        }

        // Two-cell fade uses only the drawn edges. It never feeds back into the owner grid.
        internal static Color Wash(Color tint,int depth,bool contested)
        {
            double alpha=contested?.12+.043*depth:.17+.074*depth;
            alpha=Math.Min(contested?.27:.42,alpha);
            return new Color((int)(Ink.R+(tint.R-Ink.R)*alpha),(int)(Ink.G+(tint.G-Ink.G)*alpha),
                (int)(Ink.B+(tint.B-Ink.B)*alpha));
        }

        internal void Refresh(GalaxySpaceMap next)
        {
            if(space==next)return;
            space=next;runs.Clear();captions.Clear();
            if(!GalaxySpaceControl.Valid(next))return;
            int w=GalaxySpaceControl.Width,h=GalaxySpaceControl.Height;
            var grid=new int[w*h];var depth=new int[grid.Length];
            var rim=new int[grid.Length];
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)
            {
                grid[y*w+x]=GalaxySpaceControl.Display(GalaxySpaceControl.Read(next,x,y));
                rim[y*w+x]=RimOpacity(x,y,w,h);
            }
            for(int y=1;y<h-1;y++)for(int x=1;x<w-1;x++)
            {
                int p=y*w+x,o=grid[p];
                if(o!=GalaxySpaceControl.Empty&&grid[p-1]==o&&grid[p+1]==o&&grid[p-w]==o&&grid[p+w]==o)
                    depth[p]=1+Math.Min(depth[p-1],depth[p-w]);
            }
            var best=new Dictionary<int,int>();
            for(int y=h-2;y>0;y--)for(int x=w-2;x>0;x--)
            {
                int p=y*w+x,o=grid[p];
                if(depth[p]==0)continue;
                depth[p]=Math.Min(depth[p],1+Math.Min(depth[p+1],depth[p+w]));
                int old;if(o>=0&&depth[p]>=4&&(!best.TryGetValue(o,out old)||depth[p]>depth[old]))best[o]=p;
            }
            foreach(var pair in best)captions.Add(new Caption{Owner=pair.Key,X=pair.Value%w,Y=pair.Value/w});
            captions.Sort((a,b)=>a.Owner.CompareTo(b.Owner));
            for(int y=0;y<h;y++)
            {
                int x=0;
                while(x<w)
                {
                    int i=y*w+x,o=grid[i],opacity=rim[i];
                    if(o==GalaxySpaceControl.Empty||opacity==0){x++;continue;}
                    int fade=Math.Min(3,depth[i]),end=x+1;
                    while(end<w&&grid[y*w+end]==o&&Math.Min(3,depth[y*w+end])==fade&&rim[y*w+end]==opacity)end++;
                    runs.Add(new Run{X=x,Y=y,Owner=o,Len=end-x,Fade=fade,Rim=opacity});x=end;
                }
            }
        }

        internal static Vector2 ScreenCentre(Rectangle r){return new Vector2(r.X+r.Width*.5f,r.Y+r.Height*.5f);}
        internal static Vector2D WorldPoint(SystemConquestCatalog.Body b){return new Vector2D(b.Centre.X,b.Centre.Z);}

        private static int BodyRadius(SystemConquestCatalog.Body b,long focus)
        {return b.Id==focus?21:b.Radius<23500?5:9;}

        internal static Vector2 PositionSymbol(Vector2 anchor,int radius,Rectangle frame,List<Vector3> used)
        {
            for(int i=0;i<41;i++)
            {
                float distance=i==0?0:15+(i-1)/8*12;double angle=(i-1)*Math.PI/4;
                Vector2 p=anchor+new Vector2((float)Math.Cos(angle)*distance,(float)Math.Sin(angle)*distance);
                if(p.X-radius<frame.Left+3||p.X+radius>frame.Right-3||p.Y-radius<frame.Top+3||p.Y+radius>frame.Bottom-3)continue;
                bool overlaps=false;
                foreach(var q in used)
                    if(Vector2.DistanceSquared(p,new Vector2(q.X,q.Y))<(q.Z+radius+7)*(q.Z+radius+7)){overlaps=true;break;}
                if(!overlaps)return p;
            }
            return anchor;
        }

        private void Layout(SystemMapCamera camera,Rectangle frame,IReadOnlyList<SystemConquestCatalog.Body> bodies,long focus)
        {
            symbols.Clear();var ranked=new List<SystemConquestCatalog.Body>();
            foreach(var b in bodies)ranked.Add(b);
            ranked.Sort((a,b)=>a.Id==focus&&b.Id!=focus?-1:b.Id==focus&&a.Id!=focus?1:
                a.Radius!=b.Radius?b.Radius.CompareTo(a.Radius):a.Id.CompareTo(b.Id));
            var used=new List<Vector3>();var middle=ScreenCentre(frame);
            foreach(var b in ranked)
            {
                var anchor=camera.Project(WorldPoint(b),middle);int radius=BodyRadius(b,focus);
                if(anchor.X<frame.Left||anchor.X>frame.Right||anchor.Y<frame.Top||anchor.Y>frame.Bottom)continue;
                var point=PositionSymbol(anchor,radius,frame,used);
                used.Add(new Vector3(point.X,point.Y,radius));
                symbols.Add(new Symbol{World=b,Anchor=anchor,Point=point,Radius=radius});
            }
        }

        internal SystemConquestCatalog.Body Hit(SystemMapCamera camera,Rectangle frame,
            IReadOnlyList<SystemConquestCatalog.Body> bodies,long focus,Vector2 pixel)
        {
            Layout(camera,frame,bodies,focus);
            float best=float.MaxValue;SystemConquestCatalog.Body result=null;
            foreach(var symbol in symbols)
            {
                var d=Vector2.DistanceSquared(pixel,symbol.Point);int radius=symbol.Radius+4;
                if(d<=radius*radius&&d<best){best=d;result=symbol.World;}
            }
            return result;
        }

        internal void Draw(ConquestCanvas c,ConquestRect chart,SystemMapCamera camera,
            IReadOnlyList<SystemConquestCatalog.Body> bodies,long focus,SystemGlobe globe,GalaxyCampaignSave state,Func<int,Color> tint)
        {
            var frame=chart.Pixels;var mid=ScreenCentre(frame);
            Layout(camera,frame,bodies,focus);labels.Clear();
            c.Rect(chart,Ink);
            using(MyScreenSpace.UsingScissorRectangle(chart.Bounds,MyScreenSpaceLayer.BelowHud))
            {
                DrawRegions(c,frame,mid,camera,tint);
                GridAndRings(c,frame,mid,camera);
                DrawStars(c,frame,mid,camera);
                foreach(var s in symbols)
                {
                    bool selected=s.World.Id==focus;
                    if(Vector2.DistanceSquared(s.Anchor,s.Point)>4)
                    {
                        c.LinePixels(s.Anchor,s.Point,new Color(144,166,183,176));
                        c.FillPixels(new Rectangle((int)s.Anchor.X,(int)s.Anchor.Y,2,2),new Color(164,184,199));
                    }
                    var uv=MyScreenSpace.PixelsToNormalized(s.Point);
                    c.Marker(uv,s.Radius,selected?ConquestCanvas.Gold:new Color(219,232,241),selected);
                    if(selected)globe.Draw(c,s.Point,s.Radius);
                }
                foreach(var s in symbols)WorldLabel(c,frame,s,focus);
                DrawCaptions(c,frame,mid,camera,state);
            }
        }

        private void DrawStars(ConquestCanvas c,Rectangle frame,Vector2 mid,SystemMapCamera camera)
        {
            if(!GalaxySpaceControl.Valid(space))return;
            var origin=new Vector2D(space.Left,space.Top);
            double tile=space.Span/24;
            while(tile*camera.Scale<66)tile*=2;
            var lo=(camera.Unproject(new Vector2(frame.Left,frame.Top),mid)-origin)/tile;
            var hi=(camera.Unproject(new Vector2(frame.Right,frame.Bottom),mid)-origin)/tile;
            for(long y=(long)Math.Floor(lo.Y);y<=(long)Math.Floor(hi.Y);y++)
            for(long x=(long)Math.Floor(lo.X);x<=(long)Math.Floor(hi.X);x++)
            {
                uint h=GalaxyCampaignRules.RandomKey(1402,x,y);
                if((h&3)==0)continue;
                double u=(h&65535)/65536.0,v=(h>>16)/65536.0;
                var p=camera.Project(origin+new Vector2D((x+u)*tile,(y+v)*tile),mid);
                int px=(int)Math.Floor(p.X),py=(int)Math.Floor(p.Y);
                if(px>=frame.Left&&px<frame.Right&&py>=frame.Top&&py<frame.Bottom)
                    c.FillPixels(new Rectangle(px,py,1,1),new Color(75,90,108));
            }
        }

        private void DrawRegions(ConquestCanvas c,Rectangle frame,Vector2 mid,SystemMapCamera camera,Func<int,Color> tint)
        {
            if(!GalaxySpaceControl.Valid(space))return;
            var p=camera.Project(new Vector2D(space.Left,space.Top),mid);
            double cw=space.Span*camera.Scale/GalaxySpaceControl.Width,ch=space.Span*camera.Scale/GalaxySpaceControl.Height;
            foreach(var run in runs)
            {
                double x=p.X+run.X*cw,y=p.Y+run.Y*ch,right=x+run.Len*cw,bottom=y+ch;
                if(x>=frame.Right||right<=frame.Left||y>=frame.Bottom||bottom<=frame.Top)continue;
                int a=(int)Math.Round(Math.Max(frame.Left,x)),b=(int)Math.Round(Math.Max(frame.Top,y));
                int w=(int)Math.Round(Math.Min(frame.Right,right))-a,h=(int)Math.Round(Math.Min(frame.Bottom,bottom))-b;
                if(w<=0||h<=0)continue;
                var color=Wash(run.Owner<0?Contested:tint(run.Owner),run.Fade,run.Owner<0);
                if(run.Rim<15)color=new Color(Ink.R+(color.R-Ink.R)*run.Rim/15,
                    Ink.G+(color.G-Ink.G)*run.Rim/15,Ink.B+(color.B-Ink.B)*run.Rim/15);
                c.FillPixels(new Rectangle(a,b,w,h),color);
            }
        }

        private void GridAndRings(ConquestCanvas c,Rectangle frame,Vector2 mid,SystemMapCamera camera)
        {
            if(!GalaxySpaceControl.Valid(space))return;
            var p=camera.Project(new Vector2D(space.Left,space.Top),mid);
            double span=space.Span*camera.Scale;
            var cx=p+new Vector2((float)(span*.5));var marks=new Color(142,163,181);
            double cell=space.Span/Columns,cellPixels=cell*camera.Scale;
            var anchor=new Vector2D(space.Left,space.Top);
            var lo=camera.Unproject(new Vector2(frame.Left,frame.Top),mid)-anchor;
            var hi=camera.Unproject(new Vector2(frame.Right,frame.Bottom),mid)-anchor;
            long first,last;int stride;
            GridWindow(lo.X,hi.X,cell,cell*31/cellPixels,out first,out last,out stride);
            for(long i=first;i<=last;i+=stride)
            {
                double x=mid.X+(anchor.X+i*cell-camera.Centre.X)*camera.Scale;
                int xx=(int)Math.Round(x);
                if(xx>=frame.Left&&xx<frame.Right)c.FillPixels(new Rectangle(xx,frame.Top,1,frame.Height),Grid*.68f);
                int tx=(int)(x+cellPixels*(stride==1?.5:.23));
                if(tx>=frame.Left+20&&tx<frame.Right-25)TextPixels(c,Column(i),new Vector2(tx-3,frame.Top+6),marks,.49f);
            }
            GridWindow(lo.Y,hi.Y,cell,cell*31/cellPixels,out first,out last,out stride);
            for(long i=first;i<=last;i+=stride)
            {
                double y=mid.Y+(anchor.Y+i*cell-camera.Centre.Y)*camera.Scale;
                int yy=(int)Math.Round(y);
                if(yy>=frame.Top&&yy<frame.Bottom)c.FillPixels(new Rectangle(frame.Left,yy,frame.Width,1),Grid*.68f);
                int ty=(int)(y+cellPixels*(stride==1?.5:.23));
                if(ty>=frame.Top+22&&ty<frame.Bottom-13)TextPixels(c,Row(i),new Vector2(frame.Left+7,ty-6),marks,.49f);
            }
            for(int i=1;i<=3;i++)
            {
                double r=space.Span*i*.153;float rr=(float)(r*camera.Scale);
                if(rr<10||rr>16384)continue;
                c.RingPixels(cx,rr,new Color(93,119,141,124));
                var label=cx+new Vector2(rr*.7071f,-rr*.7071f);
                if(label.X>frame.Left+24&&label.X<frame.Right-76&&label.Y>frame.Top+25&&label.Y<frame.Bottom-20)
                    TextPixels(c,(r/1000).ToString("N0",CultureInfo.InvariantCulture)+" km",label+new Vector2(6,-6),marks,.49f);
            }
        }

        private void WorldLabel(ConquestCanvas c,Rectangle frame,Symbol s,long focus)
        {
            int w=Math.Max(38,s.World.Name.Length*8+9),r=s.Radius;var p=s.Point;
            for(int i=0;i<7;i++)
            {
                int offset=i==0?0:((i+1)/2)*(i%2==0?1:-1)*19;
                int x=(int)p.X+r+7;if(x+w>frame.Right-3)x=(int)p.X-r-7-w;
                var box=new Rectangle(x,(int)p.Y-9+offset,w,18);
                if(Free(box,frame,true))
                {
                    labels.Add(box);TextPixels(c,s.World.Name,new Vector2(box.X,box.Y),
                        s.World.Id==focus?ConquestCanvas.Gold:new Color(229,236,242),.65f);return;
                }
            }
        }

        private bool Free(Rectangle box,Rectangle frame,bool worldLabel=false)
        {
            if(box.Left<frame.Left+(worldLabel?19:3)||box.Right>frame.Right-3||box.Top<frame.Top+18||box.Bottom>frame.Bottom-3)return false;
            foreach(var other in labels)if(other.Intersects(box))return false;
            foreach(var s in symbols)
            {
                int r=s.Radius+2;
                if(new Rectangle((int)s.Point.X-r,(int)s.Point.Y-r,2*r,2*r).Intersects(box))return false;
            }
            return true;
        }

        private void DrawCaptions(ConquestCanvas c,Rectangle frame,Vector2 mid,SystemMapCamera camera,GalaxyCampaignSave state)
        {
            if(state==null||!GalaxySpaceControl.Valid(space))return;
            foreach(var e in captions)
            {
                if(e.Owner>=state.Factions.Count)continue;
                for(int i=0;i<5;i++)
                {
                    int x=e.X+(i==1?4:i==2?-4:0),y=e.Y+(i==3?4:i==4?-4:0);
                    if(GalaxySpaceControl.Display(GalaxySpaceControl.Read(space,x,y))!=e.Owner)continue;
                    var point=new Vector2D(space.Left+(x+.5)*space.Span/GalaxySpaceControl.Width,
                        space.Top+(y+.5)*space.Span/GalaxySpaceControl.Height);
                    var p=camera.Project(point,mid);var box=new Rectangle((int)p.X-34,(int)p.Y-8,68,16);
                    if(!Free(box,frame))continue;
                    labels.Add(box);TextPixels(c,state.Factions[e.Owner].Tag+" / "+Sector(space,point),
                        new Vector2(box.X,box.Y),new Color(193,205,216),.54f);break;
                }
            }
        }

        private static void TextPixels(ConquestCanvas c,string value,Vector2 px,Color color,float scale)
        {
            var p=MyScreenSpace.PixelsToNormalized(px);
            c.Text(value,p.X,p.Y,.157f,scale,color);
        }
    }
}
