using System;
using System.Collections.Generic;
using System.Globalization;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Ingame;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyCampaignRuntime
    {
        internal int ReconOwner()
        {
            var session=MyAPIGateway.Session;
            var p=session==null?null:session.Player;
            var f=p==null?null:session.Factions.TryGetPlayerFaction(p.IdentityId);
            return State==null||f==null?-1:GalaxyFronts.Slot(State,f.FactionId);
        }

        private bool ReconCanOrder(int owner)
        {
            return State!=null&&draft==null&&State.Winner<0&&owner>=0&&State.Factions[owner].Player&&
                (MyAPIGateway.Multiplayer==null||MyAPIGateway.Multiplayer.IsServer);
        }

        internal bool CanSeeScout(GalaxyOperation op)
        {
            int owner=ReconOwner();
            return op.Owner==owner||physicalAssets.ScoutInVisualRange(op.Id,PlayerPosition);
        }

        internal long OwnScout(long world)
        {
            int owner=ReconOwner();
            var op=State==null?null:State.Operations.Find(x=>x.World==world&&x.Owner==owner&&x.Kind==GalaxyOperations.Scout&&
                !GalaxyExpeditions.HoldsCargo(State,x.Id));
            return op==null?0:op.Id;
        }

        private void CommitRecon(GalaxyCampaignSave copy)
        {GalaxyCampaignRules.Validate(copy);Persist(copy);State=copy;}

        internal void AssertScoutState(long id,int expected,Action<GalaxyCampaignSave,GalaxyWorld,GalaxyOperation> update)
        {
            var op=State==null?null:State.Operations.Find(x=>x.Id==id&&x.Kind==GalaxyOperations.Scout);
            if(op==null||GalaxyExpeditions.HoldsCargo(State,id)||GalaxyScout.Phase(op)!=expected)return;
            var copy=GalaxyCampaignRules.Copy(State);
            var scout=copy.Operations.Find(x=>x.Id==id);
            var world=GalaxyCampaignRules.Find(copy,scout.World);
            update(copy,world,scout);CommitRecon(copy);
            log("GALAXY SCOUT "+id+" "+GalaxyScout.Status(scout,copy.Turn));
            if(copy.Factions[scout.Owner].Player&&(
                expected==GalaxyScout.Observe||expected==GalaxyScout.Return||expected==GalaxyScout.Service))
                say("Scout #"+id+" | "+GalaxyScout.Status(scout,copy.Turn));
        }

        internal void RecordScoutDock(long id,string status)
        {log("GALAXY SCOUT "+id+" docking: "+status);}

        internal void RecordScoutAttitude(long id,int phase,int tick,string hull,string controller,string lift,string speed)
        {log("GALAXY SCOUT "+id+" attitude phase="+phase+" tick="+tick+" hullUp="+hull+" remoteUp="+controller+" liftN="+lift+" speed="+speed);}

        internal void StreamScoutOut(long id,Vector3D last,bool functional)
        {
            var a=State==null?null:State.Operations.Find(x=>x.Id==id&&x.Kind==GalaxyOperations.Scout);
            if(a==null)return;
            int phase=GalaxyScout.Phase(a);
            if(phase==GalaxyScout.Ready||phase==GalaxyScout.Service)return;
            AssertScoutState(id,phase,(state,w,scout)=>
            {
                var point=Vector3D.Normalize(last-w.Centre);
                if(phase==GalaxyScout.Return||!functional)
                    GalaxyScout.Recall(scout,w,state.Turn,point,!functional?"Equipment offline at stream-out":scout.ScoutCondition);
                else GalaxyScout.Leg(scout,w,state.Turn,point,false);
            });
        }

        internal string RecruitScoutAtBase()
        {
            int owner=ReconOwner();
            if(!ReconCanOrder(owner))return "Scout recruitment requires an active player faction and the campaign host.";
            var world=PlayerWorld;
            var player=MyAPIGateway.Session.Player;
            if(world==null||player==null)return "Go to your base on a planet first.";
            var faction=State.Factions[owner];
            long ship=OwnScout(world.Id);
            var active=State.Operations.Find(x=>x.Id==ship&&x.Owner==owner&&x.Kind==GalaxyOperations.Scout);
            var pad=active!=null&&active.ScoutPadEntity!=0?
                GalaxyScoutField.FindPad(active.ScoutPad,12,faction.NativeId,active.ScoutPadEntity):
                GalaxyScoutField.FindPad(PlayerPosition,250,faction.NativeId);
            if(pad==null||Vector3D.DistanceSquared(pad.GetPosition(),PlayerPosition)>250*250)
                return "Go within 250 m of your assigned Scout Pad.";
            var up=Vector3D.Normalize(pad.GetPosition()-world.Centre);
            if(Vector3D.Dot(pad.WorldMatrix.Forward,up)<.90||
                !State.Sites.Exists(x=>x.Owner==owner&&x.World==world.Id&&x.Cell==TerritorialControl.Region(up)))
                return "Use an upward-facing Scout Pad in your HQ sector.";
            return physicalAssets.RecruitScoutPerson(State,world.Id,faction.NativeId,player.IdentityId,pad,ship);
        }

        internal string ScoutCrewStatus(long world,int owner,long ship)
        {return State==null||owner<0?"No scout crew recruited":physicalAssets.ScoutPersonStatus(State,world,State.Factions[owner].NativeId,ship);}

        internal void ScoutOrder(long id,long worldId,Vector3D direction)
        {
            int owner=ReconOwner();
            if(!ReconCanOrder(owner)){say("Scout orders require an active player faction and the campaign host.");return;}
            var op=State.Operations.Find(x=>x.Id==id&&x.World==worldId&&x.Owner==owner&&x.Kind==GalaxyOperations.Scout);
            if(op==null||GalaxyExpeditions.HoldsCargo(State,id)||!GalaxyScout.IsOwnReady(op,State.Turn)){say("Select your commissioned, ready scout that is not in transport.");return;}
            var w=GalaxyCampaignRules.Find(State,worldId);
            if(w==null||direction.LengthSquared()<.1)return;
            direction=Vector3D.Normalize(direction);
            int cell=TerritorialControl.Region(direction),target=w.Control[cell];
            if(ForecastFrontier.Distance(GalaxyScout.Home(op),direction,w.Radius)>Math.Min(w.Radius*1.65,110000))
            {say("That destination is outside this scout's range.");return;}
            if(target>=0&&target!=owner&&State.Diplomacy[owner*State.Factions.Count+target]<0&&
                !GalaxyOperations.Operational(State,w,owner,InstallationKind.IntelligenceCenter))
            {say("Scouting hostile sectors requires an operational Intelligence Centre.");return;}
            if(!GalaxyScout.CanFund(State.Factions[owner],op,GalaxyScout.Upkeep))
            {say("Scout sortie needs 2,000 campaign credits or remaining starter sortie allowance.");return;}
            var crewFailure=physicalAssets.AuthorizeScoutPerson(State,op);
            if(crewFailure!=null){say(crewFailure);return;}
            AssertScoutState(id,GalaxyScout.Ready,(s,world,a)=>GalaxyScout.Dispatch(a,world,s.Turn,cell,direction));
            say("Scout #"+id+" ordered to "+w.Name+" sector "+(cell+1)+". Crew boarding first.");
        }

        internal string AssignScoutHomePad(long id)
        {
            int owner=ReconOwner();
            if(!ReconCanOrder(owner))return "Scout orders require your player faction.";
            var scout=State.Operations.Find(x=>x.Id==id&&x.Owner==owner&&x.Kind==GalaxyOperations.Scout);
            if(scout==null||!GalaxyScout.IsOwnReady(scout,State.Turn)||GalaxyExpeditions.HoldsCargo(State,id))
                return "Only an idle scout can change its home pad.";
            var world=GalaxyCampaignRules.Find(State,scout.World);
            if(world==null||PlayerWorld!=world)return "Go to the scout's home world.";
            var pad=GalaxyScoutField.FindPad(PlayerPosition,250,State.Factions[owner].NativeId);
            if(pad==null)return "Set an owned station connector's Conquest Purpose to Scout Pad within 250 m.";
            var point=pad.GetPosition();
            var up=Vector3D.Normalize(point-world.Centre);
            if(Vector3D.Dot(pad.WorldMatrix.Forward,up)<.90||TerritorialControl.Region(up)!=scout.Home)
                return "The pad must face up and be in the scout's home sector.";
            var next=GalaxyCampaignRules.Copy(State);
            var order=next.Operations.Find(x=>x.Id==id);
            order.ScoutPad=point;order.ScoutPadEntity=pad.EntityId;order.ScoutHome=point-world.Centre;
            CommitRecon(next);physicalAssets.RestartScoutDocking(id);
            return "Scout #"+id+" assigned to "+pad.CustomName+".";
        }

        internal void RecallScout(long id)
        {
            int owner=ReconOwner();if(!ReconCanOrder(owner))return;
            var op=State.Operations.Find(x=>x.Id==id&&x.Owner==owner&&x.Kind==GalaxyOperations.Scout);
            if(op==null)return;
            int phase=GalaxyScout.Phase(op);
            if(phase!=GalaxyScout.Outbound&&phase!=GalaxyScout.Observe){say("That scout is not on an outbound or observation leg.");return;}
            var world=GalaxyCampaignRules.Find(State,op.World);
            var from=PhysicalDirection(op,world,State.Turn);
            AssertScoutState(id,phase,(s,w,a)=>GalaxyScout.Recall(a,w,s.Turn,from,"Recalled"));
            say("Scout #"+id+" recalled.");
        }

        internal bool ScoutBoardingWaypoint(long id)
        {
            int owner=ReconOwner();
            var op=State==null||owner<0?null:State.Operations.Find(x=>x.Id==id&&x.Owner==owner&&x.Kind==GalaxyOperations.Scout);
            if(op==null){say("No scout with that ID belongs to your faction.");return false;}
            Vector3D position;
            if(physicalAssets.TryLiveOperationPosition(id,out position))
                return mark(OperationName(op),OperationGpsKey(id),position);
            say("Scout #"+id+" has no live boarding GPS yet. "+physicalAssets.Status(op,State.Turn)+".");
            return false;
        }

        internal void NotifyScoutDeployed(GalaxyOperation op)
        {
            if(State==null||op.Owner!=ReconOwner())return;
            ScoutBoardingWaypoint(op.Id);
            say("Scout Mk I #"+op.Id+" deployed. It will dock automatically at its Scout Pad.");
        }

        internal bool ScoutReportWaypoint(long id)
        {
            int owner=ReconOwner();if(State==null||owner<0)return false;
            GalaxyReconReport report=null;
            foreach(var r in State.Recon)
                if(r.Owner==owner&&r.Scout==id&&(report==null||r.Turn>=report.Turn))report=r;
            if(report==null){say("This scout has not reported yet.");return false;}
            return mark("CQ Scout #"+id+" / Last report","Conquest scout report "+id,report.Fix);
        }

        internal string SectorReport(long world,int cell)
        {
            if(State==null)return null;
            var r=GalaxyScout.Latest(State,world,ReconOwner(),cell);
            if(r==null)return null;
            return (r.Expires<State.Turn?"Last known":r.ObservedLive?"Camera report":"Campaign report")+" R"+r.Turn+": "+
                r.Facilities+" facilities, "+r.Units+" units"+(string.IsNullOrEmpty(r.Contacts)?"":" / "+r.Contacts);
        }

        internal void ScoutChat(string[] args)
        {
            int owner=ReconOwner();
            string cmd=args.Length>2?args[2].ToLowerInvariant():"help";
            long id;
            if(cmd=="board"&&args.Length==4&&long.TryParse(args[3],out id)){ScoutBoardingWaypoint(id);return;}
            if(cmd=="gps"&&args.Length==4&&long.TryParse(args[3],out id)){ScoutReportWaypoint(id);return;}
            if(cmd=="recall"&&args.Length==4&&long.TryParse(args[3],out id)){RecallScout(id);return;}
                        if(cmd=="retrofit"&&args.Length==4&&long.TryParse(args[3],out id))
            {
                if(!ReconCanOrder(owner)){say("Scout orders require your player faction.");return;}
                var current=State.Operations.Find(x=>x.Id==id&&x.Owner==owner&&x.Kind==GalaxyOperations.Scout);
                if(current==null||GalaxyExpeditions.HoldsCargo(State,id)||!GalaxyScout.IsOwnReady(current,State.Turn))
                {say("Only your idle scout can be retrofitted.");return;}
                string failure=physicalAssets.RetireLegacyScout(State,current,PlayerPosition);
                say(failure??"Refitted Scout #"+id+" will appear on clear ground near its pad; the old hull is left as salvage.");return;
            }
            if(cmd=="release"&&args.Length==4&&long.TryParse(args[3],out id))
            {
                if(!ReconCanOrder(owner)){say("Scout orders require your player faction.");return;}
                var copy=GalaxyCampaignRules.Copy(State);
                var scout=copy.Operations.Find(x=>x.Id==id&&x.Owner==owner&&x.Kind==GalaxyOperations.Scout);
                if(scout==null||GalaxyExpeditions.HoldsCargo(copy,id)||!GalaxyScout.IsOwnReady(scout,copy.Turn))
                {say("Only your idle, deployed scout can be released from Conquest.");return;}
                string failure=physicalAssets.ReleasePlayerScout(State,scout,PlayerPosition);
                if(failure!=null){say(failure);return;}
                copy.Operations.Remove(scout);
                CommitRecon(copy);
                say("Scout #"+id+" released. The grid was kept; you can now order a replacement.");
                return;
            }
            if(cmd=="buy")
            {
                if(!ReconCanOrder(owner)){say("Scout orders require a player faction and the campaign host.");return;}
                var world=PlayerWorld;
                if(world==null){say("Go to your ground HQ to order a scout.");return;}
                var at=PlayerPosition;
                int cell=TerritorialControl.Region(Vector3D.Normalize(at-world.Centre));
                var home=State.Sites.Find(x=>x.Owner==owner&&x.World==world.Id&&x.Cell==cell);
                if(home==null){say("Stand in your HQ sector to order a scout.");return;}
                var pad=GalaxyScoutField.FindPad(at,250,State.Factions[owner].NativeId);
                if(pad==null||Vector3D.Dot(pad.WorldMatrix.Forward,Vector3D.Normalize(pad.GetPosition()-world.Centre))<.90){say("Set Conquest Purpose to Scout Pad on a powered, upward-facing connector on your faction station, within 250 m.");return;}
                if(TerritorialControl.Region(Vector3D.Normalize(pad.GetPosition()-world.Centre))!=home.Cell)
                {say("The scout pad must be inside your HQ sector.");return;}
                var copy=GalaxyCampaignRules.Copy(State);
                var existing=copy.Operations.Find(x=>x.Owner==owner&&x.World==world.Id&&x.Kind==GalaxyOperations.Scout);
                if(existing!=null)
                {{ScoutBoardingWaypoint(existing.Id);return;}}
                string fault;
                var a=GalaxyOperations.PlayerScout(copy,GalaxyCampaignRules.Find(copy,world.Id),owner,home,pad.GetPosition(),out fault,DebugFreeShipOrders);
                if(a==null){say("Scout order unavailable: "+fault);return;}
                a.ScoutPadEntity=pad.EntityId;
                                CommitRecon(copy);
                log("GALAXY SCOUT "+a.Id+" commissioned "+(a.ScoutAllowance>0?"starter":"paid")+" for "+copy.Factions[owner].Tag);
                say("Scout Mk I #"+a.Id+(a.Ready==copy.Turn?" registered. Checking the space above your pad. ":" ordered; delivery starts after production. ")+
                    "A boarding GPS appears when the ship spawns.");
                return;
            }
            if(cmd=="drop"&&args.Length>=5&&long.TryParse(args[3],out id))
            {
                if(!ReconCanOrder(owner)){say("Scout orders require an active player faction and the campaign host.");return;}
                var op=State.Operations.Find(x=>x.Id==id&&x.Owner==owner&&x.Kind==GalaxyOperations.Scout);
                if(op==null){say("That is not your scout.");return;}
                string label=string.Join(" ",args,4,args.Length-4);
                var session=MyAPIGateway.Session;
                var places=session.GPS.GetGpsList(session.Player.IdentityId);
                var w=GalaxyCampaignRules.Find(State,op.World);
                foreach(var place in places)
                    if(string.Equals(place.Name,label,StringComparison.OrdinalIgnoreCase))
                    {
                        var surface=Surface(w.Id);
                        if(surface==null||Math.Abs((place.Coords-w.Centre).Length()-(surface.ProjectSurface(place.Coords)-w.Centre).Length())>400)
                        {say("The drop GPS must be near the surface of the scout's planet.");return;}
                        ScoutOrder(id,w.Id,place.Coords-w.Centre);return;
                    }
                say("No personal GPS with that name.");return;
            }
            say("/cq scout buy | /cq scout board ID | /cq scout drop ID GPS name | /cq scout recall ID | /cq scout gps ID | /cq scout retrofit ID | /cq scout release ID");
        }
    }
}
