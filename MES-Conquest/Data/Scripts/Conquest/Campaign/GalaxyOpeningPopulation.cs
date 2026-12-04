using System;
using System.Collections.Generic;

namespace Conquest
{
    internal static class GalaxyOpeningPopulation
    {
        internal sealed class Charter
        {
            public readonly string Tag,Name,Type,Description;
            public Charter(string tag,string name,string type,string description)
            {Tag=tag;Name=name;Type=type;Description=description;}
        }

        // Real Space Engineers NPCs, registered through the native faction API.
        // This profile supplies their campaign behavior even if native Type is None.
        internal static readonly Charter[] Charters={
            new Charter("FSTC","First Colonists","Independent","Founding settlers with an established supply network. Used by Conquest only if the tag is available."),
            new Charter("CQIR","Ironwake Directorate","Military","Fleet veterans who turned their supply network into an independent state."),
            new Charter("CQKE","Kestrel Protectorate","Military","Border garrisons pooled their defenses and now compete for secure approaches."),
            new Charter("CQVF","Vanguard Free Companies","Military","Independent security companies competing for contracts and frontier control."),
            new Charter("CQAR","Ashline Corsairs","Pirate","Breakaway salvagers and smugglers fighting to hold their own territory."),
            new Charter("CQDR","Dustrunner Compact","Pirate","Mobile frontier crews financing new settlements through raids and salvage."),
            new Charter("CQDH","Deep Horizon Extractors","Miner","Prospecting crews united around deep deposits and dependable haulage."),
            new Charter("CQVM","Viridian Mining League","Miner","Independent mining settlements coordinating access to rich claims."),
            new Charter("CQTW","Tideworks Cooperative","Builder","Construction crews that specialize in sustaining isolated settlements."),
            new Charter("CQAF","Aster Forge Union","Builder","Refinery towns and fabricators united by a shared industrial network."),
            new Charter("CQOB","Orison Habitat Trust","Builder","Habitat builders safeguarding infrastructure and construction yards."),
            new Charter("CQMS","Meridian Shipping Combine","Trader","Cargo carriers and brokers protecting reliable trade lanes."),
            new Charter("CQPF","Peregrine Freeports","Trader","Independent exchange hubs competing for commercial access.")
        };

        internal static string NativeType(string tag,string native)
        {
            if(native!="None")return native;
            foreach(var charter in Charters)if(string.Equals(charter.Tag,tag,StringComparison.OrdinalIgnoreCase))return charter.Type;
            return native;
        }

        internal static int Target(GalaxyWorld w)
        {
            if(string.Equals(w.Name,"EarthLike",StringComparison.OrdinalIgnoreCase)||
                string.Equals(w.Name,"Earth",StringComparison.OrdinalIgnoreCase))return 12;
            return w.Radius<23500?4:w.Radius<42000?6:8;
        }

        internal static int Count(GalaxyWorld w)
        {
            return Slots(w).Count;
        }

        internal static List<int> Slots(GalaxyWorld w)
        {
            var result=new List<int>();
            if(w==null)return result;
            foreach(int owner in w.Control)if(owner>=0&&!result.Contains(owner))result.Add(owner);
            return result;
        }

        internal static bool SurveyCandidate(GalaxyCampaignSave s,GalaxyWorld w,int owner)
        {
            if(w==null)return false;
            if(Array.IndexOf(w.Control,owner)<0&&Count(w)>=Target(w))return false;
            return Math.PI*w.Radius>=GalaxyCampaignRules.HeadquartersGap(w)||!s.Sites.Exists(h=>h.World==w.Id);
        }

