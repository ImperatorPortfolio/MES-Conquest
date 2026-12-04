using System;

namespace Conquest
{
    internal enum InstallationKind { Headquarters, FrontierFort, Mine, Refinery, TradingStation, IndustrialComplex, MilitaryBase, Shipyard, LogisticsDepot, Barracks, VehicleFactory, DroneFactory, ScienceCenter, IntelligenceCenter, Relay, SpecialOperations, RepairYard, FieldHospital, DetentionWing, FuelYard, Airfield, Agriculture, OrbitalPort }
    internal sealed class InstallationDefinition
    {
        public readonly InstallationKind Kind;
        public readonly string Name,Symbol;
        public readonly long Cost,Income,Upkeep;
        public readonly int Hours,Admin,Supply,Security,AdminOutput,SupplyOutput,SecurityOutput,WorkOutput;
        public InstallationDefinition(InstallationKind kind,string name,string symbol,long cost,long income,long upkeep,int hours,
            int admin,int supply,int security,int adminOutput,int supplyOutput,int securityOutput,int workOutput)
        {Kind=kind;Name=name;Symbol=symbol;Cost=cost;Income=income;Upkeep=upkeep;Hours=hours;Admin=admin;Supply=supply;Security=security;
         AdminOutput=adminOutput;SupplyOutput=supplyOutput;SecurityOutput=securityOutput;WorkOutput=workOutput;}
        public long UpgradeCost(int next){return Cost*next/2;}
    }
    internal static class AssetCatalogue
    {
        // Production and sales are posted from the material economy, not these site definitions.
        public static readonly InstallationDefinition[] Entries={
            new InstallationDefinition(InstallationKind.Headquarters,"Headquarters","HQ",1000000,90000,5000,4,0,0,0,18,18,10,5),
            new InstallationDefinition(InstallationKind.FrontierFort,"Frontier Fort","F",220000,0,3000,3,1,1,0,0,0,3,0),
            new InstallationDefinition(InstallationKind.Mine,"Mining Outpost","M",180000,0,3000,2,1,1,1,0,0,0,0),
            new InstallationDefinition(InstallationKind.Refinery,"Refinery","R",300000,0,5000,3,2,2,1,0,0,0,0),
            new InstallationDefinition(InstallationKind.TradingStation,"Trading Station","T",360000,0,12000,3,2,2,1,0,0,0,0),
            new InstallationDefinition(InstallationKind.IndustrialComplex,"Industrial Complex","I",470000,0,12000,5,3,3,2,8,0,0,3),
            new InstallationDefinition(InstallationKind.MilitaryBase,"Military Base","B",300000,0,9000,3,2,2,0,0,0,12,0),
            new InstallationDefinition(InstallationKind.Shipyard,"Surface Shipyard","Y",2000000,0,60000,6,3,4,2,0,0,0,0),
            new InstallationDefinition(InstallationKind.LogisticsDepot,"Logistics Depot","L",240000,0,6500,2,1,0,1,0,16,0,0),
            new InstallationDefinition(InstallationKind.Barracks,"Barracks","BR",195000,0,4200,3,1,1,0,0,0,0,0),
            new InstallationDefinition(InstallationKind.VehicleFactory,"Vehicle Factory","VF",345000,0,7800,4,2,2,0,0,0,0,0),
            new InstallationDefinition(InstallationKind.DroneFactory,"Drone Factory","DF",330000,0,5800,4,2,1,0,0,0,0,0),
            new InstallationDefinition(InstallationKind.ScienceCenter,"Science Centre","SC",355000,0,6500,4,2,1,0,0,0,0,0),
            new InstallationDefinition(InstallationKind.IntelligenceCenter,"Intelligence Centre","IC",255000,0,4700,3,1,1,0,0,0,0,0),
            new InstallationDefinition(InstallationKind.Relay,"Communications Relay","CR",115000,0,2100,2,1,0,0,0,0,0,0),
            new InstallationDefinition(InstallationKind.SpecialOperations,"Special Operations Wing","SO",260000,0,5500,3,1,1,0,0,0,0,0),
            new InstallationDefinition(InstallationKind.RepairYard,"Recovery Garage","RG",215000,0,4400,3,1,1,0,0,0,0,0),
            new InstallationDefinition(InstallationKind.FieldHospital,"Field Hospital","FH",175000,0,3400,3,1,1,0,0,0,0,0),
            new InstallationDefinition(InstallationKind.DetentionWing,"Detention Wing","DW",170000,0,3300,3,1,1,0,0,0,0,0),
            new InstallationDefinition(InstallationKind.FuelYard,"Fuel & Utility Yard","FY",190000,0,3600,3,1,1,0,0,0,0,0),
            new InstallationDefinition(InstallationKind.Airfield,"Surface Port","SP",440000,0,7900,4,2,2,0,0,0,0,0),
            new InstallationDefinition(InstallationKind.Agriculture,"Agricultural Settlement","AG",150000,0,2800,3,1,1,0,0,0,0,0),
            new InstallationDefinition(InstallationKind.OrbitalPort,"Launch Complex","OP",590000,0,9500,5,2,2,0,0,0,0,0)
        };
        // One ground installation per role. The live streamer validates its footprint before spawning.
        private static readonly string[][] PrefabTiers={
            new[]{"P9_RegionalHeadquarters"},
            new[]{"P11_VanguardOutpost"},
            new[]{"CQ_ProspectingStation_Automated"},
            new[]{"P4_ProcessingPlant"},
            new[]{"Economy_Outpost_11"},
            new[]{"P3_ManufacturingFacility"},
            new[]{"P15_PirateStronghold"},
            new[]{"P6_OreProcessingFacility"},
            new[]{"P2_StorageDepot"},
            new[]{"P10_MilitaryBarracks"},
            new[]{"P14_SalvageYard"},
            new[]{"Pirate_Base_Medium_mk.1"},
            new[]{"P7_FieldResearchOutpost"},
            new[]{"P12_MilitaryWatchtower"},
            new[]{"P13_PirateRelayPost"},
            new[]{"P1_SupplyPost"},
            new[]{"ScrapRaceGarage"},
            new[]{"Economy_Outpost_7"},
            new[]{"Economy_Outpost_12_Pirate"},
            new[]{"Economy_Outpost_8"},
            new[]{"P8_ShippingPlatform"},
            new[]{"P30_AbandonedFarmstead"},
            new[]{"CQ_OrbitalLaunchComplex"}
        };
        public static string PrefabAt(InstallationKind kind,int tier)
        {
            var row=PrefabTiers[(int)kind];
            return tier>0?row[0]:"";
        }
        public static InstallationDefinition Get(InstallationKind kind){return Entries[(int)kind];}
    }
}
