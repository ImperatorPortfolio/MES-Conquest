using System;

namespace Conquest
{
    internal enum InstallationKind { Headquarters, FrontierFort, Mine, Refinery, TradingStation, IndustrialComplex, MilitaryBase, Shipyard, LogisticsDepot }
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
        // Provisional balance. Trading stations do not earn until routes exist.
        public static readonly InstallationDefinition[] Entries={
            new InstallationDefinition(InstallationKind.Headquarters,"Headquarters","HQ",1000000,50000,5000,4,0,0,0,18,18,10,5),
            new InstallationDefinition(InstallationKind.FrontierFort,"Frontier Fort","F",400000,0,5000,3,1,1,0,0,0,3,0),
            new InstallationDefinition(InstallationKind.Mine,"Mining Outpost","M",250000,100000,10000,2,1,1,1,0,0,0,0),
            new InstallationDefinition(InstallationKind.Refinery,"Refinery","R",500000,200000,25000,3,2,2,1,0,0,0,0),
            new InstallationDefinition(InstallationKind.TradingStation,"Trading Station","T",750000,0,20000,3,2,2,1,0,0,0,0),
            new InstallationDefinition(InstallationKind.IndustrialComplex,"Industrial Complex","I",1500000,600000,70000,5,3,3,2,0,0,0,3),
            new InstallationDefinition(InstallationKind.MilitaryBase,"Military Base","B",400000,0,20000,3,2,2,0,0,0,12,0),
            new InstallationDefinition(InstallationKind.Shipyard,"Shipyard","Y",2000000,0,60000,6,3,4,2,0,0,0,0),
            new InstallationDefinition(InstallationKind.LogisticsDepot,"Logistics Depot","L",300000,0,12000,2,1,0,1,0,16,0,0)
        };
        public static InstallationDefinition Get(InstallationKind kind){return Entries[(int)kind];}
    }
}
