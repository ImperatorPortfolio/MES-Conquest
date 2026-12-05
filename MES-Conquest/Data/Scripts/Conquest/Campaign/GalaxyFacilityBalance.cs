using System;
using System.Collections.Generic;

namespace Conquest
{
    // One strategic ledger for both live turns and forecasts. Site inventory is
    // owned by the site, so a change of government does not duplicate its cargo.
    internal static class GalaxyFacilityBalance
    {
        private const int OrePerRound=6, IngotsPerRound=3, OrePrice=6500;
        private static readonly int[] UpgradePrice={0,60,80,100,125};
        private static bool Is(GalaxyOperation a,InstallationKind kind){return a.Kind==(int)kind;}
        internal static int Level(GalaxyOperation a){return Math.Max(1,Math.Min(5,a.Level));}
        internal static bool Active(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation a)
        {return a.Ready<=s.Turn&&!a.OrePending&&!a.Disabled&&!a.Standby&&w.Control[a.Home]==a.Owner;}
        internal static long Upkeep(GalaxyOperation a)
        {
            if(a.Occupation&&!a.Fortified)return 500;
            if(Is(a,InstallationKind.Mine)&&a.DepositLinked&&a.Stock==0&&a.StoredOre==0)return 0;
            return AssetCatalogue.Get((InstallationKind)a.Kind).Upkeep*(5+Level(a)-1)/5;
        }
        internal static bool Exhausted(GalaxyWorld w,int cell){return w.Deposits!=null&&w.Deposits[cell]==1;}
        internal static void BindDeposit(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation a,bool fresh)
        {
            if(w.Deposits==null)w.Deposits=new int[w.Control.Length];
            if(w.Deposits[a.Home]==0)
            {
                // Older saved sites retain exactly the ore left on their books.
                int initial=fresh?360+(int)(GalaxyCampaignRules.RandomKey(s.Seed,w.Id,a.Home,333)%181):a.Stock;
                w.Deposits[a.Home]=initial+1;
            }
            a.Stock=w.Deposits[a.Home]-1;a.DepositLinked=true;
        }
        private static int Rate(GalaxyOperation a,int baseline)
        {
            // Fixed-point carry preserves a 1.25x upgrade on a one-batch output.
            int units=baseline*(Level(a)+3)+a.CapacityProgress;
            a.CapacityProgress=units%4;
            return units/4;
        }
        internal static string Status(GalaxyOperation a,int turn)
        {
            string label=a.Occupation&&!a.Fortified?"Claim anchor":"Level "+Level(a);
            if(a.Disabled)return label+" / Disabled by damage";
            if(a.Standby)return label+" / Upkeep unavailable";
            if(a.UpgradeReady>turn)label+=" / Upgrade in "+(a.UpgradeReady-turn)+" rounds";
            if(Is(a,InstallationKind.Mine))return label+" / "+a.Stock+" ore remaining / "+a.StoredOre+" awaiting delivery"+
                (string.IsNullOrEmpty(a.OreType)?"":" / "+a.OreType+" at "+a.OreDepth+" m");
            if(Is(a,InstallationKind.Refinery))return label+" / "+a.Stock+" ingots in reserve";
            if(Is(a,InstallationKind.IndustrialComplex))return label+" / "+a.Stock+" component batches";
            if(Is(a,InstallationKind.ScienceCenter))return label+" / "+a.Stock+" component batches committed to research";
            if(Is(a,InstallationKind.TradingStation))return label+" / "+a.Sales+" credits last round";
            return label+(Managed((InstallationKind)a.Kind)?" / Operational":" / No active campaign service");
        }

