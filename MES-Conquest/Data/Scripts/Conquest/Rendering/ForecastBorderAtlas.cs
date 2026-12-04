using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // Cartography only: control, treaties and manoeuvres still use TerritorialControl.
    // The full-resolution atlas shares boundary curves between neighbouring factions.
    internal sealed class ForecastBorderAtlas
    {
        private readonly Sample[] samples;
        private readonly int width,height;
        private readonly List<int>[] sectorSamples=new List<int>[TerritorialControl.Count];
        private readonly Vector3D[] directions;
        private struct Sample
        {
            public int NW,NE,SW,SE;
            public float East,South;
        }

        public ForecastBorderAtlas(int width,int height)
        {
            this.width=width;this.height=height;
            samples=new Sample[width*height];directions=new Vector3D[samples.Length];
            for(int i=0;i<sectorSamples.Length;i++)sectorSamples[i]=new List<int>();
            for(int y=0;y<height;y++)for(int x=0;x<width;x++)
            {
                double u=(x+.5)/width,v=(y+.5)/height;
                var d=PlanetMapProjection.Direction(u,v);
                int index=y*width+x;
                directions[index]=d;
                sectorSamples[TerritorialControl.Region(d)].Add(index);
                samples[y*width+x]=Shape(u,v,d.Y);
            }
        }

        private static Sample Shape(double u,double v,double latitudeY)
        {
            double phase=u*2*Math.PI;
            double taper=Math.Sin(v*Math.PI);
            // Periodic in longitude; fade the offset at the poles. Two different
            // wavelengths bend both north-south and east-west frontiers.
            double column=u*TerritorialControl.Columns-.5+taper*
                (.36*Math.Sin(phase*5+v*15)+.15*Math.Sin(phase*11-v*20));
            double row=(1-latitudeY)*.5*TerritorialControl.Rows-.5+taper*
                (.30*Math.Sin(phase*7-v*12)+.13*Math.Sin(phase*13+v*24));
            int x=(int)Math.Floor(column),y=(int)Math.Floor(row);
            int left=(x+TerritorialControl.Columns)%TerritorialControl.Columns;
            int right=(left+1)%TerritorialControl.Columns;
            int top=Math.Max(0,Math.Min(TerritorialControl.Rows-1,y))*TerritorialControl.Columns;
            int bottom=Math.Max(0,Math.Min(TerritorialControl.Rows-1,y+1))*TerritorialControl.Columns;
            return new Sample{NW=top+left,NE=top+right,SW=bottom+left,SE=bottom+right,East=(float)(column-x),South=(float)(row-y)};
        }

        private static float Cover(int slot,int a,int b,int c,int d,float wa,float wb,float wc,float wd)
        {return (slot==a?wa:0)+(slot==b?wb:0)+(slot==c?wc:0)+(slot==d?wd:0);}

        public int Classify(CampaignState state,int x,int y,int width)
        {
            int index=y*width+x;
            return Resolve(state,samples[index],directions[index]);
        }

        // Keep the decorative frontier connected to the genuine ground site.
        // The narrow repair is clipped to the site's authoritative sector;
        // it does not change sovereignty or paint over any other actual owner.
        internal void ProtectSite(int[] pixels,int[] authority,Vector3D direction,int owner,int sector,bool exact)
        {
            if(owner<0||sector<0||sector>=authority.Length||authority[sector]!=owner)return;
            var at=PlanetMapProjection.Coordinates(direction);
            double ax=at.X*width,ay=at.Y*height;
            int x=Math.Max(0,Math.Min(width-1,(int)Math.Floor(ax)));
            int y=Math.Max(0,Math.Min(height-1,(int)Math.Floor(ay)));
            int site=y*width+x;
            if(exact){pixels[site]=owner;return;}

            // If the site already has a solid neighborhood, leave its outline alone.
            bool solid=true;
            for(int dy=-1;dy<=1&&solid;dy++)for(int dx=-1;dx<=1;dx++)
            {
                int row=y+dy;
                if(row<0||row>=height)continue;
                if(pixels[row*width+(x+dx+width)%width]!=owner){solid=false;break;}
            }
            if(solid)return;
            var mid=PlanetMapProjection.Coordinates(TerritorialControl.Centre(sector));
            double vx=WrapDelta(mid.X*width-ax),vy=mid.Y*height-ay;
            double length=vx*vx+vy*vy;
            foreach(int i in sectorSamples[sector])
            {
                double px=WrapDelta(i%width+.5-ax),py=i/width+.5-ay;
                double t=length<.001?0:Math.Max(0,Math.Min(1,(px*vx+py*vy)/length));
                double dx=px-t*vx,dy=py-t*vy;
                double radius=3; // atlas pixels, not screen pixels or a new radius of control
                if(dx*dx+dy*dy<=radius*radius)pixels[i]=owner;
            }
        }

        private double WrapDelta(double x)
        {return x>width*.5?x-width:x< -width*.5?x+width:x;}

        public static int At(CampaignState state,Vector3D direction)
        {
            var d=Vector3D.Normalize(direction);var uv=PlanetMapProjection.Coordinates(d);
            return Resolve(state,Shape(uv.X,uv.Y,d.Y),d);
        }

        private static int Resolve(CampaignState state,Sample sample,Vector3D point)
        {
            var map=state.Control;
            int a=map[sample.NW],b=map[sample.NE],c=map[sample.SW],d=map[sample.SE];
            int owner=a;
            if(a!=b||a!=c||a!=d)
            {
                float wa=(1-sample.East)*(1-sample.South),wb=sample.East*(1-sample.South),
                    wc=(1-sample.East)*sample.South,wd=sample.East*sample.South;
                float coverage=Cover(a,a,b,c,d,wa,wb,wc,wd),other;
                if(b!=owner&&(other=Cover(b,a,b,c,d,wa,wb,wc,wd))>coverage){owner=b;coverage=other;}
                if(c!=owner&&(other=Cover(c,a,b,c,d,wa,wb,wc,wd))>coverage){owner=c;coverage=other;}
                if(d!=owner&&Cover(d,a,b,c,d,wa,wb,wc,wd)>coverage)owner=d;
            }
            if(owner>=0)return owner;
            // Where the strategic frontier meets wilderness, keep the exact local
            // HQ cap or commissioned fort polygon visible. Never paint over a rival.
            foreach(var colony in state.Colonies)
                if(!colony.Defeated&&colony.Holding.Contains(point))return colony.Slot;
            return -1;
        }
    }
}
