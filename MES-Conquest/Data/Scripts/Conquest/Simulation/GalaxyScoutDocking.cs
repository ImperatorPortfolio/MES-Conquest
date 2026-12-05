using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Ingame;
using Sandbox.ModAPI.Interfaces;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    // Conquest supplies a pad-relative pose. The vanilla Recorder and Move
    // blocks fly it. The connector pair, not waypoint completion, proves capture.
    internal sealed class GalaxyScoutDocking
    {
        private const string ActivateBehavior="ActivateBehavior";
        private const double PadClearance=36;
        private const double DescentGateClearance=12;
        private const double BrakeGateClearance=4;
        private const float CruiseSpeed=8, LineupSpeed=2, CaptureSpeed=1;
        private const int CruiseApproach=1, PrecisionDescent=2, HoverAlignment=3, DropHandoff=4;
        private const double NativePadThreshold=20;
        internal const double GroundHandoff=25;
        private GalaxyScoutDrop drop;
        private bool measuredGround;
        private double padAboveGround;
        internal bool Dropping{get{return drop!=null;}}
        private sealed class Waypoint : IMyAutopilotWaypoint
        {
            public MatrixD Matrix{get;private set;}
            public MatrixD RelativeMatrix{get{return Matrix;}}
            public long RelatedEntityId{get{return 0;}}
            public string Name{get;private set;}
            internal Waypoint(MatrixD pose,string name){Matrix=pose;Name=name;}
        }

        private readonly List<IMyAutopilotWaypoint> points=new List<IMyAutopilotWaypoint>();
        private long padId;
        private int stage,started,deadline,pendingCount,progressAt,quietSince;
        private bool retried;
        private double bestHeight;
        private double approachHeight;
        private float speedCap;
        private string reason;
        private Sandbox.ModAPI.IMyTerminalBlock activeTimer;
        private Sandbox.ModAPI.IMyFunctionalBlock activeAutoConnect;
        private int captureStarted=-1, attemptStarted=-1;

        internal void StopDrop()
        {
            if(drop==null)return;
            drop.Stop();drop=null;
        }

        internal void TickDrop(Action<string> log)
        {
            if(drop==null)return;
            string failure;
            try{failure=drop.Step();}
            catch(Exception e){failure=e.Message;}
            if(failure==null)return;
            StopDrop();stage=-1;reason="Docking held: controlled drop aborted: "+failure;
            log(reason);
        }

        internal int Elapsed(int ticks){return attemptStarted<0?-1:ticks-attemptStarted;}

        internal bool Active{get{return stage>0||retried&&stage==0;}}
        internal void Cancel(Sandbox.ModAPI.IMyRemoteControl remote,Sandbox.ModAPI.IMyPathRecorderBlock recorder,
            Sandbox.ModAPI.IMyFlightMovementBlock move)
        {
            StopDrop();
            DisarmCapture();
            Stop(recorder,move);
            if(remote!=null&&remote.CurrentWaypoint.Name=="CQ Pad / Remote capture")
            {
                remote.SetAutoPilotEnabled(false);
                remote.ClearWaypoints();
                remote.SetDockingMode(false);
            }
            stage=0;padId=0;reason=null;pendingCount=0;retried=false;quietSince=0;attemptStarted=-1;measuredGround=false;
        }

        private static void Stop(Sandbox.ModAPI.IMyPathRecorderBlock recorder,Sandbox.ModAPI.IMyFlightMovementBlock move)
        {
            Sandbox.ModAPI.IMyPathRecorderComponent path;
            if(recorder!=null&&recorder.GetComponent(out path)&&path.IsPlaying)path.StopPlay();
            var active=move==null?null:move.GetProperty(ActivateBehavior) as ITerminalProperty<bool>;
            if(active!=null&&active.GetValue(move))active.SetValue(move,false);
        }

        private string Hold(Sandbox.ModAPI.IMyPathRecorderBlock recorder,Sandbox.ModAPI.IMyFlightMovementBlock move,string why)
        {
            DisarmCapture();Stop(recorder,move);stage=-1;reason=why;pendingCount=0;return why;
        }

        internal string Follow(Sandbox.ModAPI.IMyRemoteControl remote,Sandbox.ModAPI.IMyPathRecorderBlock recorder,
            Sandbox.ModAPI.IMyFlightMovementBlock move,Sandbox.ModAPI.IMyShipConnector dock,Sandbox.ModAPI.IMyShipConnector pad,
            Sandbox.ModAPI.IMyTerminalBlock timer,Sandbox.ModAPI.IMyFunctionalBlock autoConnect,
            bool mk1,EarthPlanet planet,int ticks,Action<string> log)
        {
            if(padId!=pad.EntityId){Cancel(remote,recorder,move);padId=pad.EntityId;}
            if(remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);
            activeTimer=timer;activeAutoConnect=autoConnect;
            if(pad.Status==MyShipConnectorStatus.Connected)
            {
                bool exact=dock.Status==MyShipConnectorStatus.Connected&&dock.OtherConnector!=null&&dock.OtherConnector.EntityId==pad.EntityId;
                Cancel(remote,recorder,move);
                return exact?"Connected to Scout Pad":"Home Scout Pad is occupied";
            }

            if(drop!=null)return "Controlled drop to Scout Pad";
            var padMatrix=pad.WorldMatrix;
            var up=padMatrix.Forward;
            var offset=dock.GetPosition()-pad.GetPosition();
            double height=Vector3D.Dot(offset,up);
            double side=(offset-up*height).Length();
            double mateGap=.5*(pad.CubeGrid.GridSize+dock.CubeGrid.GridSize)+.05;
            double facing=-Vector3D.Dot(dock.WorldMatrix.Forward,up);
            bool aligned=facing>.98;
            bool exactCapture=aligned&&height>=0&&offset.LengthSquared()<(mateGap+1.25)*(mateGap+1.25)&&remote.GetShipSpeed()<1.6&&
                dock.Status==MyShipConnectorStatus.Connectable&&pad.Status==MyShipConnectorStatus.Connectable&&
                dock.OtherConnector!=null&&dock.OtherConnector.EntityId==pad.EntityId;
            if(exactCapture)
            {
                if(timer!=null&&stage==PrecisionDescent)
                {
                    if(captureStarted<0)
                    {
                        Stop(recorder,move);
                        captureStarted=ticks;
                        if(autoConnect!=null)autoConnect.Enabled=true;
                        var start=timer.GetActionWithName("Start");
                        if(start!=null)start.Apply(timer);
                        log("Scout Mk1 final dock timer started for assigned pad "+pad.EntityId);
                    }
                    if(ticks-captureStarted<3)return "Connecting to Scout Pad";
                }
                int elapsedFrom=attemptStarted;
                Cancel(remote,recorder,move);
                attemptStarted=elapsedFrom;
                dock.Connect();
                return "Connecting to Scout Pad";
            }
            if(captureStarted>=0)return Hold(recorder,move,"Docking held: assigned connector moved out of capture range");
            if(stage<0)return reason;
            if(side>350||height>650)
            {Cancel(remote,recorder,move);return "Waiting outside automatic docking range";}
            if(attemptStarted<0)attemptStarted=ticks;

            Sandbox.ModAPI.IMyPathRecorderComponent route;
            var activate=move==null?null:move.GetProperty(ActivateBehavior) as ITerminalProperty<bool>;
            if(recorder==null||!recorder.IsWorking||move==null||!move.IsWorking||activate==null||!recorder.GetComponent(out route))
                return Hold(recorder,move,"Docking held: AI Recorder or AI Flight unavailable");
            if(route.IsRecording)return Hold(recorder,move,"Docking held: AI Recorder is recording");

            if(pendingCount!=0)
            {
                points.Clear();route.GetWaypoints(points);
                if(points.Count!=pendingCount)
                {
                    if(ticks-started>4)return Hold(recorder,move,"Docking held: native waypoints were not accepted");
                    return "Loading Scout Pad waypoints";
                }
                activate.SetValue(move,true);
                route.Play();
                pendingCount=0;
                if(!route.IsPlaying)
                    return Hold(recorder,move,"Docking held: vanilla AI Recorder refused to play");
                if(stage==DropHandoff)return "AI Flight to controlled-drop handoff";
                return stage==PrecisionDescent?"AI Flight descending to Scout Pad":stage==HoverAlignment?"AI Flight lining up with Scout Pad":"AI Flight approaching Scout Pad";
            }

            // The game records the Recorder's own world matrix, not the
            // connector's. Preserve that rigid offset at every target.
            var recorderFromDock=recorder.WorldMatrix*MatrixD.Invert(dock.WorldMatrix);
            var mate=ConnectorPose(padMatrix,pad.GetPosition(),mk1,recorderFromDock,mateGap);
            double speed=remote.GetShipSpeed();
            if(!measuredGround&&mk1&&planet!=null)
            {
                var point=pad.GetPosition();
                padAboveGround=Vector3D.Dot(point-planet.ProjectSurface(point),up);
                measuredGround=true;
            }
            if(measuredGround&&LowPad(padAboveGround)&&
                (stage==0||stage==DropHandoff))
            {
                // Keep the precision drop above the terrain-avoidance stall before taking over.
                double targetHeight=HandoffFromPad(padAboveGround,mateGap);
                if(height+padAboveGround>=GroundHandoff&&height>=mateGap+.65&&height<=targetHeight+15&&
                    side<=GalaxyScoutDrop.MaxHandoffOffset&&aligned&&speed<=.55)
                {
                    if(!ClearLane(dock,pad,up,mateGap,padMatrix.Up,padMatrix.Right,true))
                        return Hold(recorder,move,"Docking held: controlled-drop lane is obstructed");
                    var ready=GalaxyScoutDrop.TryStart(remote,dock,pad,mateGap,log);
                    if(ready==null)return Hold(recorder,move,"Docking held: controlled drop needs spare lift and no manual thrust overrides");
                    Stop(recorder,move);
                    drop=ready;stage=DropHandoff;
                    log("Controlled drop started "+(height+padAboveGround).ToString("F1",System.Globalization.CultureInfo.InvariantCulture)+
                        " m above local ground; pad "+pad.EntityId);
                    return "Controlled drop to Scout Pad";
                }
                if(stage==0)
                {
                    var target=mate;target.Translation=pad.GetPosition()+up*targetHeight;
                    var entry=recorder.WorldMatrix;entry.Translation+=up*Math.Max(0,targetHeight-height);
                    bool climb=height<targetHeight-2&&side>.8;
                    QueueRoute(move,route,true,ApproachSpeed(side,targetHeight-height),
                        climb?new Waypoint(entry,"CQ Pad / Clear terrain"):null,
                        new Waypoint(recorderFromDock*target,"CQ Pad / Controlled drop handoff"));
                    stage=DropHandoff;started=ticks;deadline=ticks+(int)Math.Ceiling((side+Math.Abs(height-targetHeight))/2+45);
                    return "AI Flight to controlled-drop handoff";
                }
                SetSpeed(move,ApproachSpeed(side,targetHeight-height));
                if(ticks>deadline)
                {
                    log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Drop handoff missed: {0:F1} m above ground, {1:F2} m off centre, {2:F2} m/s, alignment {3:F3}",
                        height+padAboveGround,side,speed,facing));
                    return Hold(recorder,move,"Docking held: could not settle at the controlled-drop handoff");
                }
                return "AI Flight to controlled-drop handoff";
            }
            // The close drop can keep its current yaw. The mate axis and
            // verified connector pair matter; a dock timer is not an airframe ID.
            bool shortEntry=mk1&&!retried&&(stage==0||stage==HoverAlignment)
                &&height>=mateGap+2&&height<=mateGap+13&&side<=2.25&&aligned&&speed<.85;
            if(shortEntry)
                mate=MatrixD.CreateWorld(mate.Translation,-up,dock.WorldMatrix.Up);
            bool headingAligned=Vector3D.Dot(dock.WorldMatrix.Up,mate.Up)>.96;
            // An already hovering scout can enter precision from its present height.
            // A failed descent still gets the existing full overhead recovery once.
            bool resumeClose=shortEntry||stage==0&&!retried&&height>=mateGap+2&&height<PadClearance
                &&side<=(height>=14?3:.8)&&aligned&&headingAligned&&speed<.75;
            if(resumeClose)approachHeight=height;

            // Cross the last few meters and turn at constant altitude. Do not
            // ask the same short waypoint to brake, turn and descend at once.
            bool canAlignHere=!retried&&height>=mateGap+5&&height<=PadClearance+3
                &&side<=10&&aligned&&speed<=1.5&&(!mk1||height>=14);
            // The authored descent itself supplies orientation. Permit its
            // first high waypoint to finish lining up a settled, upright ship.
            bool recordedEntry=mk1&&(stage==0||stage==CruiseApproach||stage==HoverAlignment)
                &&height>=14&&height<=PadClearance+4&&side<=2.5&&facing>.85&&speed<.85;
            if(!recordedEntry&&!resumeClose&&(stage==0||stage==CruiseApproach)&&canAlignHere&&
                ClearLane(dock,pad,up,mateGap,padMatrix.Up,padMatrix.Right))
            {
                approachHeight=height;
                var center=mate;center.Translation=pad.GetPosition()+up*height;
                var start=mate;start.Translation=dock.GetPosition();
                // Both points command the same heading; only the second
                // translates sideways. This route never commands a climb.
                QueueRoute(move,route,false,LineupSpeed,headingAligned?null:new Waypoint(recorderFromDock*start,"CQ Pad / Turn at hover"),
                    new Waypoint(recorderFromDock*center,"CQ Pad / Center at hover"));
                stage=HoverAlignment;started=ticks;deadline=ticks+35;
                log("AI Recorder lining up at current height over Scout Pad "+pad.EntityId);
                return "AI Flight lining up with Scout Pad";
            }
            if(stage==0&&!resumeClose&&!recordedEntry)
            {
                approachHeight=PadClearance;
                var approach=mate;approach.Translation=pad.GetPosition()+up*approachHeight;
                var entry=recorder.WorldMatrix;
                entry.Translation+=up*(approachHeight-height);
                bool climb=approachHeight-height>4&&side>3;
                QueueRoute(move,route,true,retried?3:ApproachSpeed(side,approachHeight-height),climb?new Waypoint(entry,"CQ Pad / Clear apron"):null,
                    new Waypoint(recorderFromDock*approach,"CQ Pad / Overhead"));
                stage=CruiseApproach;started=ticks;deadline=ticks+(int)Math.Ceiling((Math.Abs(approachHeight-height)+side)/2+45);
                log("AI Recorder approaching Scout Pad "+pad.EntityId);
                return "AI Flight approaching Scout Pad";
            }

            bool atAlignment=(stage==CruiseApproach||stage==HoverAlignment)&&side<1.5
                &&Math.Abs(height-approachHeight)<2&&aligned&&headingAligned&&speed<.75;
            if(resumeClose||recordedEntry||atAlignment)
            {
                if(!ClearLane(dock,pad,up,mateGap,padMatrix.Up,padMatrix.Right,true))
                    return Hold(recorder,move,"Docking held: Scout Pad descent lane is obstructed");
                if(recordedEntry)approachHeight=height;
                started=ticks;deadline=ticks+70;progressAt=ticks;bestHeight=height;quietSince=0;
                // The pad's Forward is its mating normal. Every flight target
                // is a desired ship connector pose on that normal, converted
                // to the Recorder's reference frame by the live rigid offset.
                // Keep one route active while adjusting its speed, not one
                // stop/restart per gate. A low entry skips gates above it.
                var capture=mate;capture.Translation=pad.GetPosition();
                var brake=mate;brake.Translation=capture.Translation+up*(mateGap+BrakeGateClearance);
                var descent=mate;descent.Translation=capture.Translation+up*(mateGap+DescentGateClearance);
                var lineup=mate;lineup.Translation=capture.Translation+up*height;
                bool needsLineup=!shortEntry&&(side>1.25||!aligned||!headingAligned);
                var first=needsLineup?new Waypoint(recorderFromDock*lineup,"CQ Pad / Precision alignment"):null;
                var upper=height>mateGap+DescentGateClearance+3?
                    new Waypoint(recorderFromDock*descent,"CQ Pad / Descent gate"):null;
                var lower=height>mateGap+BrakeGateClearance+2?
                    new Waypoint(recorderFromDock*brake,"CQ Pad / Brake gate"):null;
                if(first==null&&upper==null&&lower==null)
                    first=new Waypoint(recorderFromDock*lineup,"CQ Pad / Precision alignment");
                var final=new Waypoint(recorderFromDock*capture,"CQ Pad / Connector center");
                QueueRoute(move,route,false,DescentSpeed(height-mateGap,side,aligned&&headingAligned,retried),
                    first,upper,lower,final);
                stage=PrecisionDescent;
                log((shortEntry?"AI Recorder starting straight-down delivery to Scout Pad ":"AI Recorder flying connector-axis descent to Scout Pad ")+pad.EntityId+
                    " with "+pendingCount+" points; stock avoidance off inside checked lane");
                return "AI Flight descending to Scout Pad";
            }
            if(stage==HoverAlignment)
            {
                if(!ClearLane(dock,pad,up,mateGap,padMatrix.Up,padMatrix.Right,true))
                    return Hold(recorder,move,"Docking held: Scout Pad lineup lane became obstructed");
                if(side>12||Math.Abs(height-approachHeight)>4||!aligned)
                    return Hold(recorder,move,"Docking held: scout drifted out of the hover alignment area");
                if(ticks>deadline)
                {
                    var f=System.Globalization.CultureInfo.InvariantCulture;
                    return Hold(recorder,move,"Docking held: scout did not settle at approach height (lateral="+
                        side.ToString("F1",f)+" m, heading="+headingAligned+", speed="+speed.ToString("F1",f)+" m/s)");
                }
                return "AI Flight lining up with Scout Pad";
            }
            if(stage==CruiseApproach)
            {
                SetSpeed(move,retried?3:ApproachSpeed(side,approachHeight-height));
                if(ticks>deadline)
                {
                    var f=System.Globalization.CultureInfo.InvariantCulture;
                    return Hold(recorder,move,"Docking held: native AI did not align above pad (height="+
                        height.ToString("F1",f)+" m, lateral="+side.ToString("F1",f)+" m, facing="+
                        facing.ToString("F3",f)+", heading="+headingAligned+", speed="+speed.ToString("F1",f)+" m/s)");
                }
                return "AI Flight approaching Scout Pad";
            }

            SetSpeed(move,DescentSpeed(height-mateGap,side,aligned&&headingAligned,retried));
            bool driving=route.IsPlaying&&move.IsAutoPilotEnabled;
            if(driving)quietSince=0;
            else if(quietSince==0)quietSince=ticks;
            if(height<bestHeight-.5){bestHeight=height;progressAt=ticks;}

            if(ticks%5==0)
            {
                var waypoint=move.CurrentWaypoint;
                var f=System.Globalization.CultureInfo.InvariantCulture;
                log("precision sample: driver=AI Flight, height="+height.ToString("F1",f)+" m, lateral="+
                    side.ToString("F1",f)+" m, speed="+remote.GetShipSpeed().ToString("F1",f)+" m/s, waypoint="+
                    (waypoint==null?"none":waypoint.Name)+", aboveMate="+(height-mateGap).ToString("F1",f)+" m"+
                    ", cap="+speedCap.ToString("F1",f)+" m/s, dock="+dock.Status+", pad="+pad.Status);
            }
            if(height>mateGap+1&&(speedCap>CaptureSpeed||ticks%3==0)&&!ClearLane(dock,pad,up,mateGap,padMatrix.Up,padMatrix.Right))
                return Hold(recorder,move,"Docking held: Scout Pad descent lane became obstructed");

            string missed=null;
            // Keep the exact lock gate strict. At the top of an authored
            // descent, allow the Recorder to settle its own recorded pose.
            bool highAlignment=mk1&&height>=14&&facing>.85;
            if(side>5||height<.1||(!aligned&&!highAlignment))missed="scout left the precision docking lane";
            else if(height<mateGap-.35)missed="scout passed the expected capture height without connector lock";
            else if(quietSince!=0&&ticks-quietSince>=2)missed="AI Flight ended its waypoint without connector lock";
            else if(ticks-progressAt>13||ticks>deadline)missed="AI Flight stopped closing on the pad";
            if(missed!=null)
            {
                if(!retried&&aligned&&side<=5&&height>mateGap+2)
                {
                    Stop(recorder,move);stage=0;pendingCount=0;quietSince=0;retried=true;
                    log(missed+"; returning overhead for one Keen AI Flight retry");
                    return "Repositioning above Scout Pad for a native docking retry";
                }
                return Hold(recorder,move,"Docking held: "+missed);
            }
            return "AI Flight descending to Scout Pad";
        }

        private void QueueRoute(Sandbox.ModAPI.IMyFlightMovementBlock move,Sandbox.ModAPI.IMyPathRecorderComponent route,bool avoidance,float speed,Waypoint first,Waypoint last,Waypoint final=null,Waypoint fourth=null)
        {
            if(route.IsPlaying)route.StopPlay();
            route.DeleteAllWaypoints();
            route.RemoveBeacon(); // static pads use world coordinates
            route.RepeatPath=false;
            move.AlignToPGravity=true;
            move.LookAtPosition=null;
            move.MinimalAltitude=0;
            move.CollisionAvoidance=avoidance;
            move.PrecisionMode=true;
            move.SpeedLimit=speed;
            speedCap=speed;
            if(first!=null)route.AddWaypoint(first);
            if(last!=null)route.AddWaypoint(last);
            if(final!=null)route.AddWaypoint(final);
            if(fourth!=null)route.AddWaypoint(fourth);
            pendingCount=(first==null?0:1)+(last==null?0:1)+(final==null?0:1)+(fourth==null?0:1);
        }

        private void DisarmCapture()
        {
            if(activeAutoConnect!=null&&!activeAutoConnect.Closed&&activeAutoConnect.Enabled)activeAutoConnect.Enabled=false;
            if(captureStarted>=0&&activeTimer!=null&&!activeTimer.Closed)
            {
                var stop=activeTimer.GetActionWithName("Stop");
                if(stop!=null)stop.Apply(activeTimer);
            }
            captureStarted=-1;
        }

        internal static bool LowPad(double height){return height>=-.25&&height<NativePadThreshold-.1;}

        internal static double HandoffFromPad(double padAboveGround,double mateGap)
        {return Math.Max(GroundHandoff+.85-padAboveGround,mateGap+2.25);}

        internal void SuspendDrop(){if(drop!=null)drop.Suspend();}

        internal static MatrixD ConnectorPose(MatrixD pad,Vector3D center,bool mk1,MatrixD recorderFromDock,double height)
        {
            var axis=pad.Forward;
            var heading=pad.Up;
            if(mk1)
            {
                var recorderHeading=MatrixD.CreateWorld(Vector3D.Zero,pad.Right-.0352*pad.Up,axis);
                var authoredDock=MatrixD.Invert(recorderFromDock)*recorderHeading;
                var flat=authoredDock.Up-axis*Vector3D.Dot(authoredDock.Up,axis);
                if(flat.LengthSquared()>.5)heading=Vector3D.Normalize(flat);
            }
            return MatrixD.CreateWorld(center+axis*height,-axis,heading);
        }

        private static float ApproachSpeed(double side,double vertical)
        {
            // Fly the open approach faster; lower the cap as the hover gate
            // gets close, whether this leg is lateral or vertical.
            double remaining=Math.Max(side,Math.Abs(vertical));
            return (float)Math.Min(CruiseSpeed,Math.Max(3,remaining*.28));
        }

        private static float DescentSpeed(double aboveMate,double side,bool aligned,bool retry)
        {
            if(retry||aboveMate<=5)return CaptureSpeed;
            if(!aligned||side>1.5)return LineupSpeed;
            // Blend into the stock 1 m/s capture instead of arriving at the
            // connector with the higher descent cap. Updates are ~1 s apart.
            return (float)Math.Min(4,1+(aboveMate-5)*.25);
        }

        private void SetSpeed(Sandbox.ModAPI.IMyFlightMovementBlock move,float target)
        {
            if(Math.Abs(speedCap-target)<.05f)return;
            move.SpeedLimit=target;
            speedCap=target;
        }

        internal static bool ClearLane(Sandbox.ModAPI.IMyShipConnector dock,Sandbox.ModAPI.IMyShipConnector pad,
            Vector3D up,double mateGap,Vector3D forward,Vector3D right,bool centerFirst=false)
        {
            var position=dock.GetPosition();
            var bottom=pad.GetPosition()+up*(mateGap+.15);
            var grid=dock.CubeGrid;
            var bounds=grid.LocalAABB;
            var frame=grid.WorldMatrix;
            var centered=bottom+up*Vector3D.Dot(position-bottom,up);
            double loF=0,hiF=0,loR=0,hiR=0;
            for(int i=0;i<8;i++)
            {
                var local=new Vector3D((i&1)==0?bounds.Min.X:bounds.Max.X,
                    (i&2)==0?bounds.Min.Y:bounds.Max.Y,(i&4)==0?bounds.Min.Z:bounds.Max.Z);
                var edge=Vector3D.Transform(local,frame)-position;
                var f=Vector3D.Dot(edge,forward);var r=Vector3D.Dot(edge,right);
                loF=Math.Min(loF,f);hiF=Math.Max(hiF,f);loR=Math.Min(loR,r);hiR=Math.Max(hiR,r);
            }
            // Sample the projected hull footprint, not just rays near its connector.
            var hits=new List<IHitInfo>();
            for(int f=0;f<3;f++)for(int r=0;r<3;r++)
            {
                var shift=forward*(loF+(hiF-loF)*f*.5)+right*(loR+(hiR-loR)*r*.5);
                hits.Clear();
                if(centerFirst&&Vector3D.DistanceSquared(position,centered)>.01)
                    MyAPIGateway.Physics.CastRay(position+shift,centered+shift,hits,0);
                foreach(var hit in hits)
                    if(hit.HitEntity==null||hit.HitEntity.EntityId!=grid.EntityId&&hit.HitEntity.EntityId!=dock.EntityId)
                        return false;
                hits.Clear();
                MyAPIGateway.Physics.CastRay((centerFirst?centered:position)+shift,bottom+shift,hits,0);
                foreach(var hit in hits)
                    if(hit.HitEntity==null||hit.HitEntity.EntityId!=grid.EntityId&&hit.HitEntity.EntityId!=dock.EntityId)
                        return false;
            }
            return true;
        }
    }
}
