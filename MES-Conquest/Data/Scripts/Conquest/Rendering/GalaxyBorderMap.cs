using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // One cartography source for the chart and the live surface renderer.
    internal static class GalaxyBorderMap
    {
        internal const int Width=512,Height=256,Influence=65536;
        private static readonly ForecastBorderAtlas atlas=new ForecastBorderAtlas(Width,Height);
        internal struct Pin {public int Owner,Sector;public Vector3D Direction;}

        private static void PinSite(List<Pin> pins,GalaxyWorld world,int owner,Vector3D offset)
        {
            if(offset.LengthSquared()<.1)return;
            var direction=Vector3D.Normalize(offset);
            int sector=TerritorialControl.Region(direction);
            if(world.Control[sector]==owner&&owner>=0)pins.Add(new Pin{Owner=owner,Sector=sector,Direction=direction});
        }

        internal static void CollectPins(GalaxyCampaignRuntime runtime,GalaxyCampaignSave state,GalaxyWorld world,List<Pin> pins)
        {
            pins.Clear();
            if(state==null||world==null)return;
            foreach(var h in state.Sites)
                if(h.World==world.Id)PinSite(pins,world,h.Owner,h.Position-world.Centre);
            foreach(var a in state.Anchors)
                if(a.World==world.Id&&a.Cell>=0)PinSite(pins,world,a.Owner,a.Position-world.Centre);
            foreach(var a in state.Operations)
                if(a.World==world.Id&&GalaxyOperations.Facility(a)&&a.Ready<=state.Turn&&!a.OrePending)
                    PinSite(pins,world,a.Owner,runtime.PhysicalDirection(a,world,state.Turn));
        }

        internal static bool SamePins(List<Pin> a,List<Pin> b)
        {
            if(a.Count!=b.Count)return false;
            for(int i=0;i<a.Count;i++)
                if(a[i].Owner!=b[i].Owner||a[i].Sector!=b[i].Sector||
                    Vector3D.DistanceSquared(a[i].Direction,b[i].Direction)>.00000001)return false;
            return true;
        }

        internal static int[] Paint(GalaxyCampaignSave state,GalaxyWorld world,List<Pin> pins)
        {
            var display=GalaxyCampaignRules.Cartography(state,world);
            if(state.GroundRules&&world.Influence!=null)
                for(int i=0;i<display.Control.Length;i++)
                    if(display.Control[i]<0&&world.Influence[i]>=0)display.Control[i]=world.Influence[i]+Influence;
            var pixels=new int[Width*Height];
            for(int y=0;y<Height;y++)for(int x=0;x<Width;x++)pixels[y*Width+x]=atlas.Classify(display,x,y,Width);
            foreach(var pin in pins)atlas.ProtectSite(pixels,world.Control,pin.Direction,pin.Owner,pin.Sector,false);
            foreach(var pin in pins)atlas.ProtectSite(pixels,world.Control,pin.Direction,pin.Owner,pin.Sector,true);
            return pixels;
        }

        private struct Crossing {public double X,Y,AX,AY;public int A,B;}
        private static int Owner(int value){return value>=Influence?-1:value;}

        private static void Cross(Crossing[] edges,ref int count,int a,int b,double x,double y,double ax,double ay)
        {
            if(a!=b)edges[count++]=new Crossing{X=x,Y=y,AX=ax,AY=ay,A=a,B=b};
        }

        internal static List<BorderArc> Trace(int[] pixels)
        {
            var arcs=new List<BorderArc>();
            var edges=new Crossing[4];
            // Use crossings between pixel centres, including the longitude seam.
            // Midpoint connections round pixel stair steps without changing which
            // raster samples belong to each faction. Different owners meet at a junction.
            for(int y=0;y<Height-1;y++)for(int x=0;x<Width;x++)
            {
                int east=(x+1)%Width;
                int nw=Owner(pixels[y*Width+x]),ne=Owner(pixels[y*Width+east]),
                    sw=Owner(pixels[(y+1)*Width+x]),se=Owner(pixels[(y+1)*Width+east]);
                if(nw==ne&&nw==sw&&nw==se)continue;
                int n=0;
                Cross(edges,ref n,nw,ne,x+1,y+.5,x+.5,y+.5);
                Cross(edges,ref n,ne,se,x+1.5,y+1,x+1.5,y+.5);
                Cross(edges,ref n,se,sw,x+1,y+1.5,x+1.5,y+1.5);
                Cross(edges,ref n,sw,nw,x+.5,y+1,x+.5,y+1.5);
                if(n==2)AddArc(arcs,edges[0],edges[1].X,edges[1].Y);
                else for(int i=0;i<n;i++)AddArc(arcs,edges[i],x+1,y+1);
            }
            // Close longitude boundaries at both poles instead of leaving the final half-pixel open.
            for(int x=0;x<Width;x++)for(int side=0;side<2;side++)
            {
                double y=side==0?.5:Height-.5;
                int row=side==0?0:Height-1;
                int a=Owner(pixels[row*Width+x]),b=Owner(pixels[row*Width+(x+1)%Width]);
                if(a!=b)AddArc(arcs,new Crossing{X=x+1,Y=y,AX=x+.5,AY=y,A=a,B=b},x+1,side==0?0:Height);
            }
            return arcs;
        }

        private static void AddArc(List<BorderArc> arcs,Crossing edge,double x,double y)
        {
            var u=PlanetMapProjection.Direction(edge.X/Width,edge.Y/Height);
            var end=PlanetMapProjection.Direction(x/Width,y/Height);
            var north=Vector3D.Cross(u,end);
            double sine=north.Length();
            if(sine<1e-10)return;
            var side=PlanetMapProjection.Direction(edge.AX/Width,edge.AY/Height);
            var tangent=Vector3D.Cross(north/sine,u);
            double angle=Math.Atan2(sine,Vector3D.Dot(u,end));
            bool aPositive=Vector3D.Dot(north,side)>=0;
            arcs.Add(new BorderArc(aPositive?edge.A:edge.B,aPositive?edge.B:edge.A,u,tangent,0,angle));
        }

        internal static int Ahead(BorderArc arc,Vector3D observer)
        {return Vector3D.Dot(Vector3D.Cross(arc.U,arc.V),observer)>=0?arc.B:arc.A;}
    }
}