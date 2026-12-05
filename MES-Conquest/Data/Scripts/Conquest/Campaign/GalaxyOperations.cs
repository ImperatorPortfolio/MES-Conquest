using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // Paid strategic records, not automatically spawned NPCs or native grids.
    public sealed class GalaxyOperation
    {
        public long Id,World,Paid,ResponseSite,ProductionSite,EscortScout,GuardWorld,GuardDockOperation;
        public int GuardTurn;
        public Vector3D GuardPosition;
        public Vector3D EscortDepartDirection;
        public int ProductionWork,ProductionTotal,EngineerWorkTurn=-1;
        public string ProductionRole;
        public bool PlayerCommissioned,NativeProductionPowerOff,DebugFreeShip;
        public Vector3D MobileHome;
        public int Owner,Home,Target=-1,Kind,Ready,Depart,Arrival,Completed,Strength,Stock;
        public bool Returning,Occupation,Standby,Disabled,Fortified,Distress;
        public Vector3D SiteDirection,ResponseDirection;
        public int PhysicalLosses;
        public int Level=1,UpgradeReady,StoredOre,CapacityProgress,Sales;
        public bool DepositLinked,OrePending;
        public string OreType;
        public int OreDepth;
        public int ScoutPhase,ScoutAllowance;
        public bool ScoutSweep;
        public long ScoutPadEntity,ScoutAlternatePad,ScoutSupplyFort;
        public int ScoutSupplyLeg;
        public Vector3D ScoutSupplyPad;
        public Vector3D ScoutHome,ScoutFrom,ScoutFix,ScoutPad;
        public string ScoutCondition;
        internal GalaxyOperation Copy(){return (GalaxyOperation)MemberwiseClone();}
    }

    internal static class GalaxyOperations
    {
        internal const int Scout=-1,Prospector=-2,Troops=-3,Escort=-4,LightAttack=-5,OrbitalEscort=-6,Interceptor=-7,HeavyAssault=-8,FleetTender=-9,SiegeBomber=-10,RecoveryCraft=-11;
        private static long Reserve(GalaxyFaction f){return 180000+40000L*f.Power;}
        internal static bool Facility(GalaxyOperation a){return a.Kind>=0;}
        internal static bool Garrison(GalaxyOperation a){return a.Kind==Troops&&a.ProductionRole=="GARRISON";}
        internal static bool Engineers(GalaxyOperation a){return a.Kind==Troops&&a.ProductionRole=="ENGINEERS";}
        internal static bool HeavyInfantry(GalaxyOperation a){return a.Kind==Troops&&a.ProductionRole=="HEAVYINF";}
        internal static bool FixedDetachment(GalaxyOperation a){return Garrison(a)||Engineers(a)||HeavyInfantry(a)||GalaxySpecialOperations.Is(a);}
        internal static GalaxyOperation AvailableEngineers(GalaxyCampaignSave s,GalaxyWorld w,int owner,int cell)
        {
            foreach(var a in s.Operations)
            {
                if(a.Owner!=owner||a.World!=w.Id||!Engineers(a)||a.Strength<=0||a.Ready>s.Turn||a.EngineerWorkTurn==s.Turn||
                    !CanPay(s.Factions[owner],2500)||w.Control[a.Home]!=owner||!GalaxyFronts.Supplied(s,owner,w,a.Home))continue;
                if(a.Home==cell)return a;
                foreach(int n in GalaxyCampaignRules.Neighbours(a.Home))if(n==cell)return a;
            }
            return null;
        }
        internal static string Name(GalaxyOperation a)
        {return a.Occupation&&!a.Fortified?"Claim outpost":Facility(a)?AssetCatalogue.Get((InstallationKind)a.Kind).Name:a.Kind==Scout?"Scout":a.Kind==Prospector?"Prospector":a.Kind==Escort?"Atmospheric escort":a.Kind==LightAttack?"Sabre attack craft":a.Kind==HeavyAssault?"Mastodon assault craft":a.Kind==SiegeBomber?"Hammer siege bomber":a.Kind==RecoveryCraft?"Mule recovery tug":a.Kind==OrbitalEscort?"Kite orbital escort":a.Kind==FleetTender?"Fleet tender":a.Kind==Interceptor?"Wasp interceptor":GalaxySpecialOperations.Signals(a)?"Mossveil signals detachment":GalaxySpecialOperations.Is(a)?"Special Operations detachment":Garrison(a)?"Garrison squad":HeavyInfantry(a)?"Bastion heavy infantry":Engineers(a)?"Combat engineer detachment":"Patrol formation";}
        internal static string Status(GalaxyOperation a,int turn)
        {
            if(GalaxyProduction.Pending(a))return "Build queue / "+a.ProductionWork+" work rounds remaining";
            if(a.Kind==Scout)return GalaxyScout.Status(a,turn);
            if(a.OrePending)return "Surveying for native ore / construction on hold";
            if(turn<a.Ready)return (Facility(a)?"Under construction":"In training")+"  /  Ready in "+(a.Ready-turn)+" turns";
            if(Facility(a))return GalaxyFacilityBalance.Status(a,turn)+(a.NativeProductionPowerOff?" / No native power":"")+(a.Distress?" / Distress active":"");
            if(Garrison(a))return a.Strength+" infantry / Holding this sector";
            if(HeavyInfantry(a))return a.Strength+" heavy infantry / Fortified sector defence";
            if(Engineers(a))return a.Strength+" engineers / "+(a.EngineerWorkTurn==turn?"Assigned this round":"Available for nearby upgrades");
            if(GalaxySpecialOperations.Is(a))return a.Strength+" operators / "+
                (a.Target<0?"No observation sector assigned":"Watching sector "+(a.Target+1));
            if(GalaxyInterceptor.Is(a))return a.Target<0?"Standing by":(a.Returning?"Returning to drone factory":"Defending sector "+(a.Target+1));
            if(GalaxyRecovery.Is(a))return "Commissioned / Manual towing";
            if(GalaxyOrbitalGuard.Tender(a))return a.GuardWorld!=0?"On orbital service station":"Commissioned / Manual supply ship";
            if(GalaxyOrbitalGuard.Is(a))return a.GuardWorld!=0?"On supplied orbital guard":"Commissioned / Manual flight";
            if(GalaxyAirPatrol.Is(a))return a.Target<0?"Standing by":(a.Returning?"Returning to base":"Air cover in sector "+(a.Target+1));
            if(GalaxyEscort.Is(a))
                return (a.EscortScout==0?"No scout assigned":"Scout #"+a.EscortScout)+" / "+
                    (a.Target<0?"Holding at home":a.Returning?"Returning to drone factory":"Flying escort");
            if(a.Target<0)return a.Kind==Prospector&&a.Completed>0?"Survey complete":"At base";
            string sector="  /  Sector "+(a.Target+1).ToString("000");
            if(a.Kind==Troops)
                return a.Strength+" infantry  /  "+(a.Returning?"Returning":a.ResponseSite!=0?(turn>=a.Arrival?"Guarding distressed mine":"Relief en route"):turn>=a.Arrival?"On watch":"On patrol")+sector;
            return (a.Returning?"Returning":a.Kind==Scout?"Recon mission":"Geological survey")+sector;
        }
        internal static Vector3D Direction(GalaxyOperation a,GalaxyWorld w,int turn)
        {
            if(a.Kind==Scout)return GalaxyScout.Direction(a,w,turn);
            var origin=Facility(a)&&a.SiteDirection.LengthSquared()>.5?a.SiteDirection:
                !Facility(a)&&a.MobileHome.LengthSquared()>.5?a.MobileHome:TerritorialControl.Centre(a.Home);
            if(a.Target<0||turn<a.Ready||FixedDetachment(a))return origin;
            if(GalaxyAirPatrol.AirWing(a)&&a.EscortDepartDirection.LengthSquared()>.5)origin=a.EscortDepartDirection;
            var target=a.ResponseDirection.LengthSquared()>.5?a.ResponseDirection:TerritorialControl.Centre(a.Target);
            double distance=ForecastFrontier.Distance(origin,target,w.Radius);
            double elapsed=Math.Max(0,Math.Min(1,(turn-a.Depart)/(double)Math.Max(1,a.Arrival-a.Depart)));
            if(a.Returning&&!GalaxyAirPatrol.AirWing(a))elapsed=1-elapsed;
            return distance<.01?origin:ForecastFrontier.AtDistance(origin,target,distance*elapsed,w.Radius);
        }
        internal static void Validate(GalaxyCampaignSave s)
        {
            if(s.Operations==null||s.NextOperation<1)throw new InvalidOperationException("Invalid strategic operations.");
            var ids=new HashSet<long>();var sites=new HashSet<string>();
            foreach(var a in s.Operations)
            {
                if(a==null||a.Id<=0||a.Id>=s.NextOperation||!ids.Add(a.Id)||a.Owner<0||a.Owner>=s.Factions.Count||
                    (!string.IsNullOrEmpty(a.ProductionRole)&&(GalaxyProduction.Find(a.ProductionRole)==null||GalaxyProduction.Find(a.ProductionRole).Kind!=a.Kind))||
                    a.ScoutSupplyLeg<0||a.ScoutSupplyLeg>4||a.ScoutSupplyFort<0||a.ScoutAllowance<0||a.ScoutAllowance>GalaxyScout.StarterAllowance||a.EscortScout<0||a.GuardWorld<0||a.GuardDockOperation<0||a.GuardTurn<0||a.GuardTurn>s.Turn||a.Kind<RecoveryCraft||a.Kind==0||a.Kind>=AssetCatalogue.Entries.Length||GalaxyCampaignRules.Find(s,a.World)==null||
                    a.Home<0||a.Home>=TerritorialControl.Count||a.Target< -1||a.Target>=TerritorialControl.Count||a.Paid<=0||
                    (a.EngineerWorkTurn< -1||a.EngineerWorkTurn>s.Turn||a.ProductionWork<0||a.ProductionWork>8||a.ProductionTotal<0||a.ProductionTotal>8||
                    a.ProductionTotal>0&&a.ProductionWork>a.ProductionTotal||a.ProductionSite<0||
                    a.ProductionWork>0&&(a.Kind>=0||a.Ready!=int.MaxValue)||a.ProductionWork==0&&(a.ProductionSite!=0||a.Ready==int.MaxValue))||
                    a.Ready<0||a.Level<0||a.Level>5||a.StoredOre<0||a.UpgradeReady<0||a.CapacityProgress<0||a.CapacityProgress>3||a.Completed<0||a.Completed>s.Turn||a.Stock<0||(Facility(a)&&!sites.Add(a.World+":"+a.Home+":"+a.Occupation)))
                    throw new InvalidOperationException("Invalid paid strategic asset.");
            }
        }
        internal static bool CanPay(GalaxyFaction f,long cost){return f.Credits>=Reserve(f)+cost;}
        internal static GalaxyOperation Order(GalaxyCampaignSave s,GalaxyWorld w,int owner,int home,int kind,long cost,int delay,int stock=0,bool playerOrder=false,bool debugFreeShip=false)
        {
            var f=s.Factions[owner];
            bool free=debugFreeShip&&playerOrder&&f.Player&&kind<0&&kind!=Troops;
            if(kind==(int)InstallationKind.Mine||f.Player&&!playerOrder||f.Defeated||!free&&!CanPay(f,cost))return null;
            Vector3D direction=Vector3D.Zero;
            if(s.GroundRules&&kind>=0&&!TryFacilityDirection(s,w,home,out direction))return null;
            if(!free)f.Credits-=cost;
            var a=new GalaxyOperation{Id=s.NextOperation++,Owner=owner,World=w.Id,Home=home,
                Kind=kind,Paid=cost,DebugFreeShip=free,SiteDirection=direction,Ready=s.Turn+delay,Strength=kind==Troops?12:0,Stock=stock};
            s.Operations.Add(a);return a;
        }
        internal static GalaxyOperation RequestMineGuard(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation site,Func<long,bool> materialized)
        {
            if(site.Kind!=(int)InstallationKind.Mine||s.Factions[site.Owner].Player||
                s.Operations.Exists(x=>x.ResponseSite==site.Id)||!GalaxyFronts.Supplied(s,site.Owner,w,site.Home))return null;
            var target=Direction(site,w,s.Turn);GalaxyOperation best=null;double nearest=double.MaxValue;
            foreach(var patrol in s.Operations)
            {
                if(patrol.Kind!=Troops||FixedDetachment(patrol)||patrol.Owner!=site.Owner||patrol.World!=site.World||patrol.Ready>s.Turn||
                    patrol.Strength<=0||patrol.ResponseSite!=0||patrol.Target>=0||materialized(patrol.Id))continue;
                double travel=ForecastFrontier.Distance(Direction(patrol,w,s.Turn),target,w.Radius);
                if(travel>=nearest||travel>40000)continue;
                nearest=travel;best=patrol;
            }
            if(best==null||!CanPay(s.Factions[site.Owner],3500))return null;
            s.Factions[site.Owner].Credits-=3500;
            best.ResponseSite=site.Id;best.ResponseDirection=target;best.Target=site.Home;
            Leg(best,w,s.Turn,false);return best;
        }

        internal static long TreasuryIncome(int sectors,int headquarters)
        {return 4000L*Math.Min(2,headquarters)+2500L*Math.Min(12,sectors)+1250L*Math.Max(0,sectors-12);}

        internal static bool Operational(GalaxyCampaignSave s,GalaxyWorld w,int owner,InstallationKind kind)
        {
            return s.Operations.Exists(x=>x.Owner==owner&&x.World==w.Id&&x.Kind==(int)kind&&GalaxyFacilityBalance.Active(s,w,x));
        }

        internal static int ReconBonus(GalaxyCampaignSave s,GalaxyWorld w,int owner,int sector)
        {
            var report=GalaxyScout.Latest(s,w.Id,owner,sector);return report!=null&&report.Expires>=s.Turn?18:0;
        }

        internal static int DefencePremium(GalaxyCampaignSave s,GalaxyWorld w,int owner,int sector)
        {
            int value=0;
            foreach(var x in s.Operations)
            {
                if(x.Owner!=owner||x.World!=w.Id||x.Ready>s.Turn||w.Control[x.Home]!=owner)continue;
                if(x.Kind==(int)InstallationKind.FrontierFort&&x.Home==sector&&GalaxyFacilityBalance.Active(s,w,x)&&CanPay(s.Factions[owner],GalaxyFacilityBalance.Upkeep(x)))
                    value+=x.Occupation&&!x.Fortified?500:1000+500*GalaxyFacilityBalance.Level(x);
                if(HeavyInfantry(x)&&x.Home==sector&&x.Strength>0&&CanPay(s.Factions[owner],5500)&&
                    GalaxyFronts.Supplied(s,owner,w,sector))
                    value+=Math.Min(2500,x.Strength*250);
                else if(Garrison(x)&&x.Home==sector&&x.Strength>0&&CanPay(s.Factions[owner],2000))
                    value+=Math.Min(1800,x.Strength*225);
                else if(x.Kind==Troops&&x.Strength>0&&!Garrison(x)&&!x.Returning&&x.Target==sector&&
                    (s.Turn==x.Arrival+1||x.ResponseSite!=0&&s.Turn>=x.Arrival)&&CanPay(s.Factions[owner],3000))
                    value+=Math.Min(2000,x.Strength*170);
            }
            return Math.Min(5000,value+GalaxyAirPatrol.Support(s,w,owner,sector)+(GalaxyInterceptor.OnStation(s,w,owner,sector)?800:0));
        }

        internal static double OwnedAreaKm2(GalaxyWorld w,int held)
        {return held*4*Math.PI*w.Radius*w.Radius/(TerritorialControl.Count*1000000.0);}

        internal static int FacilityCapacity(GalaxyWorld w,int held)
        {return held<2?0:Math.Min(held-1,Math.Max(Math.Min(3,held-1),1+(int)Math.Floor(OwnedAreaKm2(w,held)/700)));}

        internal static bool PlayerUnitRoom(GalaxyCampaignSave s,GalaxyWorld w,int owner,int kind)
        {
            int held=0,hqs=0,support=0,fielded=0;
            foreach(int i in w.Control)if(i==owner)held++;
            foreach(var h in s.Sites)if(h.World==w.Id&&h.Owner==owner)hqs++;
            foreach(var a in s.Operations)
            {
                if(a.World!=w.Id||a.Owner!=owner)continue;
                if(a.Kind==kind&&(kind!=Troops||a.Strength>0))fielded++;
                if(kind==Troops&&(a.Kind==(int)InstallationKind.Barracks||a.Kind==(int)InstallationKind.MilitaryBase)&&GalaxyFacilityBalance.Active(s,w,a))
                    support+=GalaxyFacilityBalance.Level(a);
            }
            if(kind==RecoveryCraft)
            {
                int bays=0;
                foreach(var a in s.Operations)
                    if(a.World==w.Id&&a.Owner==owner&&(a.Kind==(int)InstallationKind.RepairYard||
                        a.Kind==(int)InstallationKind.VehicleFactory||a.Kind==(int)InstallationKind.LogisticsDepot)&&
                        GalaxyFacilityBalance.Active(s,w,a))bays++;
                return w.AtmosphericWings&&fielded<bays;
            }
            if(kind==OrbitalEscort||kind==FleetTender)
            {
                int shipyards=0;
                foreach(var a in s.Operations)
                    if(a.World==w.Id&&a.Owner==owner&&a.Kind==(int)InstallationKind.Shipyard&&GalaxyFacilityBalance.Active(s,w,a))
                        shipyards+=Math.Max(0,GalaxyFacilityBalance.Level(a)-(kind==FleetTender?1:0));
                return fielded<shipyards;
            }
            if(kind==Escort||kind==LightAttack||kind==HeavyAssault||kind==SiegeBomber||kind==Interceptor)
            {
                int factories=0;
                var recipe=GalaxyProduction.Find(kind);
                foreach(var a in s.Operations)
                    if(a.World==w.Id&&a.Owner==owner&&Facility(a)&&recipe!=null&&recipe.At((InstallationKind)a.Kind)&&
                        GalaxyProduction.Active(s,w,a))
                        factories+=Math.Max(0,GalaxyFacilityBalance.Level(a)-recipe.Level+1);
                return w.AtmosphericWings&&fielded<factories;
            }
            return kind==Scout?fielded==0:fielded<UnitCapacity(kind,OwnedAreaKm2(w,held),hqs,support);
        }
        internal static int UnitCapacity(int kind,double area,int hqs,int support)
        {
            if(hqs<1)return 0;
            int baseCount=kind==Scout?hqs:1+(hqs-1)/2;
            double allocation=kind==Scout?1000:kind==Prospector?1500:1150;
            return baseCount+(int)Math.Floor(area/allocation)+support;
        }

        // Great-circle separation, not cell adjacency: equal-area sectors narrow
        // towards the poles, and a native station may be near the next sector.
        internal static double FacilitySpacing(GalaxyWorld w)
        {return Math.Max(1500,Math.Min(6000,w.Radius*.10));}

        internal static bool FacilityLocationAllowed(GalaxyCampaignSave s,GalaxyWorld w,Vector3D point,long exceptOperation=0)
        {
            var offset=point-w.Centre;
            if(offset.LengthSquared()<1)return false;
            var direction=Vector3D.Normalize(offset);
            double separation=FacilitySpacing(w),minimum=Math.Cos(separation/w.Radius);
            foreach(var h in s.Sites)
                if(h.World==w.Id&&Vector3D.Dot(direction,Vector3D.Normalize(h.Position-w.Centre))>minimum)return false;
            foreach(var m in s.Markets)
                if(m.World==w.Id&&m.Cell>=0&&Vector3D.Dot(direction,Vector3D.Normalize(m.Position-w.Centre))>minimum)return false;
            foreach(var a in s.Operations)
                if(a.Id!=exceptOperation&&a.World==w.Id&&Facility(a)&&Vector3D.Dot(direction,Direction(a,w,s.Turn))>minimum)return false;
            return true;
        }

        private static bool Buildable(GalaxyCampaignSave s,GalaxyWorld w,int owner,int cell)
        {
            if(w.Control[cell]!=owner||GalaxyFronts.Site(s,w.Id,cell)!=null||
                s.Operations.Exists(x=>x.World==w.Id&&x.Home==cell&&Facility(x)&&(!s.GroundRules||!x.Occupation)))return false;
            Vector3D location;
            return (s.GroundRules?TryFacilityDirection(s,w,cell,out location):FacilityLocationAllowed(s,w,w.Centre+TerritorialControl.Centre(cell)*w.Radius))&&GalaxyFronts.Supplied(s,owner,w,cell);
        }

        internal static bool TryFacilityDirection(GalaxyCampaignSave s,GalaxyWorld w,int cell,out Vector3D chosen)
        {
            var root=TerritorialControl.Centre(cell);
            chosen=root;
            for(int trial=0;trial<SurfaceSiteSurvey.Count;trial++)
            {
                var d=SurfaceSiteSurvey.Direction(root,trial,w.Radius);
                if(TerritorialControl.Region(d)==cell&&FacilityLocationAllowed(s,w,w.Centre+d*w.Radius))
                {chosen=d;return true;}
            }
            return false;
        }

        private static List<GalaxyHeadquarters> LocalBases(GalaxyCampaignSave s,GalaxyWorld w)
        {
            var result=new List<GalaxyHeadquarters>();
            var seen=new HashSet<int>();
            foreach(var h in s.Sites)if(h.World==w.Id){result.Add(h);seen.Add(h.Owner);}
            if(s.GroundRules)for(int cell=0;cell<w.Control.Length;cell++)
            {
                int owner=w.Control[cell];if(owner<0||seen.Contains(owner)||!GalaxyGroundControl.Building(s,w,cell,owner,true))continue;
                result.Add(new GalaxyHeadquarters{World=w.Id,Owner=owner,Cell=cell,Position=w.Centre+TerritorialControl.Centre(cell)*w.Radius});
                seen.Add(owner);
            }
            return result;
        }

        private static long UnitUpkeep(int kind)
        {
            return kind==Troops?3000:kind==Escort?GalaxyEscort.Upkeep:kind==LightAttack?GalaxyAirPatrol.Upkeep:kind==HeavyAssault?GalaxyAirPatrol.HeavyUpkeep:kind==SiegeBomber?GalaxyAirPatrol.BomberUpkeep:kind==OrbitalEscort?GalaxyOrbitalGuard.Upkeep:kind==FleetTender?GalaxyOrbitalGuard.TenderUpkeep:kind==RecoveryCraft?GalaxyRecovery.Upkeep:kind==Interceptor?GalaxyInterceptor.Upkeep:2000;
        }

        private static GalaxyHeadquarters HomeFor(GalaxyCampaignSave s,GalaxyWorld w,GalaxyHeadquarters initial,int kind)
        {
            GalaxyHeadquarters best=initial;int count=int.MaxValue;
            foreach(var h in s.Sites)
            {
                if(h.World!=w.Id||h.Owner!=initial.Owner)continue;
                int at=0;
                foreach(var unit in s.Operations)if(unit.World==w.Id&&unit.Owner==h.Owner&&unit.Home==h.Cell&&unit.Kind==kind)at++;
                if(at<count||at==count&&h.Primary){best=h;count=at;}
            }
            return best;
        }

        private static bool Recruit(GalaxyCampaignSave s,GalaxyWorld w,GalaxyHeadquarters h,int kind,
            ref long projectedUpkeep,long upkeepBudget,bool spare=false)
        {
            long recurring=UnitUpkeep(kind);
            if(projectedUpkeep+recurring>upkeepBudget)return false;
            var recipe=GalaxyProduction.Find(kind);
            var site=GalaxyProduction.BestSite(s,w,h.Owner,recipe);
            if(spare&&kind==Troops&&site==null)return false;
            var home=HomeFor(s,w,h,kind);
            int sector=site==null?home.Cell:site.Home;
            var position=site==null?home.Position:w.Centre+Direction(site,w,s.Turn)*w.Radius;
            var kit=spare&&kind==Troops?GalaxyFacilityBalance.ComponentSource(s,w,h.Owner,sector,1):null;
            if(spare&&kind==Troops&&kit==null)return false;
            GalaxyOperation commissioned;
            if(GalaxyProduction.Queue(s,w,h.Owner,sector,site,recipe,false,position,out commissioned)!=null)return false;
            if(kit!=null)kit.Stock--;
            projectedUpkeep+=recurring;
            return true;
        }
        private static bool RecruitGarrison(GalaxyCampaignSave s,GalaxyWorld w,int owner,ref long upkeep,long budget)
        {
            if(upkeep+2000>budget)return false;
            GalaxyOperation site=null;int rank=-1;
            foreach(var x in s.Operations)
            {
                if(x.Owner!=owner||x.World!=w.Id||x.Kind!=(int)InstallationKind.Barracks||
                    !GalaxyProduction.Active(s,w,x)||
                    GalaxyProduction.Jobs(s,x.Id,x.World,owner,x.Home)>=2*GalaxyProduction.Slots(InstallationKind.Barracks,GalaxyFacilityBalance.Level(x))||
                    s.Operations.Exists(y=>y.Owner==owner&&y.World==w.Id&&y.Home==x.Home&&Garrison(y)&&y.Strength>0))continue;
                int threats=0;
                foreach(int n in GalaxyCampaignRules.Neighbours(x.Home))
                    if(n>=0&&w.Control[n]>=0&&s.Diplomacy[owner*s.Factions.Count+w.Control[n]]<0)threats++;
                if(threats==0)continue;
                if(site==null||threats>rank||threats==rank&&x.Id<site.Id){site=x;rank=threats;}
            }
            if(site==null)return false;
            GalaxyOperation unit;
            var at=w.Centre+Direction(site,w,s.Turn)*w.Radius;
            if(GalaxyProduction.Queue(s,w,owner,site.Home,site,GalaxyProduction.Find("GARRISON"),false,at,out unit)!=null)return false;
            upkeep+=2000;return true;
        }

        internal static bool HasHostileBorder(GalaxyCampaignSave s,GalaxyWorld w,int owner,int cell)
        {
            foreach(int near in GalaxyCampaignRules.Neighbours(cell))
                if(near>=0&&w.Control[near]>=0&&s.Diplomacy[owner*s.Factions.Count+w.Control[near]]<0)return true;
            return false;
        }
        internal static int Target(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation a)
        {
            int best=-1;long rank=long.MinValue;
            for(int i=0;i<w.Control.Length;i++)
            {
                int owner=w.Control[i];
                if(i==a.Home||i==a.Target)continue;
                if(s.Operations.Exists(x=>x.Id!=a.Id&&x.World==a.World&&x.Owner==a.Owner&&x.Kind==a.Kind&&x.Target==i&&!x.Returning))continue;
                double travel=ForecastFrontier.Distance(TerritorialControl.Centre(a.Home),TerritorialControl.Centre(i),w.Radius);
                if(travel>(a.Kind==Scout?GalaxyScout.Range(a):Math.Min(w.Radius*1.65,110000)))continue;
                if(a.Kind==Prospector&&(owner!=a.Owner||GalaxyFacilityBalance.Exhausted(w,i)||SurveyDeferred(w,i,s.Turn)||!Buildable(s,w,a.Owner,i)))continue;
                if(a.Kind==Scout&&owner!=a.Owner&&owner>=0&&s.Diplomacy[a.Owner*s.Factions.Count+owner]<0&&!Operational(s,w,a.Owner,InstallationKind.IntelligenceCenter))continue;
                if(a.Kind==Troops&&(owner!=a.Owner||!HasHostileBorder(s,w,owner,i)))continue;
                                long r=GalaxyCampaignRules.RandomKey(s.Seed,w.Id,i,a.Id+s.Turn*73L);
                if(a.Kind==Scout)
                {
                    var sight=GalaxyScout.Latest(s,w.Id,a.Owner,i);
                    if(sight!=null&&sight.Expires>=s.Turn)continue;
                    bool frontier=false;
                    foreach(int edge in GalaxyCampaignRules.Neighbours(i))
                        if(edge>=0&&w.Control[edge]==a.Owner){frontier=true;break;}
                    r=(frontier?40:0)+(owner>=0&&owner!=a.Owner?20:0)+(sight==null?14:7)
                        -(long)(travel/2500)+r%13;
                }
                if(best<0||r>rank){best=i;rank=r;}
            }
            return best;
        }
        private static void Leg(GalaxyOperation a,GalaxyWorld w,int turn,bool returning)
        {
            var destination=a.ResponseDirection.LengthSquared()>.5?a.ResponseDirection:TerritorialControl.Centre(a.Target);
            double length=ForecastFrontier.Distance(a.MobileHome.LengthSquared()>.5?a.MobileHome:TerritorialControl.Centre(a.Home),destination,w.Radius);
            a.Returning=returning;a.Depart=turn;
            a.Arrival=turn+Math.Max(1,(int)Math.Ceiling(length/19000));
        }
        private static void UpdateUnit(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation a)
        {
            if(a.Kind==Troops&&(a.Strength<=0||FixedDetachment(a)))return;
            if(a.ResponseSite!=0)
            {
                var guarded=s.Operations.Find(x=>x.Id==a.ResponseSite&&x.Owner==a.Owner&&x.World==a.World);
                if(guarded!=null&&guarded.Distress)return;
                a.ResponseSite=0;
                if(a.Target>=0){Leg(a,w,s.Turn,true);return;}
                a.ResponseDirection=Vector3D.Zero;
            }
            if(a.Target<0)
            {
                if(a.Completed>0&&s.Turn<a.Completed+(a.Kind==Prospector?20:3))return;
                int next=Target(s,w,a);
                if(next>=0){a.Target=next;Leg(a,w,s.Turn,false);}
                return;
            }
            if(s.Turn<a.Arrival)return;
            if(a.Returning){a.Target=-1;a.Returning=false;a.ResponseDirection=Vector3D.Zero;return;}
            if(a.Kind==Troops&&s.Turn==a.Arrival&&w.Control[a.Target]==a.Owner)return;
            a.Completed=s.Turn;

            if(a.Kind==Prospector&&w.Control[a.Target]==a.Owner&&Buildable(s,w,a.Owner,a.Target))
            {
                var definition=AssetCatalogue.Get(InstallationKind.Mine);
                int active=s.Operations.FindAll(x=>x.Owner==a.Owner&&x.World==a.World&&Facility(x)&&!x.Occupation).Count;
                int held=0;foreach(int owner in w.Control)if(owner==a.Owner)held++;
                if(active<FacilityCapacity(w,held)&&!GalaxyFacilityBalance.Exhausted(w,a.Target)&&!SurveyDeferred(w,a.Target,s.Turn))
                    Order(s,w,a.Owner,a.Target,(int)definition.Kind,definition.Cost,definition.Hours);
            }
            Leg(a,w,s.Turn,true);
        }
        internal static void Advance(GalaxyCampaignSave s,Func<long,bool> liveScout=null,Action<string> audit=null)
        {
            for(int i=s.Operations.Count-1;i>=0;i--)
            {
                var a=s.Operations[i];if(GalaxyExpeditions.HoldsCargo(s,a.Id))continue;var w=GalaxyCampaignRules.Find(s,a.World);
                if(w==null||s.Factions[a.Owner].Defeated||w.Control[a.Home]!=a.Owner&&!GalaxyExpeditions.AwaitingFoundation(s,a.Id))s.Operations.RemoveAt(i);
            }
            GalaxyFacilityBalance.Advance(s);
            GalaxyProduction.Advance(s);
            int existing=s.Operations.Count;
            for(int i=0;i<existing;i++)
            {
                var a=s.Operations[i];if(Facility(a)||a.Ready>s.Turn||GalaxyExpeditions.HoldsCargo(s,a.Id))continue;
                var w=GalaxyCampaignRules.Find(s,a.World);
                long upkeep=Garrison(a)?2000:Engineers(a)?2500:HeavyInfantry(a)?5500:GalaxySpecialOperations.Is(a)?GalaxySpecialOperations.CostOf(a):UnitUpkeep(a.Kind);
                if(GalaxyOrbitalGuard.OrbitalCraft(a)||GalaxyRecovery.Is(a))
                {
                    if(CanPay(s.Factions[a.Owner],upkeep))s.Factions[a.Owner].Credits-=upkeep;
                    continue;
                }
                if(GalaxyInterceptor.Is(a))
                {
                    bool funded=CanPay(s.Factions[a.Owner],upkeep);
                    if(funded)s.Factions[a.Owner].Credits-=upkeep;
                    GalaxyInterceptor.Advance(s,w,a,funded);continue;
                }
                if(GalaxyAirPatrol.Is(a))
                {
                    bool funded=CanPay(s.Factions[a.Owner],upkeep);
                    if(funded)s.Factions[a.Owner].Credits-=upkeep;
                    GalaxyAirPatrol.Advance(s,w,a,funded);continue;
                }
                if(GalaxyEscort.Is(a))
                {
                    bool funded=CanPay(s.Factions[a.Owner],upkeep);
                    if(funded)s.Factions[a.Owner].Credits-=upkeep;
                    GalaxyEscort.Advance(s,w,a,funded);continue;
                }
                if(a.Kind==Scout){AdvanceScout(s,w,a,liveScout!=null&&liveScout(a.Id));if(!s.Operations.Contains(a)){i--;existing--;}continue;}
                if(!CanPay(s.Factions[a.Owner],upkeep))
                {
                    if(a.Target>=0&&s.Turn>=a.Arrival){if(a.Returning)a.Target=-1;else Leg(a,w,s.Turn,true);}
                    continue;
                }
                s.Factions[a.Owner].Credits-=upkeep;
                if(GalaxySpecialOperations.Is(a))GalaxySpecialOperations.Advance(s,w,a);
                else UpdateUnit(s,w,a);
            }
            Plan(s,false,audit);
        }

        private static void AdvanceScout(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation a,bool physical)
        {
            var f=s.Factions[a.Owner];int phase=GalaxyScout.Phase(a);
            bool funded=phase==GalaxyScout.Ready&&f.Player||GalaxyScout.Fund(f,a,GalaxyScout.Upkeep);
            if(!funded&&(phase==GalaxyScout.Outbound||phase==GalaxyScout.Observe))
            {GalaxyScout.Recall(a,w,s.Turn,GalaxyScout.Direction(a,w,s.Turn),"Insufficient funds");return;}
            else if(!funded&&phase==GalaxyScout.Ready)return;
            if(phase==GalaxyScout.Ready)
            {
                if(f.Player)return;
                int next=Target(s,w,a);
                if(next>=0)GalaxyScout.Dispatch(a,w,s.Turn,next,TerritorialControl.Centre(next));
                return;
            }
            // Player sorties are advanced by physical flight or the scout archive,
            // not by the hourly campaign clock.
            if(f.Player||physical||s.Turn<a.Arrival)return;
            if(phase==GalaxyScout.Outbound){a.ScoutPhase=GalaxyScout.Observe;a.Arrival=s.Turn+1;return;}
            if(phase==GalaxyScout.Observe)
            {
                int defender=w.Control[a.Target];
                bool hostile=defender>=0&&defender!=a.Owner&&s.Diplomacy[a.Owner*s.Factions.Count+defender]<0;
                if(hostile&&(GalaxyCampaignRules.RandomKey(s.Seed,w.Id,a.Id,a.Depart)%100)<12-GalaxyEscort.InterceptionReduction(s,w,a)+
                    (GalaxyInterceptor.OnStation(s,w,defender,a.Target)?9:0))
                {s.Operations.Remove(a);return;}
                GalaxyScout.Report(s,w,a,w.Centre+GalaxyScout.Objective(a)*w.Radius,false,null);return;
            }
            if(phase==GalaxyScout.Return){if(!f.Player)GalaxyScout.ServiceAtHome(a,s.Turn);return;}
            if(phase==GalaxyScout.Service&&!f.Player&&GalaxyScout.Fund(f,a,GalaxyScout.ServiceCost))
            {a.ScoutPhase=GalaxyScout.Ready;a.ScoutCondition=null;}
        }

        private const int CustomStarterScoutAirframe=5;

        internal static GalaxyOperation PlayerScout(GalaxyCampaignSave s,GalaxyWorld w,int owner,
            GalaxyHeadquarters home,Vector3D pad,out string fault,bool debugFreeShip=false)
        {
            fault=null;
            if(s.Operations.Exists(x=>x.Owner==owner&&x.World==w.Id&&x.Kind==Scout))
            {fault="You already have a scout on this world.";return null;}
            var f=s.Factions[owner];
            if(!f.Player||f.Defeated){fault="An active player faction is required.";return null;}
                        bool hasScout=s.Operations.Exists(x=>x.Owner==owner&&x.Kind==Scout);
            // Recover at most one pre-revision starter lost before delivering
            // any intel. Existing aircraft and wrecks are never replaced in place.
            bool legacyLoss=f.StarterScoutIssued&&f.StarterScoutAirframe<CustomStarterScoutAirframe&&!s.Recon.Exists(x=>x.Owner==owner);
            bool starter=(!f.StarterScoutIssued||legacyLoss)&&!hasScout;
            if(!starter)
            {
                GalaxyOperation ordered;
                fault=GalaxyProduction.Queue(s,w,owner,home.Cell,null,GalaxyProduction.Find(Scout),true,pad,out ordered,debugFreeShip);
                if(fault!=null)return null;
                ordered.ScoutPad=pad;
                f.StarterScoutIssued=true;f.StarterScoutAirframe=CustomStarterScoutAirframe;
                return ordered;
            }
            // One non-transferable airframe requisition at the player's first HQ,
            // not a treasury grant. All additional airframes are fully paid.
            f.StarterScoutIssued=true;f.StarterScoutAirframe=CustomStarterScoutAirframe;
            var a=new GalaxyOperation{Id=s.NextOperation++,Owner=owner,World=w.Id,Home=home.Cell,Kind=Scout,
                Ready=s.Turn,Paid=GalaxyScout.Purchase,ScoutAllowance=GalaxyScout.StarterAllowance,
                ScoutHome=pad-w.Centre,ScoutPad=pad};
            s.Operations.Add(a);return a;
        }

        internal static void Initialize(GalaxyCampaignSave s)
        {
            if(s.OperationsInitialized||s.Winner>=0||!s.PlayEnabled)return;
            Plan(s,true);s.OperationsInitialized=true;
        }

        private static void Plan(GalaxyCampaignSave s,bool opening,Action<string> audit=null)
        {
            foreach(var w in s.Worlds)
            {
                var planned=new HashSet<int>();
                foreach(var hq in LocalBases(s,w))
                {
                    if(hq.World!=w.Id||!planned.Add(hq.Owner))continue;
                    var f=s.Factions[hq.Owner];
                    if(f.Player||f.Defeated||!opening&&(hq.Owner+s.Turn)%3!=0)continue;
                    int held=0;foreach(int owner in w.Control)if(owner==hq.Owner)held++;
                    int localHqs=0,command=0;
                    foreach(var h in s.Sites)if(h.World==w.Id&&h.Owner==hq.Owner){localHqs++;command+=Math.Max(0,h.Level-1);}
                    int localBases=Math.Max(localHqs,1);
                    double area=OwnedAreaKm2(w,held);
                    int facilityCount=0,scouts=0,prospectors=0,patrols=0,garrisons=0,engineers=0,heavies=0,escorts=0,sabres=0,assault=0,bombers=0,orbitals=0,tenders=0,recovery=0,interceptors=0,detachments=0,signals=0,workingMines=0,localUpkeep=0;
                    var facilities=new int[AssetCatalogue.Entries.Length];
                    var active=new int[facilities.Length];
                    foreach(var a in s.Operations)
                    {
                        if(a.Owner!=hq.Owner||a.World!=w.Id)continue;
                        if(a.Kind==Scout){scouts++;continue;}
                        if(a.Kind==Prospector){prospectors++;continue;}
                        if(a.Kind==Escort){escorts++;continue;}
                        if(a.Kind==LightAttack){sabres++;continue;}
                        if(a.Kind==HeavyAssault){assault++;continue;}
                        if(a.Kind==SiegeBomber){bombers++;continue;}
                        if(a.Kind==OrbitalEscort){orbitals++;continue;}
                        if(a.Kind==FleetTender){tenders++;continue;}
                        if(a.Kind==RecoveryCraft){recovery++;continue;}
                        if(a.Kind==Interceptor){interceptors++;continue;}
                        if(a.Kind==Troops){if(a.Strength>0){patrols++;if(Garrison(a))garrisons++;else if(Engineers(a))engineers++;else if(HeavyInfantry(a))heavies++;else if(GalaxySpecialOperations.Is(a)){detachments++;if(GalaxySpecialOperations.Signals(a))signals++;}}continue;}
                        if(!a.Occupation)facilityCount++;facilities[a.Kind]++;
                        if(GalaxyFacilityBalance.Active(s,w,a))
                        {
                            if(!a.Occupation)active[a.Kind]+=GalaxyFacilityBalance.Level(a);
                            localUpkeep+=(int)GalaxyFacilityBalance.Upkeep(a);
                        }
                        if(a.Kind==(int)InstallationKind.Mine&&!a.Disabled&&(a.Stock>0||a.StoredOre>0))workingMines++;
                    }
                    int barracks=active[(int)InstallationKind.Barracks];
                    long mobileUpkeep=(scouts+prospectors)*UnitUpkeep(Scout)+(patrols-garrisons-engineers-heavies-detachments)*UnitUpkeep(Troops)+garrisons*2000L+engineers*2500L+heavies*5500L+escorts*GalaxyEscort.Upkeep+sabres*GalaxyAirPatrol.Upkeep+assault*GalaxyAirPatrol.HeavyUpkeep+bombers*GalaxyAirPatrol.BomberUpkeep+orbitals*GalaxyOrbitalGuard.Upkeep+tenders*GalaxyOrbitalGuard.TenderUpkeep+recovery*GalaxyRecovery.Upkeep+interceptors*GalaxyInterceptor.Upkeep+(detachments-signals)*GalaxySpecialOperations.Upkeep+signals*GalaxySpecialOperations.SignalsUpkeep;
                    // Cover recurring mobilization from local land and commercial income, not a huge starting treasury.
                    long procurementIncome=TreasuryIncome(held,localHqs)+
                        GalaxyFacilityBalance.LastSales(s,w,hq.Owner);
                    // Existing expenditure is grandfathered when a faction loses area. No asset disappears solely because its cap falls.
                    long mobileBudget=Math.Max(procurementIncome/3,procurementIncome*4/5-localUpkeep);
                    var priorities=GalaxyFactionPriorities.Assess(s,w,hq.Owner,hq.Cell,held,workingMines,
                        facilities[(int)InstallationKind.Refinery],active[(int)InstallationKind.Refinery],mobileBudget,mobileUpkeep);
                    if(!opening&&facilityCount<FacilityCapacity(w,held))
                    {
                        bool defend=priorities.FacilityWeight(InstallationKind.FrontierFort)>priorities.FacilityWeight(InstallationKind.Refinery);
                        if(defend&&facilities[(int)InstallationKind.FrontierFort]==0&&PlanFacility(s,w,hq,InstallationKind.FrontierFort))
                        {if(audit!=null)audit("GALAXY PRODUCTION "+f.Tag+" frontier fort: "+priorities.Reason);continue;}
                        if(priorities.RefineryRecovery&&PlanFacility(s,w,hq,InstallationKind.Refinery))
                        {if(audit!=null)audit("GALAXY PRODUCTION "+f.Tag+" refinery: "+priorities.Reason);continue;}
                    }
                    if(scouts==0&&Recruit(s,w,hq,Scout,ref mobileUpkeep,mobileBudget)&&!opening)continue;
                    if(prospectors==0&&held>=2&&Recruit(s,w,hq,Prospector,ref mobileUpkeep,mobileBudget)&&!opening)continue;
                    if(patrols==0&&held>=2&&Recruit(s,w,hq,Troops,ref mobileUpkeep,mobileBudget)&&!opening)continue;

                    int capsScout=UnitCapacity(Scout,area,localBases,active[(int)InstallationKind.IntelligenceCenter]+active[(int)InstallationKind.Relay]);
                    int capsProspector=UnitCapacity(Prospector,area,localBases,Math.Min(2,workingMines/2));
                    int capsPatrol=UnitCapacity(Troops,area,localBases,barracks+command+active[(int)InstallationKind.MilitaryBase]);
                    if(!opening&&f.Profile==2&&engineers==0&&patrols<capsPatrol&&facilityCount>=3&&mobileUpkeep+2500<=mobileBudget)
                    {
                        var special=GalaxyProduction.Find("ENGINEERS");
                        var site=GalaxyProduction.BestSite(s,w,hq.Owner,special);
                        GalaxyOperation crew;
                        if(site!=null&&GalaxyProduction.Queue(s,w,hq.Owner,site.Home,site,special,false,
                            w.Centre+Direction(site,w,s.Turn)*w.Radius,out crew)==null)
                        {if(audit!=null)audit("GALAXY PRODUCTION "+f.Tag+" engineer crew: improve industrial upgrade speed");continue;}
                    }
                    if(!opening&&w.AtmosphericWings&&f.Profile==4&&priorities.HostileBorders>0&&
                        PlayerUnitRoom(s,w,hq.Owner,Interceptor)&&Recruit(s,w,hq,Interceptor,ref mobileUpkeep,mobileBudget))continue;
                    if(!opening&&w.AtmosphericWings&&scouts>escorts&&priorities.HostileBorders>0&&
                        PlayerUnitRoom(s,w,hq.Owner,Escort)&&Recruit(s,w,hq,Escort,ref mobileUpkeep,mobileBudget))continue;
                    if(!opening&&w.AtmosphericWings&&f.Power>=2&&
                        s.Sieges.Exists(z=>z.World==w.Id&&z.Attacker==hq.Owner&&
                            GalaxyGroundControl.Building(s,w,z.Cell,z.Defender,true))&&
                        PlayerUnitRoom(s,w,hq.Owner,SiegeBomber)&&Recruit(s,w,hq,SiegeBomber,ref mobileUpkeep,mobileBudget))continue;
                    if(!opening&&w.AtmosphericWings&&priorities.UnderAttack&&f.Power>=2&&
                        PlayerUnitRoom(s,w,hq.Owner,HeavyAssault)&&Recruit(s,w,hq,HeavyAssault,ref mobileUpkeep,mobileBudget))continue;
                    if(!opening&&w.AtmosphericWings&&priorities.UnderAttack&&PlayerUnitRoom(s,w,hq.Owner,LightAttack)&&
                        Recruit(s,w,hq,LightAttack,ref mobileUpkeep,mobileBudget))continue;
                    if(!opening&&f.Profile==5&&detachments==0&&patrols<capsPatrol&&priorities.HostileBorders>0&&
                        mobileUpkeep+GalaxySpecialOperations.Upkeep<=mobileBudget)
                    {
                        var special=GalaxyProduction.Find("INFIL");
                        var site=mobileUpkeep+GalaxySpecialOperations.SignalsUpkeep<=mobileBudget?GalaxyProduction.BestSite(s,w,hq.Owner,special):null;
                        if(site==null){special=GalaxyProduction.Find("SPECOPS");site=GalaxyProduction.BestSite(s,w,hq.Owner,special);}
                        GalaxyOperation crew;
                        if(site!=null&&GalaxyProduction.Queue(s,w,hq.Owner,site.Home,site,special,false,
                            w.Centre+Direction(site,w,s.Turn)*w.Radius,out crew)==null)
                        {if(audit!=null)audit("GALAXY PRODUCTION "+f.Tag+" special ops detachment: hostile frontier intelligence");continue;}
                    }
                    if(!opening&&f.Profile==4&&heavies==0&&patrols<capsPatrol&&priorities.UnderAttack&&
                        mobileUpkeep+5500<=mobileBudget)
                    {
                        var heavy=GalaxyProduction.Find("HEAVYINF");
                        var site=GalaxyProduction.BestSite(s,w,hq.Owner,heavy);
                        GalaxyOperation crew;
                        if(site!=null&&HasHostileBorder(s,w,hq.Owner,site.Home)&&
                            GalaxyProduction.Queue(s,w,hq.Owner,site.Home,site,heavy,false,
                                w.Centre+Direction(site,w,s.Turn)*w.Radius,out crew)==null)
                        {if(audit!=null)audit("GALAXY PRODUCTION "+f.Tag+" Bastion infantry: threatened home sector");continue;}
                    }
                    // Rotate which role expands first. Facility turns retain their own planning slot.
                    int expansionSlot=(s.Turn/3+hq.Owner)%4;
                    if(!opening&&expansionSlot!=3)
                    {
                        int borders=priorities.HostileBorders;
                        int[] roles={Scout,Prospector,Troops};
                        int[] weights={
                            scouts>=capsScout?0:12+(f.Profile==5?23:0)+(borders>0?7:0),
                            held<2||prospectors>=capsProspector?0:8+(f.Profile==2?22:f.Profile==3?12:0)+(workingMines==0?10:0),
                            held<2||patrols>=capsPatrol?0:8+Math.Min(26,borders*5)+(f.Profile==4?16:f.Profile==1?9:0)
                        };
                        for(int i=0;i<weights.Length;i++)
                            if(weights[i]>0)weights[i]=Math.Max(1,weights[i]+priorities.RecruitWeight(roles[i]));
                        for(int attempt=0;attempt<roles.Length;attempt++)
                        {
                            int total=weights[0]+weights[1]+weights[2];
                            if(total<=0)break;
                            int draw=(int)(GalaxyCampaignRules.RandomKey(s.Seed,w.Id,hq.Owner,s.Turn*37L+attempt+9181)%(uint)total);
                            int pick=0;
                            while(pick<2&&draw>=weights[pick]){draw-=weights[pick];pick++;}
                            weights[pick]=0;
                            if(roles[pick]==Troops&&f.Profile==4&&borders>0&&
                                RecruitGarrison(s,w,hq.Owner,ref mobileUpkeep,mobileBudget))goto Planned;
                            if(Recruit(s,w,hq,roles[pick],ref mobileUpkeep,mobileBudget,true))goto Planned;
                        }
                    }
                    if(facilityCount<FacilityCapacity(w,held))
                    {
                        if(!opening&&s.NpcExpeditionsEnabled&&s.Turn>=8&&localHqs>0&&held>=(f.Profile==1?5:8)&&
                            !priorities.UnderAttack&&facilities[(int)InstallationKind.OrbitalPort]==0&&
                            !s.Operations.Exists(x=>x.Owner==hq.Owner&&x.Kind==(int)InstallationKind.OrbitalPort)&&
                            CanPay(f,AssetCatalogue.Get(InstallationKind.OrbitalPort).Cost+480000)&&
                            PlanFacility(s,w,hq,InstallationKind.OrbitalPort))
                        {if(audit!=null)audit("GALAXY PRODUCTION "+f.Tag+" launch complex: supplied holdings and expedition reserve");continue;}
                        int assignedDepots=facilities[(int)InstallationKind.LogisticsDepot],
                            assignedBarracks=facilities[(int)InstallationKind.Barracks],assignedRefineries=facilities[(int)InstallationKind.Refinery];
                        // Prioritize completing a mine-to-market supply chain, then widen support to match local size.
                        if(workingMines>assignedRefineries&&PlanFacility(s,w,hq,InstallationKind.Refinery))continue;
                        if(assignedRefineries>0&&workingMines>0&&facilities[(int)InstallationKind.IndustrialComplex]==0&&held>=4
                            &&PlanFacility(s,w,hq,InstallationKind.IndustrialComplex))continue;
                        if(assignedBarracks==0&&patrols>0&&HasHostileBorder(s,w,hq.Owner,hq.Cell)&&
                            PlanFacility(s,w,hq,InstallationKind.Barracks))continue;
                        if(facilityCount>=Math.Max(0,FacilityCapacity(w,held)-Math.Max(0,3-workingMines-assignedRefineries-facilities[(int)InstallationKind.IndustrialComplex])))goto Planned;
                        if(assignedBarracks<1+(int)(area/3600)&&PlanFacility(s,w,hq,InstallationKind.Barracks))continue;
                        if(held>=5&&workingMines>0&&assignedRefineries>0&&assignedDepots<1+workingMines/4&&PlanFacility(s,w,hq,InstallationKind.LogisticsDepot))continue;
                        InstallationKind doctrine=f.Profile==5?InstallationKind.IntelligenceCenter:
                            f.Profile==4?InstallationKind.FrontierFort:InstallationKind.IndustrialComplex;
                        int limit=doctrine==InstallationKind.FrontierFort?1+(int)(area/2400):1;
                        if(doctrine!=InstallationKind.IndustrialComplex&&facilities[(int)doctrine]<limit&&PlanFacility(s,w,hq,doctrine))continue;
                        if(f.Profile==2&&held>=7&&f.IndustryResearch<3&&facilities[(int)InstallationKind.IndustrialComplex]>0&&facilities[(int)InstallationKind.ScienceCenter]==0&&PlanFacility(s,w,hq,InstallationKind.ScienceCenter))continue;
                        if(f.Profile==5&&held>=6&&scouts>=2&&facilities[(int)InstallationKind.Relay]==0&&PlanFacility(s,w,hq,InstallationKind.Relay))continue;
                        if(w.AtmosphericWings&&held>=5&&(f.Profile==1||f.Profile==4)&&priorities.HostileBorders>0&&
                            facilities[(int)InstallationKind.VehicleFactory]==0&&PlanFacility(s,w,hq,InstallationKind.VehicleFactory))continue;
                        if(held>=5&&f.Profile==5&&priorities.HostileBorders>0&&facilities[(int)InstallationKind.SpecialOperations]==0&&
                            PlanFacility(s,w,hq,InstallationKind.SpecialOperations))continue;
                        if(w.AtmosphericWings&&scouts>=1&&held>=5&&(f.Profile==4||f.Profile==5)&&
                            facilities[(int)InstallationKind.DroneFactory]==0&&priorities.HostileBorders>0&&
                            PlanFacility(s,w,hq,InstallationKind.DroneFactory))continue;
                        if(patrols>=2&&facilities[(int)InstallationKind.MilitaryBase]==0&&PlanFacility(s,w,hq,InstallationKind.MilitaryBase))continue;
                        if(f.Profile==3&&held>=5&&assignedRefineries>0&&facilities[(int)InstallationKind.TradingStation]==0&&PlanFacility(s,w,hq,InstallationKind.TradingStation))continue;
                    }
                    if(!opening&&f.Credits>Reserve(f)+450000&&expansionSlot==3)
                    {
                        var droneLine=s.Operations.Find(x=>x.World==w.Id&&x.Owner==hq.Owner&&x.Kind==(int)InstallationKind.DroneFactory&&
                            GalaxyFacilityBalance.Level(x)==1&&GalaxyFacilityBalance.Active(s,w,x));
                        if(droneLine!=null&&w.AtmosphericWings&&priorities.HostileBorders>0&&GalaxyFacilityBalance.TryUpgrade(s,w,droneLine))continue;
                        var vehicleLine=s.Operations.Find(x=>x.World==w.Id&&x.Owner==hq.Owner&&x.Kind==(int)InstallationKind.VehicleFactory&&
                            GalaxyFacilityBalance.Level(x)<3&&GalaxyFacilityBalance.Active(s,w,x));
                        if(vehicleLine!=null&&f.Power>=2&&w.AtmosphericWings&&priorities.HostileBorders>0&&
                            GalaxyFacilityBalance.TryUpgrade(s,w,vehicleLine))continue;
                        if(!GalaxyFacilityBalance.TryAiUpgrade(s,w,hq.Owner)&&patrols>=2)
                            GalaxyFacilityBalance.TryHeadquartersUpgrade(s,w,hq);
                    }
                    Planned:;
                }
            }
        }

        private static bool SurveyDeferred(GalaxyWorld w,int cell,int turn)
        {return w.MineSurveyRetry!=null&&w.MineSurveyRetry[cell]>turn;}

        internal static string PlayerBuild(GalaxyCampaignSave s,GalaxyWorld w,int owner,int cell,InstallationKind kind,bool colonyLaunchAvailable=false)
        {
            if(!GalaxyFacilityBalance.Managed(kind)||kind==InstallationKind.FrontierFort)return "That type is not available for player construction. Upgrade a claim outpost to build a Fort.";
            if((kind==InstallationKind.DroneFactory||kind==InstallationKind.VehicleFactory||kind==InstallationKind.Airfield||kind==InstallationKind.RepairYard)&&!w.AtmosphericWings)
                return "This production site needs an atmospheric world for its recruitable air wing. No credits charged.";
            if(GalaxyProduction.Producer(kind)&&!GalaxyProduction.OperationalRecipe(kind)&&
                !(kind==InstallationKind.OrbitalPort&&colonyLaunchAvailable))
                return "No production-ready units are installed for this facility. No credits charged.";
            if(w.Control[cell]!=owner||!Buildable(s,w,owner,cell))return "Build in a supplied sector you own with a free, spaced facility site.";
            int held=0;foreach(int i in w.Control)if(i==owner)held++;
            if(s.Operations.FindAll(a=>a.World==w.Id&&a.Owner==owner&&Facility(a)&&!a.Occupation).Count>=FacilityCapacity(w,held))
                return "This territory has no room for more industrial or support sites.";
            if(kind==InstallationKind.Mine)return "New mine construction is paused: this build cannot verify native ore. No credits charged.";

            var def=AssetCatalogue.Get(kind);
            var site=Order(s,w,owner,cell,(int)kind,def.Cost,def.Hours,0,true);
            if(site==null)return "Construction needs "+def.Cost+" campaign credits above the protected reserve.";

            return null;
        }

        private static bool PlanFacility(GalaxyCampaignSave s,GalaxyWorld w,GalaxyHeadquarters hq,InstallationKind kind)
        {
            var def=AssetCatalogue.Get(kind);
            if(!CanPay(s.Factions[hq.Owner],def.Cost))return false;
            int pick=-1;double best=double.MaxValue;
            for(int i=0;i<w.Control.Length;i++)
            {
                if(!Buildable(s,w,hq.Owner,i)||kind==InstallationKind.FrontierFort&&!HasHostileBorder(s,w,hq.Owner,i))continue;
                double d=Vector3D.DistanceSquared(hq.Position,w.Centre+TerritorialControl.Centre(i)*w.Radius);
                if(kind==InstallationKind.Refinery||kind==InstallationKind.IndustrialComplex||kind==InstallationKind.TradingStation)
                {
                    var input=kind==InstallationKind.Refinery?InstallationKind.Mine:InstallationKind.Refinery;
                    int hops=GalaxyFacilityBalance.SourceDistance(s,w,hq.Owner,i,input);
                    if(hops<0)continue;
                    d+=hops*4*w.Radius*w.Radius;
                }
                if(d<best){best=d;pick=i;}
            }
            return pick>=0&&Order(s,w,hq.Owner,pick,(int)kind,def.Cost,def.Hours)!=null;
        }
    }
}
