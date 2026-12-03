using System;
using System.Globalization;

namespace Conquest
{
    // Deterministic strategic transition. No native session, save, UI or grid APIs.
    // The existing expansion and diplomatic test heuristics are retained until
    // their scheduled replacement; the forecast is the first engine consumer.
    internal sealed class CampaignEngine
    {
        private readonly double radius;
        private readonly FrontierPlanner frontier;
        public CampaignEngine(double planetRadius)
        {
            if(!(planetRadius>0)||double.IsInfinity(planetRadius))
                throw new ArgumentException("Planet radius must be positive and finite.","planetRadius");
            radius=planetRadius;
            frontier=new FrontierPlanner(radius);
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
            // Phase 2: resolve decisions in a stable rotating priority order.
            // All expansion checks include reserved holdings, so no simultaneous overlap.
            for(int step=0;step<n;step++)
            {
                int i=(round+step)%n;var c=next.Colonies[i];
                // Save for expansion once a viable income base exists; no ring-dependent mine ceiling.
                int desiredMines=CampaignRules.MineLimit;
                long reserve=c.Mines>=3&&c.FrontierRemaining==0&&c.RetireRemaining==0
                    ?(c.Holding.IsCap?4*CampaignRules.FortCost:CampaignRules.FortCost):0;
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
                    next.Decisions.Add(c.Tag+" FRONTIER SELECTION "+(target==null?"none":"best area="+CampaignRules.Number(target.Area)+" build="+build+" retire="+retire+" vertices="+FrontierPlanner.Vertices(target)));
                    if(target==null)c.FrontierStatus="Blocked: neighbours, link range or geometry";
                    else
                    {
                        long cost=build*CampaignRules.FortCost;
                        if(c.Credits<cost)c.FrontierStatus="Saving "+CampaignRules.Money(cost)+" for frontier";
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
            // Phase 3: bilateral decisions use the same completed/reserved snapshot.
            // No combat or territorial transfers are fabricated.
            for(int i=0;i<n;i++)for(int j=i+1;j<n;j++)
            {
                var a=next.Colonies[i];var b=next.Colonies[j];
                double gap=ForecastFrontier.Distance(a.Centre,b.Centre,radius)-a.Radius-b.Radius;
                int old=before.Relations[i,j],value=old;
                bool aggressive=a.Tag=="SPRT"||a.Tag=="FCTM"||b.Tag=="SPRT"||b.Tag=="FCTM"||
                    a.Type.StartsWith("Military",StringComparison.Ordinal)||b.Type.StartsWith("Military",StringComparison.Ordinal);
                int schedule=(i*17+j*31+round)%11;
                if(old>=0&&gap<30000&&aggressive&&schedule==0)value=-1;
                else if(old==-1&&gap>40000&&schedule==0)value=0;
                else if(old==0&&gap<50000&&!aggressive&&schedule==0)value=1;
                next.Decisions.Add("DIPLOMACY "+a.Tag+"/"+b.Tag+" old="+old+" new="+value+
                    " capGapM="+CampaignRules.Number(gap)+" aggressive="+aggressive+" schedule="+schedule+
                    " decision="+(old!=value?"change":schedule!=0?"hold: decision interval":"hold: relation or distance threshold"));
                if(old!=value)
                {
                    next.Relations[i,j]=next.Relations[j,i]=value;
                    next.Record(value<0?CampaignEventKind.TestHostility:value>0?CampaignEventKind.TestFriendly:CampaignEventKind.TestPeace,a,b);
                }
            }
            foreach(var c in next.Colonies)
                next.Decisions.Add(c.Tag+" END cash="+c.Credits+" mines="+c.Mines+" forts="+c.Forts+
                    " areaKm2="+CampaignRules.Number(c.Holding.Area)+" military=NOT_IMPLEMENTED");
            TreasuryLedger.Validate(before,next);
            return next;
        }

    }
}
