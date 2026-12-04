using System;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyCampaignRuntime
    {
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
                    say("Expedition #"+route.Id+" / "+(route.Kind==GalaxyExpeditions.Lander?"Colony lander":"Grid carrier")+" / "+destination.Name+" sector "+(route.DestinationCell+1)+
                        " / "+GalaxyExpeditions.Status(route));count++;
                }
                if(count==0)say("No active expedition. /cq voyage order LAUNCH-SITE-ID [LANDER|CARRIER] PLANET SECTOR");
                return;
            }
            if(action=="order")
            {
                OrderPlayerVoyage(args,owner);return;
            }
            long id;
            if(args.Length<4||args.Length>5||!long.TryParse(args[3],out id)||args.Length==5&&action!="depart")
            {say("/cq voyage list | commission ID | depart ID | land ID | complete ID | abandon ID");return;}
            var copy=GalaxyCampaignRules.Copy(State);
            var order=copy.Expeditions.Find(x=>x.Id==id&&x.Owner==owner&&(x.Kind==GalaxyExpeditions.Lander||x.Kind==GalaxyExpeditions.GridCarrier));
            if(order==null){say("No supported voyage with that ID belongs to your faction.");return;}
            bool colony=order.Kind==GalaxyExpeditions.Lander;
            if(action=="abandon")
            {
                if(!GalaxyExpeditions.AbandonBeforeCargo(copy,owner,id)){say("No active voyage without embarked cargo to abandon.");return;}
                CommitRecon(copy);say("Expedition abandoned. No refund; any surviving ship remains yours.");return;
            }
            if(action=="commission")
            {
                if(colony?!GalaxyExpeditions.AwaitingCommission(order):!GalaxyExpeditions.AwaitingCargoCommission(order))
                {say(GalaxyExpeditions.Status(order));return;}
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
                    "Atlas carrier #"+id+" ready. Dock the funded grid to its payload clamp, board, clear the launch site, then /cq voyage depart "+id+" ASSET-ID.");return;
            }
            if(action=="depart")
            {
                long cargoId=0;
                if(colony&&args.Length!=4||!colony&&(args.Length!=5||!long.TryParse(args[4],out cargoId)||cargoId<=0))
                {say(colony?"Use /cq voyage depart "+id+".":"Use /cq voyage depart "+id+" ASSET-ID.");return;}
                string failure=GalaxyExpeditions.Launch(copy,owner,id,cargoId,(carrier,cargo)=>
                {
                    if(colony)return cargo==0&&physicalAssets.ColonyDeparted(copy,order,carrier);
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
                        "Landing recorded. Release the docked grid within 200 m, then /cq voyage complete "+id+".");return;
                }
                if(!GalaxyExpeditions.Complete(copy,id,position,(carrier,cargo,world,cell)=>
                    carrier==order.Carrier&&world==order.Destination&&cell==order.DestinationCell&&
                    (colony?cargo==0:physicalAssets.GridCargoReleased(copy,order,carrier,cargo,world,cell))))
                {say(colony?"A powered faction Core within 1 km of this lander is required. Check territory ownership and HQ spacing.":
                    "Release the original grid near this carrier and a supplied destination installation.");return;}
                CommitRecon(copy);
                say(colony?"Colony established. The regional HQ is now on the map.":
                    "Grid delivered. The same unit is now posted to the destination sector.");return;
            }
            say("/cq voyage list | commission ID | depart ID | land ID | complete ID | abandon ID");
        }

        private void OrderPlayerVoyage(string[] args,int owner)
        {
            long siteId;int sector;
            if(args.Length<6||!long.TryParse(args[3],out siteId)||
                !int.TryParse(args[args.Length-1],out sector)||sector<1||sector>TerritorialControl.Count)
            {say("Use /cq voyage order LAUNCH-SITE-ID [LANDER|CARRIER] PLANET SECTOR.");return;}
            if(GalaxyExpeditions.PlayerVoyageActive(State,owner))
            {say("Complete your current expedition before ordering another.");return;}
            var site=State.Operations.Find(x=>x.Id==siteId&&x.Owner==owner&&x.Kind==(int)InstallationKind.OrbitalPort);
            Vector3D launch;
            if(site==null||!physicalAssets.IsMaterialized(siteId)||!physicalAssets.TryFixedPosition(siteId,out launch)||
                Vector3D.DistanceSquared(launch,PlayerPosition)>4500*4500)
            {say("Visit your live launch complex to order a colony lander.");return;}
            int role=GalaxyExpeditions.Lander,planetStart=4;
            if(args[4].Equals("CARRIER",StringComparison.OrdinalIgnoreCase))
            {role=GalaxyExpeditions.GridCarrier;planetStart++;}
            else if(args[4].Equals("LANDER",StringComparison.OrdinalIgnoreCase))planetStart++;
            if(args.Length-planetStart<2){say("Choose a destination planet and sector.");return;}
            string name=string.Join(" ",args,planetStart,args.Length-planetStart-1);
            long worldId;
            var target=long.TryParse(name,out worldId)?GalaxyCampaignRules.Find(State,worldId):
                State.Worlds.Find(w=>w.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
            if(target==null){say("Planet not found in this campaign.");return;}
            var copy=GalaxyCampaignRules.Copy(State);
            GalaxyExpedition order;
            string failure=GalaxyExpeditions.Queue(copy,owner,siteId,target.Id,sector-1,role,
                prefab=>prefab==GalaxyExpeditions.Prefab(role)&&(role==GalaxyExpeditions.Lander?GalaxyPhysicalAssets.ColonyLanderAvailable():
                    GalaxyPhysicalAssets.CargoCarrierAvailable(role)),out order);
            if(failure!=null){say(failure+" No credits charged.");return;}
            CommitRecon(copy);
            say((role==GalaxyExpeditions.Lander?"Colony lander #":"Grid carrier #")+order.Id+
                " queued at your launch complex. Check /cq voyage list.");
        }
    }
}
