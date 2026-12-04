using System;
using VRageMath;

namespace Conquest
{
    internal sealed class InfrastructureCapacity
    {
        public int Admin,Supply,Security,Work,AdminUsed,SupplyUsed,SecurityUsed,WorkUsed,Projects,Operational,Scouts,FormationSupport;
        public int MineLevels,RefineryLevels,IndustrialLevels;
        public long Income,Upkeep,ReservedUpkeep;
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
                if(!a.Operational)continue;
                Operational++;Levels[(int)a.Kind]+=a.Integrity<50&&(a.Kind==InstallationKind.Refinery||a.Kind==InstallationKind.IndustrialComplex)?0:a.Level;
                Admin+=d.AdminOutput*a.Level;Supply+=d.SupplyOutput*a.Level;Security+=d.SecurityOutput*a.Level;Work+=d.WorkOutput*a.Level;
                if(a.Kind==InstallationKind.Headquarters||a.Kind==InstallationKind.Mine)Income+=d.Income*a.Level*a.Integrity/100;
                FormationSupport+=ForceSystem.Support(a);
                if(a.Kind==InstallationKind.Headquarters||a.Kind==InstallationKind.MilitaryBase)Scouts+=a.Level*(a.Kind==InstallationKind.Headquarters?c.Doctrine.ScoutSupport:2);
            }
            MineLevels=Levels[(int)InstallationKind.Mine];RefineryLevels=Levels[(int)InstallationKind.Refinery];IndustrialLevels=Levels[(int)InstallationKind.IndustrialComplex];
            // Local processing capacity is consumed once per hour; trade/routes and material inventories arrive in Stage 09.
            int processed=Math.Min(RefineryLevels,MineLevels/2);
            Income+=processed*AssetCatalogue.Get(InstallationKind.Refinery).Income;
            Income+=Math.Min(IndustrialLevels,processed/2)*AssetCatalogue.Get(InstallationKind.IndustrialComplex).Income;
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
            if(ReservedUpkeep+d.Upkeep*additionalLevel>Income)return "operating affordability";
            return null;
        }
        public string AuditLine()
        {return "admin="+AdminUsed+"/"+Admin+" supply="+SupplyUsed+"/"+Supply+" security="+SecurityUsed+"/"+Security+" work="+WorkUsed+"/"+Work+" committedUpkeep="+ReservedUpkeep;}
    }
}
