using System;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyCampaignRuntime
    {
        private static string VoyageClass(int kind)
        {return kind==GalaxyExpeditions.Lander?"Colony lander":kind==GalaxyExpeditions.Dropship?"Troop dropship":"Grid carrier";}

        internal void CommissionVoyageFromMap(long id)
        {VoyageChat(new[]{"/cq","voyage","commission",id.ToString()});}

        internal void VoyageWaypoint(long id)
        {VoyageChat(new[]{"/cq","voyage","gps",id.ToString()});}

        private void VoyageChat(string[] args)
        {
            int owner=ReconOwner();
            if(!ReconCanOrder(owner)){say("Expeditions require your active player faction and the campaign host.");return;}
            string action=args.Length>2?args[2].ToLowerInvariant():"list";
            if(action=="list")
            {
                int count=0;
                foreach(var route in State.Expeditions)
                {
                    if(route.Owner!=owner||!GalaxyExpeditions.Open(route))continue;
                    var destination=GalaxyCampaignRules.Find(State,route.Destination);
                    say("Expedition #"+route.Id+" / "+VoyageClass(route.Kind)+" / "+destination.Name+" sector "+(route.DestinationCell+1)+
                        " / "+GalaxyExpeditions.Status(route));count++;
                }
                if(count==0)say("No active expedition. /cq voyage order LAUNCH-SITE-ID [LANDER|DROPSHIP|CARRIER] PLANET SECTOR");
                return;
            }
            if(action=="order")
            {
                OrderPlayerVoyage(args,owner);return;
            }
            long id;
            if(args.Length<4||args.Length>5||!long.TryParse(args[3],out id)||args.Length==5&&action!="depart"&&action!="board")
            {say("/cq voyage list | commission ID | board ID SQUAD-ID | depart ID | land ID | complete ID | gps ID | recover ID | abandon ID");return;}
            var copy=GalaxyCampaignRules.Copy(State);
            var order=copy.Expeditions.Find(x=>x.Id==id&&x.Owner==owner&&(x.Kind==GalaxyExpeditions.Lander||x.Kind==GalaxyExpeditions.GridCarrier||x.Kind==GalaxyExpeditions.Dropship));
            if(order==null){say("No supported voyage with that ID belongs to your faction.");return;}
            bool colony=order.Kind==GalaxyExpeditions.Lander,troops=order.Kind==GalaxyExpeditions.Dropship;
            if(action=="gps")
            {
                IMyCubeGrid grid;
                bool found=colony?physicalAssets.ColonyCarrier(order.Carrier,order,out grid):
                    physicalAssets.TryCargoCarrier(order.Carrier,order,out grid);
                if(!found){say("No confirmed native ship location for this voyage.");return;}
                mark("CQ "+VoyageClass(order.Kind)+" #"+id,"Conquest voyage "+State.Seed+"/"+id,grid.GetPosition());return;
            }
            if(action=="recover")
            {
                if(troops)
                {
                    IMyCubeGrid jackal;
                    long squad=physicalAssets.LineOperationForVoyage(copy,id);
                    if(squad<=0||!physicalAssets.TryCargoCarrier(order.Carrier,order,out jackal))
                    {say("No original Jackal troop manifest could be recovered.");return;}
                    Vector3D post;int sector;
                    string result=physicalAssets.ReturnLineTroops(copy,squad,id,jackal,out post,out sector);
                    if(result!=null){say(result);return;}
                    if(!GalaxyExpeditions.RestoreLineOrigin(copy,owner,id,squad,post,sector))
                    {say("The squad is not yet posted to a supplied origin sector. Its recovery manifest is preserved.");return;}
                    CommitRecon(copy);
                    physicalAssets.FinishLineOriginReturn(squad,id);
                    say("The same squad has returned to your origin sector. Voyage closed without a refund.");return;
                }
                string failure=GalaxyExpeditions.RecoverGridCargo(copy,owner,id,(carrier,cargo)=>
                    physicalAssets.GridCargoRecovered(copy,order,carrier,cargo));
                if(failure!=null){say(failure);return;}
                CommitRecon(copy);say("The original grid is back at its home sector. Voyage closed without a refund.");return;
            }
            if(action=="abandon")
            {
                if(troops&&physicalAssets.HasLineManifestForVoyage(id))
                {say("The Jackal still has a native troop manifest. Resolve or retry boarding before abandoning this voyage.");return;}
                if(!GalaxyExpeditions.AbandonBeforeCargo(copy,owner,id)){say("No active voyage without embarked cargo to abandon.");return;}
                CommitRecon(copy);say("Expedition abandoned. No refund; any surviving ship remains yours.");return;
            }
            if(action=="commission")
            {
                if(colony?!GalaxyExpeditions.AwaitingCommission(order):!GalaxyExpeditions.AwaitingCargoCommission(order))
                {say(GalaxyExpeditions.Status(order));return;}
                bool powered;
                if(!physicalAssets.TryProductionPower(order.LaunchSite,out powered)||!powered)
                {say("Power the live launch complex before commissioning the ship.");return;}
                long carrier;
                string failure=colony?physicalAssets.CommissionColonyLander(copy,order,PlayerPosition,out carrier):
                    physicalAssets.CommissionCargoCarrier(copy,order,PlayerPosition,out carrier);
                if(failure!=null){say(failure);return;}
                if(!GalaxyExpeditions.Commission(copy,id,carrier,(prefab,gridId)=>
                    {
                        IMyCubeGrid grid;
                        return prefab==GalaxyExpeditions.Prefab(order.Kind)&&(colony?physicalAssets.ColonyCarrier(gridId,order,out grid):
                            physicalAssets.TryCargoCarrier(gridId,order,out grid));
                    }))
                {say("The ship has not been commissioned. Return to the launch complex.");return;}
                CommitRecon(copy);
                say(colony?"Colony lander #"+id+" ready. Board it, clear the site, then /cq voyage depart "+id+".":
                    troops?"Jackal dropship #"+id+" ready. Gather the paid line squad nearby, then /cq voyage board "+id+" SQUAD-ID.":
                    "Atlas carrier #"+id+" ready. Dock the funded grid to its clamp, board, clear the launch site, then /cq voyage depart "+id+" ASSET-ID.");return;
            }
            if(action=="board")
            {
                long troopId;
                if(!troops||args.Length!=5||!long.TryParse(args[4],out troopId)||troopId<=0)
                {say("Use /cq voyage board DROPSHIP-ID SQUAD-ID with a paid line squad.");return;}
                string detail=null;
                string failure=GalaxyExpeditions.Board(copy,owner,id,troopId,(carrier,cargo)=>
                {
                    IMyCubeGrid grid;
                    if(!physicalAssets.TryCargoCarrier(carrier,order,out grid))return false;
                    detail=physicalAssets.LoadLineTroops(copy,cargo,id,grid);
                    return detail==null;
                });
                if(failure!=null){say(detail??failure);return;}
                CommitRecon(copy);
                say("The original squad is seated. Clear the launch site and /cq voyage depart "+id+" "+troopId+".");return;
            }
            if(action=="depart")
            {
                long cargoId=0;
                if(colony&&args.Length!=4||!colony&&(args.Length!=5||!long.TryParse(args[4],out cargoId)||cargoId<=0))
                {say(colony?"Use /cq voyage depart "+id+".":"Use /cq voyage depart "+id+" ASSET-ID.");return;}
                string failure=GalaxyExpeditions.Launch(copy,owner,id,cargoId,(carrier,cargo)=>
                {
                    if(colony)return cargo==0&&physicalAssets.ColonyDeparted(copy,order,carrier);
                    if(troops)
                    {
                        IMyCubeGrid drop;
                        return physicalAssets.TryCargoCarrier(carrier,order,out drop)&&
                            physicalAssets.LineTroopsStillAboard(copy,cargo,id,drop)&&physicalAssets.CargoDeparted(copy,order,carrier);
                    }
                    long payload;
                    return physicalAssets.GridCargoAttached(copy,order,carrier,cargo,out payload)&&
                        physicalAssets.CargoDeparted(copy,order,carrier,payload);
                });
                if(failure!=null){say(failure);return;}
                CommitRecon(copy);
                say("Departure recorded. Fly to the target sector and use /cq voyage land "+id+".");return;
            }
            if(action=="land"||action=="complete")
            {
                Vector3D position;
                bool grounded=colony?physicalAssets.ColonyLanded(copy,order,order.Carrier,order.Destination,order.DestinationCell,out position):
                    physicalAssets.CargoLanded(copy,order,order.Carrier,order.Destination,order.DestinationCell,out position);
                if(!grounded)
                {say("You must be with this expedition's stationary ship on solid ground in the target sector.");return;}
                if(action=="land")
                {
                    if(!GalaxyExpeditions.RecordLanding(copy,id,(carrier,world,cell)=>
                        carrier==order.Carrier&&world==order.Destination&&cell==order.DestinationCell))
                    {say(GalaxyExpeditions.Status(order));return;}
                    CommitRecon(copy);
                    say(colony?"Landing recorded. Establish a powered AI Core near the lander, then /cq voyage complete "+id+".":
                        troops?"Landing recorded. Use /cq voyage complete "+id+" to deploy the same squad.":
                        "Landing recorded. Release the docked grid within 200 m, then /cq voyage complete "+id+".");return;
                }
                long transferred=0;string detail=null;
                if(!GalaxyExpeditions.Complete(copy,id,position,(carrier,cargo,world,cell)=>
                {
                    if(carrier!=order.Carrier||world!=order.Destination||cell!=order.DestinationCell)return false;
                    if(colony)return cargo==0;
                    if(!troops)return physicalAssets.GridCargoReleased(copy,order,carrier,cargo,world,cell);
                    IMyCubeGrid drop;
                    if(!physicalAssets.TryCargoCarrier(carrier,order,out drop))return false;
                    detail=physicalAssets.UnloadLineTroops(copy,cargo,id,drop,GalaxyCampaignRules.Find(copy,world),position);
                    if(detail!=null)return false;
                    transferred=cargo;return true;
                }))
                {say(detail??(colony?"A powered faction Core within 1 km of this lander is required. Check ownership and HQ spacing.":
                    troops?"A verified landing and the registered squad are required at a supplied friendly installation.":
                    "Release the original grid near this carrier and a supplied destination installation."));return;}
                CommitRecon(copy);
                if(transferred!=0)physicalAssets.ReleaseLineTransport(transferred,id);
                say(colony?"Colony established. The regional HQ is now on the map.":
                    troops?"Squad delivered. The same squad is now posted to the destination sector.":
                    "Grid delivered. The same unit is now posted to the destination sector.");return;
            }
            say("/cq voyage list | commission ID | board ID SQUAD-ID | depart ID | land ID | complete ID | gps ID | recover ID | abandon ID");
        }

        internal bool CanPlanVoyage(int kind)
        {return kind==GalaxyExpeditions.Lander?GalaxyPhysicalAssets.ColonyLanderAvailable():GalaxyPhysicalAssets.CargoCarrierAvailable(kind);}

        internal bool OrderVoyageFromMap(long launch,int kind,long world,int cell)
        {
            int owner=ReconOwner();
            if(!ReconCanOrder(owner)){say("Expeditions require your active player faction and the campaign host.");return false;}
            string role=kind==GalaxyExpeditions.Lander?"LANDER":kind==GalaxyExpeditions.Dropship?"DROPSHIP":"CARRIER";
            return OrderPlayerVoyage(new[]{"/cq","voyage","order",launch.ToString(),role,world.ToString(),(cell+1).ToString()},owner);
        }

        private bool OrderPlayerVoyage(string[] args,int owner)
        {
            long siteId;int sector;
            if(args.Length<6||!long.TryParse(args[3],out siteId)||
                !int.TryParse(args[args.Length-1],out sector)||sector<1||sector>TerritorialControl.Count)
            {say("Use /cq voyage order LAUNCH-SITE-ID [LANDER|DROPSHIP|CARRIER] PLANET SECTOR.");return false;}
            if(GalaxyExpeditions.PlayerVoyageActive(State,owner))
            {say("Complete your current expedition before ordering another.");return false;}
            var site=State.Operations.Find(x=>x.Id==siteId&&x.Owner==owner&&x.Kind==(int)InstallationKind.OrbitalPort);
            Vector3D launch;
            if(site==null||!physicalAssets.IsMaterialized(siteId)||!physicalAssets.TryFixedPosition(siteId,out launch)||
                Vector3D.DistanceSquared(launch,PlayerPosition)>4500*4500)
            {say("Visit your live launch complex to order a colony lander.");return false;}
            bool powered;
            if(!physicalAssets.TryProductionPower(siteId,out powered)||!powered)
            {say("Power the live launch complex before ordering a voyage. No credits charged.");return false;}
            int role=GalaxyExpeditions.Lander,planetStart=4;
            if(args[4].Equals("CARRIER",StringComparison.OrdinalIgnoreCase))
            {role=GalaxyExpeditions.GridCarrier;planetStart++;}
            else if(args[4].Equals("DROPSHIP",StringComparison.OrdinalIgnoreCase))
            {role=GalaxyExpeditions.Dropship;planetStart++;}
            else if(args[4].Equals("LANDER",StringComparison.OrdinalIgnoreCase))planetStart++;
            if(args.Length-planetStart<2){say("Choose a destination planet and sector.");return false;}
            string name=string.Join(" ",args,planetStart,args.Length-planetStart-1);
            long worldId;
            var target=long.TryParse(name,out worldId)?GalaxyCampaignRules.Find(State,worldId):
                State.Worlds.Find(w=>w.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
            if(target==null){say("Planet not found in this campaign.");return false;}
            var copy=GalaxyCampaignRules.Copy(State);
            GalaxyExpedition order;
            string failure=GalaxyExpeditions.Queue(copy,owner,siteId,target.Id,sector-1,role,
                prefab=>prefab==GalaxyExpeditions.Prefab(role)&&(role==GalaxyExpeditions.Lander?GalaxyPhysicalAssets.ColonyLanderAvailable():
                    GalaxyPhysicalAssets.CargoCarrierAvailable(role)),out order,DebugFreeShipOrders);
            if(failure!=null){say(failure+" No credits charged.");return false;}
            CommitRecon(copy);
            say(VoyageClass(role)+" #"+order.Id+
                " assembled at your launch complex. Check /cq voyage list.");
            return true;
        }
    }
}
