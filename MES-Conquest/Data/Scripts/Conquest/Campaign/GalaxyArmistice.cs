using System;
using System.Collections.Generic;

namespace Conquest
{
    public sealed class GalaxyArmisticeTerms
    {
        public int A,B,Until;
        internal GalaxyArmisticeTerms Copy(){return (GalaxyArmisticeTerms)MemberwiseClone();}
    }

    internal static class GalaxyArmistice
    {
        internal static void Start(GalaxyCampaignSave s,int left,int right)
        {
            if(left==right||left<0||right<0||left>=s.Factions.Count||right>=s.Factions.Count||
                s.Diplomacy[left*s.Factions.Count+right]<0)return;
            int a=Math.Min(left,right),b=Math.Max(left,right);
            s.Armistices.RemoveAll(x=>x.A==a&&x.B==b);
            s.Armistices.Add(new GalaxyArmisticeTerms{A=a,B=b,Until=(int)Math.Min(int.MaxValue,(long)s.Turn+6)});
        }
        internal static bool Active(GalaxyCampaignSave s,int left,int right)
        {
            if(s.Armistices.Count==0||left==right||s.Diplomacy[left*s.Factions.Count+right]<0)return false;
            int a=Math.Min(left,right),b=Math.Max(left,right);
            return s.Armistices.Exists(x=>x.A==a&&x.B==b&&x.Until>s.Turn);
        }
        internal static void Advance(GalaxyCampaignSave s)
        {s.Armistices.RemoveAll(x=>x.Until<=s.Turn||s.Diplomacy[x.A*s.Factions.Count+x.B]<0);}
        internal static void Validate(GalaxyCampaignSave s)
        {
            if(s.Armistices==null)throw new InvalidOperationException("Missing campaign armistice ledger.");
            var keys=new HashSet<long>();int n=s.Factions.Count;
            foreach(var x in s.Armistices)
                if(x==null||x.A<0||x.B<=x.A||x.B>=n||x.Until<0||!keys.Add((long)x.A*n+x.B))
                    throw new InvalidOperationException("Invalid campaign armistice.");
        }
    }
}