        // Every intermediate sector on a ground route must be friendly.
        // A public market may be the one non-owned destination at its edge.
        private static int[] Routes(GalaxyWorld w,int origin,int owner)
        {
            var hops=new int[w.Control.Length];for(int i=0;i<hops.Length;i++)hops[i]=-1;
            if(w.Control[origin]!=owner)return hops;
            var queue=new Queue<int>();queue.Enqueue(origin);hops[origin]=0;
            while(queue.Count>0)
            {
                int cell=queue.Dequeue();
                foreach(int next in GalaxyCampaignRules.Neighbours(cell))
                    if(next>=0&&w.Control[next]==owner&&hops[next]<0){hops[next]=hops[cell]+1;queue.Enqueue(next);}
            }
            return hops;
        }
        private static int Range(GalaxyCampaignSave s,GalaxyWorld w,int owner,int[] routes)
        {
            int best=0;
            foreach(var depot in s.Operations)
                if(depot.World==w.Id&&depot.Owner==owner&&Is(depot,InstallationKind.LogisticsDepot)&&
                    routes[depot.Home]>=0&&routes[depot.Home]<=2&&Active(s,w,depot))
                    best=Math.Max(best,Level(depot));
            int command=0;
            foreach(var h in s.Sites)
                if(h.World==w.Id&&h.Owner==owner&&h.Level>1&&routes[h.Cell]>=0&&routes[h.Cell]<=2&&
                    (!s.Factions[owner].Player||GalaxyFronts.PoweredHead(s,owner)))
                    command=Math.Max(command,(h.Level-1)/2+1);
            return Math.Max(2+command,best==0?2:3+best);
        }
        private static bool Reach(int[] route,int cell,int range,bool market)
        {
            if(route[cell]>=0&&route[cell]<=range)return true;
            if(market)foreach(int near in GalaxyCampaignRules.Neighbours(cell))
                if(near>=0&&route[near]>=0&&route[near]<range)return true;
            return false;
        }
        internal static GalaxyOperation ComponentSource(GalaxyCampaignSave s,GalaxyWorld w,int owner,int cell,int amount)
        {
            var route=Routes(w,cell,owner);int range=Range(s,w,owner,route);
            return s.Operations.Find(x=>x.World==w.Id&&x.Owner==owner&&Is(x,InstallationKind.IndustrialComplex)&&
                x.Stock>=amount&&Active(s,w,x)&&Reach(route,x.Home,range,false));
        }
        private static int Pull(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation a,InstallationKind kind,int amount)
        {
            var route=Routes(w,a.Home,a.Owner);int range=Range(s,w,a.Owner,route),taken=0;
            foreach(var donor in s.Operations)
            {
                if(taken>=amount)break;
                if(donor.World!=w.Id||donor.Owner!=a.Owner||!Is(donor,kind)||!Active(s,w,donor)||!Reach(route,donor.Home,range,false))continue;
                int available=kind==InstallationKind.Mine?donor.StoredOre:donor.Stock;
                int units=Math.Min(available,amount-taken);taken+=units;
                if(kind==InstallationKind.Mine)donor.StoredOre-=units;else donor.Stock-=units;
            }
            return taken;
        }
        private static int Sell(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation a,int count,Dictionary<long,int> demand)
        {
            if(count<=0)return 0;
            var route=Routes(w,a.Home,a.Owner);int range=Range(s,w,a.Owner,route);
            int total=0;
            foreach(var market in s.Markets)
            {
                if(market.World!=w.Id||market.Cell<0||!Reach(route,market.Cell,range,true))continue;
                int buyer=GalaxyFronts.Slot(s,market.Faction);
                if(buyer<0||buyer==a.Owner||s.Factions[buyer].Defeated||s.Factions[buyer].Player||
                    s.Diplomacy[buyer*s.Factions.Count+a.Owner]<0||s.Diplomacy[a.Owner*s.Factions.Count+buyer]<0)continue;
                int left;
                if(!demand.TryGetValue(market.Id,out left))left=IngotsPerRound;
                long funds=Math.Max(0,s.Factions[buyer].Credits-300000);
                int sold=(int)Math.Min(Math.Min(count-total,left),funds/OrePrice);
                if(sold<=0)continue;
                int cash=sold*OrePrice;demand[market.Id]=left-sold;
                s.Factions[buyer].Credits-=cash;s.Factions[a.Owner].Credits+=cash;a.Sales+=cash;
                total+=sold;if(total==count)break;
            }
            return total;
        }
        internal static long LastSales(GalaxyCampaignSave s,GalaxyWorld w,int owner)
        {
            long sum=0;
            foreach(var x in s.Operations)if(x.World==w.Id&&x.Owner==owner&&Active(s,w,x))sum+=x.Sales;
            return sum;
        }
        internal static bool Managed(InstallationKind kind)
        {
            return kind==InstallationKind.Mine||kind==InstallationKind.Refinery||
                kind==InstallationKind.IndustrialComplex||kind==InstallationKind.TradingStation||
                kind==InstallationKind.FrontierFort||kind==InstallationKind.MilitaryBase||
                kind==InstallationKind.Barracks||kind==InstallationKind.LogisticsDepot||kind==InstallationKind.IntelligenceCenter||
                kind==InstallationKind.ScienceCenter||kind==InstallationKind.Relay||
                kind!=InstallationKind.Headquarters&&GalaxyProduction.Producer(kind);
        }
        internal static int SourceDistance(GalaxyCampaignSave s,GalaxyWorld w,int owner,int cell,InstallationKind kind)
        {
            var route=Routes(w,cell,owner);int range=Range(s,w,owner,route),best=int.MaxValue;
            foreach(var a in s.Operations)
            {
                if(a.World!=w.Id||a.Owner!=owner||!Is(a,kind)||a.Disabled||!Reach(route,a.Home,range,false))continue;
                if(kind==InstallationKind.Mine&&a.Stock<=0&&a.StoredOre<=0)continue;
                best=Math.Min(best,route[a.Home]);
            }
            return best==int.MaxValue?-1:best;
        }
        internal static int FacilityUpgradeComponents(GalaxyCampaignSave s,GalaxyOperation a)
        {return Math.Max(1,Level(a)+1-s.Factions[a.Owner].IndustryResearch);}
        internal static long FacilityUpgradePrice(GalaxyOperation a)
        {return a.Occupation&&!a.Fortified?80000:AssetCatalogue.Get((InstallationKind)a.Kind).Cost*UpgradePrice[Level(a)]/100;}

