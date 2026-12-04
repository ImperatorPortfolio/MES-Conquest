using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    internal struct BorderGrievance
    {
        public int Count,LastHour,Pressure,ResponseHour;
        public long UnitId;
        public Vector3D Direction;
        public int At(int hour){return Math.Max(0,Pressure-Math.Max(0,hour-LastHour)/12);}
    }
    internal struct CampaignWar
    {
        public long Id,Attacker,Defender,ObjectiveId,Winner;
        public int AttackerCaptures,DefenderCaptures,ObjectiveSecuredHour;
        public string Outcome;
        public int StartHour,EndHour,LastOperationHour;
        public Vector3D Objective;
        public string Cause,ObjectiveName;
        public bool Active {get{return EndHour==0;}}
        public string AuditLine()
        {return "war="+Id+" attacker="+Attacker+" defender="+Defender+" start="+StartHour+" end="+EndHour+" lastOperation="+LastOperationHour+" objective="+ObjectiveId+" cause="+Cause+" captures="+AttackerCaptures+","+DefenderCaptures+" objectiveSecured="+ObjectiveSecuredHour+" winner="+Winner+" outcome="+Outcome;}
    }
    // Owns bilateral agreements, evidence and formal war lifecycle. Relations
    // are attitudes; only an active war authorizes offensive movement.
    internal sealed class DiplomacySystem
    {
        public const long Mobilization=65000,SortieCost=15000;
        private readonly double radius;
        public DiplomacySystem(double radius){this.radius=radius;}
        public static int Index(CampaignState s,long id)
        {for(int i=0;i<s.Colonies.Count;i++)if(s.Colonies[i].Id==id)return i;return -1;}
        public static bool Knows(CampaignColony c,long id)
        {foreach(var k in c.Contacts)if(k.FactionId==id)return true;return false;}
        public static long War(CampaignState s,int a,int b){return s.WarIds[a,b];}
        public static bool Access(CampaignState s,int a,int b){return a==b||s.Relations[a,b]>0||War(s,a,b)!=0;}
        public static int SlotIndex(CampaignState s,int slot)
        {for(int i=0;i<s.Colonies.Count;i++)if(s.Colonies[i].Slot==slot)return i;return -1;}
        public static bool IsSortie(MilitaryFormation f){return f.Order==FormationOrder.Expedition||f.Order==FormationOrder.ExpeditionGuard||f.Order==FormationOrder.Battle&&f.MissionWar!=0;}
        public static void NoteOperation(CampaignState s,long id)
        {var w=s.Wars[(int)id-1];w.LastOperationHour=s.Hour;s.Wars[(int)id-1]=w;}
        // Called only by actual sensor observations: exact trespass plus a
        // detecting installation or formation within sensor range. One warning
        // per scout mission/defender. No knowledge obtained from a remote roster.
        public static bool ReportIncursion(CampaignState s,CampaignColony defender,CampaignColony intruder,long scoutId,Vector3D position,bool intercepted)
        {
            int a=Index(s,defender.Id),b=Index(s,intruder.Id);
            if(a<0||b<0||a==b||s.Relations[a,b]>0||TerritorialControl.Owner(s,position)!=defender.Slot)return false;
            foreach(var scout in intruder.Scouts)
            {
                if(scout.Id!=scoutId)continue;
                int bit=1<<defender.Slot;
                if((scout.WarnedSlots&bit)!=0)
                {
                    if(!intercepted||(scout.InterceptedSlots&bit)!=0)return false;
                    scout.InterceptedSlots|=bit;
                    s.Record(CampaignEventKind.ScoutIntercepted,defender,intruder,subject:scoutId,location:position,detail:"Formation sensor contact during withdrawal; no combat");
                    return true;
                }
                if(intercepted)scout.InterceptedSlots|=bit;
                scout.WarnedSlots|=bit;
                if(scout.Active&&!scout.Returning){scout.Returning=true;scout.Interrupted=true;}
                var g=s.Grievances[a,b];g.Pressure=Math.Min(100,g.At(s.Hour)+(intercepted?18:12));
                g.Count++;g.LastHour=s.Hour;g.UnitId=scoutId;g.Direction=position;s.Grievances[a,b]=g;
                if(!Knows(intruder,defender.Id))intruder.Contacts.Add(new ReconContact(defender.Id,position,s.Hour));
                s.Record(CampaignEventKind.BorderIncident,defender,intruder,subject:scoutId,location:position,detail:"Unauthorized reconnaissance");
                s.Record(intercepted?CampaignEventKind.ScoutIntercepted:CampaignEventKind.ScoutChallenged,defender,intruder,subject:scoutId,location:position,detail:"Warning issued; no combat");
                s.Decisions.Add(defender.Tag+" BORDER unit="+scoutId+" intruder="+intruder.Tag+" pressure="+g.Pressure+" count="+g.Count+" intercepted="+intercepted);
                return true;
            }
            return false;
        }
        // Exact minor-arc intersection with a convex spherical holding. For
        // polygons, clip the unnormalized chord against every inward plane.
        // For starter caps, maximize the centre dot along the minor arc.
        private static bool Crosses(ForecastFrontier h,Vector3D from,Vector3D to)
        {
            if(h.IsEmpty)return false;
            if(h.Contains(from)||h.Contains(to))return true;
            if(h.IsCap)
            {
                double d=Math.Max(-1,Math.Min(1,Vector3D.Dot(from,to)));
                double angle=Math.Acos(d);
                if(angle<1e-8)return false;
                var tangent=Vector3D.Normalize(to-from*d);
                double x=Vector3D.Dot(h.Centre,from),y=Vector3D.Dot(h.Centre,tangent);
                double peak=Math.Atan2(y,x);
                return peak>0&&peak<angle&&Math.Sqrt(x*x+y*y)>=h.CosRadius-1e-9;
            }
            double lo=0,hi=1;
            foreach(var n in h.Normals)
            {
                double a=Vector3D.Dot(n,from)+1e-9,b=Vector3D.Dot(n,to)+1e-9;
                if(a<0&&b<0)return false;
                if(a<0)lo=Math.Max(lo,-a/(b-a));
                else if(b<0)hi=Math.Min(hi,a/(a-b));
                if(lo>hi)return false;
            }
            return true;
        }
        public bool RouteAllowed(CampaignState s,int actor,int enemy,Vector3D from,Vector3D to)
        {
            if(Vector3D.Dot(from,to)< -1+1e-10)return false;
            for(int j=0;j<s.Colonies.Count;j++)
                if(j!=actor&&j!=enemy&&s.Relations[actor,j]<=0&&Crosses(s.Colonies[j].Holding,from,to))return false;
            return true;
        }
        public static int TravelHours(Vector3D from,Vector3D to,double radius)
        {return Math.Max(1,(int)Math.Ceiling(ForecastFrontier.Distance(from,to,radius)/MilitaryFormation.Speed-1e-10));}
        public static bool Reachable(MilitaryFormation f,Vector3D position,double radius)
        {return 2*TravelHours(f.Home,position,radius)+2<=MilitaryFormation.Endurance;}
        // Shared objective policy: only observed command status and installation type.
        public static double ObjectiveValue(Sighting sight)
        {
            if(sight.Command)return 200;
            if(sight.Name.StartsWith("Military Base",StringComparison.Ordinal))return 105;
            if(sight.Name.StartsWith("Frontier Fort",StringComparison.Ordinal))return 75;
            if(sight.Name.StartsWith("Logistics Depot",StringComparison.Ordinal))return 60;
            if(sight.Name.StartsWith("Headquarters",StringComparison.Ordinal))return 65;
            if(sight.Name.StartsWith("Industrial Complex",StringComparison.Ordinal))return 50;
            return 35;
        }
        private static bool Military(CampaignColony c){return c.Doctrine.Name=="Raider"||c.Doctrine.Name=="Security";}
        private sealed class Assessment
        {
            public Sighting Objective;
            public double Score;
            public int Strength,ReadyStrength;
            public long Net,Reserve;
            public bool Funded,Sustainable,ResourceObjective,BorderObjective;
        }
        // One scan of known objects per actor; only fresh, registered-in-intel
        // installation locations are objectives. Never consult hidden asset lists.
        private Assessment[] Assess(CampaignState s,int actor)
        {
            var c=s.Colonies[actor];int n=s.Colonies.Count;var results=new Assessment[n];
            var cap=new InfrastructureCapacity(c);long reserve=c.Doctrine.StrategicReserve(s,actor);
            int strength=0,ready=0;var homes=new Dictionary<long,Vector3D>();var readyHomes=new Dictionary<long,Vector3D>();
            foreach(var f in c.Forces)if(f.Order!=FormationOrder.Training)
            {strength+=f.Strength;if(!homes.ContainsKey(f.HomeId))homes.Add(f.HomeId,f.Home);if(f.Order==FormationOrder.Ready){ready+=f.Strength;if(!readyHomes.ContainsKey(f.HomeId))readyHomes.Add(f.HomeId,f.Home);}}
            bool funded=c.Credits>=reserve+Mobilization+SortieCost+Math.Max(0L,cap.Upkeep),sustainable=c.Credits>=reserve+SortieCost&&cap.OperatingIncome>cap.Upkeep;
            var relevant=new bool[n];var border=new bool[n];bool any=false;
            bool scarcity=ResourceEconomy.NeedsMaterial(c)&&c.SurveyedDeposits.Count>=2;
            for(int j=0;j<n;j++)
            {
                results[j]=new Assessment{Strength=strength,ReadyStrength=ready,Net=cap.OperatingIncome-cap.Upkeep,Reserve=reserve,Funded=funded,Sustainable=sustainable};
                if(c.Defeated||s.Colonies[j].Defeated||j==actor||!Knows(c,s.Colonies[j].Id)||!Knows(s.Colonies[j],c.Id))continue;
                long id=War(s,actor,j);
                border[j]=s.Hour>=24&&c.GovernedRegions>=3&&TerritorialControl.Touches(s,c.Slot,s.Colonies[j].Slot);
                if(id!=0)
                {
                    var war=s.Wars[(int)id-1];
                    relevant[j]=sustainable&&s.Hour-Math.Max(war.LastOperationHour,Math.Max(s.Grievances[actor,j].LastHour,s.Grievances[j,actor].LastHour))>=24;
                }
                else relevant[j]=funded&&ready>0&&s.Hour>=s.TruceUntil[actor,j]&&s.Relations[actor,j]<=0&&(s.Grievances[actor,j].At(s.Hour)>=24||s.Relations[actor,j]<0&&c.Doctrine.Name=="Raider"||scarcity||border[j]);
                any|=relevant[j];
            }
            if(!any||strength==0)return results;
            double rangeCos=Math.Cos(Math.Min(Math.PI,MilitaryFormation.Speed*((MilitaryFormation.Endurance-4)/2)/radius));
            foreach(var sight in c.Knowledge.Observations())
            {
                if(sight.Kind!=SightingKind.Installation||s.Hour-sight.Hour>ReconnaissanceSystem.RefreshHours)continue;
                int j=Index(s,sight.OwnerId);if(j<0||!relevant[j])continue;
                double bestDistance=double.PositiveInfinity;
                foreach(var home in War(s,actor,j)!=0?homes:readyHomes)
                {
                    double dot=Vector3D.Dot(home.Value,sight.Direction);if(dot<rangeCos-1e-10)continue;
                    double distance=ForecastFrontier.Distance(home.Value,sight.Direction,radius);
                    if(distance<bestDistance&&RouteAllowed(s,actor,j,home.Value,sight.Direction))bestDistance=distance;
                }
                if(double.IsInfinity(bestDistance))continue;
                bool resource=scarcity&&s.Relations[actor,j]<=0&&(s.Relations[actor,j]<0||bestDistance<=32000)&&
                    (sight.Name.StartsWith("Mining Outpost",StringComparison.Ordinal)||sight.Name.StartsWith("Refinery",StringComparison.Ordinal));
                bool needsCause=War(s,actor,j)==0&&c.Doctrine.Name!="Raider"&&s.Grievances[actor,j].At(s.Hour)<24;
                if(needsCause&&!resource&&!border[j])continue;
                double value=ObjectiveValue(sight)+5*sight.Level-bestDistance/3000+(resource?90:0)+(border[j]?30:0);
                var a=results[j];
                if(a.Objective==null||value>a.Score||value==a.Score&&sight.Id<a.Objective.Id)
                {a.Objective=sight;a.Score=value;a.ResourceObjective=resource;a.BorderObjective=border[j];}
            }
            return results;
        }
        public void Advance(CampaignState s)
        {
            int n=s.Colonies.Count;
            var assessments=new Assessment[n][];
            for(int i=0;i<n;i++)assessments[i]=Assess(s,i);
            var fronts=new int[n];var declared=new bool[n];
            var proposals=new bool[n,n];
            foreach(var w in s.Wars)if(w.Active)
            {int a=Index(s,w.Attacker),b=Index(s,w.Defender);fronts[a]++;fronts[b]++;}
            for(int i=0;i<n;i++)for(int j=i+1;j<n;j++)
            {
                var a=s.Colonies[i];var b=s.Colonies[j];
                if(a.Defeated||b.Defeated||!Knows(a,b.Id)||!Knows(b,a.Id))continue;
                long id=War(s,i,j);var ab=s.Grievances[i,j];var ba=s.Grievances[j,i];
                int p=ab.At(s.Hour),q=ba.At(s.Hour);
                var x=assessments[i][j];var y=assessments[j][i];
                if(id!=0)
                {
                    var w=s.Wars[(int)id-1];
                    bool quiet=s.Hour-Math.Max(w.LastOperationHour,Math.Max(ab.LastHour,ba.LastHour))>=24;
                    bool secured=w.ObjectiveSecuredHour>0;
                    bool wantsA=(!x.Sustainable||x.Objective==null||secured&&w.Attacker==a.Id)&&p<24;
                    bool wantsB=(!y.Sustainable||y.Objective==null||secured&&w.Attacker==b.Id)&&q<24;
                    bool deployed=false;
                    foreach(var f in a.Forces)if(f.MissionWar==id&&IsSortie(f)){deployed=true;break;}
                    foreach(var f in b.Forces)if(f.MissionWar==id&&IsSortie(f)){deployed=true;break;}
                    bool stalled=s.Hour-w.LastOperationHour>=96;
                    if(!deployed&&(quiet&&wantsA&&wantsB||stalled))
                    {
                        w.EndHour=s.Hour;w.Outcome=secured?"Objective settlement":stalled?"Front exhausted":"Negotiated peace";w.Winner=secured?w.Attacker:0;s.Wars[(int)id-1]=w;s.WarIds[i,j]=s.WarIds[j,i]=0;
                        s.Relations[i,j]=s.Relations[j,i]=0;s.TruceUntil[i,j]=s.TruceUntil[j,i]=s.Hour+24;fronts[i]--;fronts[j]--;
                        s.Record(CampaignEventKind.PeaceAgreed,a,b,subject:id,location:w.Objective,detail:secured?"Declared objective secured; opponent consents to settlement":"Mutual lack of sustainable objectives");
                        s.Decisions.Add(a.Tag+"/"+b.Tag+" PEACE war="+id+" mutual consent; outcome="+w.Outcome);
                    }
                    continue;
                }
                if(s.Hour<s.TruceUntil[i,j])continue;
                if(s.Relations[i,j]>0)
                {
                    // Border accommodation ends when a regional power runs
                    // out of neutral neighbors. Give time to evacuate freight.
                    int free=0;foreach(int owner in s.Control)if(owner<0)free++;
                    if(free<=TerritorialControl.Count/5&&TerritorialControl.Touches(s,a.Slot,b.Slot)&&
                        Math.Max(a.GovernedRegions,b.GovernedRegions)>=8)
                    {
                        s.Relations[i,j]=s.Relations[j,i]=0;s.TruceUntil[i,j]=s.TruceUntil[j,i]=s.Hour+10;
                        s.Record(CampaignEventKind.AccessEnded,a,b,location:a.Centre);
                    }
                    continue;
                }
                double ux=Utility(s,i,j,x,p,fronts[i],false),uy=Utility(s,j,i,y,q,fronts[j],false);
                proposals[i,j]=ux>0;
                proposals[j,i]=uy>0;
                if(ux<=0&&uy<=0&&s.Relations[i,j]==0&&p==0&&q==0&&
                    !(s.Hour>=24&&TerritorialControl.Touches(s,a.Slot,b.Slot))&&a.Doctrine.Name!="Raider"&&b.Doctrine.Name!="Raider"&&(a.Doctrine.Name=="Commerce"||b.Doctrine.Name=="Commerce")&&ab.Count==0&&ba.Count==0)
                {
                    s.Relations[i,j]=s.Relations[j,i]=1;
                    s.Record(CampaignEventKind.AccessAgreed,a,b,detail:"Mutual commercial access");
                }
            }
            for(int offset=0;offset<n;offset++)
            {
                int actor=(s.Hour+offset)%n,target=-1;
                var c=s.Colonies[actor];
                if(c.Credits<c.Doctrine.StrategicReserve(s,actor)+Mobilization+SortieCost)continue;
                var choice=new StrategicChoice(s,StrategicChoiceKind.War,c.Id,0,25);
                choice.Consider(0,35); // Defer this round rather than forcing an eligible war.
                for(int j=0;j<n;j++)
                {
                    if(!proposals[actor,j]||War(s,actor,j)!=0||s.Relations[actor,j]>0||s.Hour<s.TruceUntil[actor,j])continue;
                    double utility=Utility(s,actor,j,assessments[actor][j],s.Grievances[actor,j].At(s.Hour),fronts[actor],declared[actor],false);
                    if(utility>0&&choice.Consider(j+1,utility))target=j;
                }
                choice.Audit(s,c,0,target<0?"defer":s.Colonies[target].Tag);
                if(target<0)continue;
                var offer=assessments[actor][target];var other=s.Colonies[target];
                double score=choice.Score;
                long warId=s.Wars.Count+1;
                string cause=s.Grievances[actor,target].At(s.Hour)>=24?"Repeated border violations":
                    offer.ResourceObjective?"Material shortage and contested production":
                    offer.BorderObjective?"Rival territorial expansion":"Raider expansion toward observed installation";
                var w=new CampaignWar{Id=warId,Attacker=c.Id,Defender=other.Id,StartHour=s.Hour,LastOperationHour=s.Hour,ObjectiveId=offer.Objective.Id,Objective=offer.Objective.Direction,ObjectiveName=offer.Objective.Name,Cause=cause};
                TreasuryLedger.Post(s,c,CampaignTransactionKind.WarMobilization,-Mobilization,warId);
                s.Wars.Add(w);s.WarIds[actor,target]=s.WarIds[target,actor]=warId;s.Relations[actor,target]=s.Relations[target,actor]=-1;
                declared[actor]=true;fronts[actor]++;fronts[target]++;
                s.Record(CampaignEventKind.WarDeclared,c,other,amount:Mobilization,subject:warId,sight:offer.Objective,location:w.Objective,detail:cause);
                s.Decisions.Add(c.Tag+" WAR declare="+warId+" target="+other.Tag+" objective="+w.ObjectiveId+" score="+CampaignRules.Number(score)+" strength="+offer.Strength+" cost="+Mobilization+" cause="+cause);
            }
        }
        private double Utility(CampaignState s,int i,int j,Assessment a,int pressure,int fronts,bool declared,bool audit=true)
        {
            var c=s.Colonies[i];var other=s.Colonies[j];
            if(c.Defeated||other.Defeated||declared||a.Objective==null||!a.Funded||a.Net<=0||a.ReadyStrength<=0)return 0;
            bool raider=c.Doctrine.Name=="Raider"&&s.Relations[i,j]<0;
            if(pressure<24&&!raider&&!a.ResourceObjective&&!a.BorderObjective)return 0;
            // Do not open an additional front without proportionate available force.
            if(fronts>0&&a.Strength<(fronts+1)*(Military(c)?72:48))return 0;
            double score=pressure+(raider?30:0)+a.Score-25*fronts;
            if(audit)s.Decisions.Add(c.Tag+" WAR candidate="+other.Tag+" objective="+a.Objective.Id+" pressure="+pressure+" strength="+a.Strength+" score="+CampaignRules.Number(score));
            return score>35?score:0;
        }
        public void Validate(CampaignState s)
        {
            int n=s.Colonies.Count;
            for(int i=0;i<n;i++)for(int j=i+1;j<n;j++)
            {
                long id=s.WarIds[i,j];
                if(id!=s.WarIds[j,i]||s.Relations[i,j]!=s.Relations[j,i]||s.TruceUntil[i,j]!=s.TruceUntil[j,i]||id<0||id>s.Wars.Count)
                    throw new InvalidOperationException("Invalid bilateral state");
                if(id!=0)
                {
                    var w=s.Wars[(int)id-1];long a=s.Colonies[i].Id,b=s.Colonies[j].Id;
                    if(!w.Active||s.Relations[i,j]!=-1||!(w.Attacker==a&&w.Defender==b||w.Attacker==b&&w.Defender==a))throw new InvalidOperationException("Invalid active war");
                }
            }
            for(int i=0;i<s.Wars.Count;i++)
            {
                var w=s.Wars[i];int a=Index(s,w.Attacker),b=Index(s,w.Defender);
                if(w.Id!=i+1||a<0||b<0||a==b||w.StartHour<=0||w.StartHour>s.Hour||w.EndHour!=0&&(w.EndHour<w.StartHour||w.EndHour>s.Hour)||w.Active&&s.WarIds[a,b]!=w.Id)
                    throw new InvalidOperationException("Invalid war history");
            }
        }
    }
}
