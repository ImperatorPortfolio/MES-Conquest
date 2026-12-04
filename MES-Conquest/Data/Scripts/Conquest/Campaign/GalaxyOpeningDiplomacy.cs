using System;
using System.Collections.Generic;

namespace Conquest
{
    // Strategic rivalries and native player relations are separate. A rival
    // of a rival is not automatically an enemy of the player.
    internal static class GalaxyOpeningDiplomacy
    {
        internal const int OpeningReputation=-650; // Vanilla neutral starts at -500.
        private enum Role{Independent,Pirate,Military,Industry,Trader}
        private struct Pair{public int A,B;public double Rank;}
        private struct Candidate{public int Slot;public double Rank;}

        private static Role Of(GalaxyFaction f)
        {
            if(f.Type=="Pirate"||f.Tag=="SPRT")return Role.Pirate;
            if(f.Type=="Military")return Role.Military;
            if(f.Type=="Builder"||f.Type=="Miner")return Role.Industry;
            if(f.Type=="Trader")return Role.Trader;
            return Role.Independent;
        }

        private static long Key(GalaxyFaction f)
        {
            unchecked
            {
                uint h=2166136261;
                foreach(char ch in f.Tag)h=(h^char.ToUpperInvariant(ch))*16777619;
                return h;
            }
        }

        private static double Draw(long seed,long a,long b,long salt,double weight)
        {
            double u=(GalaxyCampaignRules.RandomKey(seed,a,b,salt)+.5)/4294967296.0;
            return -Math.Log(u)/weight;
        }

        private static double Aggression(Role role)
        {
            switch(role)
            {
                case Role.Pirate:return 5;
                case Role.Military:return 3.2;
                case Role.Industry:return 1.65;
                case Role.Trader:return .72;
                default:return 1.8;
            }
        }

        private static int Cap(Role role)
        {return role==Role.Pirate?4:role==Role.Military?3:role==Role.Trader?2:3;}

        internal static List<int> PlayerTargets(GalaxyCampaignSave s,long home,
            Func<GalaxyFaction,Relation> relation,Func<GalaxyFaction,int> reputation,int first=0)
        {
            int active=s.Factions.Count,nativeHostiles=0,safePorts=0;
            var expected=new List<int>();var candidates=new List<Candidate>();
            var onHome=new HashSet<int>();
            var world=GalaxyCampaignRules.Find(s,home);
            foreach(int owner in GalaxyOpeningPopulation.Slots(world))onHome.Add(owner);
            for(int i=0;i<s.Factions.Count;i++)
            {
                var faction=s.Factions[i];var r=relation(faction);
                if(r==Relation.Missing||r==Relation.Player){active--;continue;}
            }
            for(int i=0;i<s.Factions.Count;i++)
            {
                var f=s.Factions[i];var r=relation(f);
                if(r==Relation.Hostile){nativeHostiles++;continue;}
                if(r==Relation.Friendly||r==Relation.Neutral)safePorts++;
                if(i<first||r!=Relation.Neutral||reputation(f)!=0)continue;
                if(GalaxyCampaignRules.SpecialEnemy(f)||f.Tag=="SPRT"){expected.Add(i);continue;}
                double weight=Aggression(Of(f))*(onHome.Contains(i)?1.35:1)*(f.Profile==1?1.2:1);
                candidates.Add(new Candidate{Slot=i,Rank=Draw(s.Seed,Key(f),0,581,weight)});
            }
            candidates.Sort((a,b)=>a.Rank!=b.Rank?a.Rank.CompareTo(b.Rank):
                string.CompareOrdinal(s.Factions[a.Slot].Tag,s.Factions[b.Slot].Tag));
            double share=.44+(GalaxyCampaignRules.RandomKey(s.Seed,581,488)%13)/100.0;
            int goal=(int)Math.Round(active*share,MidpointRounding.AwayFromZero);
            int reserve=Math.Min(2,safePorts);
            foreach(var c in candidates)
            {
                if(nativeHostiles+expected.Count>=goal||safePorts-expected.Count<=reserve)break;
                expected.Add(c.Slot);
            }
            return expected;
        }