        internal static bool TryUpgrade(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation a)
        {
            if(!Managed((InstallationKind)a.Kind)||!Active(s,w,a)||Level(a)>=5||a.UpgradeReady!=0)return false;
            if(Is(a,InstallationKind.Mine)&&a.Stock<120)return false;
            int level=Level(a),materials=FacilityUpgradeComponents(s,a);
            long price=FacilityUpgradePrice(a);
            var faction=s.Factions[a.Owner];
            if(!GalaxyOperations.CanPay(faction,price))return false;
            var parts=ComponentSource(s,w,a.Owner,a.Home,materials);if(parts==null)return false;
            var engineers=GalaxyOperations.AvailableEngineers(s,w,a.Owner,a.Home);
            faction.Credits-=price;parts.Stock-=materials;a.UpgradeReady=s.Turn+level+1-(engineers==null?0:1);
            if(engineers!=null)engineers.EngineerWorkTurn=s.Turn;
            return true;
        }
        internal static bool TryAiUpgrade(GalaxyCampaignSave s,GalaxyWorld w,int owner)
        {
            // Prefer a line that has actually been using its input or storing a surplus.
            foreach(var a in s.Operations)
            {
                if(a.Owner!=owner||a.World!=w.Id||!GalaxyOperations.Facility(a))continue;
                if(Is(a,InstallationKind.FrontierFort)&&!GalaxyOperations.HasHostileBorder(s,w,owner,a.Home))continue;
                if(Is(a,InstallationKind.ScienceCenter)&&s.Factions[owner].IndustryResearch>=3)continue;
                if(Is(a,InstallationKind.Mine)&&a.StoredOre>OrePerRound)continue;
                if(Is(a,InstallationKind.Refinery)&&a.Sales==0)continue;
                if(Is(a,InstallationKind.IndustrialComplex)&&a.Stock<8)continue;
                if(Is(a,InstallationKind.TradingStation)&&a.Sales==0)continue;
                if(TryUpgrade(s,w,a))return true;
            }
            return false;
        }
        internal static int IntelLifetime(GalaxyCampaignSave s,GalaxyWorld w,int owner,int home)
        {
            int best=0;
            foreach(var a in s.Operations)
            {
                if(a.World!=w.Id||a.Owner!=owner||!Is(a,InstallationKind.Relay)||!Active(s,w,a))continue;
                var route=Routes(w,a.Home,owner);
                if(Reach(route,home,1+Level(a),false))best=Math.Max(best,Level(a));
            }
            return 8+2*best;
        }

        internal static bool TryHeadquartersUpgrade(GalaxyCampaignSave s,GalaxyWorld w,GalaxyHeadquarters h)
        {
            var owner=s.Factions[h.Owner];int level=Math.Max(1,h.Level);
            if(w.Control[h.Cell]!=h.Owner||level>=(h.Primary?5:3)||h.UpgradeReady!=0||
                owner.Player&&!GalaxyFronts.PoweredHead(s,h.Owner))return false;
            long price=220000L*UpgradePrice[level]/100;
            var parts=ComponentSource(s,w,h.Owner,h.Cell,level+1);
            if(parts==null||!GalaxyOperations.CanPay(owner,price))return false;
            owner.Credits-=price;parts.Stock-=level+1;h.UpgradeReady=s.Turn+level+1;return true;
        }

