using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // CampaignEngine exclusively mutates a new snapshot. History and views consume
    // completed snapshots; shared frontier geometry is immutable by contract.
    internal sealed class CampaignColony
    {
        public int Slot, Mines, MineRemaining, FrontierRemaining, RetiringForts, RetireRemaining, PendingForts, PendingRetire;
        public long Id,Credits;
        public FactionDoctrine Doctrine;
        public int NextSector;
        public readonly List<ReconScout> Scouts=new List<ReconScout>();
        public readonly List<ReconContact> Contacts=new List<ReconContact>();
        public string Tag,Name,Type;
        public Vector3D Centre,U,V;
        public ForecastFrontier Holding, PendingHolding;
        public string FrontierStatus="Awaiting first decision";
        public CampaignColony Copy()
        {
            var copy=new CampaignColony{Doctrine=Doctrine,NextSector=NextSector,Slot=Slot,Id=Id,Tag=Tag,Name=Name,Type=Type,Centre=Centre,U=U,V=V,Credits=Credits,
                Mines=Mines,MineRemaining=MineRemaining,FrontierRemaining=FrontierRemaining,
                RetiringForts=RetiringForts,RetireRemaining=RetireRemaining,PendingForts=PendingForts,PendingRetire=PendingRetire,
                Holding=Holding,PendingHolding=PendingHolding,FrontierStatus=FrontierStatus};
            foreach(var scout in Scouts)copy.Scouts.Add(scout.Copy());
            foreach(var contact in Contacts)copy.Contacts.Add(contact);
            return copy;
        }
        public int Forts {get{return Holding.Points.Length+RetiringForts;}}
        public int TargetForts {get{return PendingForts;}}
        public double Radius {get{return Holding.Radius;}}
        public long Income {get{return CampaignRules.HqIncome+Mines*CampaignRules.MineIncome;}}
        public long Upkeep {get{long cost=Mines*CampaignRules.MineUpkeep+Forts*CampaignRules.FortUpkeep;foreach(var scout in Scouts)if(scout.Remaining==0)cost+=ReconnaissanceSystem.Upkeep;return cost;}}
    }

    internal sealed class CampaignState
    {
        public readonly int Hour;
        public readonly long Seed;
        public readonly double PlanetRadius;
        public readonly List<CampaignColony> Colonies=new List<CampaignColony>();
        public readonly List<CampaignEvent> Events=new List<CampaignEvent>();
        public readonly List<string> Decisions=new List<string>();
        public readonly List<CampaignTransaction> Transactions=new List<CampaignTransaction>();
        public int[,] Relations;
        public CampaignState(int hour,long seed,double planetRadius)
        {Hour=hour;Seed=seed;PlanetRadius=planetRadius;}
        public CampaignState Next()
        {
            var next=new CampaignState(checked(Hour+1),Seed,PlanetRadius);
            foreach(var c in Colonies)next.Colonies.Add(c.Copy());
            int n=Colonies.Count;next.Relations=new int[n,n];
            for(int i=0;i<n;i++)for(int j=0;j<n;j++)next.Relations[i,j]=Relations[i,j];
            return next;
        }
        public void Record(CampaignEventKind kind,CampaignColony actor=null,CampaignColony target=null,
            int count=0,long amount=0,double area=0)
        {
            Events.Add(new CampaignEvent(Hour,Events.Count,kind,actor,target,count,amount,area));
        }
    }
}
