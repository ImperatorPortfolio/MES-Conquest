using System;

namespace Conquest
{
    // Stable faction identity + seeded personality; no per-tick random choices.
    internal sealed class FactionDoctrine
    {
        public readonly string Name;
        public readonly int EconomyFirst,ScoutSupport;
        public readonly long Reserve;
        public readonly double Bearing,ExpansionStep;
        public long StrategicReserve(CampaignState state,int index)
        {
            var c=state.Colonies[index];int threats=0;
            foreach(var contact in c.Contacts)
                for(int j=0;j<state.Colonies.Count;j++)
                    if(!state.Colonies[j].Defeated&&state.Colonies[j].Id==contact.FactionId&&state.Relations[index,j]<0)threats++;
            return Reserve+Math.Min(threats,3)*(Name=="Security"?100000L:Name=="Commerce"?75000L:50000L);
        }
        public FactionDoctrine(string type,string tag,long id,long seed)
        {
            ulong key=unchecked((ulong)(id^seed));
            double variation=(key%997)/996.0;
            Bearing=2*Math.PI*variation;
            if(tag=="SPRT"||tag=="FCTM"||type.StartsWith("Pirate",StringComparison.Ordinal))
            {Name="Raider";EconomyFirst=1;ScoutSupport=2;Reserve=100000;ExpansionStep=1.2;}
            else if(type.StartsWith("Military",StringComparison.Ordinal))
            {Name="Security";EconomyFirst=2;ScoutSupport=2;Reserve=200000;ExpansionStep=1.0;}
            else if(type.StartsWith("Miner",StringComparison.Ordinal))
            {Name="Extraction";EconomyFirst=5;ScoutSupport=1;Reserve=75000;ExpansionStep=.8;}
            else if(type.StartsWith("Builder",StringComparison.Ordinal))
            {Name="Development";EconomyFirst=2;ScoutSupport=1;Reserve=150000;ExpansionStep=1.4;}
            else if(type.StartsWith("Trader",StringComparison.Ordinal))
            {Name="Commerce";EconomyFirst=3;ScoutSupport=1;Reserve=250000;ExpansionStep=.9;}
            else {Name="Balanced";EconomyFirst=3;ScoutSupport=1;Reserve=150000;ExpansionStep=1;}
            EconomyFirst+=(int)(key%2);
            ExpansionStep*=.9+.2*variation;
        }
    }
}
