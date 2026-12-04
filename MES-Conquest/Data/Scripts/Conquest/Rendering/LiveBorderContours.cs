using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // Trace shared edges from the same labelled view as the live map.
    internal static class LiveBorderContours
    {
        private const int Width=256,Height=128;
        public static bool Changed(CampaignState before,CampaignState after)
        {
            if(before==null)return true;
            if(before==after)return false;
            for(int i=0;i<after.Control.Length;i++)if(before.Control[i]!=after.Control[i])return true;
            for(int i=0;i<after.Colonies.Count;i++)
                if(before.Colonies[i].Holding!=after.Colonies[i].Holding||before.Colonies[i].Defeated!=after.Colonies[i].Defeated)return true;
            return false;
        }

        public static List<BorderArc> Build(CampaignState s)
        {
            var arcs=new List<BorderArc>();
            if(s==null)return arcs;
            var atlas=new ForecastBorderAtlas(Width,Height);
            var labels=new int[Width*Height];
            for(int y=0;y<Height;y++)for(int x=0;x<Width;x++)
                labels[y*Width+x]=atlas.Classify(s,x,y,Width);
            var points=new Vector3D[4];var owners=new int[4];var edges=new Vector3D[4];var indices=new int[4];
            for(int y=0;y<Height-1;y++)for(int x=0;x<Width;x++)
            {
                int next=(x+1)%Width;
                owners[0]=labels[y*Width+x];owners[1]=labels[y*Width+next];
                owners[2]=labels[(y+1)*Width+next];owners[3]=labels[(y+1)*Width+x];
                if(owners[0]==owners[1]&&owners[0]==owners[2]&&owners[0]==owners[3])continue;
                double left=(x+.5)/Width,right=(x+1.5)/Width,top=(y+.5)/Height,bottom=(y+1.5)/Height;
                points[0]=PlanetMapProjection.Direction(left,top);points[1]=PlanetMapProjection.Direction(right,top);
                points[2]=PlanetMapProjection.Direction(right,bottom);points[3]=PlanetMapProjection.Direction(left,bottom);
                int hits=0;
                for(int i=0;i<4;i++)
                {
                    int j=(i+1)%4;if(owners[i]==owners[j])continue;
                    var a=points[i];var b=points[j];
                    for(int step=0;step<4;step++)
                    {
                        var mid=Vector3D.Normalize(a+b);
                        if(ForecastBorderAtlas.At(s,mid)==owners[i])a=mid;else b=mid;
                    }
                    edges[hits]=Vector3D.Normalize(a+b);indices[hits++]=i;
                }
                if(hits==2)
                {
                    int i=indices[0];Arc(arcs,edges[0],edges[1],owners[i],owners[(i+1)%4]);
                }
                else
                {
                    var hub=Vector3D.Normalize(points[0]+points[1]+points[2]+points[3]);
                    for(int k=0;k<hits;k++)
                    {
                        int i=indices[k];Arc(arcs,edges[k],hub,owners[i],owners[(i+1)%4]);
                    }
                }
            }
            return arcs;
        }

        private static void Arc(List<BorderArc> result,Vector3D a,Vector3D b,int left,int right)
        {
            if(left==right||left<0&&right<0)return;
            var dot=Math.Max(-1,Math.Min(1,Vector3D.Dot(a,b)));
            if(dot>=1-1e-10)return;
            if(left<0){left=right;right=-1;}
            result.Add(new BorderArc(left,right,a,Vector3D.Normalize(b-a*dot),0,Math.Acos(dot)));
        }
    }
}
