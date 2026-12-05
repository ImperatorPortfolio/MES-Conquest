using System;
using Sandbox.Definitions;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyCampaignRuntime
    {
        internal bool CanCancelRecruitment()
        {
            var session=Sandbox.ModAPI.MyAPIGateway.Session;
            var player=session==null?null:session.Player;
            var faction=player==null||session.Factions==null?null:session.Factions.TryGetPlayerFaction(player.IdentityId);
            return player!=null&&faction!=null&&faction.FounderId==player.IdentityId&&ReconCanOrder(ReconOwner());
        }

        internal void CancelRecruitment(long id)
        {
            if(!CanCancelRecruitment()){say("Only the faction founder on the campaign host can cancel a paid job.");return;}
            int owner=ReconOwner();
            var copy=GalaxyCampaignRules.Copy(State);
            long refund;
            string failure=GalaxyProduction.Cancel(copy,owner,id,out refund);
            if(failure!=null){say(failure);return;}
            CommitRecon(copy);
            say("Production #"+id+" cancelled. Refunded "+refund.ToString("N0")+" campaign SC for unfinished work.");
        }

        internal void RecruitAt(long site,string code)
        {RecruitmentChat(new[]{"/cq","recruit",site.ToString(),code});}
        private void RecruitmentChat(string[] args)
        {
            long id;
            if(args.Length==4&&args[2].Equals("cancel",StringComparison.OrdinalIgnoreCase)&&long.TryParse(args[3],out id))
            {CancelRecruitment(id);return;}
            if(args.Length<3||args.Length>4||!long.TryParse(args[2],out id))
            {say("Use /cq recruit SITE-ID [ROLE], or /cq recruit cancel JOB-ID.");return;}
            int owner=ReconOwner();
            if(!ReconCanOrder(owner)){say("Production orders require your player faction and the campaign host.");return;}
            var site=State.Operations.Find(x=>x.Id==id&&x.Owner==owner&&GalaxyOperations.Facility(x));
            if(site==null){say("That production site is not owned by your faction.");return;}
            var world=GalaxyCampaignRules.Find(State,site.World);
            if(world==null){say("The facility world is unavailable.");return;}
            var kind=(InstallationKind)site.Kind;
            int level=GalaxyFacilityBalance.Level(site);
            if(args.Length==3)
            {
                say(AssetCatalogue.Get(kind).Name+" #"+site.Id+" | "+GalaxyProduction.Jobs(State,site.Id,site.World,owner,site.Home)+
                    " queued, "+GalaxyProduction.Slots(kind,level)+" concurrent slots | "+GalaxyProduction.Roster(kind,level,true));
                foreach(var job in State.Operations)
                    if(GalaxyProduction.Pending(job)&&job.ProductionSite==site.Id&&job.Owner==owner)
                        say("#"+job.Id+" "+GalaxyOperations.Name(job)+" | "+job.ProductionWork+" work rounds left. Cancel refund: "+GalaxyProduction.CancelRefund(job).ToString("N0")+" SC.");
                return;
            }
            var recipe=GalaxyProduction.Find(args[3]);
            if(recipe==null||!recipe.At(kind)){say("This facility cannot produce that role. Use /cq recruit "+site.Id+" to see its roster.");return;}
            if(recipe.Kind>=0||!recipe.Player){say(recipe.Name+" is not deployable by players yet. No credits charged.");return;}
            if(recipe.Kind==GalaxyOperations.Troops)
            {
                string blocked=GalaxyPhysicalAssets.PlayerTroopDeploymentBlocker(State.Factions[owner].NativeId,recipe.Prefab);
                if(blocked!=null){say(blocked+" No credits charged.");return;}
            }
            Vector3D position;
            if(!physicalAssets.TryFixedPosition(site.Id,out position)||Vector3D.DistanceSquared(position,PlayerPosition)>4500*4500)
            {say("Visit the verified facility before placing a production order.");return;}
            if((recipe.Kind==GalaxyOperations.OrbitalEscort||recipe.Kind==GalaxyOperations.FleetTender)&&!physicalAssets.ShipyardPowered(site.Id))
            {say("Power the live shipyard utility dock to commission an orbital ship. No credits charged.");return;}
            bool powered;
            if(!physicalAssets.TryProductionPower(site.Id,out powered)||!powered)
            {say("The live production grid needs power before taking an order. No credits charged.");return;}
            var planet=Surface(site.World);
            if((recipe.Kind==GalaxyOperations.Escort||recipe.Kind==GalaxyOperations.LightAttack||recipe.Kind==GalaxyOperations.HeavyAssault||recipe.Kind==GalaxyOperations.SiegeBomber||recipe.Kind==GalaxyOperations.RecoveryCraft||recipe.Kind==GalaxyOperations.Interceptor)&&(!world.AtmosphericWings||planet==null||planet.Entity.GetAirDensity(position)<.60))
            {say("This airframe needs a dense atmosphere at its production site. No credits charged.");return;}
            if(recipe.Kind!=GalaxyOperations.Scout)
            {
                var prefab=MyDefinitionManager.Static.GetPrefabDefinition(recipe.Prefab);
                if(prefab==null||prefab.CubeGrids==null||prefab.CubeGrids.Length!=1)
                {say("No compatible "+recipe.Name+" prefab is installed. No credits charged.");return;}
            }
            if(!GalaxyOperations.PlayerUnitRoom(State,world,owner,recipe.Kind))
            {say("Your faction has reached field capacity for this unit on this planet.");return;}
            Vector3D pad=Vector3D.Zero,bedside=Vector3D.Zero;
            long padEntity=0;
            Sandbox.ModAPI.IMyShipConnector scoutPad=null;
            Sandbox.ModAPI.IMyCryoChamber scoutBed=null;
            if(recipe.Kind==GalaxyOperations.Scout)
            {
                var connector=GalaxyScoutField.FindPad(PlayerPosition,250,State.Factions[owner].NativeId);
                if(connector==null){say("Set Conquest Purpose to Scout Pad on a powered upward-facing connector within 250 m.");return;}
                pad=connector.GetPosition();padEntity=connector.EntityId;
                var delta=pad-world.Centre;
                if(delta.LengthSquared()<1||Vector3D.Dot(connector.WorldMatrix.Forward,Vector3D.Normalize(delta))<.90||
                    TerritorialControl.Region(Vector3D.Normalize(delta))!=site.Home)
                {say("The upward-facing scout pad must be in this facility's sector.");return;}
                var blocked=physicalAssets.PrepareScoutPair(State,State.Factions[owner].NativeId,connector,0,out scoutBed,out bedside);
                if(blocked!=null){say(blocked+" No credits charged.");return;}
                scoutPad=connector;position=pad;
            }
            var copy=GalaxyCampaignRules.Copy(State);
            var target=copy.Operations.Find(x=>x.Id==id);
            GalaxyOperation unit;
            string failure=GalaxyProduction.Queue(copy,GalaxyCampaignRules.Find(copy,site.World),owner,site.Home,target,recipe,true,position,out unit,DebugFreeShipOrders);
            if(failure!=null){say(failure);return;}
            unit.ScoutPad=pad;unit.ScoutPadEntity=padEntity;
            CommitRecon(copy);
            if(scoutPad!=null)
            {
                var faction=copy.Factions[owner];
                physicalAssets.CompleteScoutPair(world.Id,faction.NativeId,MyAPIGateway.Session.Player.IdentityId,scoutPad,unit.Id,scoutBed);
                say("Scout #"+unit.Id+" ordered: Mk I to the Scout Pad, then pilot to the Scout Bed.");
            }
            else say(recipe.Name+" #"+unit.Id+" ready to deploy from "+AssetCatalogue.Get(kind).Name+" #"+site.Id+".");
        }
    }
}
