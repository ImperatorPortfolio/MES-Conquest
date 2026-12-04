using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // CampaignEngine exclusively mutates a new snapshot. History and views consume
    // completed snapshots; shared frontier geometry is immutable by contract.
    internal sealed class CampaignColony
    {
        public int Slot,SiteCursor,GovernedRegions;
        public bool Defeated;
        public double PlanetRadius;
        public readonly List<Installation> Assets=new List<Installation>();
        public readonly List<MilitaryFormation> Forces=new List<MilitaryFormation>();
        public readonly FactionKnowledge Knowledge;
        public CampaignColony(FactionKnowledge knowledge=null){Knowledge=knowledge??new FactionKnowledge();}
        public long Id,Credits,CapitalId,GoodsIncome,SmoothedGoodsIncome;
        public int Ore,Ingots,Components=16,EmergencyCommandKits=1,CommandDisabledHours;
        public long CommandBreachBy;
        public int StoredRovers,StoredDrones,Wounded,Recovered,Research,Fuel,Rations,Orbitals,OrbitalFreight,SpecialReady;
        public readonly List<FacilityJob> FacilityJobs=new List<FacilityJob>();
        public readonly List<Custody> Prisoners=new List<Custody>();
        public readonly Dictionary<int,Vector3D> SurveyedDeposits=new Dictionary<int,Vector3D>();
        public readonly Dictionary<long,MaterialStock> SiteStock=new Dictionary<long,MaterialStock>();
        public readonly List<MaterialFreight> Freight=new List<MaterialFreight>();
        public ProspectingOrder Prospect;
        public FactionDoctrine Doctrine;
        public int NextSector,NextScoutSerial;
        public readonly int[] SurveyCompleted=new int[ReconnaissanceSystem.Sectors];
        public readonly List<ReconScout> Scouts=new List<ReconScout>();
        public readonly List<ReconContact> Contacts=new List<ReconContact>();
        public string Tag,Name,Type;
        public Vector3D Centre,U,V;
        public ForecastFrontier Holding, PendingHolding;
        public string FrontierStatus="Awaiting first decision";
        public CampaignColony Copy()
        {
            var copy=new CampaignColony(Knowledge.Copy()){Doctrine=Doctrine,Defeated=Defeated,NextSector=NextSector,NextScoutSerial=NextScoutSerial,Slot=Slot,Id=Id,CapitalId=CapitalId,Tag=Tag,Name=Name,Type=Type,Centre=Centre,U=U,V=V,Credits=Credits,
                SiteCursor=SiteCursor,GovernedRegions=GovernedRegions,PlanetRadius=PlanetRadius,GoodsIncome=GoodsIncome,SmoothedGoodsIncome=SmoothedGoodsIncome,
                Ore=Ore,Ingots=Ingots,Components=Components,EmergencyCommandKits=EmergencyCommandKits,CommandDisabledHours=CommandDisabledHours,CommandBreachBy=CommandBreachBy,Prospect=Prospect,
                Holding=Holding,PendingHolding=PendingHolding,FrontierStatus=FrontierStatus,
                StoredRovers=StoredRovers,StoredDrones=StoredDrones,Wounded=Wounded,Recovered=Recovered,Research=Research,
                Fuel=Fuel,Rations=Rations,Orbitals=Orbitals,OrbitalFreight=OrbitalFreight,SpecialReady=SpecialReady};
            copy.FacilityJobs.AddRange(FacilityJobs);copy.Prisoners.AddRange(Prisoners);
            Array.Copy(SurveyCompleted,copy.SurveyCompleted,SurveyCompleted.Length);
            foreach(var a in Assets)copy.Assets.Add(a);
            foreach(var f in Forces)copy.Forces.Add(f);
            foreach(var scout in Scouts)copy.Scouts.Add(scout.Copy());
            foreach(var contact in Contacts)copy.Contacts.Add(contact);
            foreach(var pair in SurveyedDeposits)copy.SurveyedDeposits.Add(pair.Key,pair.Value);
            foreach(var pair in SiteStock)copy.SiteStock.Add(pair.Key,pair.Value);
            copy.Freight.AddRange(Freight);
            return copy;
        }
        public int Mines {get{int n=0;foreach(var a in Assets)if(a.Kind==InstallationKind.Mine&&a.Operational)n++;return n;}}
        public double Radius {get{return Holding.Radius;}}
    }

    internal sealed class CampaignState
    {
        public readonly int Hour;
        public readonly long Seed,DecisionSeed;
        public long NextAssetId=1;
        public long StrategicWinner;
        public bool ControlInitialized;
        public readonly int[] Control=new int[TerritorialControl.Count];
        public readonly double PlanetRadius;
        public readonly List<CampaignColony> Colonies=new List<CampaignColony>();
        public readonly List<CampaignEvent> Events=new List<CampaignEvent>();
        public readonly List<string> Decisions=new List<string>();
        public readonly List<CampaignTransaction> Transactions=new List<CampaignTransaction>();
        public int[,] Relations,TruceUntil;
        public long[,] WarIds;
        public BorderGrievance[,] Grievances;
        public readonly List<CampaignWar> Wars=new List<CampaignWar>();
        public readonly BattleHistory Battles;
        public readonly Dictionary<long,int> ActiveBattles=new Dictionary<long,int>();
        public readonly Dictionary<int,int> ExtractedOre=new Dictionary<int,int>();
        public CampaignState(int hour,long seed,double planetRadius,BattleHistory battles=null,long decisionSeed=0)
        {Hour=hour;Seed=seed;DecisionSeed=decisionSeed;PlanetRadius=planetRadius;Battles=battles??new BattleHistory();for(int i=0;i<Control.Length;i++)Control[i]=-1;}
        public CampaignState Next()
        {
            var next=new CampaignState(checked(Hour+1),Seed,PlanetRadius,Battles.Copy(),DecisionSeed);next.NextAssetId=NextAssetId;next.StrategicWinner=StrategicWinner;next.ControlInitialized=ControlInitialized;
            Array.Copy(Control,next.Control,Control.Length);
            foreach(var c in Colonies)next.Colonies.Add(c.Copy());
            int n=Colonies.Count;next.Relations=new int[n,n];next.TruceUntil=new int[n,n];next.WarIds=new long[n,n];next.Grievances=new BorderGrievance[n,n];
            for(int i=0;i<n;i++)for(int j=0;j<n;j++)
            {next.Relations[i,j]=Relations[i,j];next.TruceUntil[i,j]=TruceUntil[i,j];next.WarIds[i,j]=WarIds[i,j];next.Grievances[i,j]=Grievances[i,j];}
            foreach(var w in Wars)next.Wars.Add(w);
            foreach(var pair in ActiveBattles)next.ActiveBattles.Add(pair.Key,pair.Value);
            foreach(var pair in ExtractedOre)next.ExtractedOre.Add(pair.Key,pair.Value);
            return next;
        }
        public void Record(CampaignEventKind kind,CampaignColony actor=null,CampaignColony target=null,
            int count=0,long amount=0,double area=0,Installation asset=null,MilitaryFormation? force=null,Sighting sight=null,long subject=0,Vector3D? location=null,string detail=null)
        {
            Events.Add(new CampaignEvent(Hour,Events.Count,kind,actor,target,count,amount,area,asset,force,sight,subject,location,detail));
        }
    }
}
