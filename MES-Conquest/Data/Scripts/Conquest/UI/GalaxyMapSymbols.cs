using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    internal enum AtlasSymbol { Headquarters, Facility, Outpost, Market, Troops, Prospector, Scout }

    internal static class GalaxyMapSymbols
    {
        private static readonly Vector2[] Directions={new Vector2(0,-1),new Vector2(1,-1),new Vector2(-1,-1),Vector2.UnitX,
            -Vector2.UnitX,new Vector2(1,1),new Vector2(-1,1),-new Vector2(0,-1)};

        internal const int UnitDetailZoom=4;

        internal static int UnitRadius(AtlasSymbol shape,int zoom)
        {
            if(shape==AtlasSymbol.Troops)return zoom<2?0:zoom<UnitDetailZoom?2:zoom<8?4:5;
            return zoom<2?2:zoom<UnitDetailZoom?3:zoom<8?7:8;
        }

        internal static int Radius(AtlasSymbol shape)
        {
            switch(shape)
            {
                case AtlasSymbol.Headquarters:return 6;
                case AtlasSymbol.Facility:return 4;
                case AtlasSymbol.Troops:return 4;
                case AtlasSymbol.Outpost:return 3;
                case AtlasSymbol.Market:return 4;
                default:return 7;
            }
        }

        internal static int FacilityRadius(InstallationKind kind)
        {
            switch(kind)
            {
                case InstallationKind.Headquarters:return 6;
                case InstallationKind.Shipyard:
                case InstallationKind.OrbitalPort:
                case InstallationKind.Airfield:
                case InstallationKind.IndustrialComplex:
                case InstallationKind.MilitaryBase:return 5;
                case InstallationKind.FrontierFort:
                case InstallationKind.Relay:
                case InstallationKind.Agriculture:return 3;
                default:return 4;
            }
        }

        internal static bool TryPlace(Vector2 source,int radius,Rectangle map,List<Vector3> occupied,out Vector2 point,bool preview=false)
        {
            int extent=radius+3;
            point=source;
            if(map.Width<=extent*2||map.Height<=extent*2)return false;
            for(int ring=0;ring<=(preview?0:3);ring++)
            for(int i=0;i<(ring==0?1:Directions.Length);i++)
            {
                var p=source+(ring==0?Vector2.Zero:Directions[i]*(ring*12));
                p.X=Math.Max(map.Left+extent,Math.Min(map.Right-extent-1,p.X));
                p.Y=Math.Max(map.Top+extent,Math.Min(map.Bottom-extent-1,p.Y));
                bool fits=true;
                foreach(var other in occupied)
                {
                    float gap=radius+other.Z+4;
                    if(Vector2.DistanceSquared(p,new Vector2(other.X,other.Y))<gap*gap){fits=false;break;}
                }
                if(!fits)continue;
                occupied.Add(new Vector3(p.X,p.Y,radius));point=p;return true;
            }
            return false;
        }

        internal static int HalfWidth(AtlasSymbol shape,int r,int y)
        {
            if(shape==AtlasSymbol.Scout||shape==AtlasSymbol.Prospector)return (y+r)/2;
            if(shape==AtlasSymbol.Troops)return r;
            return (int)Math.Sqrt(Math.Max(0,r*r-y*y));
        }

        private static readonly byte[] ScoutLetter={7,4,7,1,7},ProspectorLetter={7,5,7,4,4};

        internal static byte[] Letter(AtlasSymbol shape)
        {return shape==AtlasSymbol.Scout?ScoutLetter:shape==AtlasSymbol.Prospector?ProspectorLetter:null;}

        internal static void Draw(ConquestCanvas canvas,AtlasSymbol shape,Vector2 at,int radius,Color colour,bool preview=false)
        {
            int x=(int)Math.Round(at.X),y=(int)Math.Round(at.Y);
            Silhouette(canvas,shape,x,y,radius+1,new Color(8,15,22));
            if(preview){Silhouette(canvas,shape,x,y,radius,Color.Lerp(colour,new Color(128,140,146),.40f));return;}
            Silhouette(canvas,shape,x,y,radius,new Color(198,211,219));
            Silhouette(canvas,shape,x,y,Math.Max(1,radius-1),colour);
            var letter=Letter(shape);
            if(letter!=null&&radius>=6)
            {
                int scale=radius>=11?2:1;
                Color ink=colour.R*3+colour.G*6+colour.B>=1230?new Color(8,15,22):Color.White;
                for(int row=0;row<letter.Length;row++)
                    for(int column=0;column<3;column++)
                        if((letter[row]&(4>>column))!=0)
                            canvas.FillPixels(new Rectangle(x-3*scale/2+column*scale,y+row*scale,scale,scale),ink);
            }
        }

        private static void Silhouette(ConquestCanvas canvas,AtlasSymbol shape,int x,int y,int r,Color color)
        {
            int start=-r,half=HalfWidth(shape,r,start);
            for(int i=start+1;i<=r+1;i++)
            {
                int next=i<=r?HalfWidth(shape,r,i):-1;
                if(next==half)continue;
                canvas.FillPixels(new Rectangle(x-half,y+start,2*half+1,i-start),color);
                start=i;half=next;
            }
        }
    }
}