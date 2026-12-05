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

        internal Sandbox.ModAPI.IMyShipConnector ScoutFortPad(GalaxyCampaignSave state,GalaxyWorld world,GalaxyOperation scout)
        {return physicalAssets.ScoutFortPad(state,world,scout);}

        internal void CompleteArchivedRefuel(long id,Vector3D direction,bool returning)
        {
            AssertScoutState(id,returning?GalaxyScout.Return:GalaxyScout.Outbound,(state,w,scout)=>
            {
                if(!GalaxyScout.Fund(state.Factions[scout.Owner],scout,GalaxyScout.ServiceCost))return;
                scout.ScoutSupplyLeg++;
                GalaxyScout.Leg(scout,w,state.Turn,direction,returning);
                scout.ScoutCondition="Resupplied at Frontier Fort";
            });
        }

        internal void CompleteArchivedSurvey(long id,Vector3D direction)
        {
            AssertScoutState(id,GalaxyScout.Outbound,(state,w,scout)=>
            {
                // A simulated strategic survey never fabricates a camera hit or GPS fix.
                scout.ScoutPhase=GalaxyScout.Observe;
                GalaxyScout.Report(state,w,scout,w.Centre+direction*w.Radius,false,null);
                scout.ScoutCondition="Simulated survey complete; no camera fix";
            });
            var op=State.Operations.Find(x=>x.Id==id);
            if(op!=null&&op.Owner==ReconOwner())
                RecordSimulatedScoutSurvey(op.World,direction);
        }

        internal string ScoutMapFlightStatus(GalaxyOperation scout)
        {return physicalAssets.Status(scout,State.Turn);}

        internal bool ScoutPairExists(long world,int owner,long ship)
        {return State!=null&&owner>=0&&ship!=0&&physicalAssets.HasScoutPerson(State,world,State.Factions[owner].NativeId,ship);}
        internal string ScoutCrewStatus(long world,int owner,long ship)
        {return State==null||owner<0?"No scout crew recruited":physicalAssets.ScoutPersonStatus(State,world,State.Factions[owner].NativeId,ship);}

        internal void RecheckScoutContact(long id,long worldId)
        {
            int owner=ReconOwner();
            if(!ReconCanOrder(owner))return;
            GalaxyReconReport latest=null;
            foreach(var report in State.Recon)
                if(report.Scout==id&&report.World==worldId&&report.Owner==owner&&report.ObservedLive&&report.CameraContacts>0&&
                    (latest==null||report.Turn>=latest.Turn))latest=report;
            var world=GalaxyCampaignRules.Find(State,worldId);
            if(world==null||latest==null){say("This scout has no camera contact to recheck yet.");return;}
            ScoutOrder(id,worldId,latest.Fix-world.Centre,true);
        }

        internal void ScoutOrder(long id,long worldId,Vector3D direction,bool sweep=false)
        {
            int owner=ReconOwner();
            if(!ReconCanOrder(owner)){say("Scout orders require an active player faction and the campaign host.");return;}
            var op=State.Operations.Find(x=>x.Id==id&&x.World==worldId&&x.Owner==owner&&x.Kind==GalaxyOperations.Scout);
            if(op==null||GalaxyExpeditions.HoldsCargo(State,id)){say("Select your own commissioned scout that is not in transport.");return;}
            if(!GalaxyScout.IsOwnReady(op,State.Turn))
            {
                int phase=GalaxyScout.Phase(op);
                say(phase==GalaxyScout.Outbound||phase==GalaxyScout.Observe?"Scout already on a sortie. Recall it to end the sortie.":
                    "Scout is not ready. Wait for it to dock and finish servicing.");return;
            }
            var w=GalaxyCampaignRules.Find(State,worldId);
            if(w==null||direction.LengthSquared()<.1)return;
            direction=Vector3D.Normalize(direction);
            int cell=TerritorialControl.Region(direction),target=SurfaceIntel(worldId).Known(direction);
            double range=GalaxyScout.Range(op);
            double distance=ForecastFrontier.Distance(GalaxyScout.Home(op),direction,w.Radius);
            long fort=0;
            Vector3D supply=Vector3D.Zero;
            if(distance>range&&!physicalAssets.PlanScoutFort(State,w,op,direction,range,out fort,out supply))
            {say("Scout range: "+(range/1000).ToString("0")+" km per leg. No verified friendly Frontier Fort Scout Pad can reach the "+(distance/1000).ToString("0.0")+" km destination.");return;}
            if(target>=0&&target!=owner&&State.Diplomacy[owner*State.Factions.Count+target]<0&&
                !GalaxyOperations.Operational(State,w,owner,InstallationKind.IntelligenceCenter))
            {say("Scouting identified hostile territory requires an operational Intelligence Centre.");return;}
            int required=GalaxyScout.Upkeep+(fort==0?0:2*GalaxyScout.ServiceCost);
            if(!GalaxyScout.CanFund(State.Factions[owner],op,required))
            {say(fort==0?"Scout sortie needs 2,000 campaign credits or remaining starter sortie allowance.":
                "A Frontier Fort sortie needs 5,000 credits or starter allowance, including two off-screen service stops.");return;}
            var crewFailure=physicalAssets.AuthorizeScoutPerson(State,op);
            if(crewFailure!=null){say(crewFailure);return;}
            AssertScoutState(id,GalaxyScout.Ready,(s,world,a)=>
            {
                a.ScoutSupplyFort=fort;a.ScoutSupplyPad=supply;a.ScoutSupplyLeg=fort==0?0:1;
                GalaxyScout.Dispatch(a,world,s.Turn,cell,direction);a.ScoutSweep=sweep;
            });
            say("Scout #"+id+" ordered to "+w.Name+" sector "+(cell+1)+(fort==0?".":" via Frontier Fort.")+" Crew boarding first.");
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
            var crewFailure=physicalAssets.MoveScoutCrewPad(State,id,pad);
            if(crewFailure!=null)return crewFailure;
            var next=GalaxyCampaignRules.Copy(State);
            var order=next.Operations.Find(x=>x.Id==id);
            order.ScoutPad=point;order.ScoutPadEntity=pad.EntityId;order.ScoutAlternatePad=0;order.ScoutHome=point-world.Centre;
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
                if(r.Owner==owner&&r.Scout==id&&r.ObservedLive&&r.CameraSamples>0&&(report==null||r.Turn>=report.Turn))report=r;
            if(report==null){say("This scout has not reported yet.");return false;}
            return mark("CQ Scout #"+id+" / Last report","Conquest scout report "+id,report.Fix);
        }

        internal string SectorReport(long world,int cell)
        {
            if(State==null)return null;
            var r=GalaxyScout.Latest(State,world,ReconOwner(),cell);
            if(r==null||!r.ObservedLive||r.CameraSamples<=0)return null;
            return "Camera report R"+r.Turn+": "+r.CameraSamples+" fix(es), "+r.CameraContacts+
                " contact(s). Unseen area not cleared."+(string.IsNullOrEmpty(r.Contacts)?"":" "+r.Contacts);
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
                var faction=State.Factions[owner];
                var current=State.Operations.Find(x=>x.Owner==owner&&x.World==world.Id&&x.Kind==GalaxyOperations.Scout);
                if(current!=null&&ScoutPairExists(world.Id,owner,current.Id)){ScoutBoardingWaypoint(current.Id);return;}
                var pad=current!=null&&current.ScoutPadEntity!=0?
                    GalaxyScoutField.FindPad(current.ScoutPad,12,faction.NativeId,current.ScoutPadEntity):
                    GalaxyScoutField.FindPad(at,250,faction.NativeId);
                if(pad==null||Vector3D.DistanceSquared(pad.GetPosition(),at)>250*250||Vector3D.Dot(pad.WorldMatrix.Forward,Vector3D.Normalize(pad.GetPosition()-world.Centre))<.90){say("Set Conquest Purpose to Scout Pad on a powered, upward-facing connector on your faction station, within 250 m.");return;}
                if(TerritorialControl.Region(Vector3D.Normalize(pad.GetPosition()-world.Centre))!=home.Cell)
                {say("The scout pad must be inside your HQ sector.");return;}
                Sandbox.ModAPI.IMyCryoChamber berth;Vector3D bedside;
                var blocked=physicalAssets.PrepareScoutPair(State,faction.NativeId,pad,current==null?0:current.Id,out berth,out bedside);
                if(blocked!=null){say(blocked+" No credits charged.");return;}
                var identity=MyAPIGateway.Session.Player.IdentityId;
                if(current!=null)
                {
                    if(current.ScoutPadEntity==0)
                    {
                        var assigned=AssignScoutHomePad(current.Id);
                        var updated=State.Operations.Find(x=>x.Id==current.Id);
                        if(updated==null||updated.ScoutPadEntity!=pad.EntityId){say(assigned);return;}
                    }
                    physicalAssets.CompleteScoutPair(world.Id,faction.NativeId,identity,pad,current.Id,berth);
                    say("Scout crew assigned to your existing Mk I #"+current.Id+".");return;
                }
                var copy=GalaxyCampaignRules.Copy(State);
                string fault;
                var a=GalaxyOperations.PlayerScout(copy,GalaxyCampaignRules.Find(copy,world.Id),owner,home,pad.GetPosition(),out fault,DebugFreeShipOrders);
                if(a==null){say("Scout order unavailable: "+fault);return;}
                a.ScoutPadEntity=pad.EntityId;
                CommitRecon(copy);
                physicalAssets.CompleteScoutPair(world.Id,faction.NativeId,identity,pad,a.Id,berth);
                log("GALAXY SCOUT "+a.Id+" commissioned "+(a.ScoutAllowance>0?"starter":"paid")+" for "+copy.Factions[owner].Tag);
                say("Scout #"+a.Id+" ordered: Mk I and pilot inbound to the Scout Pad.");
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
