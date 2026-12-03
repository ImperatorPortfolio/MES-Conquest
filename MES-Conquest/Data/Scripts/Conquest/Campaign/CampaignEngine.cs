using System;
using System.Globalization;

namespace Conquest
{
    // Deterministic strategic transition. No native session, save, UI or grid APIs.
    // Reconnaissance and differentiated investment share this transition.
    // Native diplomatic metadata remains unchanged until the war system.
    internal sealed class CampaignEngine
    {
        private readonly double radius;
        private readonly FrontierPlanner frontier;
        private readonly ReconnaissanceSystem recon;
        public CampaignEngine(double planetRadius)
        {
            if(!(planetRadius>0)||double.IsInfinity(planetRadius))
                throw new ArgumentException("Planet radius must be positive and finite.","planetRadius");
            radius=planetRadius;
            frontier=new FrontierPlanner(radius);recon=new ReconnaissanceSystem(radius);
        }
        public CampaignState Advance(CampaignState before)
        {
            if(before==null||before.PlanetRadius!=radius||before.Colonies.Count==0)
                throw new InvalidOperationException("Invalid campaign snapshot.");
            var next=before.Next();int round=next.Hour,n=next.Colonies.Count;
            // Phase 1: settle income from previously operational assets; advance projects.
            for(int i=0;i<n;i++)
            {
                var c=next.Colonies[i];long income=c.Income,upkeep=c.Upkeep;
                long opening=c.Credits;
                TreasuryLedger.Post(next,c,CampaignTransactionKind.Income,income);
                TreasuryLedger.Post(next,c,CampaignTransactionKind.Upkeep,-upkeep);
                next.Record(CampaignEventKind.Income,c,amount:income-upkeep);
                string completed="";
                if(c.MineRemaining>0&&--c.MineRemaining==0){c.Mines++;completed+="; mine completed";next.Record(CampaignEventKind.MineCommissioned,c,count:1); }
                if(c.RetireRemaining>0&&--c.RetireRemaining==0)
                {
                    int retired=c.RetiringForts;c.RetiringForts=0;
                    long salvage=retired*CampaignRules.FortCost/4;TreasuryLedger.Post(next,c,CampaignTransactionKind.Salvage,salvage);
                    next.Record(CampaignEventKind.FortsRetired,c,count:retired,amount:salvage);
                    completed+="; retired "+retired+" forts, +"+CampaignRules.Money(salvage);
                }
                if(c.FrontierRemaining>0&&--c.FrontierRemaining==0)
                {
                    int built=c.PendingForts;
                    c.Holding=c.PendingHolding;c.PendingHolding=null;
                    c.RetiringForts=c.PendingRetire;c.PendingRetire=0;c.PendingForts=0;
                    if(c.RetiringForts>0)c.RetireRemaining=1;
                    next.Record(CampaignEventKind.FrontierCommissioned,c,count:built,area:c.Holding.Area);
                    completed+="; "+built+" forts complete, frontier "+c.Holding.Area.ToString("N1",CultureInfo.InvariantCulture)+" km2";
                }
                next.Decisions.Add(c.Tag+" SETTLE opening="+opening+" income="+income+" upkeep="+upkeep+
                    " balance="+c.Credits+" completed="+(completed.Length>0?completed:"none"));
            }
            recon.Advance(next);
            // Phase 2: resolve decisions in a stable rotating priority order.
            // All expansion checks include reserved holdings, so no simultaneous overlap.
            for(int step=0;step<n;step++)
            {
                int i=(round+step)%n;var c=next.Colonies[i];
                // Reconnaissance and construction compete for actual treasury.
                // Economic-first doctrines purchase their first mine before their scout.
                if(c.Doctrine.EconomyFirst<=2||c.Mines>0)recon.Plan(next,c);
                else next.Decisions.Add(c.Tag+" SCOUT PROCUREMENT defer: establish first operating mine");
                int desiredMines=CampaignRules.MineLimit;
                long strategicReserve=c.Doctrine.StrategicReserve(next,i);
                long reserve=strategicReserve;
                if(c.Mines>=c.Doctrine.EconomyFirst&&c.FrontierRemaining==0&&c.RetireRemaining==0)
                    reserve+=c.Holding.IsCap?4*CampaignRules.FortCost:CampaignRules.FortCost;
                next.Decisions.Add(c.Tag+" DOCTRINE "+c.Doctrine.Name+" economyFirst="+c.Doctrine.EconomyFirst+" contacts="+c.Contacts.Count+" reserve="+reserve);
                string mineDecision=c.MineRemaining>0?"reject: construction active":c.Mines>=desiredMines?"reject: mine cap":
                    c.Credits<CampaignRules.MineCost+reserve?"reject: treasury or expansion reserve":"accept: available capacity and funds";
                next.Decisions.Add(c.Tag+" MINE "+mineDecision+" count="+c.Mines+" remaining="+c.MineRemaining+
                    " cash="+c.Credits+" cost="+CampaignRules.MineCost+" reserve="+reserve);
                if(c.MineRemaining==0&&c.Mines<desiredMines&&c.Credits>=CampaignRules.MineCost+reserve)
                {
                    TreasuryLedger.Post(next,c,CampaignTransactionKind.MineConstruction,-CampaignRules.MineCost);c.MineRemaining=2;
                    next.Record(CampaignEventKind.MineOrdered,c,count:1,amount:CampaignRules.MineCost);
                }
                string previousStatus=c.FrontierStatus;
                if(c.FrontierRemaining>0)c.FrontierStatus="Building frontier";
                else if(c.RetireRemaining>0)c.FrontierStatus="Retiring replaced fort";
                else
                {
                    int build,retire;
                    ForecastFrontier target=frontier.ChooseExpansion(next,i,out build,out retire);
                    next.Decisions.Add(c.Tag+" FRONTIER SELECTION "+(target==null?"none":"selected area="+CampaignRules.Number(target.Area)+" build="+build+" retire="+retire+" vertices="+FrontierPlanner.Vertices(target)));
                    if(target==null)c.FrontierStatus="Blocked: neighbours, link range or geometry";
                    else
                    {
                        long cost=build*CampaignRules.FortCost;
                        if(c.Credits<cost+strategicReserve)c.FrontierStatus="Saving "+CampaignRules.Money(cost)+" for frontier";
                        else
                        {
                            TreasuryLedger.Post(next,c,CampaignTransactionKind.FrontierConstruction,-cost);c.FrontierRemaining=CampaignRules.FrontierDuration;
                            c.PendingHolding=target;c.PendingForts=build;c.PendingRetire=retire;
                            c.FrontierStatus="Building frontier";
                            next.Record(retire>0?CampaignEventKind.FrontierRelocationOrdered:CampaignEventKind.FrontierOrdered,c,count:build,amount:cost,area:target.Area);
                        }
                    }
                }
                next.Decisions.Add(c.Tag+" FRONTIER "+c.FrontierStatus+" activeForts="+c.Holding.Points.Length+
                    " retiring="+c.RetiringForts+" pending="+c.PendingForts+" remaining="+c.FrontierRemaining+
                    " area="+CampaignRules.Number(c.Holding.Area)+" pendingArea="+(c.PendingHolding==null?"none":CampaignRules.Number(c.PendingHolding.Area))+
                    " cash="+c.Credits);
                if(c.FrontierStatus!=previousStatus&&c.FrontierStatus.StartsWith("Blocked",StringComparison.Ordinal))
                    next.Record(CampaignEventKind.FrontierBlocked,c);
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
                next.Decisions.Add(c.Tag+" END cash="+c.Credits+" mines="+c.Mines+" forts="+c.Forts+
                    " areaKm2="+CampaignRules.Number(c.Holding.Area)+" scouts="+c.Scouts.Count+" contacts="+c.Contacts.Count+" combat=NOT_IMPLEMENTED");
            TreasuryLedger.Validate(before,next);
            return next;
        }

    }
}
