using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // One recipe catalogue and one round-based queue for every production site.
    // Operation IDs also identify paid jobs; completion never creates a second record.
    internal static class GalaxyProduction
    {
        internal sealed class Recipe
        {
            internal readonly string Code,Name,Prefab;
            internal readonly int Kind,Level,Rounds;
            internal readonly long Cost;
            internal readonly bool Player;
            internal readonly InstallationKind[] Producers;
            internal Recipe(string code,string name,string prefab,int kind,int level,int rounds,long cost,bool player,params InstallationKind[] producers)
            {Code=code;Name=name;Prefab=prefab;Kind=kind;Level=level;Rounds=rounds;Cost=cost;Player=player;Producers=producers;}
            internal bool At(InstallationKind site){return Array.IndexOf(Producers,site)>=0;}
            internal int Voyage
            {get{return Code=="LANDER"?GalaxyExpeditions.Lander:Code=="DROPSHIP"?GalaxyExpeditions.Dropship:Code=="CARRIER"?GalaxyExpeditions.GridCarrier:0;}}
        }

        // Kind == 0 is a reserved role, not a recruitable unit. A future prefab
        // alone cannot enable it until movement, persistence and play are supported.
        private static readonly Recipe[] Catalogue={
            new Recipe("SCOUT","Crewed recon scout",GalaxyPhysicalAssets.CustomScoutPrefab,GalaxyOperations.Scout,1,1,75000,true,InstallationKind.Headquarters,InstallationKind.IntelligenceCenter,InstallationKind.Airfield),
            new Recipe("PROSPECTOR","Prospecting drone","DS_Miner_DrifterDrone",GalaxyOperations.Prospector,1,2,65000,false,InstallationKind.Headquarters,InstallationKind.IntelligenceCenter,InstallationKind.DroneFactory),
            new Recipe("LINE","Line infantry patrol","Salvage_Planetary_PatrolCraft",GalaxyOperations.Troops,1,1,72000,true,InstallationKind.Headquarters,InstallationKind.Barracks,InstallationKind.MilitaryBase),
            new Recipe("GARRISON","Garrison squad","CQ_GarrisonSquad",GalaxyOperations.Troops,1,1,55000,true,InstallationKind.Barracks),
            new Recipe("ENGINEERS","Combat engineers","CQ_CombatEngineerSquad",GalaxyOperations.Troops,2,2,90000,true,InstallationKind.Barracks),
            new Recipe("HEAVYINF","Bastion heavy infantry","CQ_HeavyInfantrySquad",GalaxyOperations.Troops,3,2,120000,true,InstallationKind.Barracks),
            new Recipe("SPECOPS","Special operations detachment","CQ_SpecialOperationsTransport",GalaxyOperations.Troops,1,2,165000,true,InstallationKind.SpecialOperations),
            new Recipe("INFIL","Mossveil signals detachment","CQ_InfiltrationTransport",GalaxyOperations.Troops,2,2,210000,true,InstallationKind.SpecialOperations),
            new Recipe("ATTACK","Sabre light attack craft","CQ_LightAttackCraft",GalaxyOperations.LightAttack,1,2,155000,true,InstallationKind.VehicleFactory,InstallationKind.Airfield),
            new Recipe("HEAVY","Mastodon assault craft","CQ_HeavyAssaultCraft",GalaxyOperations.HeavyAssault,3,3,290000,true,InstallationKind.VehicleFactory),
            new Recipe("RECOVERY","Mule recovery tug","CQ_RecoveryCraft",GalaxyOperations.RecoveryCraft,1,2,130000,true,InstallationKind.VehicleFactory,InstallationKind.RepairYard,InstallationKind.LogisticsDepot),
            new Recipe("INTERCEPTOR","Wasp interceptor","CQ_InterceptorDrone",GalaxyOperations.Interceptor,1,1,105000,true,InstallationKind.DroneFactory),
            new Recipe("ESCORT","Escort drone","CQ_EscortDrone",GalaxyOperations.Escort,2,2,125000,true,InstallationKind.DroneFactory),
            new Recipe("BOMBER","Hammer siege bomber","CQ_SiegeBomber",GalaxyOperations.SiegeBomber,3,3,260000,true,InstallationKind.VehicleFactory,InstallationKind.Airfield),
            new Recipe("ORBITAL","Kite orbital escort","CQ_OrbitalEscort",GalaxyOperations.OrbitalEscort,1,3,320000,true,InstallationKind.Shipyard),
            new Recipe("TENDER","Fleet tender","CQ_FleetTender",GalaxyOperations.FleetTender,2,3,420000,true,InstallationKind.Shipyard),
            new Recipe("LANDER","Colony lander","CQ_ColonyLander",0,1,3,260000,false,InstallationKind.OrbitalPort),
            new Recipe("DROPSHIP","Troop dropship","CQ_TroopDropship",0,1,2,180000,false,InstallationKind.OrbitalPort,InstallationKind.Airfield),
            new Recipe("CARRIER","Heavy grid carrier","CQ_HeavyGridCarrier",0,2,3,330000,false,InstallationKind.OrbitalPort,InstallationKind.Shipyard)
        };
        private static readonly Recipe[][] ByFacility=IndexRecipes();
        private static Recipe[][] IndexRecipes()
        {
            var index=new Recipe[(int)InstallationKind.OrbitalPort+1][];
            for(int i=0;i<index.Length;i++)
            {
                var entries=new List<Recipe>();
                foreach(var recipe in Catalogue)if(recipe.At((InstallationKind)i))entries.Add(recipe);
                index[i]=entries.ToArray();
            }
            return index;
        }
        private static readonly Recipe[] NoRecipes=new Recipe[0];
        internal static Recipe[] Options(InstallationKind kind)
        {
            int index=(int)kind;
            return index>=0&&index<ByFacility.Length?ByFacility[index]:NoRecipes;
        }
        internal static Recipe Find(string code)
        {
            foreach(var recipe in Catalogue)if(recipe.Code.Equals(code,StringComparison.OrdinalIgnoreCase))return recipe;
            return null;
        }
        internal static Recipe Find(int kind)
        {
            foreach(var recipe in Catalogue)if(recipe.Kind==kind)return recipe;
            return null;
        }
        internal static bool Producer(InstallationKind kind){return Options(kind).Length!=0;}
        internal static bool OperationalRecipe(InstallationKind kind)
        {
            foreach(var recipe in Options(kind))if(recipe.Kind<0)return true;
            return false;
        }
        private struct Lane : IEquatable<Lane>
        {
            internal long Site,World;
            internal int Owner,Home;
            public bool Equals(Lane other)
            {return Site==other.Site&&World==other.World&&Owner==other.Owner&&Home==other.Home;}
            public override bool Equals(object obj){return obj is Lane&&Equals((Lane)obj);}
            public override int GetHashCode()
            {
                unchecked{return ((((Site.GetHashCode()*397)^World.GetHashCode())*397)^Owner)*397^Home;}
            }
        }
        internal static int Slots(InstallationKind kind,int level)
        {
            if(kind==InstallationKind.Headquarters||!Producer(kind))return kind==InstallationKind.Headquarters?1:0;
            int extra=kind==InstallationKind.VehicleFactory||kind==InstallationKind.DroneFactory||kind==InstallationKind.Shipyard?1:0;
            return 1+extra+(Math.Max(1,Math.Min(5,level))-1)/2;
        }
        internal static bool Pending(GalaxyOperation a){return a.ProductionWork>0;}
        private static bool SameLine(GalaxyOperation a,long site,long world,int owner,int home)
        {return Pending(a)&&a.ProductionSite==site&&a.World==world&&a.Owner==owner&&a.Home==home;}
        internal static int Jobs(GalaxyCampaignSave s,long site,long world,int owner,int home)
        {
            int count=0;
            foreach(var x in s.Operations)if(SameLine(x,site,world,owner,home))count++;
            return count;
        }
        internal static string Roster(InstallationKind kind,int level,bool player)
        {
            var list=new List<string>();
            foreach(var r in Catalogue)if(r.At(kind))
                list.Add(r.Code+" "+r.Name+(r.Level>level?" (Tier "+r.Level+")":
                    r.Voyage!=0&&kind==InstallationKind.OrbitalPort?" ("+GalaxyExpeditions.Cost(r.Voyage)/1000+"k / select destination)":
                    r.Kind==0?" (unavailable: prefab/gameplay pending)":player&&!r.Player?" (NPC only)": " ("+r.Cost/1000+"k / "+r.Rounds+"h)"));
            return list.Count==0?"No unit production at this site.":string.Join("; ",list);
        }
        private static bool Supplied(GalaxyCampaignSave s,GalaxyWorld w,int owner,int cell)
        {return w!=null&&w.Control[cell]==owner&&GalaxyFronts.Supplied(s,owner,w,cell);}
        private static bool OwnsHeadquarters(GalaxyCampaignSave s,GalaxyWorld w,int owner,int cell)
        {
            var hq=w==null?null:GalaxyFronts.Site(s,w.Id,cell);
            return hq!=null&&hq.Owner==owner;
        }
        internal static bool Active(GalaxyCampaignSave s,GalaxyWorld w,GalaxyOperation site)
        {return site!=null&&w!=null&&!site.NativeProductionPowerOff&&GalaxyFacilityBalance.Active(s,w,site)&&Supplied(s,w,site.Owner,site.Home);}

        internal static GalaxyOperation BestSite(GalaxyCampaignSave s,GalaxyWorld w,int owner,Recipe recipe)
        {
            GalaxyOperation best=null;int load=int.MaxValue;
            foreach(var site in s.Operations)
            {
                if(site.World!=w.Id||site.Owner!=owner||!GalaxyOperations.Facility(site)||
                    !recipe.At((InstallationKind)site.Kind)||GalaxyFacilityBalance.Level(site)<recipe.Level||!Active(s,w,site))continue;
                int count=Jobs(s,site.Id,w.Id,owner,site.Home);
                if(count>=Slots((InstallationKind)site.Kind,GalaxyFacilityBalance.Level(site))*2)continue;
                if(count<load||count==load&&(best==null||site.Id<best.Id)){best=site;load=count;}
            }
            return best;
        }
        internal static string Queue(GalaxyCampaignSave s,GalaxyWorld w,int owner,int home,GalaxyOperation site,Recipe recipe,
            bool player,Vector3D point,out GalaxyOperation unit,bool debugFreeShip=false)
        {
            unit=null;
            if(recipe==null||recipe.Kind>=0||player&&!recipe.Player)return "This role has no supported deployable prefab or player orders yet.";
            var kind=site==null?InstallationKind.Headquarters:(InstallationKind)site.Kind;
            int level=site==null?1:GalaxyFacilityBalance.Level(site);
            if((recipe.Kind==GalaxyOperations.Escort||recipe.Kind==GalaxyOperations.LightAttack||recipe.Kind==GalaxyOperations.HeavyAssault||recipe.Kind==GalaxyOperations.SiegeBomber||recipe.Kind==GalaxyOperations.RecoveryCraft||recipe.Kind==GalaxyOperations.Interceptor)&&!w.AtmosphericWings)return "This airframe requires a surveyed dense atmosphere.";
            if(!recipe.At(kind)||level<recipe.Level)return "That role is not unlocked at this facility.";
            if(!Supplied(s,w,owner,home)||
                (site==null?!OwnsHeadquarters(s,w,owner,home):
                    site.Owner!=owner||site.World!=w.Id||site.Home!=home||!Active(s,w,site)))
                return "This production site must be operational and supplied.";
            long siteId=site==null?0:site.Id;
            if(recipe.Code=="GARRISON"&&s.Operations.Exists(x=>x.World==w.Id&&x.Owner==owner&&x.Home==home&&
                GalaxyOperations.Garrison(x)&&x.Strength>0))
                return "This sector already has a funded garrison.";
            if(recipe.Code=="ENGINEERS"&&s.Operations.Exists(x=>x.World==w.Id&&x.Owner==owner&&x.Home==home&&
                GalaxyOperations.Engineers(x)&&x.Strength>0))
                return "This sector already has a funded engineer detachment.";
            if((recipe.Code=="SPECOPS"||recipe.Code=="INFIL")&&s.Operations.Exists(x=>x.World==w.Id&&x.Owner==owner&&x.Home==home&&
                x.ProductionRole==recipe.Code&&x.Strength>0))
                return "This sector already has a funded Special Operations detachment.";
            if(recipe.Code=="HEAVYINF"&&s.Operations.Exists(x=>x.World==w.Id&&x.Owner==owner&&x.Home==home&&
                GalaxyOperations.HeavyInfantry(x)&&x.Strength>0))
                return "This sector already has a funded heavy infantry detachment.";
            bool immediate=player&&s.Factions[owner].Player;
            if(!immediate&&Jobs(s,siteId,w.Id,owner,home)>=Slots(kind,level)*2)return "This site's build queue is full.";
            long price=recipe.Kind==GalaxyOperations.Troops&&site==null?90000:recipe.Cost;
            int hours=recipe.Kind==GalaxyOperations.Troops&&site==null?2:recipe.Rounds;
            unit=GalaxyOperations.Order(s,w,owner,home,recipe.Kind,price,immediate?0:hours,0,player,debugFreeShip);
            if(unit==null)return "Not enough credits above the protected reserve.";
            unit.ProductionRole=recipe.Code;
            if(GalaxyOperations.Garrison(unit))unit.Strength=8;
            else if(GalaxyOperations.Engineers(unit))unit.Strength=6;
            else if(GalaxyOperations.HeavyInfantry(unit))unit.Strength=10;
            else if(GalaxySpecialOperations.Is(unit))unit.Strength=GalaxySpecialOperations.Signals(unit)?3:4;
            if(!immediate)
            {unit.ProductionSite=siteId;unit.ProductionWork=hours;unit.ProductionTotal=hours;unit.Ready=int.MaxValue;}
            unit.PlayerCommissioned=player;
            if((point-w.Centre).LengthSquared()>1)unit.MobileHome=Vector3D.Normalize(point-w.Centre);
            if(recipe.Kind==GalaxyOperations.Scout)unit.ScoutHome=point-w.Centre;
            return null;
        }
        internal static bool PlayerOrderCanFinish(GalaxyCampaignSave s,GalaxyOperation order)
        {
            if(!Pending(order)||!order.PlayerCommissioned||!s.Factions[order.Owner].Player||
                s.Factions[order.Owner].Defeated)return false;
            var w=GalaxyCampaignRules.Find(s,order.World);
            if(!Supplied(s,w,order.Owner,order.Home))return false;
            if(order.ProductionSite==0)return OwnsHeadquarters(s,w,order.Owner,order.Home);
            var site=s.Operations.Find(x=>x.Id==order.ProductionSite&&x.Owner==order.Owner&&
                x.World==order.World&&x.Home==order.Home&&GalaxyOperations.Facility(x));
            return Active(s,w,site);
        }

        internal static void CompletePlayerOrders(GalaxyCampaignSave s)
        {
            foreach(var order in s.Operations)
            {
                if(!PlayerOrderCanFinish(s,order))continue;
                order.ProductionSite=0;order.ProductionWork=0;order.ProductionTotal=0;order.Ready=s.Turn;
            }
        }

        internal static long CancelRefund(GalaxyOperation job)
        {
            if(!Pending(job)||job.DebugFreeShip)return 0;
            var recipe=string.IsNullOrEmpty(job.ProductionRole)?Find(job.Kind):Find(job.ProductionRole);
            int total=job.ProductionTotal>0?job.ProductionTotal:
                Math.Max(job.ProductionWork,job.ProductionSite==0&&job.Kind==GalaxyOperations.Troops?2:recipe==null?1:recipe.Rounds);
            int work=Math.Min(job.ProductionWork,total);
            long remaining=job.Paid/total*work+(job.Paid%total)*work/total;
            return remaining/5*4+(remaining%5)*4/5;
        }
        internal static string Cancel(GalaxyCampaignSave s,int owner,long jobId,out long refund)
        {
            refund=0;
            var job=s.Operations.Find(x=>x.Id==jobId&&x.Owner==owner&&Pending(x));
            if(job==null)return "No pending recruitment job with that ID belongs to your faction.";
            var world=GalaxyCampaignRules.Find(s,job.World);
            if(world==null||world.Control[job.Home]!=owner)
                return "This production site is no longer yours.";
            if(job.ProductionSite==0?!OwnsHeadquarters(s,world,owner,job.Home):
                !s.Operations.Exists(x=>x.Id==job.ProductionSite&&x.Owner==owner&&x.World==job.World))
                return "The facility and its unfinished work have already been lost.";
            refund=CancelRefund(job);
            if(s.Factions[owner].Credits>long.MaxValue-refund)return "The treasury cannot record this refund.";
            s.Factions[owner].Credits+=refund;
            s.Operations.Remove(job);
            return null;
        }
            internal static void Advance(GalaxyCampaignSave s)
        {
            // Charge and reserve on acceptance. A captured/destroyed producer
            // loses the paid work in progress, rather than producing for its captor.
            var sites=new Dictionary<long,GalaxyOperation>();
            foreach(var a in s.Operations)if(GalaxyOperations.Facility(a))sites[a.Id]=a;
            var occupied=new Dictionary<Lane,int>();
            var removed=new List<GalaxyOperation>();
            foreach(var a in s.Operations)
            {
                if(!Pending(a))continue;
                var w=GalaxyCampaignRules.Find(s,a.World);
                GalaxyOperation site=null;
                if(a.ProductionSite==0?!OwnsHeadquarters(s,w,a.Owner,a.Home):
                    !sites.TryGetValue(a.ProductionSite,out site)||site.Owner!=a.Owner||site.World!=a.World||site.Home!=a.Home)
                {removed.Add(a);continue;}
                bool ready=site==null?Supplied(s,w,a.Owner,a.Home):Active(s,w,site);
                if(!ready)continue;
                var key=new Lane{Site=a.ProductionSite,World=a.World,Owner=a.Owner,Home=a.Home};
                int used;
                occupied.TryGetValue(key,out used);
                int capacity=site==null?1:Slots((InstallationKind)site.Kind,GalaxyFacilityBalance.Level(site));
                if(used>=capacity)continue;
                occupied[key]=used+1;
                if(--a.ProductionWork>0)continue;
                a.Ready=s.Turn;
                a.ProductionSite=0;a.ProductionTotal=0;
            }
            foreach(var a in removed)s.Operations.Remove(a);
        }
    }
}