        internal static void Advance(GalaxyCampaignSave s)
        {
            foreach(var h in s.Sites)
            {
                if(h.UpgradeReady==0)continue;
                if(s.Factions[h.Owner].Player&&!GalaxyFronts.PoweredHead(s,h.Owner)){h.UpgradeReady++;continue;}
                if(s.Turn>=h.UpgradeReady){h.Level=Math.Min(h.Primary?5:3,Math.Max(1,h.Level)+1);h.UpgradeReady=0;}
            }
            foreach(var a in s.Operations)
            {
                if(!GalaxyOperations.Facility(a)||a.OrePending||a.Ready>s.Turn||GalaxyExpeditions.AwaitingFoundation(s,a.Id))continue;
                a.Sales=0;
                var w=GalaxyCampaignRules.Find(s,a.World);
                if(Is(a,InstallationKind.Mine)&&!a.DepositLinked)BindDeposit(s,w,a,false);
                long upkeep=Upkeep(a);
                a.Standby=(!a.Occupation||a.Fortified)&&(a.Disabled||upkeep>0&&!GalaxyOperations.CanPay(s.Factions[a.Owner],upkeep));
                if(a.Disabled||a.Standby)
                {
                    if(a.UpgradeReady>0)a.UpgradeReady++;
                    continue;
                }
                if(upkeep>0)
                {
                    if(!GalaxyOperations.CanPay(s.Factions[a.Owner],upkeep))continue;
                    s.Factions[a.Owner].Credits-=upkeep;
                }
                if(a.UpgradeReady>0&&s.Turn>=a.UpgradeReady)
                {
                    if(a.Occupation&&!a.Fortified)a.Fortified=true;else a.Level=Math.Min(5,Level(a)+1);
                    a.UpgradeReady=0;
                }
                if(Is(a,InstallationKind.Mine)&&a.Stock>0&&a.StoredOre<36)
                {
                    int ore=Math.Min(Math.Min(Rate(a,OrePerRound),a.Stock),36-a.StoredOre);
                    a.Stock-=ore;a.StoredOre+=ore;w.Deposits[a.Home]=a.Stock+1;
                }
            }
            // A refinery stores incomplete pairs instead of losing the odd ore.
            foreach(var a in s.Operations)
            {
                if(!Is(a,InstallationKind.Refinery))continue;
                var w=GalaxyCampaignRules.Find(s,a.World);if(!Active(s,w,a)||a.Stock>=18)continue;
                int limit=Math.Min(18-a.Stock,Rate(a,IngotsPerRound));
                int needed=Math.Max(0,limit*2-a.StoredOre);
                a.StoredOre+=Pull(s,w,a,InstallationKind.Mine,needed);
                int ingots=Math.Min(limit,a.StoredOre/2);a.Stock+=ingots;a.StoredOre-=ingots*2;
            }
            foreach(var a in s.Operations)
            {
                if(!Is(a,InstallationKind.IndustrialComplex))continue;
                var w=GalaxyCampaignRules.Find(s,a.World);if(!Active(s,w,a)||a.Stock>=16)continue;
                int limit=Math.Min(16-a.Stock,Rate(a,1));
                a.StoredOre+=Pull(s,w,a,InstallationKind.Refinery,Math.Max(0,limit*3-a.StoredOre));
                int batches=Math.Min(limit,a.StoredOre/3);a.Stock+=batches;a.StoredOre-=batches*3;
            }
            foreach(var a in s.Operations)
            {
                if(!Is(a,InstallationKind.ScienceCenter))continue;
                var faction=s.Factions[a.Owner];var w=GalaxyCampaignRules.Find(s,a.World);
                if(!Active(s,w,a)||faction.IndustryResearch>=3)continue;
                int goal=4+2*faction.IndustryResearch;
                for(int i=Rate(a,1);i>0&&a.Stock<goal;i--)
                {
                    var source=ComponentSource(s,w,a.Owner,a.Home,1);if(source==null||source.Stock<=4)break;
                    source.Stock--;a.Stock++;
                }
                if(a.Stock>=goal){a.Stock-=goal;faction.IndustryResearch++;}
            }
            var demand=new Dictionary<long,int>();
            foreach(var a in s.Operations)
            {
                if(!Is(a,InstallationKind.TradingStation))continue;
                var w=GalaxyCampaignRules.Find(s,a.World);if(!Active(s,w,a))continue;
                a.Stock+=Pull(s,w,a,InstallationKind.Refinery,Math.Min(12-a.Stock,Rate(a,3)));
                a.Stock-=Sell(s,w,a,Math.Min(3+Level(a)-1,a.Stock),demand);
            }
            foreach(var a in s.Operations)
            {
                if(!Is(a,InstallationKind.Refinery)||a.Stock==0)continue;
                var w=GalaxyCampaignRules.Find(s,a.World);if(!Active(s,w,a))continue;
                a.Stock-=Sell(s,w,a,Math.Min(3,a.Stock),demand);
            }
        }
    }
}
