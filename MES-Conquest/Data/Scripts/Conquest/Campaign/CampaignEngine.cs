using System;
using System.Diagnostics;
using VRageMath;

namespace Conquest
{
    // Deterministic strategic transition. No native session, save, UI or grid APIs.
    // Reconnaissance and differentiated investment share this transition.
    // Native diplomatic metadata remains unchanged until the war system.
    internal struct CampaignTiming
    {
        public double SettlementMs,ReconMs,PlanningMs,ValidationMs,TotalMs;
        public string AuditLine(){return "settleMs="+CampaignRules.Number(SettlementMs)+" reconMs="+CampaignRules.Number(ReconMs)+" planMs="+CampaignRules.Number(PlanningMs)+" validateMs="+CampaignRules.Number(ValidationMs)+" totalMs="+CampaignRules.Number(TotalMs);}
    }
    internal sealed class CampaignEngine
    {
        private readonly double radius;
        private readonly ConstructionSystem construction;
        private readonly ReconnaissanceSystem recon;
        public CampaignEngine(double planetRadius,Vector3D origin)
        {
            if(!(planetRadius>0)||double.IsInfinity(planetRadius))
                throw new ArgumentException("Planet radius must be positive and finite.","planetRadius");
            radius=planetRadius;
            construction=new ConstructionSystem(radius,origin);recon=new ReconnaissanceSystem(radius);
        }
        public CampaignState Advance(CampaignState before,out CampaignTiming timing)
        {
            timing=new CampaignTiming();var timer=Stopwatch.StartNew();
            if(before==null||before.PlanetRadius!=radius||before.Colonies.Count==0)
                throw new InvalidOperationException("Invalid campaign snapshot.");
            var next=before.Next();int round=next.Hour,n=next.Colonies.Count;
            // Settle previous operational output, then complete previously paid work.
            for(int i=0;i<n;i++)
            {
                var c=next.Colonies[i];var cap=new InfrastructureCapacity(c);long opening=c.Credits;
                TreasuryLedger.Post(next,c,CampaignTransactionKind.Income,cap.Income);
                TreasuryLedger.Post(next,c,CampaignTransactionKind.Upkeep,-cap.Upkeep);
                next.Record(CampaignEventKind.Income,c,amount:cap.Income-cap.Upkeep);
                construction.Advance(next,c);
                next.Decisions.Add(c.Tag+" SETTLE opening="+opening+" income="+cap.Income+" upkeep="+cap.Upkeep+" balance="+c.Credits+" "+cap.AuditLine());
            }
            timing.SettlementMs=timer.Elapsed.TotalMilliseconds;
            recon.Advance(next);
            timing.ReconMs=timer.Elapsed.TotalMilliseconds-timing.SettlementMs;
            for(int step=0;step<n;step++)
            {
                int i=(round+step)%n;var c=next.Colonies[i];
                if(c.Doctrine.EconomyFirst<=2||c.Mines>0)recon.Plan(next,c);
                else next.Decisions.Add(c.Tag+" SCOUT PROCUREMENT defer: establish first operating mine");
                construction.Plan(next,i);
            }
            // Baseline relations and observation events are recorded independently.
            // No diplomatic decisions are made in this stage; do not generate fake
            // all-pairs 'hold' evaluations every hour.
            foreach(var c in next.Colonies)
            {
                var cap=new InfrastructureCapacity(c);
                next.Decisions.Add(c.Tag+" END cash="+c.Credits+" assets="+c.Assets.Count+" operational="+cap.Operational+
                    " areaKm2="+CampaignRules.Number(c.Holding.Area)+" scouts="+c.Scouts.Count+" contacts="+c.Contacts.Count+" "+cap.AuditLine()+" combat=NOT_IMPLEMENTED");
            }
            timing.PlanningMs=timer.Elapsed.TotalMilliseconds-timing.SettlementMs-timing.ReconMs;
            construction.Validate(next);
            TreasuryLedger.Validate(before,next);
            timing.TotalMs=timer.Elapsed.TotalMilliseconds;
            timing.ValidationMs=timing.TotalMs-timing.SettlementMs-timing.ReconMs-timing.PlanningMs;
            return next;
        }

    }
}
