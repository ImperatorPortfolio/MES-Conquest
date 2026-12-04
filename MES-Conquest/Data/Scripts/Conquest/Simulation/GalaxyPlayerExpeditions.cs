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
                    say("Expedition #"+route.Id+" / "+destination.Name+" sector "+(route.DestinationCell+1)+
                        " / "+GalaxyExpeditions.Status(route));count++;
                }
                if(count==0)say("No active expedition. /cq voyage order LAUNCH-SITE-ID PLANET SECTOR");
                return;
            }
            if(action=="order")
            {
                OrderColonyVoyage(args,owner);return;
            }
            long id;
            if(args.Length!=4||!long.TryParse(args[3],out id))
            {say("/cq voyage list | commission ID | depart ID | land ID | complete ID | abandon ID");return;}
            var copy=GalaxyCampaignRules.Copy(State);
            var order=copy.Expeditions.Find(x=>x.Id==id&&x.Owner==owner&&x.Kind==GalaxyExpeditions.Lander);
            if(order==null){say("No colony voyage with that ID belongs to your faction.");return;}
            if(action=="abandon")
            {
                if(!GalaxyExpeditions.AbandonColony(copy,owner,id)){say("No active colony voyage to abandon.");return;}
                CommitRecon(copy);say("Expedition abandoned. No refund; any surviving lander remains yours.");return;
            }
            if(action=="commission")
            {
                if(!GalaxyExpeditions.AwaitingCommission(order))
                {say(GalaxyExpeditions.Status(order));return;}
                long carrier;
                string failure=physicalAssets.CommissionColonyLander(copy,order,PlayerPosition,out carrier);
                if(failure!=null){say(failure);return;}
                if(!GalaxyExpeditions.Commission(copy,id,carrier,(prefab,gridId)=>
                    {
                        IMyCubeGrid grid;
                        return prefab==GalaxyExpeditions.Prefab(order.Kind)&&physicalAssets.ColonyCarrier(gridId,order,out grid);
                    }))
                {say("The lander has not been commissioned. Return to the launch complex.");return;}
                CommitRecon(copy);
                say("Colony lander #"+id+" ready. Board it, clear the launch site, then use /cq voyage depart "+id+".");return;
            }
            if(action=="depart")
            {
                string failure=GalaxyExpeditions.Launch(copy,owner,id,0,
                    (carrier,cargo)=>cargo==0&&physicalAssets.ColonyDeparted(copy,order,carrier));
                if(failure!=null){say(failure);return;}
                CommitRecon(copy);
                say("Departure recorded. Fly to the target sector and use /cq voyage land "+id+".");return;
            }
            if(action=="land"||action=="complete")
            {
                Vector3D position;
                if(!physicalAssets.ColonyLanded(copy,order,order.Carrier,order.Destination,order.DestinationCell,out position))
                {say("You must be with this expedition's stationary lander on solid ground in the target sector.");return;}
                if(action=="land")
                {
                    if(!GalaxyExpeditions.RecordLanding(copy,id,(carrier,world,cell)=>
                        carrier==order.Carrier&&world==order.Destination&&cell==order.DestinationCell))
                    {say(GalaxyExpeditions.Status(order));return;}
                    CommitRecon(copy);
                    say("Landing recorded. Establish a powered AI Core near the lander, then use /cq voyage complete "+id+".");return;
                }
                if(!GalaxyExpeditions.Complete(copy,id,position,(carrier,cargo,world,cell)=>
                    carrier==order.Carrier&&cargo==0&&world==order.Destination&&cell==order.DestinationCell))
                {say("A powered faction Core within 1 km of this lander is required. Check territory ownership and HQ spacing.");return;}
                CommitRecon(copy);
                say("Colony established. The regional HQ is now on the campaign map.");return;
            }
            say("/cq voyage list | commission ID | depart ID | land ID | complete ID | abandon ID");
        }

        private void OrderColonyVoyage(string[] args,int owner)
        {
            long siteId;int sector;
            if(args.Length<6||!long.TryParse(args[3],out siteId)||
                !int.TryParse(args[args.Length-1],out sector)||sector<1||sector>TerritorialControl.Count)
            {say("Use /cq voyage order LAUNCH-SITE-ID PLANET SECTOR.");return;}
            if(GalaxyExpeditions.PlayerVoyageActive(State,owner))
            {say("Complete your current expedition before ordering another.");return;}
            var site=State.Operations.Find(x=>x.Id==siteId&&x.Owner==owner&&x.Kind==(int)InstallationKind.OrbitalPort);
            Vector3D launch;
            if(site==null||!physicalAssets.IsMaterialized(siteId)||!physicalAssets.TryFixedPosition(siteId,out launch)||
                Vector3D.DistanceSquared(launch,PlayerPosition)>4500*4500)
            {say("Visit your live launch complex to order a colony lander.");return;}
            string name=string.Join(" ",args,4,args.Length-5);
            long worldId;
            var target=long.TryParse(name,out worldId)?GalaxyCampaignRules.Find(State,worldId):
                State.Worlds.Find(w=>w.Name.Equals(name,StringComparison.OrdinalIgnoreCase));
            if(target==null){say("Planet not found in this campaign.");return;}
            var copy=GalaxyCampaignRules.Copy(State);
            GalaxyExpedition order;
            string failure=GalaxyExpeditions.Queue(copy,owner,siteId,target.Id,sector-1,GalaxyExpeditions.Lander,
                prefab=>prefab==GalaxyExpeditions.Prefab(GalaxyExpeditions.Lander)&&GalaxyPhysicalAssets.ColonyLanderAvailable(),out order);
            if(failure!=null){say(failure+" No credits charged.");return;}
            CommitRecon(copy);
            say("Colony lander #"+order.Id+" queued at your launch complex. Check /cq voyage list.");
        }
    }
}
