using System;
using VRageMath;

namespace Conquest
{
    // Deterministic strategic transition. No native session, save, UI or grid APIs.
    // Reconnaissance and differentiated investment share this transition.
    // Native diplomatic metadata remains unchanged until the war system.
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
        public CampaignState Advance(CampaignState before)
        {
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
            recon.Advance(next);
            for(int step=0;step<n;step++)
            {
                int i=(round+step)%n;var c=next.Colonies[i];
                if(c.Doctrine.EconomyFirst<=2||c.Mines>0)recon.Plan(next,c);
                else next.Decisions.Add(c.Tag+" SCOUT PROCUREMENT defer: establish first operating mine");
                construction.Plan(next,i);
            }
            // No omniscient distance-driven diplomacy. Existing native relationship
            // metadata is retained until contact-based negotiation/war is implemented.
            for(int i=0;i<n;i++)for(int j=i+1;j<n;j++)
            {
                var a=next.Colonies[i];var b=next.Colonies[j];
                bool knownA=false,knownB=false;
                foreach(var contact in a.Contacts)if(contact.FactionId==b.Id)knownA=true;
                foreach(var contact in b.Contacts)if(contact.FactionId==a.Id)knownB=true;
                next.Decisions.Add("DIPLOMACY "+a.Tag+"/"+b.Tag+" relation="+next.Relations[i,j]+" discoveredByA="+knownA+" discoveredByB="+knownB+" decision=hold: negotiation and war planner pending");
            }
            foreach(var c in next.Colonies)
            {
                var cap=new InfrastructureCapacity(c);
                next.Decisions.Add(c.Tag+" END cash="+c.Credits+" assets="+c.Assets.Count+" operational="+cap.Operational+
                    " areaKm2="+CampaignRules.Number(c.Holding.Area)+" scouts="+c.Scouts.Count+" contacts="+c.Contacts.Count+" "+cap.AuditLine()+" combat=NOT_IMPLEMENTED");
            }
            construction.Validate(next);
            TreasuryLedger.Validate(before,next);
            return next;
        }

    }
}
