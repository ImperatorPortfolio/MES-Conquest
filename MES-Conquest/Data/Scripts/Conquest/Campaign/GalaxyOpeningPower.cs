using System;
using System.Collections.Generic;

namespace Conquest
{
    internal static class GalaxyOpeningPower
    {
        internal const int Small=0,Regional=1,Major=2,Special=3;

        private static bool NamedMajor(GalaxyFaction f)
        {return f.Tag=="SPRT"||f.Tag=="FSTC";}

        internal static string Label(GalaxyFaction f)
        {return f.Power==Special?"Special enemy":f.Power==Major?"Major":f.Power==Regional?"Regional":"Small";}

        internal static int Reach(GalaxyFaction f)
        {return f.Power==Major?5:f.Power==Regional?4:3;}

        internal static int Footprint(GalaxyFaction f,long seed,long world,int slot)
        {
            int roll=(int)(GalaxyCampaignRules.RandomKey(seed,world,slot,779)%2);
            if(f.Power==Major)return 4+roll+(f.Home==world?1:0);
            if(f.Power==Regional||f.Power==Special)return 3+roll;
            return 2+roll;
        }

        private static double Rank(GalaxyCampaignSave s,GalaxyFaction f)
        {
            double u=(GalaxyCampaignRules.RandomKey(s.Seed,f.NativeId,2159)+.5)/4294967296.0;
            double weight=f.Type=="Military"?2.0:f.Type=="Builder"||f.Type=="Pirate"?1.5:1.0;
            return -Math.Log(u)/weight;
        }

        internal static void Assign(GalaxyCampaignSave s,int firstNew)
        {
            int n=s.Factions.Count,majors=0,regions=0;
            var choices=new List<int>();
            for(int i=0;i<n;i++)
            {
                var f=s.Factions[i];
                if(!f.PowerAssigned)
                {
                    if(GalaxyCampaignRules.SpecialEnemy(f))f.Power=Special;
                    else if(NamedMajor(f))f.Power=Major;
                    else {choices.Add(i);continue;}
                }
                if(f.Power==Major)majors++;else if(f.Power==Regional)regions++;
            }
            choices.Sort((i,j)=>{
                int d=Rank(s,s.Factions[i]).CompareTo(Rank(s,s.Factions[j]));
                return d!=0?d:string.CompareOrdinal(s.Factions[i].Tag,s.Factions[j].Tag);
            });
            int majorGoal=Math.Min(5,Math.Max(2,1+n/10)),regionalGoal=n/4;
            foreach(int i in choices)
            {
                var f=s.Factions[i];
                if(majors<majorGoal){f.Power=Major;majors++;}
                else if(regions<regionalGoal){f.Power=Regional;regions++;}
                else f.Power=Small;
            }
            for(int i=0;i<n;i++)
            {
                var f=s.Factions[i];if(f.PowerAssigned)continue;
                f.PowerAssigned=true;
                if(i<firstNew)continue;
                int spread=(int)(GalaxyCampaignRules.RandomKey(s.Seed,f.NativeId,2153)%21);
                int percent=(f.Power==Small?80:f.Power==Regional?150:f.Power==Major?260:280)+spread;
                f.Credits=CampaignRules.StartingCredits*percent/100;
            }
        }
    }
}
