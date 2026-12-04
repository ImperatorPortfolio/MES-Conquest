using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    internal sealed class ReconScout
    {
        public long Id,OwnerId;
        public int Serial,Remaining,Sector=-1,Integrity=100;
        public Vector3D Position,Heading;
        public double Distance;
        public bool Active,Returning,Interrupted;
        public int WarnedSlots,InterceptedSlots;
        public ReconScout Copy()
        {return new ReconScout{Id=Id,OwnerId=OwnerId,Serial=Serial,Remaining=Remaining,Sector=Sector,Integrity=Integrity,Position=Position,Heading=Heading,Distance=Distance,Active=Active,Returning=Returning,Interrupted=Interrupted,WarnedSlots=WarnedSlots,InterceptedSlots=InterceptedSlots};}
    }
    internal sealed class ReconContact
    {
        public readonly long FactionId;
        public readonly Vector3D Position;
        public readonly int Hour;
        public ReconContact(long id,Vector3D position,int hour){FactionId=id;Position=position;Hour=hour;}
    }
    // Paid scout assets with deterministic outbound/return missions. Route selection
    // uses own HQ, doctrine and sector sequence only. Observation is authoritative.
    internal sealed class ReconnaissanceSystem
    {
        public const long Cost=75000,Upkeep=2000;
        private const double Speed=20000,Sample=2500;
        public const int Sectors=48,RefreshHours=120;
        private readonly double radius,range;
        private struct SurveySample {public CampaignColony Observer;public Vector3D Direction;public long Unit;}
        private readonly List<SurveySample> samples=new List<SurveySample>();
        public ReconnaissanceSystem(double radius)
        {this.radius=radius;range=Math.Min(100000,radius*Math.PI*.85);}
        public void Advance(CampaignState state)
        {
            samples.Clear();
            for(int actor=0;actor<state.Colonies.Count;actor++)
            {
            var c=state.Colonies[actor];if(c.Defeated)continue;
            int support=new InfrastructureCapacity(c).Scouts;
            for(int index=0;index<c.Scouts.Count;index++)
            {
                var s=c.Scouts[index];
                if(index>=support&&s.Active&&!s.Returning){s.Returning=true;s.Interrupted=true;state.Record(CampaignEventKind.ScoutRecalled,c,subject:s.Id,location:s.Position,detail:"Support capacity lost");}
                if(s.Remaining>0)
                {
                    if(--s.Remaining==0)state.Record(CampaignEventKind.ScoutCommissioned,c,count:s.Serial,subject:s.Id);
                    continue;
                }
                if(!s.Active)continue;
                double travel=Speed*Math.Max(.25,s.Integrity/100.0);
                while(travel>0&&s.Active)
                {
                    double step=Math.Min(Sample,Math.Min(travel,s.Returning?s.Distance:range-s.Distance));
                    if(!s.Returning&&c.Doctrine.Name!="Raider")
                    {
                        var candidate=ForecastFrontier.AtDistance(c.Centre,s.Heading,s.Distance+step,radius);
                        var uv=PlanetMapProjection.Coordinates(candidate);
                        int x=Math.Max(0,Math.Min(FactionKnowledge.Width-1,(int)(uv.X*FactionKnowledge.Width)));
                        int y=Math.Max(0,Math.Min(FactionKnowledge.Height-1,(int)(uv.Y*FactionKnowledge.Height)));
                        int known=c.Knowledge.Cell(x,y),slot=FactionKnowledge.Slot(known);
                        int owner=slot>=0?DiplomacySystem.SlotIndex(state,slot):-1;
                        if(known!=0&&owner>=0&&!c.Holding.Contains(candidate)&&!DiplomacySystem.Access(state,actor,owner))
                        {s.Returning=true;s.Interrupted=true;continue;}
                    }
                    s.Distance+=s.Returning?-step:step;
                    travel-=step;
                    s.Position=ForecastFrontier.AtDistance(c.Centre,s.Heading,s.Distance,radius);
                    samples.Add(new SurveySample{Observer=c,Direction=s.Position,Unit=s.Id});
                    if(!s.Returning&&s.Distance>=range-1e-6)s.Returning=true;
                    else if(s.Returning&&s.Distance<=1e-6)
                    {
                        // A challenged mission records its attempt time, not full coverage.
                        c.SurveyCompleted[s.Sector]=state.Hour;
                        s.Sector=-1;s.Active=false;s.Position=c.Centre;s.Distance=0;
                        state.Record(CampaignEventKind.ScoutReturned,c,count:s.Serial,subject:s.Id,detail:s.Interrupted?"Survey curtailed by border warning or known closed access":"Survey completed");
                    }
                }
                state.Decisions.Add(c.Tag+" SCOUT MOVE unit="+s.Id+" position="+Coordinates(s.Position)+" distanceM="+CampaignRules.Number(s.Distance)+" returning="+s.Returning+" integrity="+s.Integrity);
            }
            }
        }
        public void Observe(CampaignState state,IntelligenceSystem intelligence)
        {
            foreach(var s in samples)intelligence.Observe(state,s.Observer,s.Direction,s.Unit,true);
            samples.Clear();
        }
        public void Plan(CampaignState state,CampaignColony c)
        {
            // Capacity permits recruitment; actual outstanding survey work justifies it.
            // A sector is reserved by one outbound/return mission until completion.
            var assigned=new bool[Sectors];
            foreach(var s in c.Scouts)if(s.Active)assigned[s.Sector]=true;
            int due=0;
            for(int i=0;i<Sectors;i++)
                if(c.SurveyCompleted[i]==0||state.Hour-c.SurveyCompleted[i]>=RefreshHours)due++;
            int horizon=c.Doctrine.Name=="Raider"||c.Doctrine.Name=="Security"?48:96;
            if(StrategicFacilities.Find(state,c,InstallationKind.IntelligenceCenter)!=null)horizon=horizon*3/4;
            int missionHours=Math.Max(1,(int)Math.Ceiling(2*range/Speed));
            int demand=(due*missionHours+horizon-1)/horizon;
            var cap=new InfrastructureCapacity(c);
            bool eligible=c.Scouts.Count<demand&&c.Scouts.Count+1<cap.Scouts&&cap.WorkUsed<cap.Work&&cap.AdminUsed<cap.Admin&&cap.SupplyUsed<cap.Supply&&cap.ReservedUpkeep+Upkeep<=cap.OperatingIncome;
            long reserve=c.Doctrine.StrategicReserve(state,DiplomacySystem.Index(state,c.Id));
            long procurement=c.StoredDrones>0?Cost*2/3:Cost;
            bool affordable=c.Credits>=procurement+reserve;
            state.Decisions.Add(c.Tag+" SCOUT PROCUREMENT "+(!eligible?"reject: survey demand or support/economic capacity":!affordable?"reject: reserve":"accept")+" count="+c.Scouts.Count+" support="+cap.Scouts+" demand="+demand+" dueSectors="+due+" missionHours="+missionHours+" horizon="+horizon+" cash="+c.Credits+" reserve="+reserve);
            if(eligible&&affordable)
            {
                var s=new ReconScout{Id=state.NextAssetId++,OwnerId=c.Id,Serial=++c.NextScoutSerial,Remaining=1,Position=c.Centre};
                if(c.StoredDrones>0)c.StoredDrones--;
                TreasuryLedger.Post(state,c,CampaignTransactionKind.ScoutConstruction,-procurement,s.Id);
                c.Scouts.Add(s);
                state.Record(CampaignEventKind.ScoutOrdered,c,count:s.Serial,amount:procurement,subject:s.Id);
            }
            for(int index=0;index<c.Scouts.Count;index++)
            {
                var s=c.Scouts[index];
                if(index>=cap.Scouts||s.Remaining>0||s.Active)continue;
                if(s.Integrity<100)
                {
                    int repair=Math.Min(20,100-s.Integrity);long cost=Cost*repair/200;
                    if(c.Components>0&&c.Credits>=reserve+cost){c.Components--;TreasuryLedger.Post(state,c,CampaignTransactionKind.ScoutRepair,-cost,s.Id);s.Integrity+=repair;state.Record(CampaignEventKind.ScoutRepaired,c,amount:cost,subject:s.Id,location:s.Position,detail:"Integrity "+s.Integrity+"%; transitional SC service");}
                    continue;
                }
                // Do not repeatedly survey fresh sectors or duplicate an active mission.
                int sector=-1;
                for(int offset=0;offset<Sectors;offset++)
                {
                    int candidate=(c.NextSector+offset)%Sectors;
                    if(!assigned[candidate]&&(c.SurveyCompleted[candidate]==0||state.Hour-c.SurveyCompleted[candidate]>=RefreshHours))
                    {sector=candidate;break;}
                }
                if(sector<0)break;
                assigned[sector]=true;c.NextSector=(sector+1)%Sectors;s.Sector=sector;
                int spoke=((sector%24)*11)%24;
                double bearing=c.Doctrine.Bearing+2*Math.PI*(spoke+(sector>=24?.5:0))/24;
                s.Heading=c.U*Math.Cos(bearing)+c.V*Math.Sin(bearing);
                s.Distance=0;s.Returning=false;s.Active=true;s.Interrupted=false;s.WarnedSlots=s.InterceptedSlots=0;
                state.Record(CampaignEventKind.ScoutDeparted,c,count:s.Serial,subject:s.Id);
                state.Decisions.Add(c.Tag+" SCOUT DISPATCH unit="+s.Id+" sector="+sector+" bearing="+CampaignRules.Number(bearing)+" rangeM="+CampaignRules.Number(range)+" objective=survey unknown or stale sector");
            }
        }
        private static string Coordinates(Vector3D d){return CampaignRules.Number(d.X)+","+CampaignRules.Number(d.Y)+","+CampaignRules.Number(d.Z);}
    }
}