        internal static void Establish(GalaxyCampaignSave s,int previousCount)
        {
            int n=s.Factions.Count;
            var old=s.Diplomacy;var next=new int[n*n];var degree=new int[n];var caps=new int[n];
            var special=new bool[n];var roles=new Role[n];var min=new int[n];var tags=new long[n];
            for(int i=0;i<n;i++)
            {
                special[i]=GalaxyCampaignRules.SpecialEnemy(s.Factions[i]);
                roles[i]=Of(s.Factions[i]);tags[i]=Key(s.Factions[i]);caps[i]=Cap(roles[i]);
                min[i]=roles[i]==Role.Pirate?2:roles[i]==Role.Military?1:0;
            }
            int edges=0,ordinary=0;
            for(int i=0;i<n;i++)if(!special[i])ordinary++;
            var shared=new HashSet<long>[n];
            for(int i=0;i<n;i++)shared[i]=new HashSet<long>();
            foreach(var w in s.Worlds)foreach(int owner in GalaxyOpeningPopulation.Slots(w))shared[owner].Add(w.Id);
            var pairs=new List<Pair>();
            for(int i=0;i<n;i++)for(int j=i+1;j<n;j++)
            {
                bool previous=i<previousCount&&j<previousCount;
                if((s.Factions[i].Player||s.Factions[j].Player)&&!previous)
                {if(special[i]||special[j])next[i*n+j]=next[j*n+i]=-1;continue;}
                if(special[i]||special[j]){next[i*n+j]=next[j*n+i]=-1;continue;}
                if(previous)
                {
                    int d=old[i*previousCount+j];next[i*n+j]=next[j*n+i]=d;
                    if(d==-1){degree[i]++;degree[j]++;edges++;}
                    if(d!=0||s.OpeningRivalriesPlanned)continue;
                }
                double weight=(Aggression(roles[i])+Aggression(roles[j]))*(shared[i].Overlaps(shared[j])?2.45:1);
                if(roles[i]==Role.Trader&&roles[j]==Role.Trader)weight*=.21;
                if(roles[i]==Role.Military&&roles[j]==Role.Military)weight*=1.24;
                if(roles[i]==Role.Industry&&roles[j]==Role.Industry)weight*=1.16;
                pairs.Add(new Pair{A=i,B=j,Rank=Draw(s.Seed,Math.Min(tags[i],tags[j]),Math.Max(tags[i],tags[j]),953,weight)});
            }
            pairs.Sort((a,b)=>a.Rank!=b.Rank?a.Rank.CompareTo(b.Rank):a.A!=b.A?a.A.CompareTo(b.A):a.B.CompareTo(b.B));
            int target=(ordinary*5+3)/4;
            if(n>previousCount&&previousCount>0&&s.OpeningRivalriesPlanned)
                target=Math.Max(target,edges+n-previousCount);
            for(int pass=0;pass<2;pass++)
            {
                foreach(var p in pairs)
                {
                    int i=p.A,j=p.B;
                    if(next[i*n+j]!=0||degree[i]>=caps[i]||degree[j]>=caps[j])continue;
                    if(pass==0&&degree[i]>=min[i]&&degree[j]>=min[j])continue;
                    if(pass==1&&edges>=target)break;
                    next[i*n+j]=next[j*n+i]=-1;degree[i]++;degree[j]++;edges++;
                }
            }
            s.Diplomacy=new List<int>(next);
            s.OpeningRivalriesPlanned=true;
        }

        internal static int RivalCount(GalaxyCampaignSave s,int slot)
        {
            if(s==null||slot<0||slot>=s.Factions.Count)return 0;
            int count=0,n=s.Factions.Count;
            for(int j=0;j<n;j++)if(s.Diplomacy[slot*n+j]<0)count++;
            return count;
        }
    }
}
