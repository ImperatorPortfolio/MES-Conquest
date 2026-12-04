using System;
using System.Collections.Generic;
using System.Text;
using VRageMath;

namespace Conquest
{
    internal sealed class ConstructionSystem
    {
        private readonly double radius;
        private readonly Vector3D origin;
        private readonly FrontierPlanner frontier;
        private readonly InstallationGeography geography;
        private long firstNewId;
        public ConstructionSystem(double radius,Vector3D origin){this.radius=radius;this.origin=origin;geography=new InstallationGeography(radius);frontier=new FrontierPlanner(radius,geography);}
        public void BeginPlanning(CampaignState s)
        {firstNewId=s.NextAssetId;geography.Rebuild(s);}
        public void Advance(CampaignState state,CampaignColony c)
        {
            if(c.Defeated)return;
            for(int i=c.Assets.Count-1;i>=0;i--)
            {
                var a=c.Assets[i];if(BattleSystem.UnderSiege(state,a.Id))continue;
                if(a.Integrity<100&&a.Level>0&&!a.Retiring)
                {
                    int repair=Math.Min(10,100-a.Integrity);long cost=Math.Max(1000,a.Definition.Cost*a.Level*repair/200);
                    if(c.Credits>=cost+c.Doctrine.Reserve){TreasuryLedger.Post(state,c,CampaignTransactionKind.InstallationRepair,-cost,a.Id);c.Assets[i]=a.WithIntegrity(a.Integrity+repair);state.Record(CampaignEventKind.InstallationRepaired,c,amount:cost,asset:c.Assets[i]);}
                    continue;
                }
                if(a.Remaining==0)continue;
                var next=a.Progress();
                if(next.Remaining==0&&a.Retiring)
                {
                    long salvage=a.PaidCost/4;
                    TreasuryLedger.Post(state,c,CampaignTransactionKind.Salvage,salvage,a.Id);
                    c.Assets.RemoveAt(i);
                    state.Record(CampaignEventKind.InstallationRetired,c,amount:salvage,asset:a);
                    continue;
                }
                c.Assets[i]=next;
                if(next.Remaining==0)state.Record(a.Level==0?CampaignEventKind.InstallationCommissioned:CampaignEventKind.InstallationUpgraded,c,asset:next);
            }
            if(c.PendingHolding==null)return;
            foreach(var p in c.PendingHolding.Points)
                if(FindFort(c,p,true)==null)return;
            // Atomic handover: every vertex is backed by an operational installation.
            c.Holding=c.PendingHolding;c.PendingHolding=null;
            for(int i=0;i<c.Assets.Count;i++)
            {
                var a=c.Assets[i];if(a.Kind!=InstallationKind.FrontierFort||!a.Operational)continue;
                bool retained=false;
                foreach(var p in c.Holding.Points)if(Same(p,a.Direction)){retained=true;break;}
                if(!retained)
                {
                    // Retain valuable upgraded interior forts rather than destroy them.
                    bool assigned=false;foreach(var f in c.Forces)if(f.TargetId==a.Id||f.HomeId==a.Id){assigned=true;break;}
                    if(!assigned&&a.Garrison==0&&a.Level==1&&a.Remaining==0&&!BattleSystem.UnderSiege(state,a.Id))
                    {
                        var available=new InfrastructureCapacity(c);
                        if(available.SecurityUsed<=available.Security-a.Definition.SecurityOutput*a.Level&&available.WorkUsed<available.Work)c.Assets[i]=a.Retire();
                    }
                }
            }
            state.Record(CampaignEventKind.FrontierCommissioned,c,area:c.Holding.Area);
        }
        private static bool Same(Vector3D a,Vector3D b){return (a-b).LengthSquared()<1e-14;}
        private static Installation FindFort(CampaignColony c,Vector3D p,bool operational)
        {
            foreach(var a in c.Assets)if(a.Kind==InstallationKind.FrontierFort&&!a.Retiring&&Same(a.Direction,p)&&(!operational||a.Operational))return a;
            return null;
        }
        private bool Site(CampaignColony c,InstallationKind kind,out Vector3D p)
        {
            // Deterministic rotating spiral; finite work per proposal, not a category limit.
            for(int i=0;i<96;i++)
            {
                int k=c.SiteCursor++;
                double angle=c.Doctrine.Bearing+k*2.399963229728653;
                double fraction=((k%97)+.5)/97;
                p=ForecastFrontier.AtDistance(c.Centre,c.U*Math.Cos(angle)+c.V*Math.Sin(angle),Math.Sqrt(fraction)*c.Holding.Radius*.96,radius);
                if(c.Holding.Contains(p)&&geography.Clear(kind,p))return true;
            }
            p=Vector3D.Zero;return false;
        }
        private void Build(CampaignState state,CampaignColony c,InstallationDefinition d,Vector3D p)
        {
            long id=state.NextAssetId++;
            var a=new Installation(id,c.Id,d.Kind,p,origin+p*radius,0,1,d.Hours,d.Cost,InfrastructureCapacity.SupplyDemand(c,p,d,1));
            TreasuryLedger.Post(state,c,CampaignTransactionKind.InstallationConstruction,-d.Cost,id);
            c.Assets.Add(a);geography.Add(a);state.Record(CampaignEventKind.InstallationOrdered,c,amount:d.Cost,asset:a);
        }
        private double Preference(CampaignColony c,InstallationKind kind)
        {
            string doctrine=c.Doctrine.Name;
            if(kind==InstallationKind.Mine)return doctrine=="Extraction"?1.5:doctrine=="Raider"?.75:1;
            if(kind==InstallationKind.MilitaryBase)return doctrine=="Security"||doctrine=="Raider"?1.8:.7;
            if(kind==InstallationKind.IndustrialComplex||kind==InstallationKind.Refinery)return doctrine=="Development"?1.5:1;
            if(kind==InstallationKind.TradingStation)return doctrine=="Commerce"?1.8:.5;
            return 1;
        }
        private double Value(CampaignColony c,InfrastructureCapacity cap,InstallationDefinition d,int level,int formationDemand)
        {
            int count=cap.Counts[(int)d.Kind],levels=cap.Levels[(int)d.Kind],reserved=cap.ReservedLevels[(int)d.Kind];
            double score=0;
            switch(d.Kind)
            {
                case InstallationKind.Mine:
                    // Interim demand curve until actual surveyed reserves and production are authoritative.
                    int demand=Math.Max(c.Doctrine.EconomyFirst,2+(int)Math.Ceiling(c.Holding.Area/100));
                    score=reserved<demand?90.0/(1+reserved*.35):0;break;
                case InstallationKind.Refinery:score=cap.MineLevels/2>reserved?105.0/(1+reserved*.2):0;break;
                case InstallationKind.IndustrialComplex:score= Math.Min(cap.MineLevels/2,cap.RefineryLevels)/2>reserved?125.0/(1+reserved*.2):0;break;
                case InstallationKind.Headquarters:score=150*Math.Max((double)cap.AdminUsed/Math.Max(1,cap.Admin),(double)cap.WorkUsed/Math.Max(1,cap.Work))-75; if(reserved>levels)score=0;break;
                case InstallationKind.LogisticsDepot:score=reserved>levels?0:160.0*cap.SupplyUsed/Math.Max(1,cap.Supply)-75;break;
                case InstallationKind.MilitaryBase:score=reserved>levels?0:Math.Max(140.0*cap.SecurityUsed/Math.Max(1,cap.Security)-65,formationDemand>2*reserved?85:0);break;
                // Future route and ship systems: build initial capability when viable; no fictional trade income.
                case InstallationKind.TradingStation:score=c.Contacts.Count>0&&count==0&&cap.MineLevels>=3?24:0;break;
                case InstallationKind.Shipyard:score=cap.IndustrialLevels>0&&count==0?22:0;break;
                case InstallationKind.FrontierFort:score=c.Contacts.Count>0&&level>0?18.0/(1+levels*.15):0;break;
            }
            if(level>0)score*=1.25/(1+level*.15);
            return Math.Max(0,score)*Preference(c,d.Kind);
        }
        public void Plan(CampaignState state,int index)
        {
            var c=state.Colonies[index];if(c.Defeated)return;long reserve=c.Doctrine.StrategicReserve(state,index);
            if(c.Holding.IsEmpty)
            {
                var capClaim=ForecastFrontier.Starter(c.Centre,radius);bool clear=true;
                foreach(var other in state.Colonies)if(other!=c&&!capClaim.Disjoint(other.PendingHolding??other.Holding,radius,CampaignRules.Clearance)){clear=false;break;}
                if(clear){c.Holding=capClaim;state.Record(CampaignEventKind.FrontierCommissioned,c,area:capClaim.Area,detail:"Command centre restored a legal starter claim");}
            }
            var cap=new InfrastructureCapacity(c);
            // Reserve frontier first once the faction has its doctrine-specific economic foundation.
            if(!c.Holding.IsEmpty&&cap.MineLevels>=c.Doctrine.EconomyFirst)PlanFrontier(state,index,cap,reserve);
            cap=new InfrastructureCapacity(c);
            Vector3D site=Vector3D.Zero;
            int formationDemand=ForceSystem.Demand(state,index);
            Installation upgrade=null;InstallationDefinition build=null;double best=0;
            foreach(var d in AssetCatalogue.Entries)
            {
                if(d.Kind==InstallationKind.FrontierFort)continue;
                double score=Value(c,cap,d,0,formationDemand);
                Vector3D candidate=Vector3D.Zero;
                string reject=score<=0?"no marginal benefit":cap.Reject(c,d,d.Supply,1,1,d.Cost,reserve);
                if(reject==null&&score<=best)reject="lower utility than available project";
                if(reject==null&&!Site(c,d.Kind,out candidate))reject="no separated site within holding";
                if(reject==null)reject=cap.Reject(c,d,InfrastructureCapacity.SupplyDemand(c,candidate,d,1),1,1,d.Cost,reserve);
                state.Decisions.Add(c.Tag+" BUILD "+d.Kind+" score="+CampaignRules.Number(score)+" "+(reject??"eligible"));
                if(reject==null&&score>best){best=score;build=d;upgrade=null;site=candidate;}
            }
            var upgradeScores=new double[AssetCatalogue.Entries.Length,4];
            var scoreKnown=new bool[AssetCatalogue.Entries.Length,4];
            // Preserve every evaluated asset ID and outcome, grouping identical results.
            var groups=new Dictionary<string,StringBuilder>();var order=new List<string>();
            foreach(var a in c.Assets)
            {
                if(!a.Operational||a.Remaining>0||a.Level>=4||a.Integrity<100||BattleSystem.UnderSiege(state,a.Id)||a.Kind==InstallationKind.Headquarters&&a.Id!=c.CapitalId&&a.Level>=2)continue;
                int kind=(int)a.Kind,level=a.Level;
                if(!scoreKnown[kind,level]){upgradeScores[kind,level]=Value(c,cap,a.Definition,level,formationDemand);scoreKnown[kind,level]=true;}
                double score=upgradeScores[kind,level];
                long cost=a.Definition.UpgradeCost(a.Level+1);
                string reject=score<=0?"no marginal benefit":cap.Reject(c,a.Definition,a.SupplyPerTier,1,1,cost,reserve);
                string key=a.Kind+" L"+level+" score="+CampaignRules.Number(score)+" "+(reject??"eligible");
                StringBuilder ids;
                if(!groups.TryGetValue(key,out ids)){ids=new StringBuilder();groups.Add(key,ids);order.Add(key);}
                if(ids.Length>0)ids.Append(',');ids.Append(a.Id);
                if(reject==null&&score>best){best=score;upgrade=a;build=null;}
            }
            foreach(string key in order)state.Decisions.Add(c.Tag+" UPGRADE GROUP "+key+" assets="+groups[key].ToString());
            if(upgrade!=null)
            {
                long cost=upgrade.Definition.UpgradeCost(upgrade.Level+1);
                var a=upgrade.Upgrade(cost);
                TreasuryLedger.Post(state,c,CampaignTransactionKind.InstallationUpgrade,-cost,a.Id);
                c.Assets[c.Assets.IndexOf(upgrade)]=a;
                state.Record(CampaignEventKind.InstallationUpgradeOrdered,c,amount:cost,asset:a);
                state.Decisions.Add(c.Tag+" SELECT upgrade asset="+a.Id+" score="+CampaignRules.Number(best));
            }
            else if(build!=null)
            {
                Build(state,c,build,site);
                state.Decisions.Add(c.Tag+" SELECT build "+build.Kind+" score="+CampaignRules.Number(best));
            }
            else state.Decisions.Add(c.Tag+" SELECT none "+cap.AuditLine());
            if(c.PendingHolding==null&&cap.MineLevels<c.Doctrine.EconomyFirst)c.FrontierStatus="Building economic foundation";
        }
        private void PlanFrontier(CampaignState state,int index,InfrastructureCapacity cap,long reserve)
        {
            var c=state.Colonies[index];
            if(c.PendingHolding!=null){c.FrontierStatus="Building frontier";return;}
            foreach(var a in c.Assets)if(a.Retiring){c.FrontierStatus="Retiring replaced fort";return;}
            int minimum=c.Holding.IsCap?4:1;
            var fort=AssetCatalogue.Get(InstallationKind.FrontierFort);
            if(c.Credits<minimum*fort.Cost+reserve||cap.WorkUsed+minimum>cap.Work||cap.AdminUsed+minimum>cap.Admin||cap.SupplyUsed+minimum>cap.Supply||cap.ReservedUpkeep+minimum*fort.Upkeep>cap.Income)
            {
                c.FrontierStatus="Frontier: awaiting funds or capacity";
                state.Decisions.Add(c.Tag+" FRONTIER defer: minimum reservation unavailable "+cap.AuditLine());return;
            }
            int build,retire;
            var target=frontier.ChooseExpansion(state,index,cap,reserve,out build,out retire);
            string reason=null;
            if(target==null)reason="no affordable valid boundary/site";
            else
            {
                var d=AssetCatalogue.Get(InstallationKind.FrontierFort);int admin=0,supply=0,work=0;long cost=0;
                foreach(var p in target.Points)
                {
                    if(FindFort(c,p,false)!=null)continue;
                    admin+=d.Admin;supply+=InfrastructureCapacity.SupplyDemand(c,p,d,1);work++;cost+=d.Cost;
                }
                if(work==0)reason="no new control point";
                else if(c.Credits<cost+reserve)reason="treasury/reserve";
                else if(cap.WorkUsed+work>cap.Work)reason="construction throughput";
                else if(cap.AdminUsed+admin>cap.Admin)reason="administration";
                else if(cap.SupplyUsed+supply>cap.Supply)reason="supply";
                else if(cap.ReservedUpkeep+work*d.Upkeep>cap.Income)reason="operating affordability";
                if(reason==null)
                {
                    foreach(var p in target.Points)if(FindFort(c,p,false)==null)Build(state,c,d,p);
                    c.PendingHolding=target;c.FrontierStatus="Building frontier";
                    state.Record(retire>0?CampaignEventKind.FrontierRelocationOrdered:CampaignEventKind.FrontierOrdered,c,count:work,amount:cost,area:target.Area);
                    state.Decisions.Add(c.Tag+" FRONTIER reserved "+FrontierPlanner.Vertices(target));
                    return;
                }
            }
            string previous=c.FrontierStatus;c.FrontierStatus="Frontier: "+reason;
            state.Decisions.Add(c.Tag+" FRONTIER reject: "+reason);
            if(reason=="no affordable valid boundary/site"&&previous!=c.FrontierStatus)state.Record(CampaignEventKind.FrontierBlocked,c);
        }
        public void Validate(CampaignState state)
        {
            var ids=new HashSet<long>();
            for(int i=0;i<state.Colonies.Count;i++)
            {
                var c=state.Colonies[i];
                for(int j=i+1;j<state.Colonies.Count;j++)
                {
                    var other=state.Colonies[j];
                    if(!(c.PendingHolding??c.Holding).Disjoint(other.PendingHolding??other.Holding,radius,CampaignRules.Clearance))
                        throw new InvalidOperationException("Overlapping frontier reservations");
                }
                foreach(var a in c.Assets)
                {
                    if(!ids.Add(a.Id)||a.OwnerId!=c.Id||a.Level<0||a.Level>4||a.TargetLevel<1||a.TargetLevel>4||a.Remaining<0||a.Id>=state.NextAssetId||a.TargetLevel<a.Level||a.Level==0&&a.Remaining==0||a.Integrity<0||a.Integrity>100||a.Garrison<0)
                        throw new InvalidOperationException("Invalid installation "+a.Id);
                    if(a.Id>=firstNewId&&!geography.Clear(a.Kind,a.Direction,a.Id))throw new InvalidOperationException("Installation separation violated: "+a.Id);
                    // Captured or isolated installations may be outside jurisdiction.
                }
                // Capacity deficits are legitimate consequences of conquest. All new
                // reservations still pass existing affordability/capacity gates.
                if(!c.Defeated&&!c.Assets.Exists(a=>a.Id==c.CapitalId&&a.Kind==InstallationKind.Headquarters&&a.Operational))throw new InvalidOperationException("Missing command headquarters");
                if(c.Defeated&&(!c.Holding.IsEmpty||c.PendingHolding!=null))throw new InvalidOperationException("Defeated faction holds territory");
                foreach(var p in c.Holding.Points)if(FindFort(c,p,true)==null)throw new InvalidOperationException("Uncommissioned frontier");
                if(c.PendingHolding!=null)foreach(var p in c.PendingHolding.Points)if(FindFort(c,p,false)==null)throw new InvalidOperationException("Unreserved frontier");
            }
        }
    }
}
