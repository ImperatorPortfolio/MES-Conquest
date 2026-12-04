using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // CampaignEngine exclusively mutates a new snapshot. History and views consume
    // completed snapshots; shared frontier geometry is immutable by contract.
    internal sealed class CampaignColony
    {
        public int Slot,SiteCursor;
        public bool Defeated;
        public double PlanetRadius;
        public readonly List<Installation> Assets=new List<Installation>();
        public readonly List<MilitaryFormation> Forces=new List<MilitaryFormation>();
        public readonly FactionKnowledge Knowledge;
        public CampaignColony(FactionKnowledge knowledge=null){Knowledge=knowledge??new FactionKnowledge();}
        public long Id,Credits,CapitalId;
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
                SiteCursor=SiteCursor,PlanetRadius=PlanetRadius,
                Holding=Holding,PendingHolding=PendingHolding,FrontierStatus=FrontierStatus};
            Array.Copy(SurveyCompleted,copy.SurveyCompleted,SurveyCompleted.Length);
            foreach(var a in Assets)copy.Assets.Add(a);
            foreach(var f in Forces)copy.Forces.Add(f);
            foreach(var scout in Scouts)copy.Scouts.Add(scout.Copy());
            foreach(var contact in Contacts)copy.Contacts.Add(contact);
            return copy;
        }
        public int Mines {get{int n=0;foreach(var a in Assets)if(a.Kind==InstallationKind.Mine&&a.Operational)n++;return n;}}
        public double Radius {get{return Holding.Radius;}}
    }

    internal sealed class CampaignState
    {
        public readonly int Hour;
        public readonly long Seed;
        public long NextAssetId=1;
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
        public CampaignState(int hour,long seed,double planetRadius,BattleHistory battles=null)
        {Hour=hour;Seed=seed;PlanetRadius=planetRadius;Battles=battles??new BattleHistory();}
        public CampaignState Next()
        {
            var next=new CampaignState(checked(Hour+1),Seed,PlanetRadius,Battles.Copy());next.NextAssetId=NextAssetId;
            foreach(var c in Colonies)next.Colonies.Add(c.Copy());
            int n=Colonies.Count;next.Relations=new int[n,n];next.TruceUntil=new int[n,n];next.WarIds=new long[n,n];next.Grievances=new BorderGrievance[n,n];
            for(int i=0;i<n;i++)for(int j=0;j<n;j++)
            {next.Relations[i,j]=Relations[i,j];next.TruceUntil[i,j]=TruceUntil[i,j];next.WarIds[i,j]=WarIds[i,j];next.Grievances[i,j]=Grievances[i,j];}
            foreach(var w in Wars)next.Wars.Add(w);
            foreach(var pair in ActiveBattles)next.ActiveBattles.Add(pair.Key,pair.Value);
            return next;
        }
        public void Record(CampaignEventKind kind,CampaignColony actor=null,CampaignColony target=null,
            int count=0,long amount=0,double area=0,Installation asset=null,MilitaryFormation? force=null,Sighting sight=null,long subject=0,Vector3D? location=null,string detail=null)
        {
            Events.Add(new CampaignEvent(Hour,Events.Count,kind,actor,target,count,amount,area,asset,force,sight,subject,location,detail));
        }
    }
}