        internal static void Seed(GalaxyCampaignSave s,List<GalaxyWorld> worlds)
        {
            int n=s.Factions.Count;
            var global=new int[n];
            foreach(var w in s.Worlds)
                foreach(int owner in Slots(w))global[owner]++;
            foreach(var w in worlds)
            {
                if(w.OpeningPopulationSeeded)continue;
                int goal=Math.Min(Target(w),n);
                var present=new bool[n];var count=new int[n];int represented=0;
                foreach(int owner in w.Control)
                    if(owner>=0){count[owner]++;if(!present[owner]){present[owner]=true;represented++;}}
                while(represented<goal)
                {
                    int slot=-1;uint rank=0;
                    for(int i=0;i<n;i++)
                    {
                        if(present[i]||s.Factions[i].Player||s.Factions[i].Defeated)continue;
                        uint r=GalaxyCampaignRules.RandomKey(s.Seed,w.Id,i,763);
                        int pressure=global[i]*12/GalaxyOpeningPower.Reach(s.Factions[i]);
                        int incumbent=slot<0?int.MaxValue:global[slot]*12/GalaxyOpeningPower.Reach(s.Factions[slot]);
                        if(pressure<incumbent||pressure==incumbent&&r>rank){slot=i;rank=r;}
                    }
                    if(slot<0)break;
                    int cell=PickSector(s,w,slot,false);
                    if(cell<0)break;
                    w.Control[cell]=slot;present[slot]=true;count[slot]=1;global[slot]++;represented++;
                }

                // Give each faction a contiguous starting patch, not a single
                // isolated square. Existing claims are never changed.
                for(int pass=0;pass<5;pass++)
                for(int j=0;j<n;j++)
                {
                    int i=(j+(int)(GalaxyCampaignRules.RandomKey(s.Seed,w.Id,661)%(uint)n))%n;
                    int wanted=GalaxyOpeningPower.Footprint(s.Factions[i],s.Seed,w.Id,i);
                    if(!present[i]||s.Factions[i].Player||s.Factions[i].Defeated||count[i]>=wanted)continue;
                    int next=PickSector(s,w,i,true);
                    if(next>=0){w.Control[next]=i;count[i]++;}
                }
                w.OpeningPopulationSeeded=true;
            }
        }

        internal static void SeedEntrants(GalaxyCampaignSave s,List<GalaxyWorld> worlds,int first)
        {
            for(int i=first;i<s.Factions.Count;i++)
            {
                if(s.Factions[i].Player||s.Factions[i].Defeated||s.Worlds.Exists(w=>Array.IndexOf(w.Control,i)>=0))continue;
                GalaxyWorld choice=null;int cell=-1,best=999;uint rank=0;
                foreach(var w in worlds)
                {
                    int heads=Count(w),maximum=Target(w)==12?12:8;
                    if(heads>=maximum||heads>best)continue;
                    uint r=GalaxyCampaignRules.RandomKey(s.Seed,w.Id,i,1430);
                    if(heads==best&&r<=rank)continue;
                    int c=PickSector(s,w,i,false);
                    if(c<0)continue;
                    best=heads;rank=r;cell=c;choice=w;
                }
                if(choice==null)continue;
                choice.Control[cell]=i;
                int neighbour=PickSector(s,choice,i,true);
                if(neighbour>=0)choice.Control[neighbour]=i;
            }
        }

        private static int PickSector(GalaxyCampaignSave s,GalaxyWorld w,int owner,bool grow)
        {
            int best=-1;double bestScore=double.NegativeInfinity;
            int cols=TerritorialControl.Columns;
            var occupied=new List<int>();
            if(!grow)for(int i=0;i<w.Control.Length;i++)if(w.Control[i]>=0)occupied.Add(i);
            for(int i=0;i<w.Control.Length;i++)
            {
                if(w.Control[i]>=0)continue;
                var adjacent=GalaxyCampaignRules.Neighbours(i);
                int own=0,other=0,free=0;
                foreach(int j in adjacent)
                {
                    if(j<0)continue;
                    int claimant=w.Control[j];if(claimant==owner)own++;else if(claimant>=0)other++;else free++;
                }
                if(grow&&own==0)continue;
                double jitter=GalaxyCampaignRules.RandomKey(s.Seed,w.Id,i,owner+1041L)/4294967296.0;
                double score;
                if(grow)score=own*1.05+free*.18-other*.22+jitter;
                else
                {
                    int distance=99;
                    foreach(int o in occupied)
                    {
                        int dx=Math.Abs(i%cols-o%cols),dy=Math.Abs(i/cols-o/cols);
                        distance=Math.Min(distance,Math.Min(dx,cols-dx)+dy);
                    }
                    score=Math.Min(distance,5)*1.12+free*.33+jitter;
                }
                if(score>bestScore){bestScore=score;best=i;}
            }
            return best;
        }
    }
}
