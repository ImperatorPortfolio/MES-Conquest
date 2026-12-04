using System;

namespace Conquest
{
    internal enum StrategicChoiceKind { Investment=1, Expansion, War, Expedition, Reinforcement, Patrol, Research }

    // One keyed draw per legal option. This is equivalent to drawing with weights
    // proportional to exp(utility / temperature), without a shared mutable RNG.
    // The scenario seed is deliberately not consulted here.
    internal struct StrategicChoice
    {
        private readonly ulong key;
        private readonly double temperature;
        private readonly StrategicChoiceKind kind;
        private double best, total;
        public int Count {get;private set;}
        public double Priority {get;private set;}
        public double Score {get;private set;}
        private double Draw {get;set;}

        public StrategicChoice(CampaignState s,StrategicChoiceKind kind,long actor,long context,double temperature)
            : this()
        {
            this.kind=kind;this.temperature=temperature;
            key=Mix(unchecked((ulong)s.DecisionSeed));
            key=Mix(key^unchecked((ulong)s.Hour));key=Mix(key^(ulong)kind);
            key=Mix(key^unchecked((ulong)actor));key=Mix(key^unchecked((ulong)context));
        }

        public bool Consider(long option,double score)
        {
            if(double.IsNaN(score)||double.IsInfinity(score))return false;
            ulong bits=Mix(key^unchecked((ulong)option));
            // Midpoint of a 52-bit bucket, strictly between zero and one.
            double u=((bits>>12)+0.5)*(1.0/4503599627370496.0);
            double priority=score-temperature*Math.Log(-Math.Log(u));
            if(Count==0){best=score;total=1;}
            else if(score>best){total=1+total*Math.Exp((best-score)/temperature);best=score;}
            else total+=Math.Exp((score-best)/temperature);
            if(Count++>0&&priority<=Priority)return false;
            Priority=priority;Score=score;Draw=u;return true;
        }

        public void Audit(CampaignState s,CampaignColony c,long context,string selected)
        {
            if(Count<2)return;
            s.Decisions.Add(c.Tag+" WEIGHTED "+kind+" context="+context+" options="+Count+" chosen="+selected+
                " utility="+CampaignRules.Number(Score)+" highest="+CampaignRules.Number(best)+
                " probability="+CampaignRules.Number(Math.Round(Math.Exp((Score-best)/temperature)/total,6))+
                " draw="+CampaignRules.Number(Math.Round(Draw,8)));
        }

        private static ulong Mix(ulong x)
        {
            unchecked
            {
                x+=0x9E3779B97F4A7C15UL;
                x=(x^(x>>30))*0xBF58476D1CE4E5B9UL;
                x=(x^(x>>27))*0x94D049BB133111EBUL;
                return x^(x>>31);
            }
        }
    }
}
