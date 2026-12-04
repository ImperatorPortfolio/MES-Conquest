using System;
using System.Diagnostics;
using VRageMath;

namespace Conquest
{
    // Deterministic strategic transition. No native session, save, UI or grid APIs.
    // Reconnaissance and differentiated investment share this transition.
    // Native diplomacy is baseline only; the forecast owns its own war state.
    internal struct CampaignTiming
    {
        public double SettlementMs,ReconMs,ForceMs,DiplomacyMs,BattleMs,PlanningMs,ValidationMs,TotalMs;
        public string AuditLine(){return "settleMs="+CampaignRules.Number(SettlementMs)+" reconMs="+CampaignRules.Number(ReconMs)+" forceMs="+CampaignRules.Number(ForceMs)+" battleMs="+CampaignRules.Number(BattleMs)+" diplomacyMs="+CampaignRules.Number(DiplomacyMs)+" planMs="+CampaignRules.Number(PlanningMs)+" validateMs="+CampaignRules.Number(ValidationMs)+" totalMs="+CampaignRules.Number(TotalMs);}
    }
    internal sealed class CampaignEngine
    {
        private readonly double radius;
        private readonly ConstructionSystem construction;
        private readonly ReconnaissanceSystem recon;
        private readonly ForceSystem forces;
        private readonly IntelligenceSystem intelligence;
        private readonly DiplomacySystem diplomacy;
        private readonly BattleSystem battles;
        public CampaignEngine(double planetRadius,Vector3D origin)
        {
            if(!(planetRadius>0)||double.IsInfinity(planetRadius))
                throw new ArgumentException("Planet radius must be positive and finite.","planetRadius");
            radius=planetRadius;
            construction=new ConstructionSystem(radius,origin);recon=new ReconnaissanceSystem(radius);forces=new ForceSystem(radius);intelligence=new IntelligenceSystem(radius);diplomacy=new DiplomacySystem(radius);battles=new BattleSystem(radius);
        }
        public CampaignState Advance(CampaignState before,out CampaignTiming timing)
        {
            timing=new CampaignTiming();var timer=Stopwatch.StartNew();
            if(before==null||before.PlanetRadius!=radius||before.Colonies.Count==0)
                throw new InvalidOperationException("Invalid campaign snapshot.");
            var next=before.Next();int round=next.Hour,n=next.Colonies.Count;
            if(!next.ControlInitialized)TerritorialControl.Initialize(next);
            // Settle previous operational output, then complete previously paid work.
            for(int i=0;i<n;i++)
            {
                var c=next.Colonies[i];if(c.Defeated)continue;
                construction.RecoverCommand(next,c);
                ResourceEconomy.Advance(next,c,diplomacy);
                StrategicFacilities.Advance(next,c);
                var cap=new InfrastructureCapacity(c);long opening=c.Credits;
                TreasuryLedger.Post(next,c,CampaignTransactionKind.Income,cap.Income);
                long paid=Math.Min(c.Credits,cap.Upkeep);
                TreasuryLedger.Post(next,c,CampaignTransactionKind.Upkeep,-paid);
                next.Record(CampaignEventKind.Income,c,amount:cap.Income-paid);
                if(paid<cap.Upkeep)
                {
                    next.Decisions.Add(c.Tag+" DEFAULT unpaid="+(cap.Upkeep-paid));
                    construction.Austerity(next,c);
                    continue;
                }
                construction.Advance(next,c);
                next.Decisions.Add(c.Tag+" SETTLE opening="+opening+" income="+cap.Income+" upkeep="+cap.Upkeep+" balance="+c.Credits+" "+cap.AuditLine());
            }
            timing.SettlementMs=timer.Elapsed.TotalMilliseconds;
            forces.Advance(next,diplomacy);
            timing.ForceMs=timer.Elapsed.TotalMilliseconds-timing.SettlementMs;
            recon.Advance(next);intelligence.Begin(next);recon.Observe(next,intelligence);forces.Observe(before,next,intelligence);
            timing.ReconMs=timer.Elapsed.TotalMilliseconds-timing.SettlementMs-timing.ForceMs;
            battles.Advance(next,forces,diplomacy);
            timing.BattleMs=timer.Elapsed.TotalMilliseconds-timing.SettlementMs-timing.ForceMs-timing.ReconMs;
            diplomacy.Advance(next);forces.RecallInvalid(next,diplomacy,next.Hour);forces.UpdatePursuits(next);
            timing.DiplomacyMs=timer.Elapsed.TotalMilliseconds-timing.SettlementMs-timing.ForceMs-timing.ReconMs-timing.BattleMs;
            TerritorialControl.Spread(next);
            construction.BeginPlanning(next);
            for(int step=0;step<n;step++)
            {
                int i=(round+step)%n;var c=next.Colonies[i];if(c.Defeated||c.Credits==0)continue;
                // Exploration is a prerequisite for the future resource economy, not a reward for existing mines.
                recon.Plan(next,c);
                forces.Plan(next,i,diplomacy);
                construction.Plan(next,i);
            }
            // Formal diplomatic decisions are committed before new orders.
            foreach(var c in next.Colonies)
            {
                var cap=new InfrastructureCapacity(c);int wars=0,ci=DiplomacySystem.Index(next,c.Id);
                for(int j=0;j<n;j++)if(next.WarIds[ci,j]!=0)wars++;
                next.Decisions.Add(c.Tag+" END cash="+c.Credits+" assets="+c.Assets.Count+" operational="+cap.Operational+
                    " areaKm2="+CampaignRules.Number(TerritorialControl.Area(next,c.Slot))+" regions="+TerritorialControl.Regions(next,c.Slot)+" deposits="+c.SurveyedDeposits.Count+" ore="+c.Ore+" ingots="+c.Ingots+" components="+c.Components+" prospect="+c.Prospect.Id+" freight="+c.Freight.Count+" scouts="+c.Scouts.Count+" contacts="+c.Contacts.Count+" knownObjects="+c.Knowledge.Count+" forces="+c.Forces.Count+" wars="+wars+" "+cap.AuditLine()+" defeated="+c.Defeated);
            }
            timing.PlanningMs=timer.Elapsed.TotalMilliseconds-timing.SettlementMs-timing.ReconMs-timing.ForceMs-timing.DiplomacyMs-timing.BattleMs;
            construction.Validate(next);forces.Validate(next,diplomacy);diplomacy.Validate(next);battles.Validate(next);
            TreasuryLedger.Validate(before,next);ResourceEconomy.Validate(next);
            foreach(var colony in next.Colonies)StrategicFacilities.Validate(colony);
            timing.TotalMs=timer.Elapsed.TotalMilliseconds;
            timing.ValidationMs=timing.TotalMs-timing.SettlementMs-timing.ReconMs-timing.ForceMs-timing.DiplomacyMs-timing.BattleMs-timing.PlanningMs;
            return next;
        }

    }
}
