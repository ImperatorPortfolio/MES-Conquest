using System;
using VRageMath;

namespace Conquest
{
    // Strategic sovereignty is independent of the local polygon of physical
    // defenses. Cells are equal-area bands, stable across forecast snapshots.
    internal static class TerritorialControl
    {
        public const int Columns=16,Rows=8,Count=Columns*Rows;
        private const int SettlementCadence=6;

        public static int Region(Vector3D d)
        {
            var uv=PlanetMapProjection.Coordinates(d);
            int x=((int)Math.Floor(uv.X*Columns)+Columns)%Columns;
            int y=Math.Max(0,Math.Min(Rows-1,(int)Math.Floor((1-d.Y)*.5*Rows)));
            return y*Columns+x;
        }
        public static Vector3D Centre(int region)
        {
            double sine=1-(2.0*(region/Columns+.5)/Rows);
            return PlanetMapProjection.Direction((region%Columns+.5)/Columns,
                (Math.PI/2-Math.Asin(sine))/Math.PI);
        }
        public static int Owner(CampaignState s,Vector3D point)
        {return s.Control[Region(point)];}
        private static int At(CampaignState s,int x,int y)
        {return y>=0&&y<Rows?s.Control[y*Columns+(x+Columns)%Columns]:-1;}
        private static bool Neighbour(CampaignState s,int region,int slot)
        {
            int x=region%Columns,y=region/Columns;
            return At(s,x-1,y)==slot||At(s,x+1,y)==slot||At(s,x,y-1)==slot||At(s,x,y+1)==slot;
        }
        public static int Regions(CampaignState s,int slot)
        {
            int n=0;foreach(int owner in s.Control)if(owner==slot)n++;return n;
        }
        public static double Area(CampaignState s,int slot)
        {return Regions(s,slot)*4*Math.PI*s.PlanetRadius*s.PlanetRadius/(Count*1000000.0);}
        public static bool Touches(CampaignState s,int a,int b)
        {
            for(int i=0;i<Count;i++)if(s.Control[i]==a&&Neighbour(s,i,b))return true;
            return false;
        }
        public static void Initialize(CampaignState s)
        {
            foreach(var colony in s.Colonies)
            {
                int region=Region(colony.Centre);if(s.Control[region]<0){s.Control[region]=colony.Slot;continue;}
                int nearest=-1;double distance=double.MaxValue;
                for(int i=0;i<Count;i++)if(s.Control[i]<0)
                {
                    double d=ForecastFrontier.Distance(colony.Centre,Centre(i),s.PlanetRadius);
                    if(d<distance){nearest=i;distance=d;}
                }
                if(nearest>=0)s.Control[nearest]=colony.Slot;
            }
            UpdateGovernance(s);
            s.ControlInitialized=true;
        }

        public static void Spread(CampaignState s)
        {
            int n=s.Colonies.Count;
            for(int offset=0;offset<n;offset++)
            {
                var c=s.Colonies[(offset+s.Hour)%n];
                if(c.Defeated||(s.Hour+c.Slot)%SettlementCadence!=0||
                    !c.Assets.Exists(a=>a.Id==c.CapitalId&&a.Serviceable))continue;
                int best=-1;
                var choice=new StrategicChoice(s,StrategicChoiceKind.Expansion,c.Id,0,18);
                for(int k=0;k<Count;k++)
                {
                    if(s.Control[k]>=0||!Neighbour(s,k,c.Slot))continue;
                    double d=ForecastFrontier.Distance(c.Centre,Centre(k),s.PlanetRadius);
                    if(choice.Consider(k,-d/1000))best=k;
                }
                if(best<0)continue;
                choice.Audit(s,c,0,"region:"+(best+1));
                s.Control[best]=c.Slot;
                s.Record(CampaignEventKind.RegionSettled,c,count:Regions(s,c.Slot),area:Area(s,c.Slot),
                    subject:best+1,location:Centre(best));
            }
            UpdateGovernance(s);
            if(s.StrategicWinner!=0)return;
            int winner=s.Control[0];if(winner<0)return;
            for(int i=1;i<Count;i++)if(s.Control[i]!=winner)return;
            var holder=s.Colonies.Find(c=>c.Slot==winner);
            if(holder==null||holder.Defeated)return;
            s.StrategicWinner=holder.Id;
            s.Record(CampaignEventKind.PlanetUnited,holder,count:Count,area:Area(s,winner),location:holder.Centre);
        }
        private static void UpdateGovernance(CampaignState s)
        {
            foreach(var colony in s.Colonies)colony.GovernedRegions=Regions(s,colony.Slot);
        }

        public static bool BorderRegion(CampaignState s,int region,int slot)
        {
            if(s.Control[region]!=slot)return false;
            foreach(var other in s.Colonies)
                if(!other.Defeated&&other.Slot!=slot&&Neighbour(s,region,other.Slot))return true;
            return false;
        }

        public static void Capture(CampaignState s,CampaignColony victor,CampaignColony loser,Installation site)
        {
            int cell=Region(site.Direction);
            if(s.Control[cell]!=loser.Slot&&s.Control[cell]>=0)return;
            if(site.Id!=loser.CapitalId&&loser.Assets.Exists(a=>a.Id==loser.CapitalId&&Region(a.Direction)==cell))return;
            s.Control[cell]=victor.Slot;
            s.Record(CampaignEventKind.RegionTaken,victor,loser,count:1,area:Area(s,victor.Slot),
                asset:site,subject:cell+1,location:Centre(cell));
        }
        public static void Annex(CampaignState s,CampaignColony loser,CampaignColony victor)
        {
            int count=0;
            for(int i=0;i<Count;i++)if(s.Control[i]==loser.Slot)
            {s.Control[i]=victor==null?-1:victor.Slot;count++;}
            if(count>0&&victor!=null)
                s.Record(CampaignEventKind.RegionsAnnexed,victor,loser,count:count,
                    area:Area(s,victor.Slot),location:loser.Centre);
        }
    }
}
