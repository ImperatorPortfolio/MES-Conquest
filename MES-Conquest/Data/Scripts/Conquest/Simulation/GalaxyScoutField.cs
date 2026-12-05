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
        internal const int Uncrewed=2;
        private sealed class Sample
        {
            public int Near,LastTick,Ticks,Mode,Shots,Fixes;
            public readonly Dictionary<long,string> Contacts=new Dictionary<long,string>();
            public Vector3D Fix;
            public int LastBurnTick,BurnSamples;
            public double LastFuel,LastCharge,FuelBurn,ChargeBurn;
            public readonly GalaxyScoutDocking Docking=new GalaxyScoutDocking();
            public string DockNotice;
            public long Grid,ReservedPad;
            public int PadWaitSince=-1,InboundRetry,InboundBrake=-1;
            public bool InboundActive,InboundComplete;
        }
        private readonly Dictionary<long,Sample> samples=new Dictionary<long,Sample>();
        private struct PadLease{public long Scout;public int Until;}
        private readonly Dictionary<long,PadLease> padLeases=new Dictionary<long,PadLease>();
        private readonly List<IMySlimBlock> blocks=new List<IMySlimBlock>(),bedOrPadBlocks=new List<IMySlimBlock>();
        private readonly GalaxyCampaignRuntime runtime;
        internal GalaxyScoutField(GalaxyCampaignRuntime runtime){this.runtime=runtime;}
        internal void Forget(long id)
        {
            Sample sample;
            if(samples.TryGetValue(id,out sample)){sample.Docking.StopDrop();ReleasePad(id,sample);}
            samples.Remove(id);
        }

        internal void TickDrops()
        {
            foreach(var pair in samples)
                if(pair.Value.Docking.Dropping)pair.Value.Docking.TickDrop(line=>runtime.RecordScoutDock(pair.Key,line));
        }

        internal void SuspendDrop(long id)
        {
            Sample sample;
            if(samples.TryGetValue(id,out sample))sample.Docking.SuspendDrop();
        }

        internal void SuspendDrops()
        {
            foreach(var sample in samples.Values)sample.Docking.SuspendDrop();
        }

        internal void StopDrops()
        {
            foreach(var sample in samples.Values)sample.Docking.StopDrop();
        }

        private void ReleasePad(long id,Sample sample)
        {
            PadLease lease;
            if(sample.ReservedPad!=0&&padLeases.TryGetValue(sample.ReservedPad,out lease)&&lease.Scout==id)
                padLeases.Remove(sample.ReservedPad);
            sample.ReservedPad=0;
        }

        private bool ReservePad(long id,Sample sample,long pad,int ticks)
        {
            if(sample.ReservedPad!=pad)ReleasePad(id,sample);
            PadLease lease;
            if(padLeases.TryGetValue(pad,out lease)&&lease.Scout!=id&&ticks<=lease.Until)return false;
            padLeases[pad]=new PadLease{Scout=id,Until=ticks+6};
            sample.ReservedPad=pad;
            return true;
        }

        private void CancelDocking(long id,Sample sample,Sandbox.ModAPI.IMyRemoteControl remote,
            Sandbox.ModAPI.IMyPathRecorderBlock recorder,Sandbox.ModAPI.IMyFlightMovementBlock move)
        {
            sample.Docking.Cancel(remote,recorder,move);
            ReleasePad(id,sample);
        }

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

        internal static Sandbox.ModAPI.IMyShipConnector FindPad(Vector3D at,double range,long faction,long exact=0,long gridId=0)
        {
            var grids=new HashSet<IMyEntity>();
            var sphere=new BoundingSphereD(at,range);
            MyAPIGateway.Entities.GetEntities(grids,e=>e is IMyCubeGrid&&!e.MarkedForClose&&e.WorldAABB.Intersects(sphere));
            Sandbox.ModAPI.IMyShipConnector best=null;double near=range*range;
            var parts=new List<IMySlimBlock>();
            foreach(var e in grids)
            {
                var g=(IMyCubeGrid)e;if(!g.IsStatic||gridId!=0&&g.EntityId!=gridId)continue;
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

        private Sandbox.ModAPI.IMyShipConnector FreeAlternate(Sample sample,GalaxyOperation op,
            Sandbox.ModAPI.IMyShipConnector primary,Vector3D up,long faction,int ticks)
        {
            bedOrPadBlocks.Clear();primary.CubeGrid.GetBlocks(bedOrPadBlocks,x=>x.FatBlock is Sandbox.ModAPI.IMyShipConnector);
            double best=150*150;
            Sandbox.ModAPI.IMyShipConnector chosen=null;
            foreach(var part in bedOrPadBlocks)
            {
                var pad=part.FatBlock as Sandbox.ModAPI.IMyShipConnector;
                if(pad.EntityId==primary.EntityId||!pad.IsWorking||pad.Status!=MyShipConnectorStatus.Unconnected||
                    !ConquestConnectorPurpose.IsScoutPad(pad)||Vector3D.Dot(pad.WorldMatrix.Forward,up)<.90)continue;
                var owner=MyAPIGateway.Session.Factions.TryGetPlayerFaction(pad.OwnerId);
                if(owner==null||owner.FactionId!=faction)continue;
                PadLease lease;
                if(padLeases.TryGetValue(pad.EntityId,out lease)&&lease.Scout!=op.Id&&ticks<=lease.Until)continue;
                double d=Vector3D.DistanceSquared(pad.GetPosition(),primary.GetPosition());
                if(d<best){best=d;chosen=pad;}
            }
            return chosen;
        }

        internal string Follow(GalaxyCampaignSave s,GalaxyWorld world,GalaxyOperation op,IMyCubeGrid grid,
            EarthPlanet planet,GalaxyFieldFlight flight,int ticks,int observer)
        {
            Sample sample;
            if(!samples.TryGetValue(op.Id,out sample)||sample.Grid!=grid.EntityId)
            {Forget(op.Id);sample=new Sample{Grid=grid.EntityId,Mode=-1};samples[op.Id]=sample;}
            if(sample.LastTick==ticks)return null;
            sample.LastTick=ticks;
            int phase=GalaxyScout.Phase(op);
            if(sample.Mode!=phase){sample.Mode=phase;sample.Near=0;sample.Ticks=0;sample.Shots=0;sample.Fixes=0;sample.PadWaitSince=-1;sample.Contacts.Clear();}
            sample.Ticks++;
            blocks.Clear();grid.GetBlocks(blocks);
            Sandbox.ModAPI.IMyCameraBlock camera=null;
            Sandbox.ModAPI.IMyRadioAntenna antenna=null;
            Sandbox.ModAPI.IMyShipConnector dock=null;
            Sandbox.ModAPI.IMyRemoteControl remote=null;
            Sandbox.ModAPI.IMyPathRecorderBlock recorder=null;
            Sandbox.ModAPI.IMyFlightMovementBlock move=null;
            Sandbox.ModAPI.IMyTerminalBlock dockTimer=null;
            Sandbox.ModAPI.IMyFunctionalBlock autoConnect=null;
            Sandbox.ModAPI.Ingame.IMyLightingBlock light=null;
            double fuel=0,charge=0,fuelCap=0,chargeCap=0;bool humanPilot=false,singleSeat=false;
            foreach(var b in blocks)
            {
                var term=b.FatBlock as Sandbox.ModAPI.IMyTerminalBlock;if(term==null)continue;
                                var pilot=term as Sandbox.ModAPI.IMyCockpit;
                var occupant=pilot==null?null:pilot.Pilot as IMyCharacter;
                if(term.CustomName==GalaxyPhysicalAssets.ScoutSingleSeat)singleSeat=true;
                if((term.CustomName=="CQ Scout | Pilot"||term.CustomName==GalaxyPhysicalAssets.ScoutSingleSeat)&&
                    occupant!=null&&occupant.IsPlayer&&!(term.CustomName==GalaxyPhysicalAssets.ScoutSingleSeat&&observer==1))humanPilot=true;
                if(term.CustomName=="CQ Scout | Survey Camera")camera=term as Sandbox.ModAPI.IMyCameraBlock;
                if(term.CustomName=="CQ Scout | Uplink")antenna=term as Sandbox.ModAPI.IMyRadioAntenna;
                if(term.CustomName=="CQ Scout | Dock")dock=term as Sandbox.ModAPI.IMyShipConnector;
                if(term.CustomName=="CQ / Flight controller")remote=term as Sandbox.ModAPI.IMyRemoteControl;
                if(term.CustomName=="CQ Scout | Recorder / mission route")recorder=term as Sandbox.ModAPI.IMyPathRecorderBlock;
                if(term.CustomName=="CQ Scout | Flight / gravity and obstacle avoidance")move=term as Sandbox.ModAPI.IMyFlightMovementBlock;
                if(term.CustomName=="CQ Scout | Final dock timer")dockTimer=term;
                if(term.CustomName=="CQ Scout | Auto-connect")autoConnect=term as Sandbox.ModAPI.IMyFunctionalBlock;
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
                CancelDocking(op.Id,sample,remote,recorder,move);
                if(remote!=null&&remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);
                return observer==1?"Manual pilot / NPC observer aboard":"Manual pilot";
            }
            if((phase==GalaxyScout.Outbound||phase==GalaxyScout.Observe)&&sample.Ticks>=5&&(remote==null||!remote.IsWorking))
            {
                var last=Vector3D.Normalize(grid.GetPosition()-world.Centre);
                runtime.AssertScoutState(op.Id,phase,(state,w,a)=>GalaxyScout.Recall(a,w,state.Turn,last,
                    "Controller offline; no report"));
            }
            if(remote==null||!remote.IsWorking||remote.IsUnderControl)
            {
                CancelDocking(op.Id,sample,remote,recorder,move);
                return "Flight controller unavailable; no observation";
            }
            if(!sample.Docking.Dropping)remote.DampenersOverride=true;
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
            double battery=chargeCap>0?charge/chargeCap:0;
            if(connected){sample.LastBurnTick=0;sample.BurnSamples=0;sample.FuelBurn=0;sample.ChargeBurn=0;}
            else if(phase==GalaxyScout.Outbound||phase==GalaxyScout.Observe)
                ObserveBurn(sample,ticks,reserves,battery);
            var goal=GalaxyScout.FlightGoal(op,world.Centre);
            bool fortStop=GalaxyScout.SupplyStop(op);
            double distanceToGoal=ForecastFrontier.Distance(direction,goal,world.Radius);
            bool homeLaunch=connected&&dock.OtherConnector!=null&&
                (dock.OtherConnector.EntityId==op.ScoutPadEntity||dock.OtherConnector.EntityId==op.ScoutAlternatePad);
            if((phase==GalaxyScout.Outbound||phase==GalaxyScout.Observe)&&(!fortStop||homeLaunch||distanceToGoal>95&&!sample.Docking.Active))
            {
                CancelDocking(op.Id,sample,remote,recorder,move);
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
                    return "Awaiting scout crew boarding";
                }
                var reservePoint=op.ScoutSupplyLeg==2?Vector3D.Normalize(op.ScoutSupplyPad-world.Centre):GalaxyScout.Home(op);
                double returnTime=25+ForecastFrontier.Distance(direction,reservePoint,world.Radius)/10;
                bool earlyFuel=sample.BurnSamples>=8&&reserves<.13+1.3*sample.FuelBurn*returnTime;
                bool earlyPower=sample.BurnSamples>=8&&battery<.15+1.3*sample.ChargeBurn*returnTime;
                if(!payload||reserves<.13||battery<.15||earlyFuel||earlyPower)
                {
                    if(phase==GalaxyScout.Observe&&sample.Fixes>0)
                    {
                        var partial=sample.Contacts.Count==0?null:string.Join(", ",sample.Contacts.Values);
                        runtime.AssertScoutState(op.Id,phase,(state,w,a)=>
                        {
                            GalaxyScout.Report(state,w,a,sample.Fix,true,partial,sample.Fixes,sample.Contacts.Count);
                            a.ScoutCondition="Partial survey; returning on equipment or reserve limit";
                        });
                        return "Partial survey transmitted / returning";
                    }
                    runtime.AssertScoutState(op.Id,phase,(state,w,a)=>GalaxyScout.Recall(a,w,state.Turn,direction,
                        !payload?"Survey equipment offline; no report":(earlyPower||battery<.15)?"Battery return reserve; no report":"Fuel return reserve; no report"));
                    return "Aborting sortie / returning";
                }
                if(connected)
                {
                    var homePad=FindPad(op.ScoutPad,12,s.Factions[op.Owner].NativeId,op.ScoutPadEntity);
                    var other=dock.OtherConnector;
                    bool alternate=op.ScoutAlternatePad!=0&&homePad!=null&&other!=null&&other.EntityId==op.ScoutAlternatePad&&
                        other.CubeGrid.EntityId==homePad.CubeGrid.EntityId&&ConquestConnectorPurpose.IsScoutPad(other);
                    if(homePad==null||other==null||other.EntityId!=homePad.EntityId&&!alternate)
                        return "Launch held: attached to a different connector";
                    if(SetServiceMode(false))return "Preparing flight power before undocking";
                    if(chargeCap<=0||charge<chargeCap*.05)return "Launch held: flight batteries low";
                    if(op.ScoutAlternatePad!=0)
                    runtime.AssertScoutState(op.Id,phase,(state,w,a)=>a.ScoutAlternatePad=0);
                dock.Disconnect();return "Undocking from scout pad";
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
                        remote.SetDockingMode(false);
                        remote.Direction=Base6Directions.Direction.Up;
                        remote.SpeedLimit=5;remote.SetCollisionAvoidance(false);remote.FlightMode=FlightMode.OneWay;
                        remote.AddWaypoint(here+direction*(30-launchHeight),"CQ rise clear of apron");
                        remote.SetAutoPilotEnabled(true);
                    }
                    return "Climbing from boarding apron";
                }
                var aim=goal;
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
                remote.SetAutoPilotEnabled(false);
                var target=planet.Surface(aim);
                int wanted=op.ScoutSweep?3:1;
                if(sample.Shots<wanted&&sample.Ticks<30)
                {
                    camera.EnableRaycast=true;
                    // Sample the objective and two offsets inside the belly
                    // camera's local cone. This is coverage of a small patch,
                    // not a claim that the entire strategic sector is clear.
                    var tangent=SurfaceSiteSurvey.Forward(aim);
                    double spread=Math.Min(15,Math.Max(2,Vector3D.Distance(here,target)*.12));
                    double offset=sample.Shots==0?0:sample.Shots==1?spread:-spread;
                    var sight=target+offset*tangent-aim*8;
                    if(!camera.CanScan(sight))return "Acquiring camera fix";
                    var hit=camera.Raycast(sight);
                    sample.Shots++;
                    if(!hit.IsEmpty())
                    {
                        sample.Fixes++;
                        bool contact=hit.Type!=MyDetectedEntityType.Planet&&hit.Type!=MyDetectedEntityType.Asteroid;
                        if(sample.Fixes==1||contact&&sample.Contacts.Count==0)
                            sample.Fix=hit.HitPosition.HasValue?hit.HitPosition.Value:target;
                        if(contact&&!sample.Contacts.ContainsKey(hit.EntityId))
                            sample.Contacts.Add(hit.EntityId,string.IsNullOrWhiteSpace(hit.Name)?hit.Type.ToString():hit.Name);
                    }
                    if(sample.Shots<wanted)return "Scanning nearby ground";
                }
                if(sample.Fixes==0)
                {
                    runtime.AssertScoutState(op.Id,phase,(state,w,a)=>GalaxyScout.Recall(a,w,state.Turn,direction,
                        "Survey incomplete; no camera fix"));
                    return "Observation failed / returning";
                }
                var contacts=sample.Contacts.Count==0?null:string.Join(", ",sample.Contacts.Values);
                var fix=sample.Fix;
                int samples=sample.Fixes, sightings=sample.Contacts.Count;
                runtime.AssertScoutState(op.Id,phase,(state,w,a)=>GalaxyScout.Report(state,w,a,fix,true,contacts,samples,sightings));
                return samples<wanted?"Partial survey transmitted":"Survey transmitted";
            }
            bool player=s.Factions[op.Owner].Player;
            if(phase==GalaxyScout.Ready&&!connected&&(!player||op.ScoutPad.LengthSquared()<1||observer<=0))
            {
                CancelDocking(op.Id,sample,remote,recorder,move);
                if(remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);
                return observer==Uncrewed?"Parked / uncrewed":observer==1?(singleSeat?"Parked / NPC in cockpit":"Parked / NPC scout aboard / pilot seat available"):
                    "Parked / waiting for NPC scout";
            }
            if((phase==GalaxyScout.Return||fortStop)&&player&&observer<=0&&!connected)
            {
                if(remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);
                return "Holding for crew restoration";
            }
            var home=fortStop?goal:GalaxyScout.Home(op);
            double separation=ForecastFrontier.Distance(direction,home,world.Radius);
            if(phase==GalaxyScout.Return&&separation>95&&!sample.Docking.Active)
            {
                CancelDocking(op.Id,sample,remote,recorder,move);
                return flight.Follow(op,grid,planet,ticks);
            }
            if(!player&&op.ScoutPad.LengthSquared()<1)
            {
                CancelDocking(op.Id,sample,remote,recorder,move);
                if(phase==GalaxyScout.Return)
                {
                    remote.SetAutoPilotEnabled(false);
                    runtime.AssertScoutState(op.Id,phase,(state,w,a)=>GalaxyScout.ServiceAtHome(a,state.Turn));
                }
                else if(phase==GalaxyScout.Service&&s.Turn>=op.Arrival&&payload&&reserves>.30&&GalaxyScout.CanFund(s.Factions[op.Owner],op,GalaxyScout.ServiceCost))
                    runtime.AssertScoutState(op.Id,phase,(state,w,a)=>{if(GalaxyScout.Fund(state.Factions[a.Owner],a,GalaxyScout.ServiceCost)){a.ScoutPhase=GalaxyScout.Ready;a.ScoutCondition=null;}});
                return "At home holding point";
            }
            if(dock==null||!dock.IsWorking)
            {
                CancelDocking(op.Id,sample,remote,recorder,move);
                return HoldDock(remote,"Dock connector offline; repair required");
            }
            var pad=fortStop?runtime.ScoutFortPad(s,world,op):FindPad(op.ScoutPad,12,s.Factions[op.Owner].NativeId,op.ScoutPadEntity);
            if(pad==null)
            {
                CancelDocking(op.Id,sample,remote,recorder,move);
                return HoldDock(remote,fortStop?"Frontier Fort Scout Pad unavailable":"Home connector not available as a Scout Pad");
            }

            if(!fortStop&&player&&phase==GalaxyScout.Return&&!connected&&op.ScoutAlternatePad==0&&pad.Status==MyShipConnectorStatus.Connected)
            {
                if(sample.PadWaitSince<0)sample.PadWaitSince=ticks;
                if(ticks-sample.PadWaitSince>=8)
                {
                    var alternate=FreeAlternate(sample,op,pad,home,s.Factions[op.Owner].NativeId,ticks);
                    if(alternate!=null)
                    {
                        pad=alternate;
                        runtime.AssertScoutState(op.Id,phase,(state,w,a)=>a.ScoutAlternatePad=alternate.EntityId);
                        runtime.RecordScoutDock(op.Id,"Home pad occupied; diverting to "+alternate.CustomName);
                    }
                }
            }
            if(!fortStop&&player&&op.ScoutAlternatePad!=0)
            {
                var alternate=FindPad(pad.GetPosition(),150,s.Factions[op.Owner].NativeId,op.ScoutAlternatePad);
                if(alternate!=null&&alternate.CubeGrid.EntityId==pad.CubeGrid.EntityId)pad=alternate;
            }
            if(player&&phase==GalaxyScout.Ready&&observer==1&&!connected&&!sample.InboundComplete)
            {
                var padAt=pad.GetPosition();
                var up=Vector3D.Normalize(padAt-planet.Centre);
                var offset=here-padAt;
                double height=Vector3D.Dot(offset,up);
                double lateral=(offset-up*height).Length();
                double arrivalSpeed=remote.GetShipSpeed();
                // Cruise never commands the vertical docking leg. Once close,
                // discontinue Remote Control and let its dampeners settle before
                // the pad-relative Recorder takes over, even on a high reload.
                if(sample.InboundBrake>=0&&lateral>60&&arrivalSpeed<=1.2)
                {
                    sample.InboundBrake=-1;sample.InboundActive=false;
                    sample.InboundRetry=ticks;
                }
                if(lateral>45&&sample.InboundBrake<0)
                {
                    if(pad.Status==MyShipConnectorStatus.Connected)
                        return HoldDock(remote,"Crewed delivery holding: Scout Pad is occupied");
                    if(!sample.InboundActive||!remote.IsAutoPilotEnabled&&ticks>=sample.InboundRetry)
                    {
                        sample.InboundRetry=ticks+10;
                        double radius=Math.Max((here-planet.Centre).Length(),GalaxyPhysicalAssets.ScoutArrivalRadius(planet,here,padAt));
                        remote.SetAutoPilotEnabled(false);
                        remote.ClearWaypoints();
                        remote.SetDockingMode(false);
                        remote.Direction=Base6Directions.Direction.Forward;
                        remote.SpeedLimit=22;remote.SetCollisionAvoidance(true);
                        remote.FlightMode=FlightMode.OneWay;
                        if((here-planet.Centre).Length()<radius-12)
                            remote.AddWaypoint(planet.Centre+direction*radius,"CQ Delivery / Clear terrain");
                        remote.AddWaypoint(planet.Centre+up*radius,"CQ Delivery / Overhead");
                        remote.SetAutoPilotEnabled(true);
                        if(!sample.InboundActive)
                            runtime.RecordScoutDock(op.Id,"Crewed arrival from "+Math.Round(offset.Length())+" m");
                    }
                    sample.InboundActive=true;
                    return "Pilot aboard / inbound to Scout Pad";
                }
                if(sample.InboundBrake<0)
                {
                    remote.SetAutoPilotEnabled(false);
                    remote.ClearWaypoints();
                    remote.SetDockingMode(false);
                    sample.InboundBrake=ticks;
                }
                if(ticks-sample.InboundBrake<2||arrivalSpeed>1.2)
                    return "Braking before precision docking";
                if(height>600)
                    return "Arrival holding: above the precision docking range";
                runtime.RecordScoutDock(op.Id,string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Crewed arrival handed off at {0:F1} m above pad, {1:F1} m lateral, {2:F1} m/s",height,lateral,arrivalSpeed));
                sample.InboundComplete=true;
            }
            if(connected)
            {
                int dockSeconds=sample.Docking.Elapsed(ticks);
                CancelDocking(op.Id,sample,remote,recorder,move);
                var other=dock.OtherConnector;
                if(other==null||other.EntityId!=pad.EntityId)return "Connected to another grid";
                remote.SetAutoPilotEnabled(false);
                if(fortStop)
                {
                    if(reserves<.85||battery<.60){SetServiceMode(true);return "Refuelling and charging at Frontier Fort";}
                    if(!payload)return "Frontier Fort / repair required";
                    if(SetServiceMode(false))return "Frontier Fort / preparing departure";
                    dock.Disconnect();
                    runtime.AssertScoutState(op.Id,phase,(state,w,a)=>
                    {
                        a.ScoutSupplyLeg++;
                        GalaxyScout.Leg(a,w,state.Turn,direction,phase==GalaxyScout.Return);
                        a.ScoutCondition="Resupplied at Frontier Fort";
                    });
                    return "Resupplied at Frontier Fort";
                }
                SetServiceMode(true);
                if(sample.DockNotice!="Exact pad lock")
                {
                    sample.DockNotice="Exact pad lock";
                    runtime.RecordScoutDock(op.Id,"verified connector lock to Scout Pad "+pad.EntityId+
                        (dockSeconds<0?"":" after "+dockSeconds+" s"));
                }
                if(phase==GalaxyScout.Return)runtime.AssertScoutState(op.Id,phase,(state,w,a)=>GalaxyScout.ServiceAtHome(a,state.Turn));
                else if(phase==GalaxyScout.Service&&reserves>=.85&&chargeCap>0&&charge/chargeCap>=.60&&payload&&
                    GalaxyScout.CanFund(s.Factions[op.Owner],op,GalaxyScout.ServiceCost))
                    runtime.AssertScoutState(op.Id,phase,(state,w,a)=>{if(GalaxyScout.Fund(state.Factions[a.Owner],a,GalaxyScout.ServiceCost)){a.ScoutPhase=GalaxyScout.Ready;a.ScoutCondition=null;}});
                return !payload?"Docked / repair required":
                    phase==GalaxyScout.Ready?"Docked at Scout Pad / awaiting orders":"Docked / recharging and refuelling";
            }
            if(Vector3D.Dot(pad.WorldMatrix.Forward,home)<.90)
            {
                CancelDocking(op.Id,sample,remote,recorder,move);
                return HoldDock(remote,"Scout Pad must face up");
            }
            if(pad.Status==MyShipConnectorStatus.Connected||!ReservePad(op.Id,sample,pad.EntityId,ticks))
            {
                CancelDocking(op.Id,sample,remote,recorder,move);
                return HoldDock(remote,"Waiting: assigned Scout Pad is occupied or reserved");
            }
            var status=sample.Docking.Follow(remote,recorder,move,dock,pad,dockTimer,autoConnect,singleSeat&&player,planet,ticks,
                line=>runtime.RecordScoutDock(op.Id,line));
            if(status.StartsWith("Docking held:",StringComparison.Ordinal)||
                status=="Waiting outside automatic docking range")ReleasePad(op.Id,sample);
            if(status!=sample.DockNotice)
            {
                sample.DockNotice=status;
                if(status.StartsWith("Docking held:",StringComparison.Ordinal)||status=="Connecting to Scout Pad")
                    runtime.RecordScoutDock(op.Id,status);
            }
            return status;
        }

        private static void ObserveBurn(Sample sample,int ticks,double fuel,double charge)
        {
            if(sample.LastBurnTick>0&&ticks-sample.LastBurnTick<=3)
            {
                double dt=ticks-sample.LastBurnTick;
                if(dt>0)
                {
                    sample.FuelBurn=.8*sample.FuelBurn+.2*Math.Max(0,sample.LastFuel-fuel)/dt;
                    sample.ChargeBurn=.8*sample.ChargeBurn+.2*Math.Max(0,sample.LastCharge-charge)/dt;
                    sample.BurnSamples++;
                }
            }
            sample.LastFuel=fuel;sample.LastCharge=charge;sample.LastBurnTick=ticks;
        }

        private static string HoldDock(Sandbox.ModAPI.IMyRemoteControl remote,string status)
        {
            if(remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);
            return status;
        }

        private bool SetServiceMode(bool docked)
        {
            Sandbox.ModAPI.Ingame.IMyBatteryBlock reserve=null;
            if(docked)
                foreach(var b in blocks)
                {
                    var bat=b.FatBlock as Sandbox.ModAPI.Ingame.IMyBatteryBlock;
                    if(bat!=null&&bat.IsWorking&&(reserve==null||bat.MaxStoredPower>reserve.MaxStoredPower||bat.MaxStoredPower==reserve.MaxStoredPower&&bat.EntityId<reserve.EntityId))
                        reserve=bat;
                }
            bool changed=false;
            foreach(var b in blocks)
            {
                var tank=b.FatBlock as Sandbox.ModAPI.Ingame.IMyGasTank;
                if(tank!=null&&tank.Stockpile!=docked){tank.Stockpile=docked;changed=true;}
                var battery=b.FatBlock as Sandbox.ModAPI.Ingame.IMyBatteryBlock;
                var mode=docked&&battery!=reserve?ChargeMode.Recharge:ChargeMode.Auto;
                if(battery!=null&&battery.ChargeMode!=mode){battery.ChargeMode=mode;changed=true;}
            }
            return changed;
        }
    }
}
