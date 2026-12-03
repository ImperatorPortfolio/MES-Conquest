using System;
using VRageMath;

namespace Conquest
{
    internal sealed class ReconScout
    {
        public int Serial,Remaining,Sector=-1;
        public Vector3D Position,Heading;
        public double Distance;
        public bool Active,Returning;
        public ReconScout Copy()
        {return new ReconScout{Serial=Serial,Remaining=Remaining,Sector=Sector,Position=Position,Heading=Heading,Distance=Distance,Active=Active,Returning=Returning};}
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
        private const double Speed=20000,Sensor=5000,Sample=2500;
        public const int Sectors=48,RefreshHours=120;
        private readonly double radius,range,cosSensor;
        public ReconnaissanceSystem(double radius)
        {this.radius=radius;range=Math.Min(100000,radius*Math.PI*.85);cosSensor=Math.Cos(Sensor/radius);}
        public void Advance(CampaignState state)
        {
            foreach(var c in state.Colonies)
            foreach(var s in c.Scouts)
            {
                if(s.Remaining>0)
                {
                    if(--s.Remaining==0)state.Record(CampaignEventKind.ScoutCommissioned,c,count:s.Serial);
                    continue;
                }
                if(!s.Active)continue;
                double travel=Speed;
                while(travel>0&&s.Active)
                {
                    double step=Math.Min(Sample,Math.Min(travel,s.Returning?s.Distance:range-s.Distance));
                    s.Distance+=s.Returning?-step:step;
                    travel-=step;
                    s.Position=ForecastFrontier.AtDistance(c.Centre,s.Heading,s.Distance,radius);
                    Observe(state,c,s);
                    if(!s.Returning&&s.Distance>=range-1e-6)s.Returning=true;
                    else if(s.Returning&&s.Distance<=1e-6)
                    {
                        c.SurveyCompleted[s.Sector]=state.Hour;
                        s.Sector=-1;s.Active=false;s.Position=c.Centre;s.Distance=0;
                        state.Record(CampaignEventKind.ScoutReturned,c,count:s.Serial);
                    }
                }
                state.Decisions.Add(c.Tag+" SCOUT MOVE unit="+s.Serial+" position="+Coordinates(s.Position)+" distanceM="+CampaignRules.Number(s.Distance)+" returning="+s.Returning);
            }
        }
        private void Observe(CampaignState state,CampaignColony observer,ReconScout scout)
        {
            foreach(var target in state.Colonies)
            {
                if(target.Id==observer.Id||Vector3D.Dot(scout.Position,target.Centre)<cosSensor)continue;
                int known=-1;
                for(int i=0;i<observer.Contacts.Count;i++)if(observer.Contacts[i].FactionId==target.Id){known=i;break;}
                if(known>=0)
                {
                    if(observer.Contacts[known].Hour!=state.Hour)
                    {
                        observer.Contacts[known]=new ReconContact(target.Id,target.Centre,state.Hour);
                        state.Decisions.Add(observer.Tag+" CONTACT_REFRESH target="+target.Tag+" observedHQ="+Coordinates(target.Centre));
                    }
                    continue;
                }
                observer.Contacts.Add(new ReconContact(target.Id,target.Centre,state.Hour));
                state.Record(CampaignEventKind.ScoutContact,observer,target,count:scout.Serial);
                state.Decisions.Add(observer.Tag+" CONTACT_DISCOVERED unit="+scout.Serial+" target="+target.Tag+" observedHQ="+Coordinates(target.Centre)+" observer="+Coordinates(scout.Position)+" rangeM="+CampaignRules.Number(ForecastFrontier.Distance(scout.Position,target.Centre,radius)));
            }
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
            int missionHours=Math.Max(1,(int)Math.Ceiling(2*range/Speed));
            int demand=(due*missionHours+horizon-1)/horizon;
            var cap=new InfrastructureCapacity(c);
            bool eligible=c.Scouts.Count<demand&&c.Scouts.Count<cap.Scouts&&(c.Scouts.Count==0||cap.MineLevels>=c.Doctrine.EconomyFirst)&&cap.WorkUsed<cap.Work&&cap.AdminUsed<cap.Admin&&cap.SupplyUsed<cap.Supply&&cap.ReservedUpkeep+Upkeep<=cap.Income;
            long reserve=c.Doctrine.Reserve;
            bool affordable=c.Credits>=Cost+reserve;
            state.Decisions.Add(c.Tag+" SCOUT PROCUREMENT "+(!eligible?"reject: survey demand or support/economic capacity":!affordable?"reject: reserve":"accept")+" count="+c.Scouts.Count+" support="+cap.Scouts+" demand="+demand+" dueSectors="+due+" missionHours="+missionHours+" horizon="+horizon+" cash="+c.Credits+" reserve="+reserve);
            if(eligible&&affordable)
            {
                TreasuryLedger.Post(state,c,CampaignTransactionKind.ScoutConstruction,-Cost);
                var s=new ReconScout{Serial=c.Scouts.Count+1,Remaining=1,Position=c.Centre};
                c.Scouts.Add(s);
                state.Record(CampaignEventKind.ScoutOrdered,c,count:s.Serial,amount:Cost);
            }
            foreach(var s in c.Scouts)
            {
                if(s.Remaining>0||s.Active)continue;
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
                s.Distance=0;s.Returning=false;s.Active=true;
                state.Record(CampaignEventKind.ScoutDeparted,c,count:s.Serial);
                state.Decisions.Add(c.Tag+" SCOUT DISPATCH unit="+s.Serial+" sector="+sector+" bearing="+CampaignRules.Number(bearing)+" rangeM="+CampaignRules.Number(range)+" objective=survey unknown or stale sector");
            }
        }
        private static string Coordinates(Vector3D d){return CampaignRules.Number(d.X)+","+CampaignRules.Number(d.Y)+","+CampaignRules.Number(d.Z);}
    }
}
