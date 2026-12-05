using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // One saved mission records a single paid carrier and the IDs of existing
    // cargo. Physical commissioning, boarding and unloading must be confirmed
    // by the native layer; an advance in simulation time is not proof of landing.
    public sealed class GalaxyExpedition
    {
        public long Id,LaunchSite,Origin,Destination,Paid,Carrier,Foundation;
        public int Owner,DestinationCell,Kind,Stage,Work,Depart,Eta,Finished,CruisePauseRounds;
        public bool ColonyKit,NpcManaged,DebugFreeShip;
        public List<long> Cargo=new List<long>();
        internal GalaxyExpedition Copy()
        {
            var next=(GalaxyExpedition)MemberwiseClone();
            next.Cargo=new List<long>(Cargo);
            return next;
        }
    }

    internal static class GalaxyExpeditions
    {
        internal const int Lander=1,Dropship=2,GridCarrier=3;
        private const int Building=0,Assembled=1,Ready=2,InFlight=3,Approach=4,Landed=5,Finished=6,Lost=7;
        private const double StrategicTravelPerRound=900000;
        private const long ColonyKitCost=220000;
        internal static string Prefab(int kind)
        {
            switch(kind)
            {
                case Lander:return "CQ_ColonyLander";
                case Dropship:return "CQ_TroopDropship";
                case GridCarrier:return "CQ_HeavyGridCarrier";
                default:return null;
            }
        }
        internal static long Cost(int kind)
        {return kind==Lander?260000+ColonyKitCost:kind==Dropship?180000:330000;}
        private static bool JourneyStarted(GalaxyExpedition route)
        {return route.Stage==InFlight||route.Stage==Approach||route.Stage==Landed;}
        private static bool Carried(GalaxyExpedition route)
        {return JourneyStarted(route)||route.Stage==Ready&&route.Cargo!=null&&route.Cargo.Count>0;}
        internal static bool Open(GalaxyExpedition route){return route.Stage<Finished;}
        internal static bool AwaitingNpcLaunch(GalaxyExpedition route)
        {return route!=null&&route.NpcManaged&&route.Stage==Assembled;}
        internal static bool ConfirmNpcDeparture(GalaxyCampaignSave s,long voyage)
        {
            var route=s.Expeditions.Find(x=>x.Id==voyage&&AwaitingNpcLaunch(x));
            if(route==null||s.Factions[route.Owner].Defeated)return false;
            BeginNpcTransit(s,route);return true;
        }
        internal static bool NpcCruising(GalaxyExpedition route)
        {return route!=null&&route.NpcManaged&&route.Stage==InFlight;}
        internal static bool RecordNpcCruiseLoss(GalaxyCampaignSave s,long id)
        {
            var route=s.Expeditions.Find(x=>x.Id==id&&(NpcCruising(x)||AwaitingNpcLaunch(x)));
            if(route==null)return false;
            route.ColonyKit=false;route.Stage=Lost;route.Finished=s.Turn;return true;
        }
        internal static int QueuedAt(GalaxyCampaignSave s,long site)
        {
            int count=0;
            foreach(var route in s.Expeditions)if(route.LaunchSite==site&&route.Stage<InFlight)count++;
            return count;
        }
        internal static bool Track(GalaxyCampaignSave s,GalaxyExpedition route,double fraction,out Vector3D position)
        {
            position=Vector3D.Zero;
            if(!route.NpcManaged||route.Stage<InFlight||route.Stage>=Finished)return false;
            var origin=GalaxyCampaignRules.Find(s,route.Origin);
            var target=GalaxyCampaignRules.Find(s,route.Destination);
            if(origin==null||target==null)return false;
            var port=Port(s,route);
            var start=port==null?origin.Centre:origin.Centre+GalaxyOperations.Direction(port,origin,s.Turn)*origin.Radius;
            var end=target.Centre+TerritorialControl.Centre(route.DestinationCell)*target.Radius;
            double elapsed=Math.Max(0,Math.Min(1,(s.Turn-route.Depart-route.CruisePauseRounds+Math.Max(0,Math.Min(1,fraction)))/Math.Max(1,route.Eta-route.Depart-route.CruisePauseRounds)));
            position=Vector3D.Lerp(start,end,elapsed);
            return true;
        }
        internal static bool AwaitingCommission(GalaxyExpedition route){return route.Kind==Lander&&route.Stage==Assembled;}
        internal static bool ColonyWasLanded(GalaxyExpedition route){return route.Kind==Lander&&route.Stage==Landed;}
        internal static bool AwaitingCargoCommission(GalaxyExpedition route)
        {return route.Stage==Assembled&&(route.Kind==Dropship||route.Kind==GridCarrier);}
        internal static bool PlayerVoyageActive(GalaxyCampaignSave s,int owner)
        {return s.Expeditions.Exists(r=>r.Owner==owner&&Open(r));}
        internal static bool AbandonBeforeCargo(GalaxyCampaignSave s,int owner,long id)
        {
            var route=s.Expeditions.Find(r=>r.Id==id&&r.Owner==owner&&Open(r)&&r.Cargo.Count==0);
            if(route==null)return false;
            route.ColonyKit=false;route.Stage=Lost;route.Finished=s.Turn;return true;
        }
        internal static string RecoverGridCargo(GalaxyCampaignSave s,int owner,long id,Func<long,long,bool> recovered)
        {
            var route=s.Expeditions.Find(x=>x.Id==id&&x.Owner==owner&&x.Kind==GridCarrier&&Open(x)&&x.Cargo.Count==1);
            if(route==null)return "No active grid voyage with embarked cargo belongs to you.";
            if(!Owner(s,owner)||recovered==null||!recovered(route.Carrier,route.Cargo[0]))
                return "Return the original grid to its supplied origin sector and release it close to the carrier.";
            route.Stage=Lost;route.Finished=s.Turn;route.Cargo.Clear();
            return null;
        }
        internal static bool RestoreLineOrigin(GalaxyCampaignSave s,int owner,long id,long troop,Vector3D point,int cell)
        {
            var route=s.Expeditions.Find(x=>x.Id==id&&x.Owner==owner&&x.Kind==Dropship&&Open(x));
            if(route==null||!Owner(s,owner)||route.Cargo.Count!=0&&!route.Cargo.Contains(troop))return false;
            var w=GalaxyCampaignRules.Find(s,route.Origin);
            var team=s.Operations.Find(x=>x.Id==troop&&x.World==route.Origin&&x.Owner==owner&&x.Kind==GalaxyOperations.Troops&&
                !GalaxyOperations.FixedDetachment(x));
            if(w==null||team==null||cell<0||cell>=w.Control.Length||w.Control[cell]!=owner||
                !GalaxyFronts.Supplied(s,owner,w,cell))return false;
            var offset=point-w.Centre;
            if(offset.LengthSquared()<1||TerritorialControl.Region(Vector3D.Normalize(offset))!=cell)return false;
            team.Home=cell;team.MobileHome=Vector3D.Normalize(offset);team.Target=-1;
            team.Returning=false;team.ResponseSite=0;team.ResponseDirection=Vector3D.Zero;
            route.Cargo.Clear();route.Stage=Lost;route.Finished=s.Turn;return true;
        }

        internal static bool HoldsCargo(GalaxyCampaignSave s,long id)
        {return s.Expeditions!=null&&s.Expeditions.Exists(r=>Carried(r)&&r.Cargo.Contains(id));}
        internal static string Status(GalaxyExpedition route)
        {
            switch(route.Stage)
            {
                case Building:return "Building / "+route.Work+" work rounds remaining";
                case Assembled:return route.NpcManaged?"Awaiting NPC departure":"Awaiting native carrier commissioning";
                case Ready:return "Carrier ready at launch complex";
                case InFlight:return "En route / approach ETA round "+route.Eta;
                case Approach:return "Awaiting confirmed landing";
                case Landed:return route.NpcManaged?"Awaiting verified ground outpost":route.Kind==Lander?"Landed / establish a powered HQ":"Landed / awaiting cargo release";
                case Finished:return "Expedition complete";
                default:return "Carrier lost or order cancelled";
            }
        }
        internal static void Copy(GalaxyCampaignSave from,GalaxyCampaignSave to)
        {
            if(from.Expeditions==null)return;
            foreach(var r in from.Expeditions)to.Expeditions.Add(r.Copy());
        }
        internal static void Validate(GalaxyCampaignSave s)
        {
            if(s.Expeditions==null)throw new InvalidOperationException("Missing expedition records.");
            var ids=new HashSet<long>();var carriers=new HashSet<long>();var held=new HashSet<long>();
            foreach(var op in s.Operations)ids.Add(op.Id);
            foreach(var r in s.Expeditions)
            {
                var destination=r==null?null:GalaxyCampaignRules.Find(s,r.Destination);
                if(r==null||r.Id<=0||r.Id>=s.NextOperation||!ids.Add(r.Id)||r.Owner<0||
                    r.Owner>=s.Factions.Count||r.LaunchSite<=0||r.LaunchSite>=s.NextOperation||
                    r.Origin==r.Destination||GalaxyCampaignRules.Find(s,r.Origin)==null||
                    destination==null||r.DestinationCell<0||r.DestinationCell>=destination.Control.Length||
                    Prefab(r.Kind)==null||r.Paid<=0||r.Stage<Building||r.Stage>Lost||r.Work<0||r.Work>3||
                    r.Stage==Building&&r.Work==0||r.Stage>Building&&r.Stage<Lost&&r.Work!=0||
                    r.Stage>=Ready&&r.Stage<Finished&&r.Carrier==0&&!r.NpcManaged||
                    r.NpcManaged&&(s.Factions[r.Owner].Player||r.Kind!=Lander||r.Cargo==null||r.Cargo.Count!=0)||
                    r.Foundation<0||r.Foundation>=s.NextOperation||r.Foundation!=0&&!r.NpcManaged||r.CruisePauseRounds<0||
                    r.Carrier!=0&&r.Stage<Finished&&!carriers.Add(r.Carrier)||r.Cargo==null||r.Cargo.Count>1||
                    r.Kind==Lander&&r.Cargo.Count!=0||
                    JourneyStarted(r)&&(r.Depart<0||r.Depart>s.Turn||r.Eta<=r.Depart))
                    throw new InvalidOperationException("Invalid expedition route.");
                foreach(long id in r.Cargo)
                {
                    if(id<=0||id>=s.NextOperation)throw new InvalidOperationException("Invalid expedition cargo ID.");
                    if(!Carried(r))continue;
                    var asset=s.Operations.Find(x=>x.Id==id);
                    if(!held.Add(id)||asset==null||asset.World!=r.Origin||asset.Owner!=r.Owner||!Compatible(r.Kind,asset))
                        throw new InvalidOperationException("Expedition cargo is missing or assigned twice.");
                }
            }
        }

        private static bool Owner(GalaxyCampaignSave s,int owner)
        {return s.PlayEnabled&&s.Winner<0&&owner>=0&&owner<s.Factions.Count&&!s.Factions[owner].Defeated;}

        private static bool SuppliedPort(GalaxyCampaignSave s,GalaxyOperation port)
        {
            if(port==null||port.Kind!=(int)InstallationKind.OrbitalPort||!Owner(s,port.Owner))return false;
            var world=GalaxyCampaignRules.Find(s,port.World);
            if(world==null||!GalaxyProduction.Active(s,world,port))return false;
            foreach(var h in s.Sites)
            {
                if(h.Owner!=port.Owner||h.World!=port.World||world.Control[h.Cell]!=h.Owner)continue;
                if(!s.Factions[h.Owner].Player)return true;
                var core=GalaxyFronts.Anchor(s,h.Owner,world.Id,h.Cell);
                if(core!=null&&core.Core!=0&&core.Online)return true;
            }
            return false;
        }
        private static GalaxyOperation Port(GalaxyCampaignSave s,GalaxyExpedition r)
        {
            return s.Operations.Find(x=>x.Id==r.LaunchSite&&x.Owner==r.Owner&&
                x.World==r.Origin&&x.Kind==(int)InstallationKind.OrbitalPort);
        }
        private static bool DestinationAllowed(GalaxyCampaignSave s,GalaxyExpedition r)
        {
            var w=GalaxyCampaignRules.Find(s,r.Destination);
            if(w==null)return false;
            int local=w.Control[r.DestinationCell];
            if(r.Kind==Lander)return local<0&&!GalaxyGroundControl.Grounded(s,w,r.Owner)&&
                LandingSite(s,w,r.DestinationCell);
            return local==r.Owner&&GalaxyGroundControl.Building(s,w,r.DestinationCell,r.Owner,true)&&
                GalaxyFronts.Supplied(s,r.Owner,w,r.DestinationCell);
        }
        // Keep C# 6 compatibility and do not share the discarded direction as mutable state.
        private static bool LandingSite(GalaxyCampaignSave s,GalaxyWorld w,int cell)
        {
            Vector3D chosen;
            return GalaxyOperations.TryFacilityDirection(s,w,cell,out chosen);
        }

        // nativeAvailable must assert that the prefab AND the carrier backend are
        // ready to commission, fly, land and persist. Catalog presence alone
        // must never expose an order that would take credits and do nothing.
        internal static string Queue(GalaxyCampaignSave s,int owner,long portId,long destination,int cell,int kind,
            Func<string,bool> nativeAvailable,out GalaxyExpedition route,bool debugFreeShip=false)
        {
            route=null;
            string prefab=Prefab(kind);
            if(prefab==null)return "Choose a colony lander, troop dropship, or heavy grid carrier.";
            if(!Owner(s,owner))return "No active faction can order this expedition.";
            if(nativeAvailable==null||!nativeAvailable(prefab))
                return "This carrier has no active native deployment path.";
            var port=s.Operations.Find(x=>x.Id==portId&&x.Owner==owner&&x.Kind==(int)InstallationKind.OrbitalPort);
            if(!SuppliedPort(s,port))return "A powered ground HQ and supplied launch complex are required.";
            var world=GalaxyCampaignRules.Find(s,destination);
            if(world==null||destination==port.World||cell<0||cell>=world.Control.Length)
                return "Choose a sector on another world.";
            if(kind==GridCarrier&&GalaxyFacilityBalance.Level(port)<2)return "Upgrade the launch complex to Tier II.";
            int queued=s.Expeditions.FindAll(x=>x.LaunchSite==portId&&x.Stage<InFlight).Count;
            int slots=GalaxyProduction.Slots(InstallationKind.OrbitalPort,GalaxyFacilityBalance.Level(port));
            if(queued+GalaxyProduction.Jobs(s,portId,port.World,owner,port.Home)>=slots*2)
                return "The launch complex queue is full.";
            bool npc=!s.Factions[owner].Player;
            if(npc&&(!s.NpcExpeditionsEnabled||kind!=Lander))return "NPC launches require a commissioned colony capability.";
            var order=new GalaxyExpedition{Owner=owner,LaunchSite=portId,Origin=port.World,Destination=destination,
                DestinationCell=cell,Kind=kind,Paid=Cost(kind),Work=npc?(kind==Dropship?2:3):0,
                Stage=npc?Building:Assembled,ColonyKit=kind==Lander,NpcManaged=npc};
            if(!DestinationAllowed(s,order))
                return kind==Lander?"Choose an unclaimed, buildable first landing sector.":"Choose a supplied destination installation your faction owns.";
            order.DebugFreeShip=debugFreeShip&&!npc;
            if(!order.DebugFreeShip&&!GalaxyOperations.CanPay(s.Factions[owner],order.Paid))return "Insufficient credits above the protected reserve.";
            order.Id=s.NextOperation++;
            if(!order.DebugFreeShip)s.Factions[owner].Credits-=order.Paid;
            s.Expeditions.Add(order);
            route=order;return null;
        }
        internal static bool AwaitingFoundation(GalaxyCampaignSave s,long operation)
        {
            if(s==null||operation<=0||s.Expeditions==null)return false;
            return s.Expeditions.Exists(r=>r.NpcManaged&&r.Foundation==operation&&r.Stage==Landed&&
                !s.Factions[r.Owner].Defeated&&GalaxyCampaignRules.Find(s,r.Destination).Control[r.DestinationCell]<0);
        }

        internal static bool CancelUnsuitableFoundation(GalaxyCampaignSave s,long operation)
        {
            if(!AwaitingFoundation(s,operation))return false;
            var route=s.Expeditions.Find(r=>r.NpcManaged&&r.Foundation==operation&&r.Stage==Landed);
            if(route==null)return false;
            route.ColonyKit=false;route.Stage=Lost;route.Finished=s.Turn;
            s.Operations.RemoveAll(x=>x.Id==operation);
            return true;
        }

        internal static bool ConfirmFoundation(GalaxyCampaignSave s,long operation,Vector3D point)
        {
            if(!AwaitingFoundation(s,operation))return false;
            var route=s.Expeditions.Find(r=>r.Foundation==operation&&r.Stage==Landed);
            if(route==null)return false;
            var world=GalaxyCampaignRules.Find(s,route.Destination);
            var site=s.Operations.Find(x=>x.Id==operation&&x.Owner==route.Owner&&x.World==route.Destination&&
                x.Home==route.DestinationCell&&x.Kind==(int)InstallationKind.FrontierFort&&x.Occupation);
            var fromCentre=point-world.Centre;
            if(site==null||fromCentre.LengthSquared()<1||TerritorialControl.Region(Vector3D.Normalize(fromCentre))!=route.DestinationCell)
                return false;
            // Publish the claim only after the actual faction-owned site exists.
            site.SiteDirection=Vector3D.Normalize(fromCentre);
            world.Control[route.DestinationCell]=route.Owner;
            if(world.Influence!=null)world.Influence[route.DestinationCell]=-1;
            route.ColonyKit=false;route.Stage=Finished;route.Finished=s.Turn;
            return true;
        }

        private static void BeginNpcTransit(GalaxyCampaignSave s,GalaxyExpedition r)
        {
            var origin=GalaxyCampaignRules.Find(s,r.Origin);var target=GalaxyCampaignRules.Find(s,r.Destination);
            r.Depart=s.Turn;
            r.Eta=s.Turn+Math.Max(1,(int)Math.Min(72,Math.Ceiling(
                Math.Max(0,Vector3D.Distance(origin.Centre,target.Centre)-origin.Radius-target.Radius)/StrategicTravelPerRound)));
            r.Stage=InFlight;
        }

        private static bool AdvanceNpc(GalaxyCampaignSave s,GalaxyExpedition r,Func<long,bool> localVoyage)
        {
            if(!r.NpcManaged||r.Stage==Building||r.Stage>=Finished)return false;
            if(s.Factions[r.Owner].Defeated)
            {r.Stage=Lost;r.Finished=s.Turn;return true;}
            if(r.Stage==Assembled)
            {
                var port=Port(s,r);
                if(port==null){r.Stage=Lost;r.Finished=s.Turn;return true;}
                if(!SuppliedPort(s,port))return true;
                if(localVoyage!=null&&localVoyage(r.Id))return true;
                BeginNpcTransit(s,r);return true;
            }
            if(r.Stage==InFlight&&localVoyage!=null&&localVoyage(r.Id))
            {
                // A visible native hull must not skip the remaining voyage
                // merely because the distant campaign clock crossed its ETA.
                r.Eta++;r.CruisePauseRounds++;return true;
            }
            if(r.Stage==InFlight&&s.Turn<r.Eta)return true;
            var w=GalaxyCampaignRules.Find(s,r.Destination);
            if(w==null||w.Control[r.DestinationCell]>=0)
            {r.Stage=Lost;r.Finished=s.Turn;return true;}
            if(r.Foundation!=0)
            {
                if(!s.Operations.Exists(x=>x.Id==r.Foundation)){r.Stage=Lost;r.Finished=s.Turn;}
                return true;
            }
            if(!DestinationAllowed(s,r)) {r.Stage=Lost;r.Finished=s.Turn;return true;}
            Vector3D chosen;
            if(!GalaxyOperations.TryFacilityDirection(s,w,r.DestinationCell,out chosen))return true;
            // The colony kit was already paid when the voyage was ordered.
            // No second debit, and no control change before native placement.
            var pending=new GalaxyOperation{Id=s.NextOperation++,World=w.Id,Owner=r.Owner,Home=r.DestinationCell,
                Kind=(int)InstallationKind.FrontierFort,Occupation=true,Paid=ColonyKitCost,Ready=s.Turn,SiteDirection=chosen};
            s.Operations.Add(pending);
            r.Foundation=pending.Id;r.Stage=Landed;
            return true;
        }

        internal static bool PlayerOrderCanFinish(GalaxyCampaignSave s,GalaxyExpedition route)
        {
            return route.Stage==Building&&!route.NpcManaged&&Owner(s,route.Owner)&&s.Factions[route.Owner].Player&&
                SuppliedPort(s,Port(s,route));
        }

        internal static void CompletePlayerOrders(GalaxyCampaignSave s)
        {
            foreach(var route in s.Expeditions)
                if(PlayerOrderCanFinish(s,route)){route.Work=0;route.Stage=Assembled;}
        }

        internal static void Advance(GalaxyCampaignSave s,Action<string> audit=null,Func<long,bool> localVoyage=null)
        {
            if(s.Expeditions==null)return;
            var lines=new Dictionary<long,int>();
            foreach(var r in s.Expeditions)
            {
                if(r.NpcManaged&&!s.NpcExpeditionsEnabled)
                {
                    if(r.Stage==InFlight){r.Eta++;r.CruisePauseRounds++;}
                    continue;
                }
                if(AdvanceNpc(s,r,localVoyage))continue;
                if(r.Stage==InFlight&&s.Turn>=r.Eta){r.Stage=Approach;continue;}
                if(r.Stage!=Building&&r.Stage!=Assembled&&r.Stage!=Ready)continue;
                var port=Port(s,r);
                if(port==null||s.Factions[r.Owner].Defeated)
                {
                    // Once commissioned, only a physical event can mark a carrier lost.
                    if(r.Stage<Ready){r.Stage=Lost;r.Finished=s.Turn;}
                    continue;
                }
                if(r.Stage!=Building||!SuppliedPort(s,port))continue;
                int used;
                lines.TryGetValue(r.LaunchSite,out used);
                int capacity=GalaxyProduction.Slots(InstallationKind.OrbitalPort,GalaxyFacilityBalance.Level(port));
                if(used>=capacity)continue;
                lines[r.LaunchSite]=used+1;
                if(--r.Work==0)r.Stage=Assembled;
            }
            s.Expeditions.RemoveAll(x=>x.Stage>=Finished&&s.Turn-x.Finished>48);
            PlanNpcVoyages(s,audit);
        }

        private static void PlanNpcVoyages(GalaxyCampaignSave s,Action<string> audit)
        {
            if(!s.NpcExpeditionsEnabled||!s.PlayEnabled||s.Winner>=0)return;
            for(int owner=0;owner<s.Factions.Count;owner++)
            {
                if((owner+s.Turn)%8!=0||s.Factions[owner].Player||s.Factions[owner].Defeated)continue;
                long port,destination;int cell;string rationale;
                if(!GalaxyNpcExpeditionPlanner.TryChooseTarget(s,owner,Cost(Lander),out port,out destination,out cell,out rationale))
                    continue;
                GalaxyExpedition order;
                if(Queue(s,owner,port,destination,cell,Lander,prefab=>prefab==Prefab(Lander),out order)==null&&audit!=null)
                    audit("GALAXY EXPEDITION "+s.Factions[owner].Tag+" ordered #"+order.Id+" "+rationale);
            }
        }

        internal static bool Commission(GalaxyCampaignSave s,long id,long carrier,Func<string,long,bool> verifiedCarrier)
        {
            var r=s.Expeditions.Find(x=>x.Id==id&&x.Stage==Assembled);
            if(r==null||carrier==0||verifiedCarrier==null||!SuppliedPort(s,Port(s,r))||
                s.Expeditions.Exists(x=>x.Stage<Finished&&x.Carrier==carrier)||!verifiedCarrier(Prefab(r.Kind),carrier))return false;
            r.Carrier=carrier;r.Stage=Ready;return true;
        }
        private static bool Compatible(int kind,GalaxyOperation a)
        {
            if(kind==Dropship)return a.Kind==GalaxyOperations.Troops&&a.Strength>0&&!GalaxyOperations.FixedDetachment(a);
            return kind==GridCarrier&&(a.Kind==GalaxyOperations.Scout||a.Kind==GalaxyOperations.Prospector);
        }
        internal static string Board(GalaxyCampaignSave s,int owner,long id,long cargoId,Func<long,long,bool> loaded)
        {
            var r=s.Expeditions.Find(x=>x.Id==id&&x.Owner==owner&&x.Kind!=Lander&&x.Stage==Ready);
            if(r==null||!Owner(s,owner)||!SuppliedPort(s,Port(s,r)))return "The carrier is not ready at an active launch complex.";
            if(r.Cargo.Count!=0)return "This voyage already has an embarked unit.";
            if(!DestinationAllowed(s,r))return "The destination is no longer available.";
            var a=s.Operations.Find(x=>x.Id==cargoId&&x.Owner==owner&&x.World==r.Origin);
            if(a==null||!Compatible(r.Kind,a)||a.Ready>s.Turn||a.Target>=0||a.Returning||HoldsCargo(s,cargoId))
                return "Load an idle compatible unit from the origin planet.";
            if(loaded==null||!loaded(r.Carrier,cargoId))return "The original cargo is not safely aboard this carrier.";
            r.Cargo.Add(cargoId);return null;
        }
        internal static string Launch(GalaxyCampaignSave s,int owner,long id,long cargoId,
            Func<long,long,bool> loadedAndReleased)
        {
            var r=s.Expeditions.Find(x=>x.Id==id&&x.Owner==owner&&x.Stage==Ready);
            if(r==null||!Owner(s,owner)||!SuppliedPort(s,Port(s,r)))return "The carrier is not ready at an active launch complex.";
            if(!DestinationAllowed(s,r))return "The destination is no longer available.";
            if(r.Kind==Lander)
            {
                if(cargoId!=0||!r.ColonyKit)return "A colony lander needs its paid colony kit, not a troop or grid cargo.";
            }
            else
            {
                var a=s.Operations.Find(x=>x.Id==cargoId&&x.Owner==owner&&x.World==r.Origin);
                bool staged=r.Cargo.Count==1&&r.Cargo[0]==cargoId;
                if(r.Kind==Dropship&&!staged)return "Board this squad while the dropship is still landed.";
                if(r.Cargo.Count!=0&&!staged||a==null||!Compatible(r.Kind,a)||a.Ready>s.Turn||a.Target>=0||a.Returning||
                    a.Kind==GalaxyOperations.Scout&&GalaxyScout.Phase(a)!=GalaxyScout.Ready||HoldsCargo(s,cargoId)&&!staged)
                    return "Load an idle compatible unit from the origin planet.";
            }
            if(loadedAndReleased==null||!loadedAndReleased(r.Carrier,cargoId))
                return "The carrier has not physically embarked the cargo and cleared its launch pad.";
            if(cargoId!=0&&r.Cargo.Count==0)r.Cargo.Add(cargoId);
            var origin=GalaxyCampaignRules.Find(s,r.Origin);
            var destination=GalaxyCampaignRules.Find(s,r.Destination);
            double distance=Math.Max(0,Vector3D.Distance(origin.Centre,destination.Centre)-origin.Radius-destination.Radius);
            r.Depart=s.Turn;r.Eta=s.Turn+Math.Max(1,(int)Math.Min(72,Math.Ceiling(distance/StrategicTravelPerRound)));
            r.Stage=InFlight;return null;
        }
        internal static bool RecordLanding(GalaxyCampaignSave s,long id,Func<long,long,int,bool> physicallyLanded)
        {
            var r=s.Expeditions.Find(x=>x.Id==id&&(x.Stage==InFlight||x.Stage==Approach));
            if(r==null||physicallyLanded==null||!physicallyLanded(r.Carrier,r.Destination,r.DestinationCell))return false;
            r.Stage=Landed;return true;
        }
        // Never infer that archived cargo was destroyed merely because its carrier
        // is not loaded. The native bridge should submit definitive loss evidence.
        internal static bool RecordLoss(GalaxyCampaignSave s,long id,Func<long,long,bool> verifiedTotalLoss)
        {
            var r=s.Expeditions.Find(x=>x.Id==id&&x.Stage>=Ready&&x.Stage<Finished);
            if(r==null||verifiedTotalLoss==null)return false;
            long cargo=r.Cargo.Count==0?0:r.Cargo[0];
            if(!verifiedTotalLoss(r.Carrier,cargo))return false;
            if(cargo!=0)s.Operations.RemoveAll(x=>x.Id==cargo&&x.Owner==r.Owner&&x.World==r.Origin);
            r.Stage=Lost;r.Finished=s.Turn;r.ColonyKit=false;return true;
        }
        internal static bool Complete(GalaxyCampaignSave s,long id,Vector3D landingPosition,
            Func<long,long,long,int,bool> unloaded)
        {
            var r=s.Expeditions.Find(x=>x.Id==id&&x.Stage==Landed);
            if(r==null)return false;
            var w=GalaxyCampaignRules.Find(s,r.Destination);
            var landingOffset=landingPosition-w.Centre;
            double radius=landingOffset.Length();
            if(double.IsNaN(radius)||double.IsInfinity(radius)||radius<w.Radius*.8||radius>w.Radius*1.2||
                TerritorialControl.Region(Vector3D.Normalize(landingOffset))!=r.DestinationCell)return false;
            if(r.Kind==Lander)
            {
                // Deployment never flips control here. Native ground commissioning
                // must first register the powered HQ in the normal claim system.
                var head=GalaxyFronts.Site(s,w.Id,r.DestinationCell);
                var core=GalaxyFronts.Anchor(s,r.Owner,w.Id,r.DestinationCell);
                if(!r.ColonyKit||w.Control[r.DestinationCell]!=r.Owner||
                    !GalaxyFronts.Supplied(s,r.Owner,w,r.DestinationCell)||head!=null&&head.Owner!=r.Owner||
                    s.Factions[r.Owner].Player&&(core==null||core.Core==0||!core.Online||
                        Vector3D.DistanceSquared(core.Position,landingPosition)>1000*1000)||
                    unloaded==null||!unloaded(r.Carrier,0,w.Id,r.DestinationCell))return false;
                if(head==null&&(core==null||!GalaxyCampaignRules.Place(s,r.Owner,w,r.DestinationCell,core.Position,false,true)))
                    return false;
                r.ColonyKit=false;
            }
            else
            {
                if(!DestinationAllowed(s,r)||r.Cargo.Count!=1)return false;
                long cargo=r.Cargo[0];
                var a=s.Operations.Find(x=>x.Id==cargo&&x.World==r.Origin&&x.Owner==r.Owner);
                if(a==null||unloaded==null||!unloaded(r.Carrier,cargo,w.Id,r.DestinationCell))return false;
                a.World=w.Id;a.Home=r.DestinationCell;a.Target=-1;
                a.MobileHome=Vector3D.Normalize(landingOffset);
                a.Returning=false;a.ResponseSite=0;a.ResponseDirection=Vector3D.Zero;
                if(a.Kind==GalaxyOperations.Scout)
                {
                    a.ScoutHome=landingOffset;
                    a.ScoutPad=Vector3D.Zero;a.ScoutPadEntity=0;
                }
            }
            r.Stage=Finished;r.Finished=s.Turn;return true;
        }
    }
}
