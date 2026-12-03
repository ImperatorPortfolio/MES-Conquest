using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    internal sealed class FogMapView
    {
        private struct Run {public int X,Y,Length,Slot;public bool Stale;}
        private readonly List<Run> runs=new List<Run>();
        private CampaignColony source;
        private int hour=-1;
        private int Cell(CampaignColony c,int x,int y,int now,out bool stale)
        {
            var d=PlanetMapProjection.Direction((x+.5)/FactionKnowledge.Width,(y+.5)/FactionKnowledge.Height);
            if(c.Holding.Contains(d)){stale=false;return c.Slot;}
            int known=c.Knowledge.Cell(x,y);
            stale=known!=0&&now-FactionKnowledge.Hour(known)>FactionKnowledge.FreshHours;
            return known==0?-2:FactionKnowledge.Slot(known);
        }
        private void Refresh(CampaignColony c,int now)
        {
            if(source==c&&hour==now)return;source=c;hour=now;runs.Clear();
            for(int y=0;y<FactionKnowledge.Height;y++)
            {
                int x=0;
                while(x<FactionKnowledge.Width)
                {
                    bool stale,nextStale;int slot=Cell(c,x,y,now,out stale),end=x+1;
                    while(end<FactionKnowledge.Width&&Cell(c,end,y,now,out nextStale)==slot&&nextStale==stale)end++;
                    if(slot!=-1||stale)runs.Add(new Run{X=x,Y=y,Length=end-x,Slot=slot,Stale=stale});
                    x=end;
                }
            }
        }
        public void Draw(ConquestCanvas c,ConquestRect map,PlanetMapViewport viewport,CampaignColony observer,int now,CampaignData data,FactionRegistry factions)
        {
            Refresh(observer,now);var origin=viewport.Origin;double span=viewport.Span;
            foreach(var run in runs)
            {
                double left=Math.Max(origin.X,(double)run.X/FactionKnowledge.Width),right=Math.Min(origin.X+span,(double)(run.X+run.Length)/FactionKnowledge.Width);
                double top=Math.Max(origin.Y,(double)run.Y/FactionKnowledge.Height),bottom=Math.Min(origin.Y+span,(double)(run.Y+1)/FactionKnowledge.Height);
                if(right<=left||bottom<=top)continue;
                Color color;
                if(run.Slot<0)color=run.Slot==-2?new Color(10,15,23,215):new Color(20,25,32,115);
                else
                {
                    var palette=factions.StarterColor(data.Territories[run.Slot]);int alpha=run.Stale?100:160;
                    color=new Color((byte)(palette.R*alpha/255),(byte)(palette.G*alpha/255),(byte)(palette.B*alpha/255),(byte)alpha);
                }
                c.Rect(new ConquestRect(map.X+map.W*(float)((left-origin.X)/span),map.Y+map.H*(float)((top-origin.Y)/span),map.W*(float)((right-left)/span),map.H*(float)((bottom-top)/span)),color);
            }
        }
    }
}
