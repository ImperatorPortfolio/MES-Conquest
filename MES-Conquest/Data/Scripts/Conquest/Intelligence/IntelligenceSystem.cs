using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    internal sealed class IntelligenceSystem
    {
        public const double Sensor=5000;
        private readonly double radius;
        private struct Target {public long Id,Owner;public int Level;public bool Command;public string Name;public SightingKind Kind;public Vector3D Direction;}
        private readonly SphericalIndex<Target> objects;
        private readonly SphericalIndex<int> cells;
        private readonly Vector3D[] centres=new Vector3D[FactionKnowledge.Width*FactionKnowledge.Height];
        private readonly int[] truth=new int[FactionKnowledge.Width*FactionKnowledge.Height];
        private readonly List<Target> hits=new List<Target>();
        private readonly List<int> cellHits=new List<int>();
        private readonly Dictionary<long,CampaignColony> owners=new Dictionary<long,CampaignColony>();
        private readonly Dictionary<int,CampaignColony> slots=new Dictionary<int,CampaignColony>();
        public IntelligenceSystem(double radius)
        {
            this.radius=radius;objects=new SphericalIndex<Target>(radius,Sensor);cells=new SphericalIndex<int>(radius,Sensor);
            for(int y=0;y<FactionKnowledge.Height;y++)for(int x=0;x<FactionKnowledge.Width;x++)
            {int id=y*FactionKnowledge.Width+x;var d=PlanetMapProjection.Direction((x+.5)/FactionKnowledge.Width,(y+.5)/FactionKnowledge.Height);centres[id]=d;cells.Add(d,id);}
        }
        public void Begin(CampaignState state)
        {
            owners.Clear();slots.Clear();objects.Clear();for(int i=0;i<truth.Length;i++)truth[i]=-2;
            foreach(var c in state.Colonies)
            {
                owners.Add(c.Id,c);slots.Add(c.Slot,c);if(c.Defeated)continue;
                foreach(var a in c.Assets)if(a.Operational)objects.Add(a.Direction,new Target{Id=a.Id,Owner=c.Id,Level=a.Level,Command=a.Id==c.CapitalId,Name=a.Definition.Name,Kind=SightingKind.Installation,Direction=a.Direction});
                foreach(var f in c.Forces)if(f.Order!=FormationOrder.Training&&f.Order!=FormationOrder.Destroyed)
                {
                    var d=f.Position(state.Hour,radius);objects.Add(d,new Target{Id=f.Id,Owner=c.Id,Level=f.Strength,Name="Formation",Kind=SightingKind.Formation,Direction=d});
                }
                foreach(var s in c.Scouts)if(s.Remaining==0)objects.Add(s.Position,new Target{Id=s.Id,Owner=c.Id,Level=s.Integrity,Name="Scout rover",Kind=SightingKind.Scout,Direction=s.Position});
            }
            // Adjacent governments establish formal contact and know one another's capital
            // location. This does not reveal armies, industrial sites or their strength.
            foreach(var observer in state.Colonies)
            {
                if(observer.Defeated)continue;
                foreach(var other in state.Colonies)
                {
                    if(other==observer||other.Defeated||!TerritorialControl.Touches(state,observer.Slot,other.Slot))continue;
                    Discover(state,observer,other,other.Centre,null);
                    var capital=other.Assets.Find(a=>a.Id==other.CapitalId);
                    if(capital!=null)
                        observer.Knowledge.Put(new Sighting(capital.Id,other.Id,other.Slot,other.Tag,capital.Name,
                            SightingKind.Installation,1,capital.Direction,state.Hour,true));
                }
            }
        }
        public void Observe(CampaignState state,CampaignColony observer,Vector3D direction,long unit,bool scoutObserver=false)
        {
            cells.Query(direction,cellHits);
            foreach(int id in cellHits)
            {
                int x=id%FactionKnowledge.Width,y=id/FactionKnowledge.Width;
                if(FactionKnowledge.Hour(observer.Knowledge.Cell(x,y))==state.Hour)continue;
                if(truth[id]==-2)
                {
                    truth[id]=TerritorialControl.Owner(state,centres[id]);
                }
                observer.Knowledge.Mark(x,y,truth[id],state.Hour);
                if(truth[id]>=0&&truth[id]!=observer.Slot)
                {
                    var owner=slots[truth[id]];
                    if(Discover(state,observer,owner,centres[id],null))
                        state.Decisions.Add(observer.Tag+" TERRITORY CONTACT unit="+unit+" target="+owner.Tag+" cell="+x+","+y+" direction="+CampaignRules.Number(centres[id].X)+","+CampaignRules.Number(centres[id].Y)+","+CampaignRules.Number(centres[id].Z));
                }
            }
            objects.Query(direction,hits);
            foreach(var target in hits)if(target.Owner!=observer.Id)
            {
                var other=owners[target.Owner];
                ObserveObject(state,observer,other,target.Id,target.Name,target.Kind,target.Level,target.Direction,unit,target.Command);
                if(!scoutObserver&&target.Kind==SightingKind.Scout&&TerritorialControl.Owner(state,target.Direction)==observer.Slot)
                    DiplomacySystem.ReportIncursion(state,observer,other,target.Id,target.Direction,true);
                if(scoutObserver&&target.Kind!=SightingKind.Scout&&TerritorialControl.Owner(state,direction)==other.Slot&&DiplomacySystem.ReportIncursion(state,other,observer,unit,direction,target.Kind==SightingKind.Formation))
                {
                    foreach(var scout in observer.Scouts)if(scout.Id==unit){ObserveObject(state,other,observer,unit,"Scout rover",SightingKind.Scout,scout.Integrity,direction,target.Id);break;}
                }
            }
        }
        private bool Discover(CampaignState state,CampaignColony observer,CampaignColony owner,Vector3D position,Sighting sight)
        {
            foreach(var contact in observer.Contacts)if(contact.FactionId==owner.Id)return false;
            observer.Contacts.Add(new ReconContact(owner.Id,position,state.Hour));
            state.Record(CampaignEventKind.ContactDiscovered,observer,owner,sight:sight);
            return true;
        }
        private void ObserveObject(CampaignState state,CampaignColony observer,CampaignColony owner,long id,string name,SightingKind kind,int level,Vector3D position,long unit,bool command=false)
        {
            var previous=observer.Knowledge.Find(id);
            bool changed=previous==null||previous.OwnerId!=owner.Id||previous.Level!=level||previous.Command!=command||(previous.Direction-position).LengthSquared()>1e-12;
            // Static refreshes are sampled at six-hour granularity; new/changed
            // observations are immediate. Retired objects remain last-known only.
            if(!changed&&state.Hour-previous.Hour<(kind==SightingKind.Installation?6:1))return;
            var sight=new Sighting(id,owner.Id,owner.Slot,owner.Tag,previous==null?name+" "+id:previous.Name,kind,level,position,state.Hour,command);
            observer.Knowledge.Put(sight);
            if(previous==null)
            {
                Discover(state,observer,owner,position,sight);
                state.Record(CampaignEventKind.ObjectDiscovered,observer,owner,sight:sight);
            }
            if(changed)state.Decisions.Add(observer.Tag+" OBSERVATION unit="+unit+" target="+owner.Tag+" object="+id+" kind="+kind+" levelOrStrength="+level+" command="+command+" direction="+CampaignRules.Number(position.X)+","+CampaignRules.Number(position.Y)+","+CampaignRules.Number(position.Z));
            // The latest recorded contact position is observed, never read from a
            // foreign HQ. Prefer an actual installation over an observed moving unit.
            if(kind==SightingKind.Installation)for(int i=0;i<observer.Contacts.Count;i++)if(observer.Contacts[i].FactionId==owner.Id)
            {if(observer.Contacts[i].Hour!=state.Hour)observer.Contacts[i]=new ReconContact(owner.Id,position,state.Hour);break;}
        }
    }
}
