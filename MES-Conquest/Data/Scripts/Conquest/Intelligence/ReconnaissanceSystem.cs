using System;
using VRageMath;

namespace Conquest
{
    internal sealed class ReconScout
    {
        public int Serial,Remaining;
        public Vector3D Position,Heading;
        public double Distance;
        public bool Active,Returning;
        public ReconScout Copy()
        {return new ReconScout{Serial=Serial,Remaining=Remaining,Position=Position,Heading=Heading,Distance=Distance,Active=Active,Returning=Returning};}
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
        private const int Sectors=48;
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
                        s.Active=false;s.Position=c.Centre;s.Distance=0;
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
            // Support is the starter HQ's production capability, not a global unit cap.
            var cap=new InfrastructureCapacity(c);
            bool eligible=c.Scouts.Count<cap.Scouts&&(c.Scouts.Count==0||cap.MineLevels>=c.Doctrine.EconomyFirst)&&cap.WorkUsed<cap.Work&&cap.AdminUsed<cap.Admin&&cap.SupplyUsed<cap.Supply&&cap.ReservedUpkeep+Upkeep<=cap.Income;
            long reserve=c.Doctrine.Reserve;
            bool affordable=c.Credits>=Cost+reserve;
            state.Decisions.Add(c.Tag+" SCOUT PROCUREMENT "+(!eligible?"reject: support, capacity or income priority":!affordable?"reject: reserve":"accept")+" count="+c.Scouts.Count+" support="+cap.Scouts+" cash="+c.Credits+" reserve="+reserve);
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
                // Alternating widely spaced bearings; complete all sectors before revisiting.
                int sector=c.NextSector++%Sectors;
                int spoke=((sector%24)*11)%24;
                double bearing=c.Doctrine.Bearing+2*Math.PI*(spoke+(sector>=24?.5:0))/24;
                s.Heading=c.U*Math.Cos(bearing)+c.V*Math.Sin(bearing);
                s.Distance=0;s.Returning=false;s.Active=true;
                state.Record(CampaignEventKind.ScoutDeparted,c,count:s.Serial);
                state.Decisions.Add(c.Tag+" SCOUT DISPATCH unit="+s.Serial+" sector="+sector+" bearing="+CampaignRules.Number(bearing)+" rangeM="+CampaignRules.Number(range)+" objective=survey or revisit sector");
            }
        }
        private static string Coordinates(Vector3D d){return CampaignRules.Number(d.X)+","+CampaignRules.Number(d.Y)+","+CampaignRules.Number(d.Z);}
    }
}
