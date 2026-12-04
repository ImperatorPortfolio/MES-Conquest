using System;
using VRageMath;

namespace Conquest
{
    internal sealed class InfrastructureCapacity
    {
        public int Admin,Supply,Security,Work,AdminUsed,SupplyUsed,SecurityUsed,WorkUsed,Projects,Operational,Scouts,FormationSupport;
        public int MineLevels,RefineryLevels,IndustrialLevels;
        public long Income,OperatingIncome,Upkeep,ReservedUpkeep;
        public readonly int[] Counts=new int[AssetCatalogue.Entries.Length],Levels=new int[AssetCatalogue.Entries.Length],ReservedLevels=new int[AssetCatalogue.Entries.Length];
        public InfrastructureCapacity(CampaignColony c)
        {
            if(c.Defeated)return;
            foreach(var a in c.Assets)
            {
                var d=a.Definition;int l=a.ReservedLevel;
                AdminUsed+=d.Admin*l;SupplyUsed+=a.SupplyPerTier*l;SecurityUsed+=d.Security*l;
                ReservedUpkeep+=d.Upkeep*l+a.Garrison*500L;SupplyUsed+=(a.Garrison+7)/8;Counts[(int)a.Kind]++;ReservedLevels[(int)a.Kind]+=l;
                if(a.Remaining>0){Projects++;WorkUsed++;}
                if(a.Level>0)Upkeep+=d.Upkeep*a.Level+a.Garrison*500L;
                if(!a.Serviceable)continue;
                Operational++;Levels[(int)a.Kind]+=a.Integrity<50&&(a.Kind==InstallationKind.Refinery||a.Kind==InstallationKind.IndustrialComplex)?0:a.Level;
                Admin+=d.AdminOutput*a.Level;Supply+=d.SupplyOutput*a.Level;Security+=d.SecurityOutput*a.Level;Work+=d.WorkOutput*a.Level;
                if(a.Kind==InstallationKind.Headquarters&&a.Id==c.CapitalId)Income+=d.Income*a.Integrity/100;
                FormationSupport+=ForceSystem.Support(a);
                if(a.Kind==InstallationKind.Headquarters||a.Kind==InstallationKind.MilitaryBase)Scouts+=2*a.Level*a.Integrity/100;
                if(a.Kind==InstallationKind.Relay&&a.Integrity>=40)Scouts+=a.Level;
            }
            MineLevels=Levels[(int)InstallationKind.Mine];RefineryLevels=Levels[(int)InstallationKind.Refinery];IndustrialLevels=Levels[(int)InstallationKind.IndustrialComplex];
            // Modest regional revenue pays for administering and defending controlled space.
            // Cap it so holding the entire planet cannot overwhelm the material economy.
            Income+=750L*Math.Min(36,Math.Max(0,c.GovernedRegions-2));
            OperatingIncome=Income+c.SmoothedGoodsIncome*3/4;
            Income+=c.GoodsIncome;
            if(c.Prospect.Id!=0){Projects++;WorkUsed++;AdminUsed++;SupplyUsed++;ReservedUpkeep+=ResourceEconomy.SurveyUpkeep;Upkeep+=ResourceEconomy.SurveyUpkeep;}
            foreach(var force in c.Forces)
            {
                AdminUsed+=force.Admin;SupplyUsed+=force.SupplyDemand;SecurityUsed+=force.Security;ReservedUpkeep+=force.Upkeep;
                if(force.Order==FormationOrder.Training){Projects++;WorkUsed++;}else Upkeep+=force.Upkeep;
            }
            foreach(var scout in c.Scouts)
            {
                AdminUsed++;SupplyUsed++;ReservedUpkeep+=ReconnaissanceSystem.Upkeep;
                if(scout.Remaining>0){WorkUsed++;Projects++;}else Upkeep+=ReconnaissanceSystem.Upkeep;
            }
        }
        public static int SupplyDemand(CampaignColony c,Vector3D direction,InstallationDefinition d,int level)
        {
            if(d.Supply==0)return 0;
            double distance=ForecastFrontier.Distance(c.Centre,direction,c.PlanetRadius);
            return (d.Supply+(int)(distance/15000))*level;
        }
        public string Reject(CampaignColony c,InstallationDefinition d,int additionalSupply,int additionalLevel,int work,long cost,long reserve)
        {
            if(c.Credits<cost+reserve)return "treasury/reserve";
            if(WorkUsed+work>Work)return "construction throughput";
            if(d.Admin*additionalLevel>0&&AdminUsed+d.Admin*additionalLevel>Admin)return "administration";
            if(additionalSupply>0&&SupplyUsed+additionalSupply>Supply)return "supply";
            if(d.Security*additionalLevel>0&&SecurityUsed+d.Security*additionalLevel>Security)return "security";
            if(ReservedUpkeep+d.Upkeep*additionalLevel>OperatingIncome)return "operating affordability";
            return null;
        }
        public string AuditLine()
        {return "admin="+AdminUsed+"/"+Admin+" supply="+SupplyUsed+"/"+Supply+" security="+SecurityUsed+"/"+Security+" work="+WorkUsed+"/"+Work+" committedUpkeep="+ReservedUpkeep;}
    }
}
