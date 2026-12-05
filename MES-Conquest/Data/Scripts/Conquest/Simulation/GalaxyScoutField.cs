using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Ingame;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed class GalaxyScoutField
    {
        private sealed class Sample
        {
            public int Near,LastTick,Ticks,Mode,DockLeg,DockProgressTick,DockSettleTick,DockRetries;
            public double DockTargetHeight,DockStartsHeight,DockBest;
            public Vector3D DockWaypoint;
            public long Grid;
        }
        private readonly Dictionary<long,Sample> samples=new Dictionary<long,Sample>();
        private readonly List<IMySlimBlock> blocks=new List<IMySlimBlock>();
        private readonly GalaxyCampaignRuntime runtime;
        internal GalaxyScoutField(GalaxyCampaignRuntime runtime){this.runtime=runtime;}
        internal void Forget(long id){samples.Remove(id);}

        internal bool CanObserve(IMyCubeGrid grid)
        {
            blocks.Clear();grid.GetBlocks(blocks);
            bool camera=false,radio=false,controller=false,primaryFuel=false;
            foreach(var b in blocks)
            {
                var f=b.FatBlock as Sandbox.ModAPI.IMyFunctionalBlock;if(f==null||!f.IsWorking)continue;
                if(f.CustomName=="CQ Scout | Survey Camera")camera=true;
                var antenna=f as Sandbox.ModAPI.IMyRadioAntenna;
                if(f.CustomName=="CQ Scout | Uplink"&&antenna!=null&&antenna.EnableBroadcasting)radio=true;
                if(f.CustomName=="CQ / Flight controller")controller=true;
                var tank=f as Sandbox.ModAPI.Ingame.IMyGasTank;
                if(tank!=null&&tank.FilledRatio>=.13)primaryFuel=true;
            }
            return camera&&radio&&controller&&primaryFuel;
        }

        internal static Sandbox.ModAPI.IMyShipConnector FindPad(Vector3D at,double range,long faction,long exact=0)
        {
            var grids=new HashSet<IMyEntity>();
            var sphere=new BoundingSphereD(at,range);
            MyAPIGateway.Entities.GetEntities(grids,e=>e is IMyCubeGrid&&!e.MarkedForClose&&e.WorldAABB.Intersects(sphere));
            Sandbox.ModAPI.IMyShipConnector best=null;double near=range*range;
            var parts=new List<IMySlimBlock>();
            foreach(var e in grids)
            {
                var g=(IMyCubeGrid)e;if(!g.IsStatic)continue;
                parts.Clear();g.GetBlocks(parts,b=>b.FatBlock is Sandbox.ModAPI.IMyShipConnector);
                foreach(var b in parts)
                {
                    var c=b.FatBlock as Sandbox.ModAPI.IMyShipConnector;
                    if(c==null||!c.IsWorking||(exact!=0&&c.EntityId!=exact)||!ConquestConnectorPurpose.IsScoutPad(c))continue;
                    var owner=MyAPIGateway.Session.Factions.TryGetPlayerFaction(c.OwnerId);
                    if(owner==null||owner.FactionId!=faction)continue;
                    double d=Vector3D.DistanceSquared(at,c.GetPosition());
                    if(d<near){best=c;near=d;}
                }
            }
            return best;
        }

        internal string Follow(GalaxyCampaignSave s,GalaxyWorld world,GalaxyOperation op,IMyCubeGrid grid,
            EarthPlanet planet,GalaxyFieldFlight flight,int ticks,int observer)
        {
            Sample sample;
            if(!samples.TryGetValue(op.Id,out sample)||sample.Grid!=grid.EntityId)
            {sample=new Sample{Grid=grid.EntityId,Mode=-1};samples[op.Id]=sample;}
            if(sample.LastTick==ticks)return null;
            sample.LastTick=ticks;
            int phase=GalaxyScout.Phase(op);
            if(sample.Mode!=phase){sample.Mode=phase;sample.Near=0;sample.Ticks=0;sample.DockLeg=0;sample.DockSettleTick=0;sample.DockRetries=0;}
            sample.Ticks++;
            blocks.Clear();grid.GetBlocks(blocks);
            Sandbox.ModAPI.IMyCameraBlock camera=null;
            Sandbox.ModAPI.IMyRadioAntenna antenna=null;
            Sandbox.ModAPI.IMyShipConnector dock=null;
            Sandbox.ModAPI.IMyRemoteControl remote=null;
            Sandbox.ModAPI.Ingame.IMyLightingBlock light=null;
            double fuel=0,charge=0,fuelCap=0,chargeCap=0;bool humanPilot=false,singleSeat=false;
            foreach(var b in blocks)
            {
                var term=b.FatBlock as Sandbox.ModAPI.IMyTerminalBlock;if(term==null)continue;
                                var pilot=term as Sandbox.ModAPI.IMyCockpit;
                var occupant=pilot==null?null:pilot.Pilot as IMyCharacter;
                if(term.CustomName==GalaxyPhysicalAssets.ScoutSingleSeat)singleSeat=true;
                if((term.CustomName=="CQ Scout | Pilot"||term.CustomName==GalaxyPhysicalAssets.ScoutSingleSeat)&&
                    occupant!=null&&occupant.IsPlayer&&!(term.CustomName==GalaxyPhysicalAssets.ScoutSingleSeat&&observer>0))humanPilot=true;
                if(term.CustomName=="CQ Scout | Survey Camera")camera=term as Sandbox.ModAPI.IMyCameraBlock;
                if(term.CustomName=="CQ Scout | Uplink")antenna=term as Sandbox.ModAPI.IMyRadioAntenna;
                if(term.CustomName=="CQ Scout | Dock")dock=term as Sandbox.ModAPI.IMyShipConnector;
                if(term.CustomName=="CQ / Flight controller")remote=term as Sandbox.ModAPI.IMyRemoteControl;
                if(term.CustomName=="CQ Scout | Status")light=term as Sandbox.ModAPI.Ingame.IMyLightingBlock;
                var tank=term as Sandbox.ModAPI.Ingame.IMyGasTank;
                if(tank!=null&&tank.IsFunctional){fuel+=tank.FilledRatio*tank.Capacity;fuelCap+=tank.Capacity;}
                var bat=term as Sandbox.ModAPI.Ingame.IMyBatteryBlock;
                if(bat!=null&&bat.IsFunctional){charge+=bat.CurrentStoredPower;chargeCap+=bat.MaxStoredPower;}
            }
            if(light!=null)
            {
                var color=phase==GalaxyScout.Observe?new Color(70,255,140):phase==GalaxyScout.Return?new Color(255,155,55):new Color(75,180,255);
                if(light.Color!=color)light.Color=color;
            }
                                    if(humanPilot)
            {
                if(remote!=null&&remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);
                return observer>0?"Manual pilot / NPC observer aboard":"Manual pilot";
            }
            if((phase==GalaxyScout.Outbound||phase==GalaxyScout.Observe)&&sample.Ticks>=5&&(remote==null||!remote.IsWorking))
            {
                var last=Vector3D.Normalize(grid.GetPosition()-world.Centre);
                runtime.AssertScoutState(op.Id,phase,(state,w,a)=>GalaxyScout.Recall(a,w,state.Turn,last,
                    "Controller offline; no report"));
            }
            if(remote==null||!remote.IsWorking||remote.IsUnderControl)
                return "Flight controller unavailable; no observation";
            remote.DampenersOverride=true;
            var here=grid.GetPosition();
            var direction=Vector3D.Normalize(here-world.Centre);
            if(sample.Ticks==1||sample.Ticks==5)
            {
                var gravity=remote.GetNaturalGravity();
                var up=gravity.LengthSquared()>.01?-Vector3D.Normalize(gravity):direction;
                double available=0;
                foreach(var b in blocks)
                {
                    var jet=b.FatBlock as Sandbox.ModAPI.Ingame.IMyThrust;
                    if(jet!=null&&jet.IsWorking)
                        available+=Math.Max(0,Vector3D.Dot(jet.WorldMatrix.Backward,up))*jet.MaxEffectiveThrust;
                }
                var invariant=System.Globalization.CultureInfo.InvariantCulture;
                runtime.RecordScoutAttitude(op.Id,phase,sample.Ticks,
                    Vector3D.Dot(grid.WorldMatrix.Up,up).ToString("F3",invariant),
                    Vector3D.Dot(remote.WorldMatrix.Up,up).ToString("F3",invariant),
                    available.ToString("F0",invariant),remote.GetShipSpeed().ToString("F1",invariant));
            }
            bool payload=camera!=null&&camera.IsWorking&&antenna!=null&&antenna.IsWorking&&antenna.EnableBroadcasting;
            double reserves=fuelCap>0?fuel/fuelCap:0;
            bool connected=dock!=null&&dock.Status==MyShipConnectorStatus.Connected;
            if(phase==GalaxyScout.Outbound||phase==GalaxyScout.Observe)
            {
                if(observer<0)
                {
                    if(remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);
                    runtime.AssertScoutState(op.Id,phase,(state,w,a)=>GalaxyScout.Recall(a,w,state.Turn,direction,
                        "Observer lost; no report"));
                    return "No observer / returning";
                }
                if(observer==0)
                {
                    if(remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);
                    return "Awaiting seated scout";
                }
                if(!payload||reserves<.13)
                {
                    runtime.AssertScoutState(op.Id,phase,(state,w,a)=>GalaxyScout.Recall(a,w,state.Turn,direction,
                        !payload?"Survey equipment offline; no report":"Low fuel; no report"));
                    return "Aborting sortie";
                }
                if(connected)
                {
                    var homePad=FindPad(op.ScoutPad,12,s.Factions[op.Owner].NativeId,op.ScoutPadEntity);
                    if(homePad==null||dock.OtherConnector==null||dock.OtherConnector.EntityId!=homePad.EntityId)
                        return "Launch held: attached to a different connector";
                    SetServiceMode(false);dock.Disconnect();return "Undocking from scout pad";
                }
                double launchHeight=Vector3D.Dot(here-planet.Surface(direction),direction);
                if(phase==GalaxyScout.Outbound&&launchHeight<25)
                {
                    if(!remote.IsAutoPilotEnabled)
                    {
                        var gravity=remote.GetNaturalGravity().Length();
                        double lift=0;
                        foreach(var b in blocks)
                        {
                            var jet=b.FatBlock as Sandbox.ModAPI.Ingame.IMyThrust;
                            if(jet!=null&&jet.IsWorking)lift+=Math.Max(0,Vector3D.Dot(jet.WorldMatrix.Backward,direction))*jet.MaxEffectiveThrust;
                        }
                        if(lift<remote.CalculateShipMass().PhysicalMass*gravity*1.12)
                            return "Launch held: not enough verified lift";
                        remote.ClearWaypoints();
                        remote.Direction=Base6Directions.Direction.Forward;
                        remote.SpeedLimit=5;remote.SetCollisionAvoidance(false);remote.FlightMode=FlightMode.OneWay;
                        remote.AddWaypoint(here+direction*(30-launchHeight),"CQ rise clear of apron");
                        remote.SetAutoPilotEnabled(true);
                    }
                    return "Climbing from boarding apron";
                }
                var aim=GalaxyScout.Objective(op);
                double distance=ForecastFrontier.Distance(direction,aim,world.Radius);
                                if(distance>20)
                {
                    var route=flight.Follow(op,grid,planet,ticks);
                    if(route==GalaxyFieldFlight.RouteBlocked)
                        runtime.AssertScoutState(op.Id,phase,(state,w,a)=>GalaxyScout.Recall(a,w,state.Turn,direction,
                            "Outbound route blocked; no report"));
                    return route;
                }
                if(phase==GalaxyScout.Outbound)
                {
                    remote.SetAutoPilotEnabled(false);
                    runtime.AssertScoutState(op.Id,phase,(state,w,a)=>a.ScoutPhase=GalaxyScout.Observe);
                    return "Over objective; preparing survey";
                }
                if(++sample.Near<4)return "Observing objective";
                var target=planet.Surface(aim);
                camera.EnableRaycast=true;
                var sight=target-aim*4;
                if(!camera.CanScan(sight))
                {
                    if(sample.Ticks>=30)
                    {
                        runtime.AssertScoutState(op.Id,phase,(state,w,a)=>GalaxyScout.Recall(a,w,state.Turn,direction,
                            "Could not obtain a camera fix; no report"));
                        return "Observation failed";
                    }
                    return "Acquiring camera fix";
                }
                var hit=camera.Raycast(sight);
                string contact=hit.IsEmpty()||hit.Type==MyDetectedEntityType.Planet?null:hit.Name;
                                if(hit.IsEmpty())
                {
                    if(sample.Ticks>=30)runtime.AssertScoutState(op.Id,phase,(state,w,a)=>
                        GalaxyScout.Recall(a,w,state.Turn,direction,"No camera return; no report"));
                    return "No surface return yet";
                }
                var fix=hit.HitPosition.HasValue?hit.HitPosition.Value:target;
                runtime.AssertScoutState(op.Id,phase,(state,w,a)=>GalaxyScout.Report(state,w,a,fix,true,contact));
                return "Survey transmitted";
            }
            bool player=s.Factions[op.Owner].Player;
            if(phase==GalaxyScout.Ready&&!connected&&(!player||op.ScoutPad.LengthSquared()<1||observer<=0))
            {
                if(remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);
                return observer>0?(singleSeat?"Parked / NPC in cockpit":"Parked / NPC scout aboard / pilot seat available"):
                    "Parked / waiting for NPC scout";
            }
            var home=GalaxyScout.Home(op);
            double separation=ForecastFrontier.Distance(direction,home,world.Radius);
            if(phase==GalaxyScout.Return&&separation>95)return flight.Follow(op,grid,planet,ticks);
            if(!player&&op.ScoutPad.LengthSquared()<1)
            {
                if(phase==GalaxyScout.Return)
                {
                    remote.SetAutoPilotEnabled(false);
                    runtime.AssertScoutState(op.Id,phase,(state,w,a)=>GalaxyScout.ServiceAtHome(a,state.Turn));
                }
                else if(phase==GalaxyScout.Service&&s.Turn>=op.Arrival&&payload&&reserves>.30&&GalaxyScout.CanFund(s.Factions[op.Owner],op,GalaxyScout.ServiceCost))
                    runtime.AssertScoutState(op.Id,phase,(state,w,a)=>{if(GalaxyScout.Fund(state.Factions[a.Owner],a,GalaxyScout.ServiceCost)){a.ScoutPhase=GalaxyScout.Ready;a.ScoutCondition=null;}});
                return "At home holding point";
            }
            if(dock==null||!dock.IsWorking)return HoldDock(remote,"Dock connector offline; repair required");
            var pad=FindPad(op.ScoutPad,12,s.Factions[op.Owner].NativeId,op.ScoutPadEntity);
            if(pad==null)return HoldDock(remote,"Home connector not available as a Scout Pad");

            if(connected)
            {
                var other=dock.OtherConnector;
                if(other==null||other.EntityId!=pad.EntityId)return "Connected to another grid";
                remote.SetAutoPilotEnabled(false);
                SetServiceMode(true);
                if(phase==GalaxyScout.Return)runtime.AssertScoutState(op.Id,phase,(state,w,a)=>GalaxyScout.ServiceAtHome(a,state.Turn));
                else if(phase==GalaxyScout.Service&&reserves>=.85&&chargeCap>0&&charge/chargeCap>=.60&&payload&&
                    GalaxyScout.CanFund(s.Factions[op.Owner],op,GalaxyScout.ServiceCost))
                    runtime.AssertScoutState(op.Id,phase,(state,w,a)=>{if(GalaxyScout.Fund(state.Factions[a.Owner],a,GalaxyScout.ServiceCost)){a.ScoutPhase=GalaxyScout.Ready;a.ScoutCondition=null;}});
                return !payload?"Docked / repair required":
                    phase==GalaxyScout.Ready?"Docked at Scout Pad / awaiting orders":"Docked / recharging and refuelling";
            }
            var normal=pad.WorldMatrix.Forward;
            if(Vector3D.Dot(normal,home)<.90)return HoldDock(remote,"Scout Pad must face up");
            var offset=dock.GetPosition()-pad.GetPosition();
            double height=Vector3D.Dot(offset,normal);
            var side=offset-normal*height;
            double lateral=side.LengthSquared();
            if(phase==GalaxyScout.Ready&&(lateral>350*350||height>650))
                return HoldDock(remote,"Waiting outside automatic docking range");
            bool aligned=Vector3D.Dot(dock.WorldMatrix.Forward,normal)<-.96;
            if(aligned&&height>=0&&offset.LengthSquared()<6.25&&
                dock.Status==MyShipConnectorStatus.Connectable&&pad.Status==MyShipConnectorStatus.Connectable)
            {
                HoldDock(remote,null);
                dock.Connect();
                return "Connecting to Scout Pad";
            }
            if(pad.Status==MyShipConnectorStatus.Connected)
                return HoldDock(remote,"Home Scout Pad is occupied");

            // Use one stable native waypoint per approach leg. Using Forward
            // for vertical travel lets the remote pitch toward the waypoint.
            // Use its vertical flight directions instead and hold on overshoot.
            int leg=lateral>2.25?(height<18?1:2):3;
            if(leg==3&&!aligned)return HoldDock(remote,"Docking held: scout connector is not facing the pad");
            if(leg==3&&height<.35)return HoldDock(remote,"Docking held: clear or inspect the two connectors");
            if(sample.DockLeg<0)return HoldDock(remote,"Docking held: native waypoint did not converge");
            // Brake between native legs so climb velocity does not carry into
            // the lateral waypoint, and lateral velocity does not carry into descent.
            if(sample.DockLeg!=leg)
            {
                if(sample.DockSettleTick==0)sample.DockSettleTick=ticks;
                if(remote.GetShipSpeed()>1.5)
                {
                    sample.DockLeg=ticks-sample.DockSettleTick>=8?-1:0;
                    return HoldDock(remote,sample.DockLeg<0?"Docking held: unable to settle":
                        "Settling before Scout Pad approach");
                }
            }
            sample.DockSettleTick=0;
            if(sample.DockLeg!=leg)
            {
                var p=remote.GetPosition();
                sample.DockTargetHeight=leg==1?20:leg==2?Math.Max(20,height):.65;
                sample.DockWaypoint=p+(leg==1?Vector3D.Zero:-side)+normal*(sample.DockTargetHeight-height);
                sample.DockLeg=leg;sample.DockProgressTick=ticks;sample.DockStartsHeight=height;
                sample.DockBest=leg==2?lateral:Vector3D.DistanceSquared(p,sample.DockWaypoint);
                remote.SetAutoPilotEnabled(false);remote.ClearWaypoints();
                remote.SetCollisionAvoidance(leg==2);
                remote.SpeedLimit=leg==3?1:leg==2?3:5;
                remote.Direction=leg==1?Base6Directions.Direction.Up:leg==3?Base6Directions.Direction.Down:
                    Base6Directions.Direction.Forward;
                remote.FlightMode=FlightMode.OneWay;
                remote.AddWaypoint(sample.DockWaypoint,"CQ Scout Pad / "+(leg==1?"climb":leg==2?"approach":"final"));
                remote.SetAutoPilotEnabled(true);
                runtime.RecordScoutDock(op.Id,"native leg "+leg+" starting at "+GalaxyPlayerHq.PowerText(height)+" m above pad");
            }
            else
            {
                double remaining=leg==2?lateral:Vector3D.DistanceSquared(remote.GetPosition(),sample.DockWaypoint);
                if(remaining+.25<sample.DockBest)
                {sample.DockBest=remaining;sample.DockProgressTick=ticks;}
                bool wrongHeight=leg==1?height>sample.DockTargetHeight+8:
                    leg==2?height>sample.DockTargetHeight+8||height<sample.DockTargetHeight-8:
                    height>sample.DockStartsHeight+5;
                if(wrongHeight||ticks-sample.DockProgressTick>=20)
                {
                    // Collision avoidance can briefly climb during the lateral
                    // leg. Allow one level retry from the settled clearance.
                    if(leg==2&&wrongHeight&&height>sample.DockTargetHeight&&
                        height<=sample.DockTargetHeight+20&&sample.DockRetries==0)
                    {
                        sample.DockRetries++;
                        sample.DockLeg=0;
                        runtime.RecordScoutDock(op.Id,"retrying native approach from "+GalaxyPlayerHq.PowerText(height)+" m above pad");
                        return HoldDock(remote,"Settling for one Scout Pad approach retry");
                    }
                    sample.DockLeg=-1;
                    runtime.RecordScoutDock(op.Id,"native leg "+leg+" held at "+GalaxyPlayerHq.PowerText(height)+
                        " m above pad, "+GalaxyPlayerHq.PowerText(Math.Sqrt(lateral))+" m lateral: "+
                        (wrongHeight?"altitude deviation":"no progress"));
                    return HoldDock(remote,"Docking held: native waypoint did not converge");
                }
            }
            return leg==3?"Descending to Scout Pad":"Approaching Scout Pad";
        }

        private static string HoldDock(Sandbox.ModAPI.IMyRemoteControl remote,string status)
        {
            if(remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);
            return status;
        }

        private void SetServiceMode(bool docked)
        {
            foreach(var b in blocks)
            {
                var tank=b.FatBlock as Sandbox.ModAPI.Ingame.IMyGasTank;
                if(tank!=null&&tank.Stockpile!=docked)tank.Stockpile=docked;
                var battery=b.FatBlock as Sandbox.ModAPI.Ingame.IMyBatteryBlock;
                var mode=docked?ChargeMode.Recharge:ChargeMode.Auto;
                if(battery!=null&&battery.ChargeMode!=mode)battery.ChargeMode=mode;
            }
        }
    }
}
