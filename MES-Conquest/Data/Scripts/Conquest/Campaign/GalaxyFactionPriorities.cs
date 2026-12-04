using System;

namespace Conquest
{
    // Bounded adjustments for candidates the shared production and construction
    // rules already deemed legal. Pressure never authorizes or pays for an order.
    internal struct GalaxyFactionPriority
    {
        public bool Supplied,RefineryRecovery,RefineryOffline,OreShortage,GoingOverBudget;
        public int HostileBorders,IncomingSieges,Profile;
        public bool UnderAttack { get { return IncomingSieges>0; } }
        public string Reason
        {
            get
            {
                if(!Supplied)return "unsupplied base";
                if(UnderAttack&&RefineryRecovery)return "active siege and refinery supply gap";
                if(UnderAttack)return "active enemy siege";
                if(RefineryRecovery)return "working ore sites without a refinery";
                if(RefineryOffline)return "existing refinery offline";
                if(OreShortage)return "working refinery without an active ore source";
                if(GoingOverBudget)return "unit upkeep at local income limit";
                if(HostileBorders>0)return "hostile frontier";
                return "normal faction doctrine";
            }
        }

        // Add only to a positive weight; zero still means unavailable.
        internal int RecruitWeight(int kind)
        {
            if(!Supplied||GoingOverBudget)return -12;
            if(kind==GalaxyOperations.Troops)
                return UnderAttack?24+(Profile==4?8:0):Math.Min(6,HostileBorders*2);
            if(kind==GalaxyOperations.Scout)
                return UnderAttack?7:HostileBorders>0&&Profile==5?9:0;
            if(kind==GalaxyOperations.Prospector)
            {
                if(UnderAttack)return -5;
                if(OreShortage)return Profile==2||Profile==3?24:16;
                if(RefineryRecovery||RefineryOffline)return -8;
            }
            return 0;
        }

        internal int FacilityWeight(InstallationKind kind)
        {
            if(!Supplied)return -15;
            if(kind==InstallationKind.Refinery&&RefineryRecovery)return Profile==2||Profile==3?35:26;
            if(UnderAttack)
            {
                if(kind==InstallationKind.FrontierFort)return Profile==4?34:24;
                if(kind==InstallationKind.Barracks)return 19;
                if(kind==InstallationKind.MilitaryBase)return 16;
            }
            if(kind==InstallationKind.IndustrialComplex&&RefineryOffline)return -12;
            return 0;
        }
    }

    internal static class GalaxyFactionPriorities
    {
        internal static GalaxyFactionPriority Assess(GalaxyCampaignSave s,GalaxyWorld w,int owner,int home,
            int held,int workingMines,int assignedRefineries,int activeRefineries,long mobileBudget,long mobileUpkeep)
        {
            var faction=s.Factions[owner];
            // Use existing counters for assigned and operating refineries; the
            // old planning mine count also includes dormant inventory, so
            // confirm that at least one current controlled mine can supply ore.
            if(workingMines>0&&!s.Operations.Exists(x=>x.Owner==owner&&x.World==w.Id&&
                x.Kind==(int)InstallationKind.Mine&&GalaxyFacilityBalance.Active(s,w,x)&&(x.Stock>0||x.StoredOre>0)))
                workingMines=0;
            int borders=0,underSiege=0;
            if(held>0)
            {
                for(int cell=0;cell<w.Control.Length;cell++)
                {
                    if(w.Control[cell]!=owner)continue;
                    foreach(int edge in GalaxyCampaignRules.Neighbours(cell))
                    {
                        if(edge<0)continue;
                        int other=w.Control[edge];
                        if(other>=0&&other!=owner&&s.Diplomacy[owner*s.Factions.Count+other]<0)
                        {borders++;break;}
                    }
                }
                foreach(var siege in s.Sieges)
                    if(siege.World==w.Id&&siege.Defender==owner&&siege.Updated>=s.Turn-1&&
                        w.Control[siege.Cell]==owner)underSiege++;
            }
            bool supplied=held>0&&w.Control[home]==owner&&GalaxyFronts.Supplied(s,owner,w,home);
            bool canFundRefinery=GalaxyOperations.CanPay(faction,AssetCatalogue.Get(InstallationKind.Refinery).Cost);
            return new GalaxyFactionPriority
            {
                Profile=faction.Profile,Supplied=supplied,HostileBorders=borders,IncomingSieges=underSiege,
                RefineryRecovery=supplied&&workingMines>0&&assignedRefineries==0&&canFundRefinery,
                RefineryOffline=assignedRefineries>0&&activeRefineries==0,
                OreShortage=workingMines==0&&activeRefineries>0,
                GoingOverBudget=mobileUpkeep>=mobileBudget
            };
        }
    }
}
