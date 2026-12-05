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
        private const double LowerGateHeight=12;
        private const int CruiseApproach=1, PrecisionDescent=2, HoverAlignment=3;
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
        private string reason;
        private Sandbox.ModAPI.IMyTerminalBlock activeTimer;
        private Sandbox.ModAPI.IMyFunctionalBlock activeAutoConnect;
        private int captureStarted=-1;

        internal bool Active{get{return stage>0||retried&&stage==0;}}
        internal void Cancel(Sandbox.ModAPI.IMyRemoteControl remote,Sandbox.ModAPI.IMyPathRecorderBlock recorder,
            Sandbox.ModAPI.IMyFlightMovementBlock move)
        {
            DisarmCapture();
            Stop(recorder,move);
            if(remote!=null&&remote.CurrentWaypoint.Name=="CQ Pad / Remote capture")
            {
                remote.SetAutoPilotEnabled(false);
                remote.ClearWaypoints();
                remote.SetDockingMode(false);
            }
            stage=0;padId=0;reason=null;pendingCount=0;retried=false;quietSince=0;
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
            int ticks,Action<string> log)
        {
            if(padId!=pad.EntityId){Cancel(remote,recorder,move);padId=pad.EntityId;}
            if(remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);
            bool recorded=timer!=null;
            activeTimer=timer;activeAutoConnect=autoConnect;
            if(pad.Status==MyShipConnectorStatus.Connected)
            {
                bool exact=dock.Status==MyShipConnectorStatus.Connected&&dock.OtherConnector!=null&&dock.OtherConnector.EntityId==pad.EntityId;
                Cancel(remote,recorder,move);
                return exact?"Connected to Scout Pad":"Home Scout Pad is occupied";
            }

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
                if(recorded&&stage==PrecisionDescent)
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
                Cancel(remote,recorder,move);
                dock.Connect();
                return "Connecting to Scout Pad";
            }
            if(captureStarted>=0)return Hold(recorder,move,"Docking held: assigned connector moved out of capture range");
            if(stage<0)return reason;
            if(side>350||height>650)
            {Cancel(remote,recorder,move);return "Waiting outside automatic docking range";}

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
                return stage==PrecisionDescent?"AI Flight descending to Scout Pad":stage==HoverAlignment?"AI Flight lining up with Scout Pad":"AI Flight approaching Scout Pad";
            }

            // The game records the Recorder's own world matrix, not the
            // connector's. Preserve that rigid offset at every target.
            var recorderFromDock=recorder.WorldMatrix*MatrixD.Invert(dock.WorldMatrix);
            var mate=MatrixD.CreateWorld(pad.GetPosition()+up*mateGap,-up,padMatrix.Up);
            var authored=recorded?RecordedRoute(padMatrix):null;
            if(authored!=null)
            {
                // Keep the recorded yaw for cruise and alignment too; the
                // raised pad's facing labels do not prescribe cockpit heading.
                var authoredDock=MatrixD.Invert(recorderFromDock)*authored[0];
                mate=MatrixD.CreateWorld(mate.Translation,authoredDock.Forward,authoredDock.Up);
            }
            bool headingAligned=Vector3D.Dot(dock.WorldMatrix.Up,mate.Up)>.96;
            double speed=remote.GetShipSpeed();
            // An already hovering scout can enter precision from its present height.
            // A failed descent still gets the existing full overhead recovery once.
            bool resumeClose=stage==0&&!retried&&height>=mateGap+4&&height<PadClearance
                &&side<=3&&aligned&&headingAligned&&speed<.75&&(!recorded||height>=14);
            if(resumeClose)approachHeight=height;

            // Cross the last few meters and turn at constant altitude. Do not
            // ask the same short waypoint to brake, turn and descend at once.
            bool canAlignHere=!retried&&height>=mateGap+5&&height<=PadClearance+3
                &&side<=10&&aligned&&speed<=1.5&&(!recorded||height>=14);
            // The authored descent itself supplies orientation. Permit its
            // first high waypoint to finish lining up a settled, upright ship.
            bool recordedEntry=recorded&&(stage==0||stage==CruiseApproach||stage==HoverAlignment)
                &&height>=14&&height<=PadClearance+4&&side<=2.5&&facing>.85&&speed<.85;
            if(!recordedEntry&&!resumeClose&&(stage==0||stage==CruiseApproach)&&canAlignHere&&
                ClearLane(dock,pad,up,mateGap,padMatrix.Up,padMatrix.Right))
            {
                approachHeight=height;
                var center=mate;center.Translation=pad.GetPosition()+up*height;
                var start=mate;start.Translation=dock.GetPosition();
                // Both points command the same heading; only the second
                // translates sideways. This route never commands a climb.
                QueueRoute(move,route,false,1,new Waypoint(recorderFromDock*start,"CQ Pad / Turn at hover"),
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
                QueueRoute(move,route,true,3,climb?new Waypoint(entry,"CQ Pad / Clear apron"):null,
                    new Waypoint(recorderFromDock*approach,"CQ Pad / Overhead"));
                stage=CruiseApproach;started=ticks;deadline=ticks+(int)Math.Ceiling((Math.Abs(approachHeight-height)+side)/2+45);
                log("AI Recorder approaching Scout Pad "+pad.EntityId);
                return "AI Flight approaching Scout Pad";
            }

            bool atAlignment=(stage==CruiseApproach||stage==HoverAlignment)&&side<1.5
                &&Math.Abs(height-approachHeight)<2&&aligned&&headingAligned&&speed<.75;
            if(resumeClose||recordedEntry||atAlignment)
            {
                if(!ClearLane(dock,pad,up,mateGap,padMatrix.Up,padMatrix.Right))
                    return Hold(recorder,move,"Docking held: Scout Pad descent lane is obstructed");
                if(recordedEntry)approachHeight=height;
                started=ticks;deadline=ticks+70;progressAt=ticks;bestHeight=height;quietSince=0;
                // Keep alignment and descent in one Recorder run. Starting a new
                // run with the connector as its first target can finish short.
                var gate=mate;gate.Translation=pad.GetPosition()+up*approachHeight;
                var lower=mate;lower.Translation=pad.GetPosition()+up*Math.Min(LowerGateHeight,(approachHeight+mateGap)*.5);
                // Aim the ship connector at the pad block center, not the estimated
                // mating gap. Transform that pose to the Recorder's own reference.
                // The exact connector pair still has to become connectable to lock.
                var capture=mate;capture.Translation=pad.GetPosition();
                if(authored!=null)
                {
                    QueueRoute(move,route,false,1,new Waypoint(authored[0],"CQ Pad / Mk1 down 1"),
                        new Waypoint(authored[1],"CQ Pad / Mk1 down 2"),
                        new Waypoint(authored[2],"CQ Pad / Mk1 down 3"),
                        new Waypoint(authored[3],"CQ Pad / Mk1 final"));
                    stage=PrecisionDescent;
                    log("AI Recorder flying the four recorded Scout Mk1 descent points to pad "+pad.EntityId);
                    return "AI Flight descending to Scout Pad";
                }
                QueueRoute(move,route,false,1,new Waypoint(recorderFromDock*gate,"CQ Pad / Precision alignment"),
                    new Waypoint(recorderFromDock*lower,"CQ Pad / Lower approach"),
                    new Waypoint(recorderFromDock*capture,"CQ Pad / Connector center"));
                stage=PrecisionDescent;log(resumeClose?"AI Recorder resuming precision descent from current hover at Scout Pad "+pad.EntityId:
                    "AI Recorder staged precision descent to Scout Pad "+pad.EntityId);
                return "AI Flight descending to Scout Pad";
            }
            if(stage==HoverAlignment)
            {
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
                if(ticks>deadline)
                {
                    var f=System.Globalization.CultureInfo.InvariantCulture;
                    return Hold(recorder,move,"Docking held: native AI did not align above pad (height="+
                        height.ToString("F1",f)+" m, lateral="+side.ToString("F1",f)+" m, facing="+
                        facing.ToString("F3",f)+", heading="+headingAligned+", speed="+speed.ToString("F1",f)+" m/s)");
                }
                return "AI Flight approaching Scout Pad";
            }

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
                    ", moveAlt="+move.MinimalAltitude.ToString("F1",f)+" m, dock="+dock.Status+", pad="+pad.Status);
            }
            if(height>mateGap+1&&ticks%3==0&&!ClearLane(dock,pad,up,mateGap,padMatrix.Up,padMatrix.Right))
                return Hold(recorder,move,"Docking held: Scout Pad descent lane became obstructed");

            string missed=null;
            // Keep the exact lock gate strict. At the top of an authored
            // descent, allow the Recorder to settle its own recorded pose.
            bool highAlignment=recorded&&height>=14&&facing>.85;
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
            if(first!=null)route.AddWaypoint(first);
            route.AddWaypoint(last);
            if(final!=null)route.AddWaypoint(final);
            if(fourth!=null)route.AddWaypoint(fourth);
            pendingCount=(first==null?1:2)+(final==null?0:1)+(fourth==null?0:1);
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

        // Recorder positions and attitudes measured in the working pad's frame.
        // No save-specific world position, block ID or beacon is baked in.
        private static MatrixD[] RecordedRoute(MatrixD pad)
        {
            return new[]
            {
                Pose(pad,-1.00016,0.02863,13.53574,0.99935,-0.03511,-0.00855,0.00854,-0.00058,0.99996),
                Pose(pad,-1.05025,0.03206,7.66905,0.99935,-0.03511,-0.00855,0.00854,-0.00058,0.99996),
                Pose(pad,-1.08624,0.03452,3.45229,0.99935,-0.03512,-0.00855,0.00854,-0.00058,0.99996),
                Pose(pad,-0.99319,0.03558,1.51727,0.99938,-0.0352,0,0,-0.00001,1)
            };
        }

        private static MatrixD Pose(MatrixD pad,double x,double y,double z,
            double fx,double fy,double fz,double ux,double uy,double uz)
        {
            var p=pad.Translation+pad.Right*x+pad.Up*y+pad.Forward*z;
            var forward=pad.Right*fx+pad.Up*fy+pad.Forward*fz;
            var up=pad.Right*ux+pad.Up*uy+pad.Forward*uz;
            return MatrixD.CreateWorld(p,Vector3D.Normalize(forward),Vector3D.Normalize(up));
        }

        private static bool ClearLane(Sandbox.ModAPI.IMyShipConnector dock,Sandbox.ModAPI.IMyShipConnector pad,
            Vector3D up,double mateGap,Vector3D forward,Vector3D right)
        {
            var position=dock.GetPosition();
            var bottom=pad.GetPosition()+up*(mateGap+.15);
            var grid=dock.CubeGrid;
            var bounds=grid.LocalAABB;
            var frame=grid.WorldMatrix;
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
                hits.Clear();MyAPIGateway.Physics.CastRay(position+shift,bottom+shift,hits,0);
                foreach(var hit in hits)
                    if(hit.HitEntity==null||hit.HitEntity.EntityId!=grid.EntityId&&hit.HitEntity.EntityId!=dock.EntityId)
                        return false;
            }
            return true;
        }
    }
}
