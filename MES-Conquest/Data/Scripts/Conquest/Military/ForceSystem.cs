using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    internal enum FormationOrder { Training, Ready, Patrol, Guard, Return, Investigate, Expedition, ExpeditionGuard, Battle, Reinforce, Destroyed }
    // One value record per formation, independent of individual crew/vehicle count.
    // Positions are derived from timed geodesic legs. No native entities or per-frame AI.
    internal struct MilitaryFormation
    {
        public long Id,OwnerId,HomeId,TargetId,LastTargetId,MissionFaction,MissionWar,BattleId;
        public int Infantry,Rovers,ReadyHour,DepartureHour,ArrivalHour,Supply,Strength,VehicleDamage;
        public long Paid;
        public FormationOrder Order;
        public Vector3D Home,From,To;
        public const int Endurance=24;
        public const double Speed=19000;
        public string Name {get{return "Formation "+Id;}}
        public int Admin {get{return 2;}}
        public int SupplyDemand {get{return 2+Rovers;}}
        public int Security {get{return 2;}}
        public long Upkeep {get{return Infantry*250L+Rovers*1250L;}}
        public Vector3D Position(int hour,double radius)
        {
            if(Order!=FormationOrder.Patrol&&Order!=FormationOrder.Return&&Order!=FormationOrder.Expedition&&Order!=FormationOrder.Investigate&&Order!=FormationOrder.Reinforce)return To;
            if(hour<=DepartureHour)return From;
            if(hour>=ArrivalHour)return To;
            double distance=ForecastFrontier.Distance(From,To,radius);
            return distance<.01?To:ForecastFrontier.AtDistance(From,To,distance*(hour-DepartureHour)/(ArrivalHour-DepartureHour),radius);
        }
        public string AuditLine(int hour,double radius)
        {
            var p=Position(hour,radius);
            return "force="+Id+" owner="+OwnerId+" home="+HomeId+" target="+TargetId+" battle="+BattleId+" war="+MissionWar+" missionFaction="+MissionFaction+" order="+Order+" infantry="+Infantry+" rovers="+Rovers+" strength="+Strength+" vehicleDamage="+VehicleDamage+" supply="+Supply+" ready="+ReadyHour+" departure="+DepartureHour+" arrival="+ArrivalHour+" paid="+Paid+" direction="+CampaignRules.Number(p.X)+","+CampaignRules.Number(p.Y)+","+CampaignRules.Number(p.Z);
        }
    }
    internal sealed class ForceSystem
    {
        private readonly double radius;
        public ForceSystem(double radius){this.radius=radius;}
        // Demand grows with defended area and observed contacts, not unused slots.
        public static int Demand(CampaignState state,int index)
        {
            var c=state.Colonies[index];if(c.Defeated)return 0;int threats=0;
            foreach(var contact in c.Contacts)
                for(int j=0;j<state.Colonies.Count;j++)if(!state.Colonies[j].Defeated&&state.Colonies[j].Id==contact.FactionId&&state.Relations[index,j]<0){threats++;break;}
            bool military=c.Doctrine.Name=="Raider"||c.Doctrine.Name=="Security";
            if(c.Contacts.Count==0&&!military)return 0;
            int regions=TerritorialControl.Regions(state,c.Slot);
            return Math.Min(10,Math.Max(1,regions/(military?3:5))+threats*(military?2:1));
        }
        public static int Support(Installation a){return a.Operational&&a.Kind==InstallationKind.MilitaryBase?2*a.Level:0;}
        public void Travel(ref MilitaryFormation f,Vector3D destination,int hour,FormationOrder order)
        {
            Vector3D from=f.Position(hour,radius);
            f.From=from;f.To=destination;f.DepartureHour=hour;f.ArrivalHour=hour+DiplomacySystem.TravelHours(from,destination,radius);f.Order=order;
        }
        public void Advance(CampaignState state,DiplomacySystem diplomacy)
        {
            RecallInvalid(state,diplomacy,state.Hour-1);
            foreach(var c in state.Colonies)
            for(int i=0;i<c.Forces.Count;i++)
            {
                var f=c.Forces[i];
                if(f.Order==FormationOrder.Battle||f.Order==FormationOrder.Destroyed)continue;
                if(f.Order==FormationOrder.Training&&state.Hour>=f.ReadyHour)
                {f.Order=FormationOrder.Ready;state.Record(CampaignEventKind.FormationCommissioned,c,force:f);}
                else if(f.Order!=FormationOrder.Ready&&f.Order!=FormationOrder.Training)
                {
                    if(f.Supply<=0)throw new InvalidOperationException("Formation exceeded reserved endurance "+f.Id);
                    f.Supply--;
                    if(state.Hour>=f.ArrivalHour)
                    {
                        if(f.Order==FormationOrder.Patrol||f.Order==FormationOrder.Reinforce)
                        {f.Order=FormationOrder.Guard;f.ArrivalHour=state.Hour+2;state.Record(CampaignEventKind.FormationArrived,c,force:f);}
                        else if(f.Order==FormationOrder.Expedition)
                        {f.Order=FormationOrder.ExpeditionGuard;f.ArrivalHour=state.Hour+2;state.Record(CampaignEventKind.ExpeditionArrived,c,state.Colonies[DiplomacySystem.Index(state,f.MissionFaction)],force:f,subject:f.MissionWar,location:f.To);DiplomacySystem.NoteOperation(state,f.MissionWar);}
                        else if(f.Order==FormationOrder.Investigate)
                        {state.Record(CampaignEventKind.InvestigationArrived,c,state.Colonies[DiplomacySystem.Index(state,f.MissionFaction)],force:f,subject:f.TargetId,location:f.To);Travel(ref f,f.Home,state.Hour,FormationOrder.Return);}
                        else if(f.Order==FormationOrder.Guard||f.Order==FormationOrder.ExpeditionGuard)
                        {Travel(ref f,f.Home,state.Hour,FormationOrder.Return);state.Record(CampaignEventKind.FormationReturning,c,force:f);}
                        else
                        {f.Order=FormationOrder.Ready;f.LastTargetId=f.TargetId;f.TargetId=0;f.MissionFaction=0;f.MissionWar=0;f.BattleId=0;f.Supply=MilitaryFormation.Endurance;state.Record(CampaignEventKind.FormationReturned,c,force:f);}
                    }
                    // Route and supply are derived from committed departure/arrival events.
                }
                c.Forces[i]=f;
            }
        }
        public void RecallInvalid(CampaignState state,DiplomacySystem diplomacy,int hour)
        {
            for(int i=0;i<state.Colonies.Count;i++)
            {
                var c=state.Colonies[i];
                for(int k=0;k<c.Forces.Count;k++)
                {
                    var f=c.Forces[k];if(!DiplomacySystem.IsSortie(f))continue;
                    int j=DiplomacySystem.Index(state,f.MissionFaction);
                    if(j>=0&&state.WarIds[i,j]==f.MissionWar&&diplomacy.RouteAllowed(state,i,j,f.Position(hour,radius),f.To))continue;
                    f.BattleId=0;Travel(ref f,f.Home,hour,FormationOrder.Return);c.Forces[k]=f;
                    state.Record(CampaignEventKind.ExpeditionRecalled,c,j<0?null:state.Colonies[j],force:f,subject:f.MissionWar,location:f.From,detail:"Peace or access revoked");
                }
            }
        }
        public void Observe(CampaignState before,CampaignState state,IntelligenceSystem intelligence)
        {
            for(int i=0;i<state.Colonies.Count;i++)
            {
                var c=state.Colonies[i];if(c.Defeated)continue;var old=before.Colonies[i];
                var stationaryHomes=new HashSet<long>();
                var previous=new Dictionary<long,MilitaryFormation>();foreach(var prior in old.Forces)previous.Add(prior.Id,prior);
                for(int j=0;j<c.Forces.Count;j++)
                {
                    var f=c.Forces[j];if(f.Order==FormationOrder.Training||f.Order==FormationOrder.Destroyed)continue;
                    var to=f.Position(state.Hour,radius);
                    MilitaryFormation prior;var from=previous.TryGetValue(f.Id,out prior)?prior.Position(before.Hour,radius):to;
                    double distance=ForecastFrontier.Distance(from,to,radius);
                    if(distance<.01&&f.Order==FormationOrder.Ready&&!stationaryHomes.Add(f.HomeId))continue;
                    int samples=Math.Max(1,(int)Math.Ceiling(distance/2500));
                    for(int k=1;k<=samples;k++)
                        intelligence.Observe(state,c,distance<.01?to:ForecastFrontier.AtDistance(from,to,distance*k/samples,radius),f.Id);
                }
            }
        }
        // Replan a pursuit only on fresh sightings and never sacrifice return endurance.
        public void UpdatePursuits(CampaignState state)
        {
            foreach(var c in state.Colonies)
            for(int i=0;i<c.Forces.Count;i++)
            {
                var f=c.Forces[i];if(f.Order!=FormationOrder.Investigate)continue;
                var sight=c.Knowledge.Find(f.TargetId);if(sight==null||sight.Hour!=state.Hour||sight.Kind!=SightingKind.Scout)continue;
                var position=f.Position(state.Hour,radius);
                if(state.Relations[DiplomacySystem.Index(state,c.Id),DiplomacySystem.Index(state,f.MissionFaction)]>0||!c.Holding.Contains(sight.Direction)||ForecastFrontier.Distance(position,sight.Direction,radius)<=IntelligenceSystem.Sensor)
                {
                    Travel(ref f,f.Home,state.Hour,FormationOrder.Return);c.Forces[i]=f;
                    state.Record(CampaignEventKind.PursuitEnded,c,state.Colonies[DiplomacySystem.Index(state,f.MissionFaction)],force:f,subject:f.TargetId,location:position,detail:"Fresh report or access change warrants disengagement");
                    continue;
                }
                if((sight.Direction-f.To).LengthSquared()<1e-12)continue;
                int required=DiplomacySystem.TravelHours(position,sight.Direction,radius)+DiplomacySystem.TravelHours(sight.Direction,f.Home,radius)+1;
                if(required>f.Supply)continue;
                Travel(ref f,sight.Direction,state.Hour,FormationOrder.Investigate);c.Forces[i]=f;
                state.Record(CampaignEventKind.PursuitRedirected,c,state.Colonies[DiplomacySystem.Index(state,f.MissionFaction)],force:f,subject:f.TargetId,location:sight.Direction,detail:"Fresh sensor report");
            }
        }
        private struct PatrolSite {public Installation Asset;public double Priority;}
        public void Plan(CampaignState state,int index,DiplomacySystem diplomacy)
        {
            var c=state.Colonies[index];if(c.Defeated)return;var cap=new InfrastructureCapacity(c);int demand=Demand(state,index);
            bool military=c.Doctrine.Name=="Raider"||c.Doctrine.Name=="Security";
            int infantry=military?20:8,rovers=military?2:1;long cost=infantry*6500L+rovers*45000L;
            var committed=new Dictionary<long,int>();var training=new Dictionary<long,int>();var targets=new HashSet<long>();var committedAttack=new Dictionary<long,int>();var committedDefense=new Dictionary<long,int>();
            foreach(var f in c.Forces)
            {
                int n;committed.TryGetValue(f.HomeId,out n);committed[f.HomeId]=n+1;
                if(f.Order==FormationOrder.Training){training.TryGetValue(f.HomeId,out n);training[f.HomeId]=n+1;}
                if(f.TargetId!=0)
                {
                    targets.Add(f.TargetId);int power;
                    if(f.MissionWar!=0&&f.Order!=FormationOrder.Return){committedAttack.TryGetValue(f.TargetId,out power);committedAttack[f.TargetId]=power+f.Strength;}
                    else if(f.Order==FormationOrder.Reinforce||f.Order==FormationOrder.Battle||f.Order==FormationOrder.Guard){committedDefense.TryGetValue(f.TargetId,out power);committedDefense[f.TargetId]=power+f.Strength;}
                }
            }
            long reserve=c.Doctrine.StrategicReserve(state,index);
            var barracks=StrategicFacilities.Find(state,c,InstallationKind.Barracks);
            var repair=StrategicFacilities.Find(state,c,InstallationKind.RepairYard);
            bool refitUsed=false,repairUsed=false;
            // Returning units refill veteran formations instead of occupying a support
            // slot indefinitely with too few infantry to finish an occupation.
            for(int i=0;i<c.Forces.Count;i++)
            {
                var f=c.Forces[i];
                if(f.Order!=FormationOrder.Ready)continue;
                if(!repairUsed&&repair!=null&&c.Components>2&&(f.VehicleDamage>0||f.Rovers<rovers&&c.StoredRovers>0))
                {
                    bool replace=f.Rovers<rovers&&c.StoredRovers>0;
                    if(!replace||cap.SupplyUsed<cap.Supply&&cap.ReservedUpkeep+1250<=cap.OperatingIncome)
                    {
                        c.Components--;f.VehicleDamage=0;
                        if(replace){f.Rovers++;f.Strength+=8;c.StoredRovers--;cap.SupplyUsed++;cap.ReservedUpkeep+=1250;}
                        c.Forces[i]=f;repairUsed=true;
                        StrategicFacilities.Note(state,c,repair,(replace?"replaced a rover for formation ":"repaired a rover for formation ")+f.Id);
                    }
                }
                if(f.Infantry>=infantry/2)continue;
                var baseSite=c.Assets.Find(a=>a.Id==f.HomeId);
                if(baseSite==null||!baseSite.Serviceable||BattleSystem.UnderSiege(state,baseSite.Id)||cap.WorkUsed>=cap.Work)continue;
                int queued;training.TryGetValue(f.HomeId,out queued);
                if(queued>=baseSite.Level)continue;
                int replacements=infantry-f.Infantry;
                int recovered=Math.Min(replacements,c.Recovered);
                bool useRations=c.Rations>0;
                long payroll=replacements*250L,refit=(replacements-recovered)*6500L+recovered*1800L-(useRations?1200L:0);
                if(cap.ReservedUpkeep+payroll>cap.OperatingIncome||c.Credits<reserve+refit)continue;
                TreasuryLedger.Post(state,c,CampaignTransactionKind.FormationRefit,-refit,f.Id);
                c.Recovered-=recovered;if(useRations)c.Rations--;
                f.Infantry+=replacements;f.Strength+=replacements;f.Paid+=refit;
                bool fast=barracks!=null&&!refitUsed;
                f.Order=FormationOrder.Training;f.ReadyHour=state.Hour+(fast?2:3);
                if(fast){refitUsed=true;StrategicFacilities.Note(state,c,barracks,"training "+replacements+" replacements for formation "+f.Id);}
                c.Forces[i]=f;training[f.HomeId]=queued+1;cap.WorkUsed++;cap.ReservedUpkeep+=payroll;
                state.Decisions.Add(c.Tag+" FORCE REFIT id="+f.Id+" infantry="+replacements+" cost="+refit+" ready="+f.ReadyHour);
            }
            Installation home=null;
            foreach(var a in c.Assets)
            {
                int used,building;committed.TryGetValue(a.Id,out used);training.TryGetValue(a.Id,out building);
                if(used<Support(a)&&building<a.Level){home=a;break;}
            }
            int builtRovers=Math.Min(rovers,c.StoredRovers);
            cost-=builtRovers*18000L;
            var candidate=new MilitaryFormation{Infantry=infantry,Rovers=rovers};
            string reason=c.Forces.Count>=demand?"demand met":home==null?"military production/support":cap.WorkUsed>=cap.Work?"work":cap.AdminUsed+candidate.Admin>cap.Admin?"administration":cap.SupplyUsed+candidate.SupplyDemand>cap.Supply?"supply":cap.SecurityUsed+candidate.Security>cap.Security?"security":cap.ReservedUpkeep+candidate.Upkeep>cap.OperatingIncome?"upkeep":c.Credits<cost+reserve?"treasury/reserve":null;
            state.Decisions.Add(c.Tag+" FORCE RECRUIT demand="+demand+" count="+c.Forces.Count+" support="+cap.FormationSupport+" result="+(reason??"accept")+" cost="+cost);
            if(reason==null)
            {
                candidate.Id=state.NextAssetId++;candidate.OwnerId=c.Id;candidate.HomeId=home.Id;candidate.Home=candidate.From=candidate.To=home.Direction;
                c.StoredRovers-=builtRovers;
                candidate.Paid=cost;candidate.Order=FormationOrder.Training;candidate.ReadyHour=state.Hour+(barracks!=null&&!refitUsed?2:3);candidate.Supply=MilitaryFormation.Endurance;candidate.Strength=infantry+rovers*8;
                TreasuryLedger.Post(state,c,CampaignTransactionKind.FormationRecruitment,-cost,candidate.Id);
                c.Forces.Add(candidate);state.Record(CampaignEventKind.FormationOrdered,c,amount:cost,force:candidate);
            }
            bool ready=false;foreach(var f in c.Forces)if(f.Order==FormationOrder.Ready){ready=true;break;}
            if(!ready)return;
            var objectives=new List<Sighting>();bool atWar=false;
            for(int j=0;j<state.Colonies.Count;j++)if(state.WarIds[index,j]!=0){atWar=true;break;}
            if(atWar)foreach(var sight in c.Knowledge.Observations())
            {
                int j=DiplomacySystem.Index(state,sight.OwnerId);
                if(j>=0&&!state.Colonies[j].Defeated&&state.WarIds[index,j]!=0&&sight.Kind==SightingKind.Installation&&state.Hour-sight.Hour<=ReconnaissanceSystem.RefreshHours)objectives.Add(sight);
            }
            var hostile=new List<Vector3D>();
            foreach(var contact in c.Contacts)for(int j=0;j<state.Colonies.Count;j++)if(!state.Colonies[j].Defeated&&state.Colonies[j].Id==contact.FactionId&&state.Relations[index,j]<0){hostile.Add(contact.Position);break;}
            var patrolSites=new List<PatrolSite>();
            foreach(var a in c.Assets)
            {
                if(!a.Operational||!c.Holding.Contains(a.Direction))continue;
                if(a.Kind!=InstallationKind.FrontierFort&&a.Kind!=InstallationKind.MilitaryBase&&a.Kind!=InstallationKind.Headquarters)continue;
                double threat=0;foreach(var position in hostile)threat=Math.Max(threat,Math.Max(0,60-ForecastFrontier.Distance(a.Direction,position,radius)/1000));
                patrolSites.Add(new PatrolSite{Asset=a,Priority=(a.Kind==InstallationKind.FrontierFort?35:15)+threat});
            }
            bool heldReserve=false;
            for(int i=0;i<c.Forces.Count;i++)
            {
                var f=c.Forces[i];if(f.Order!=FormationOrder.Ready)continue;
                if(PlanDefense(state,index,committedDefense,ref f)||PlanSpecial(state,index,diplomacy,objectives,targets,committedAttack,ref f)){c.Forces[i]=f;continue;}
                if(!atWar&&hostile.Count>0&&!heldReserve){heldReserve=true;continue;}
                Installation best=null;
                var patrol=new StrategicChoice(state,StrategicChoiceKind.Patrol,c.Id,f.Id,18);
                int unavailable=0,rangeRejected=0,eligible=0;
                foreach(var site in patrolSites)
                {
                    var a=site.Asset;
                    if(!c.Holding.Contains(f.Home)||a.Id==f.HomeId||targets.Contains(a.Id)){unavailable++;continue;}
                    double distance=ForecastFrontier.Distance(f.Home,a.Direction,radius);
                    int leg=DiplomacySystem.TravelHours(f.Home,a.Direction,radius);
                    if(2*leg+2>MilitaryFormation.Endurance){rangeRejected++;continue;}
                    eligible++;
                    double score=site.Priority-distance/2000-(a.Id==f.LastTargetId?60:0);
                    if(patrol.Consider(a.Id,score))best=a;
                }
                state.Decisions.Add(c.Tag+" FORCE PATROL id="+f.Id+" eligible="+eligible+" unavailable="+unavailable+" rangeRejected="+rangeRejected+" chosen="+(best==null?0:best.Id));
                if(best==null)continue;
                patrol.Audit(state,c,f.Id,"asset:"+best.Id);
                f.TargetId=best.Id;targets.Add(best.Id);Travel(ref f,best.Direction,state.Hour,FormationOrder.Patrol);c.Forces[i]=f;
                state.Record(CampaignEventKind.FormationDeployed,c,asset:best,force:f);
                state.Decisions.Add(c.Tag+" FORCE ORDER "+f.AuditLine(state.Hour,radius)+" score="+CampaignRules.Number(patrol.Score)+" objective=patrol own installation using known threats");
            }
        }
        private bool PlanSpecial(CampaignState state,int index,DiplomacySystem diplomacy,List<Sighting> objectives,HashSet<long> targets,Dictionary<long,int> committedAttack,ref MilitaryFormation f)
        {
            var c=state.Colonies[index];
            // Respond to a recently detected trespass, not a hidden live position.
            int incident=-1;double nearest=double.PositiveInfinity;
            for(int j=0;j<state.Colonies.Count;j++)if(j!=index)
            {
                var g=state.Grievances[index,j];
                if(!c.Holding.Contains(f.Home)||g.Count==0||g.ResponseHour>=g.LastHour||state.Hour-g.LastHour>4||targets.Contains(g.UnitId)||!c.Holding.Contains(g.Direction)||!DiplomacySystem.Reachable(f,g.Direction,radius))continue;
                double d=ForecastFrontier.Distance(f.Home,g.Direction,radius);if(d<nearest){nearest=d;incident=j;}
            }
            if(incident>=0)
            {
                var g=state.Grievances[index,incident];g.ResponseHour=state.Hour;state.Grievances[index,incident]=g;
                f.TargetId=g.UnitId;f.MissionFaction=state.Colonies[incident].Id;f.MissionWar=0;targets.Add(f.TargetId);
                Travel(ref f,g.Direction,state.Hour,FormationOrder.Investigate);
                state.Record(CampaignEventKind.PursuitOrdered,c,state.Colonies[incident],force:f,subject:g.UnitId,location:g.Direction,detail:"Investigate last reported scout position");
                return true;
            }
            if(c.Credits<c.Doctrine.StrategicReserve(state,index)+DiplomacySystem.SortieCost)return false;
            Sighting best=null;int enemy=-1;
            var expedition=new StrategicChoice(state,StrategicChoiceKind.Expedition,c.Id,f.Id,28);
            foreach(var sight in objectives)
            {
                int power;committedAttack.TryGetValue(sight.Id,out power);
                int required=2*DiplomacySystem.TravelHours(f.Home,sight.Direction,radius)+BattleSystem.MinimumEngagement+BattleSystem.OccupationHours;
                int desired=(sight.Command?100:sight.Name.StartsWith("Military Base",StringComparison.Ordinal)?64:32)+sight.Level*12;
                // Our own active siege supplies actual observed resistance.
                int bi;if(state.ActiveBattles.TryGetValue(sight.Id,out bi)&&state.Battles[bi].Attacker==c.Id)desired=Math.Max(desired,2*state.Battles[bi].DefenseStrength);
                if(power>=desired||required>MilitaryFormation.Endurance)continue;
                int j=DiplomacySystem.Index(state,sight.OwnerId);
                double d=ForecastFrontier.Distance(f.Home,sight.Direction,radius);
                var war=state.Wars[(int)state.WarIds[index,j]-1];
                if(war.ObjectiveSecuredHour>0&&war.Attacker==c.Id&&c.Doctrine.Name!="Raider")continue;
                double value=DiplomacySystem.ObjectiveValue(sight)+sight.Level*5-d/3000-(sight.Id==f.LastTargetId?25:0)
                    +(war.ObjectiveId==sight.Id?war.Cause.StartsWith("Material shortage",StringComparison.Ordinal)?210:70:0)+(power>0?55:0);
                if(diplomacy.RouteAllowed(state,index,j,f.Home,sight.Direction)&&expedition.Consider(sight.Id,value)){best=sight;enemy=j;}
            }
            if(best==null)return false;
            expedition.Audit(state,c,f.Id,"asset:"+best.Id);
            f.TargetId=best.Id;f.MissionFaction=best.OwnerId;f.MissionWar=state.WarIds[index,enemy];targets.Add(f.TargetId);int assigned;committedAttack.TryGetValue(best.Id,out assigned);committedAttack[best.Id]=assigned+f.Strength;
            TreasuryLedger.Post(state,c,CampaignTransactionKind.ExpeditionSupply,-DiplomacySystem.SortieCost,f.Id);
            Travel(ref f,best.Direction,state.Hour,FormationOrder.Expedition);DiplomacySystem.NoteOperation(state,f.MissionWar);
            state.Record(CampaignEventKind.ExpeditionOrdered,c,state.Colonies[enemy],amount:DiplomacySystem.SortieCost,force:f,sight:best,subject:f.MissionWar,location:best.Direction,detail:"Assault deployment; engage only if objective is still valid on arrival");
            state.Decisions.Add(c.Tag+" EXPEDITION war="+f.MissionWar+" objective="+best.Id+" score="+CampaignRules.Number(expedition.Score)+" "+f.AuditLine(state.Hour,radius));
            return true;
        }
        private bool PlanDefense(CampaignState s,int index,Dictionary<long,int> committed,ref MilitaryFormation f)
        {
            var c=s.Colonies[index];if(!c.Holding.Contains(f.Home))return false;
            InstallationBattle best=new InstallationBattle();
            var reinforcement=new StrategicChoice(s,StrategicChoiceKind.Reinforcement,c.Id,f.Id,12);
            foreach(var pair in s.ActiveBattles)
            {
                var b=s.Battles[pair.Value];if(b.Defender!=c.Id||!c.Holding.Contains(b.Direction))continue;
                int strength;committed.TryGetValue(b.AssetId,out strength);
                if(strength>=Math.Max(24,b.AttackStrength)||!DiplomacySystem.Reachable(f,b.Direction,radius))continue;
                double value=b.AttackStrength-strength-ForecastFrontier.Distance(f.Home,b.Direction,radius)/2000;
                if(reinforcement.Consider(b.Id,value))best=b;
            }
            if(best.Id==0)return false;
            reinforcement.Audit(s,c,f.Id,"battle:"+best.Id);
            f.TargetId=best.AssetId;int power;committed.TryGetValue(f.TargetId,out power);committed[f.TargetId]=power+f.Strength;
            Travel(ref f,best.Direction,s.Hour,FormationOrder.Reinforce);
            s.Record(CampaignEventKind.ReinforcementOrdered,c,s.Colonies[DiplomacySystem.Index(s,best.Attacker)],force:f,subject:best.Id,location:best.Direction,detail:"Respond to own installation siege");
            return true;
        }
        public void Validate(CampaignState state,DiplomacySystem diplomacy)
        {
            var ids=new HashSet<long>();
            foreach(var c in state.Colonies)
            {
                var sites=new Dictionary<long,Installation>();foreach(var a in c.Assets){sites.Add(a.Id,a);if(!ids.Add(a.Id))throw new InvalidOperationException("Duplicate strategic asset");}
                var sectors=new HashSet<int>();var serials=new HashSet<int>();
                foreach(var scout in c.Scouts)
                {
                    if(!ids.Add(scout.Id)||scout.Id>=state.NextAssetId||scout.OwnerId!=c.Id||scout.Remaining<0||scout.Integrity<=0||scout.Integrity>100||scout.Serial<=0||scout.Serial>c.NextScoutSerial||!serials.Add(scout.Serial)||scout.Active&&(scout.Sector<0||scout.Sector>=ReconnaissanceSystem.Sectors||!sectors.Add(scout.Sector)))
                        throw new InvalidOperationException("Invalid scout assignment "+scout.Id);
                }
                var assigned=new HashSet<long>();var homes=new Dictionary<long,int>();var training=new Dictionary<long,int>();
                foreach(var f in c.Forces)
                {
                    Installation home,target;
                    if(!ids.Add(f.Id)||f.Id>=state.NextAssetId||f.OwnerId!=c.Id||f.Infantry<0||f.Rovers<0||f.Strength<=0||f.Strength!=f.Infantry+8*f.Rovers||f.VehicleDamage<0||f.VehicleDamage>7||f.Supply<0||f.Supply>MilitaryFormation.Endurance||!sites.TryGetValue(f.HomeId,out home)||Support(home)==0)
                        throw new InvalidOperationException("Invalid formation "+f.Id);
                    int n;homes.TryGetValue(home.Id,out n);homes[home.Id]=n+1;if(n+1>Support(home))throw new InvalidOperationException("Formation support exceeded");
                    if(f.Order==FormationOrder.Training){training.TryGetValue(home.Id,out n);training[home.Id]=n+1;if(n+1>home.Level)throw new InvalidOperationException("Production exceeded");}
                    if(f.TargetId!=0&&f.MissionWar==0&&f.Order!=FormationOrder.Battle&&f.Order!=FormationOrder.Reinforce&&f.Order!=FormationOrder.Guard&&f.Order!=FormationOrder.Return&&!assigned.Add(f.TargetId))throw new InvalidOperationException("Duplicate military assignment");
                    if(f.TargetId!=0&&f.MissionFaction==0&&(!sites.TryGetValue(f.TargetId,out target)||!target.Operational))throw new InvalidOperationException("Invalid patrol assignment");
                    int actor=DiplomacySystem.Index(state,c.Id),enemy=DiplomacySystem.Index(state,f.MissionFaction);
                    if(DiplomacySystem.IsSortie(f)&&(enemy<0||f.MissionWar==0||state.WarIds[actor,enemy]!=f.MissionWar||!diplomacy.RouteAllowed(state,actor,enemy,f.Position(state.Hour,radius),f.To)))throw new InvalidOperationException("Unauthorized expedition");
                    if(f.MissionWar==0&&(f.Order==FormationOrder.Patrol||f.Order==FormationOrder.Investigate||f.Order==FormationOrder.Reinforce)&&!c.Holding.Contains(f.Position(state.Hour,radius)))throw new InvalidOperationException("Unauthorized military movement");
                    if(f.Order!=FormationOrder.Training&&f.Order!=FormationOrder.Ready)
                    {
                        int remaining=Math.Max(0,f.ArrivalHour-state.Hour);
                        if(f.Order!=FormationOrder.Return)remaining+=DiplomacySystem.TravelHours(f.To,f.Home,radius)+(f.Order==FormationOrder.Expedition?4:f.Order==FormationOrder.Patrol||f.Order==FormationOrder.Reinforce?2:0);
                        if(remaining>f.Supply)throw new InvalidOperationException("Insufficient reserved return endurance "+f.Id);
                    }
                }
            }
        }
    }
}
