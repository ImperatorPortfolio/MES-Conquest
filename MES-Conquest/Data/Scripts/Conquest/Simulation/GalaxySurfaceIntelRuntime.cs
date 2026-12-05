using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyCampaignRuntime
    {
        private bool revealSurfaceForAdmin,nativeCreativeTools;
        private int nextCreativeToolsRead;
        private ulong creativeToolsUser;
        internal bool CanManageFog {get{return CheckFogAccess(false);}}

        private bool CheckFogAccess(bool refresh)
        {
            var session=MyAPIGateway.Session;
            var player=session==null?null:session.Player;
            if(player==null||!CanAdmin)return false;
            if(session.CreativeMode)return true;
            if(refresh||frame>=nextCreativeToolsRead||creativeToolsUser!=player.SteamUserId)
            {
                creativeToolsUser=player.SteamUserId;
                nextCreativeToolsRead=frame+300;
                nativeCreativeTools=false;
                try
                {
                    // Offline saves can carry Alt+F10 state on the player builder rather
                    // than the session-wide list. Read both from the in-memory checkpoint.
                    var checkpoint=session.GetCheckpoint("Conquest creative access");
                    nativeCreativeTools=HasNativeCreativeTools(checkpoint,creativeToolsUser);
                }
                catch(Exception e){log("GALAXY ADMIN Creative Tools check unavailable: "+e.Message);}
            }
            return nativeCreativeTools;
        }

        private static bool HasNativeCreativeTools(VRage.Game.MyObjectBuilder_Checkpoint checkpoint,ulong user)
        {
            if(checkpoint==null)return false;
            if(checkpoint.CreativeTools!=null&&checkpoint.CreativeTools.Contains(user))return true;
            if(checkpoint.AllPlayersData==null)return false;
            var players=checkpoint.AllPlayersData.Dictionary;
            if(players==null)return false;

            VRage.Game.MyObjectBuilder_Player player;
            if(players.TryGetValue(new VRage.Game.MyObjectBuilder_Checkpoint.PlayerId(user,0),out player)&&
                player!=null&&player.CreativeToolsEnabled)return true;
            var multiplayer=MyAPIGateway.Multiplayer;
            return multiplayer!=null&&multiplayer.IsServer&&!multiplayer.MultiplayerActive&&
                players.TryGetValue(new VRage.Game.MyObjectBuilder_Checkpoint.PlayerId(0,0),out player)&&
                player!=null&&player.CreativeToolsEnabled;
        }

        // Display-only and session-local. Exploration sampling and saves never use this flag.
        internal bool SurfaceFogEnabled {get{return !revealSurfaceForAdmin||!CanManageFog;}}
        internal void RefreshFogAccess()
        {if(!CheckFogAccess(true))revealSurfaceForAdmin=false;}
        internal void ToggleSurfaceFog()
        {
            if(!CheckFogAccess(true)){revealSurfaceForAdmin=false;return;}
            revealSurfaceForAdmin=!revealSurfaceForAdmin;
        }

        private const string FogSaveKey="MES_CONQUEST_SURFACE_INTEL_V1";
        private GalaxyFogSave fogMemory;
        private long fogObserver;
        private bool fogDirty,fogSaveFailed;
        private readonly Dictionary<long,GalaxyFogView> fogWorlds=new Dictionary<long,GalaxyFogView>();
        private readonly HashSet<long> fogTouched=new HashSet<long>();

        private void LoadFog()
        {
            if(fogMemory!=null)return;
            try
            {
                string xml;
                if(MyAPIGateway.Utilities.GetVariable<string>(FogSaveKey,out xml))
                    fogMemory=MyAPIGateway.Utilities.SerializeFromXML<GalaxyFogSave>(xml);
            }
            catch(Exception e){fogSaveFailed=true;log("GALAXY INTEL archive preserved after read error: "+e.Message);}
            if(fogMemory==null)fogMemory=new GalaxyFogSave();
            if(fogMemory.Worlds==null)fogMemory.Worlds=new List<GalaxyFogMemory>();
        }

        private void FlushFog()
        {
            if(!fogDirty||fogSaveFailed||fogMemory==null)return;
            try
            {
                MyAPIGateway.Utilities.SetVariable<string>(FogSaveKey,MyAPIGateway.Utilities.SerializeToXML(fogMemory));
                fogDirty=false;
            }
            catch(Exception e){fogSaveFailed=true;log("GALAXY INTEL could not save: "+e.Message);}
        }

        private void SetFogObserver()
        {
            var session=MyAPIGateway.Session;
            var player=session==null?null:session.Player;
            int owner=ReconOwner();
            long id=owner>=0?State.Factions[owner].NativeId:player==null?0:-player.IdentityId;
            if(id==fogObserver)return;
            fogObserver=id;fogWorlds.Clear();
        }

        internal GalaxyFogView SurfaceIntel(long world)
        {
            LoadFog();SetFogObserver();
            GalaxyFogView view;
            if(fogWorlds.TryGetValue(world,out view))return view;
            var memory=fogMemory.Worlds.Find(x=>x.Faction==fogObserver&&x.World==world)??new GalaxyFogMemory{Faction=fogObserver,World=world};
            if(fogObserver>0&&memory.Chart==null)
            {
                var player=MyAPIGateway.Session.Player;
                var personal=player==null?null:fogMemory.Worlds.Find(x=>x.Faction==-player.IdentityId&&x.World==world);
                if(personal!=null&&personal.Chart!=null)
                {
                    memory.Chart=(byte[])personal.Chart.Clone();
                    if(personal.Contacts!=null)memory.Contacts.AddRange(personal.Contacts);
                    fogMemory.Worlds.Add(memory);fogDirty=true;
                }
            }
            view=new GalaxyFogView(memory);fogWorlds.Add(world,view);return view;
        }

        private static bool FogSurfacePosition(GalaxyWorld world,Vector3D point)
        {return Math.Abs(Vector3D.Distance(point,world.Centre)-world.Radius)<=6000;}

        private void FogWatch(GalaxyWorld world,Vector3D offset,double metres)
        {
            var view=SurfaceIntel(world.Id);
            if(fogTouched.Add(world.Id))view.Begin();
            view.WatchArea(offset,world.Radius,metres);
        }

        private void RecordSimulatedScoutSurvey(long worldId,Vector3D direction)
        {
            var world=GalaxyCampaignRules.Find(State,worldId);
            if(world==null)return;
            LoadFog();SetFogObserver();
            if(fogObserver==0)return;
            var view=SurfaceIntel(worldId);
            if(!view.RememberSurvey(world,direction,1500))return;
            if(!fogMemory.Worlds.Contains(view.Memory))fogMemory.Worlds.Add(view.Memory);
            fogDirty=true;
        }

        private void UpdateSurfaceIntel()
        {
            if(revealSurfaceForAdmin&&!CanManageFog)revealSurfaceForAdmin=false;
            var session=MyAPIGateway.Session;
            if(State==null||session==null||session.Player==null)return;
            LoadFog();SetFogObserver();fogTouched.Clear();
            if(fogObserver==0)return;
            int owner=ReconOwner();
            var local=PlayerWorld;
            if(local!=null&&session.Player.Character!=null&&!session.Player.Character.IsDead&&FogSurfacePosition(local,PlayerPosition))
                FogWatch(local,PlayerPosition-local.Centre,2500);
            if(owner>=0)
            {
                foreach(var h in State.Sites)
                {
                    if(h.Owner!=owner)continue;
                    var world=GalaxyCampaignRules.Find(State,h.World);
                    if(world!=null)FogWatch(world,streamer.Position(h)-world.Centre,4000);
                }
                foreach(var a in State.Anchors)
                {
                    if(a.Owner!=owner||a.Cell<0||!a.Online)continue;
                    var world=GalaxyCampaignRules.Find(State,a.World);
                    if(world!=null)FogWatch(world,a.Position-world.Centre,2500);
                }
                foreach(var a in State.Operations)
                {
                    if(a.Owner!=owner||a.Ready>State.Turn||a.Disabled||a.OrePending||a.Standby||
                        a.NativeProductionPowerOff||GalaxyProduction.Pending(a)||GalaxyExpeditions.HoldsCargo(State,a.Id))continue;
                    var world=GalaxyCampaignRules.Find(State,a.World);
                    if(world==null)continue;
                    if(GalaxyOperations.Facility(a))
                    {
                        Vector3D position;
                        if(physicalAssets.TryFixedPosition(a.Id,out position))FogWatch(world,position-world.Centre,2500);
                        continue;
                    }
                    Vector3D live;
                    if(physicalAssets.TryLiveOperationPosition(a.Id,out live)&&FogSurfacePosition(world,live))
                        FogWatch(world,live-world.Centre,a.Kind==GalaxyOperations.Scout?3500:2000);
                }
            }
            foreach(var pair in fogWorlds)
            {
                var world=GalaxyCampaignRules.Find(State,pair.Key);
                var view=pair.Value;
                if(world==null)continue;
                if(fogTouched.Contains(world.Id))ObserveContacts(world,view,owner);
                else if(view.HasLive)view.Begin();
                else continue;
                if(!view.Finish(world))continue;
                if(!fogMemory.Worlds.Contains(view.Memory))fogMemory.Worlds.Add(view.Memory);
                fogDirty=true;
            }
        }

        private void ObserveContacts(GalaxyWorld world,GalaxyFogView view,int owner)
        {
            int turn=State.Turn;
            foreach(var h in State.Sites)
                if(h.World==world.Id&&h.Owner!=owner)
                    view.Observe("HQ/"+h.Cell,State.Factions[h.Owner].Tag+" headquarters","Tier "+h.Level,h.Owner,0,
                        streamer.Position(h)-world.Centre,turn);
            foreach(var a in State.Anchors)
                if(a.World==world.Id&&a.Cell>=0&&a.Owner!=owner&&GalaxyFronts.Site(State,world.Id,a.Cell)==null)
                    view.Observe("CORE/"+a.Core,State.Factions[a.Owner].Tag+" claim outpost",a.Online?"Core online":"Core offline",
                        a.Owner,0,a.Position-world.Centre,turn);
            foreach(var a in State.Operations)
            {
                if(a.World!=world.Id||a.Owner==owner||a.OrePending||a.Ready>turn||GalaxyProduction.Pending(a)||
                    GalaxyExpeditions.HoldsCargo(State,a.Id))continue;
                Vector3D position=Vector3D.Zero;
                bool fixedSite=GalaxyOperations.Facility(a);
                if(!fixedSite&&!physicalAssets.TryLiveOperationPosition(a.Id,out position))continue;
                var direction=fixedSite?PhysicalDirection(a,world,turn):position-world.Centre;
                view.Observe("OPS/"+a.Id,State.Factions[a.Owner].Tag+" "+GalaxyOperations.Name(a),
                    fixedSite?"Installation":"Mobile contact",a.Owner,fixedSite?0:1,direction,turn);
            }
            foreach(var battle in State.Sieges)
                if(battle.World==world.Id)
                {
                    var h=GalaxyFronts.Site(State,world.Id,battle.Cell);
                    var direction=h==null?TerritorialControl.Centre(battle.Cell):h.Position-world.Centre;
                    view.Observe("SIEGE/"+battle.Cell,"Contested sector "+(battle.Cell+1),
                        State.Factions[battle.Attacker].Tag+" vs "+State.Factions[battle.Defender].Tag+" / Hold "+battle.Progress,
                        battle.Attacker,2,direction,turn);
                }
        }

        private void RecordSurfaceChange(GalaxyCampaignSave next,GalaxyWorld world,int cell)
        {
            GalaxyFogView intel;
            if(!fogWorlds.TryGetValue(world.Id,out intel))return;
            int slot=world.Control[cell];
            var h=GalaxyFronts.Site(next,world.Id,cell);
            Vector3D direction=h==null?TerritorialControl.Centre(cell):h.Position-world.Centre;
            var evt=new GalaxyFogContact{Key="CONTROL/"+cell+"/"+next.Turn,Name="Sector "+(cell+1)+" changed control",
                Detail=slot<0?"Became unclaimed":next.Factions[slot].Name+" took control",
                Owner=slot,Kind=3,Direction=direction,Turn=next.Turn};
            if(!intel.RecordEvent(evt))return;
            if(!fogMemory.Worlds.Contains(intel.Memory))fogMemory.Worlds.Add(intel.Memory);
            fogDirty=true;
        }

        internal bool CanObserveAsset(GalaxyOperation op)
        {
            if(op.Owner==ReconOwner())return true;
            var world=State==null?null:GalaxyCampaignRules.Find(State,op.World);
            if(world==null)return false;
            var intel=SurfaceIntel(world.Id);
            Vector3D position;
            if(!GalaxyOperations.Facility(op))
                return physicalAssets.TryLiveOperationPosition(op.Id,out position)&&intel.IsLive(position-world.Centre);
            return intel.IsLive(PhysicalDirection(op,world,State.Turn));
        }

        internal string OrderScoutFromMap(long id,long world,Vector3D direction,bool sweep)
        {
            // Use the same host checks as chat and place the outcome beside the order.
            capturingFactionAction=true;factionActionResult=null;
            try{ScoutOrder(id,world,direction,sweep);return factionActionResult;}
            finally{capturingFactionAction=false;}
        }
    }
}
