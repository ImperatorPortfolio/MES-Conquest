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
    // blocks fly it. A missed close-in capture can use Keen Remote Control docking mode.
    internal sealed class GalaxyScoutDocking
    {
        private const string ActivateBehavior="ActivateBehavior";
        private const double PadClearance=36;
        private const string RemoteCapture="CQ Pad / Remote capture";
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
        private bool retryWithRemote;
        private double bestHeight;
        private double approachHeight;
        private string reason;

        internal bool Active{get{return stage>0||retryWithRemote&&stage==0;}}
        internal void Cancel(Sandbox.ModAPI.IMyRemoteControl remote,Sandbox.ModAPI.IMyPathRecorderBlock recorder,
            Sandbox.ModAPI.IMyFlightMovementBlock move)
        {
            Stop(recorder,move);
            StopRemoteCapture(remote);
            stage=0;padId=0;reason=null;pendingCount=0;retryWithRemote=false;quietSince=0;
        }

        private void StopRemoteCapture(Sandbox.ModAPI.IMyRemoteControl remote)
        {
            if(remote==null||(stage!=3&&remote.CurrentWaypoint.Name!=RemoteCapture))return;
            remote.SetAutoPilotEnabled(false);
            remote.ClearWaypoints();
            remote.SetDockingMode(false);
        }

        private static void Stop(Sandbox.ModAPI.IMyPathRecorderBlock recorder,Sandbox.ModAPI.IMyFlightMovementBlock move)
        {
            Sandbox.ModAPI.IMyPathRecorderComponent path;
            if(recorder!=null&&recorder.GetComponent(out path)&&path.IsPlaying)path.StopPlay();
            var active=move==null?null:move.GetProperty(ActivateBehavior) as ITerminalProperty<bool>;
            if(active!=null&&active.GetValue(move))active.SetValue(move,false);
        }

        private string Hold(Sandbox.ModAPI.IMyRemoteControl remote,Sandbox.ModAPI.IMyPathRecorderBlock recorder,Sandbox.ModAPI.IMyFlightMovementBlock move,string why)
        {
            Stop(recorder,move);StopRemoteCapture(remote);stage=-1;reason=why;pendingCount=0;return why;
        }

        internal string Follow(Sandbox.ModAPI.IMyRemoteControl remote,Sandbox.ModAPI.IMyPathRecorderBlock recorder,
            Sandbox.ModAPI.IMyFlightMovementBlock move,Sandbox.ModAPI.IMyShipConnector dock,Sandbox.ModAPI.IMyShipConnector pad,
            int ticks,Action<string> log)
        {
            if(padId!=pad.EntityId){Cancel(remote,recorder,move);padId=pad.EntityId;}
            if(stage!=3&&remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);
            if(pad.Status==MyShipConnectorStatus.Connected)
            {Cancel(remote,recorder,move);return "Home Scout Pad is occupied";}

            var padMatrix=pad.WorldMatrix;
            var up=padMatrix.Forward;
            var offset=dock.GetPosition()-pad.GetPosition();
            double height=Vector3D.Dot(offset,up);
            double side=(offset-up*height).Length();
            double mateGap=.5*(pad.CubeGrid.GridSize+dock.CubeGrid.GridSize)+.05;
            bool aligned=Vector3D.Dot(dock.WorldMatrix.Forward,up)<-.98;
            if(aligned&&height>=0&&offset.LengthSquared()<(mateGap+1.25)*(mateGap+1.25)&&remote.GetShipSpeed()<1.6&&
                dock.Status==MyShipConnectorStatus.Connectable&&pad.Status==MyShipConnectorStatus.Connectable&&
                dock.OtherConnector!=null&&dock.OtherConnector.EntityId==pad.EntityId)
            {
                Cancel(remote,recorder,move);
                dock.Connect();
                return "Connecting to Scout Pad";
            }
            if(stage<0)return reason;
            if(side>350||height>650)
            {Cancel(remote,recorder,move);return "Waiting outside automatic docking range";}

            Sandbox.ModAPI.IMyPathRecorderComponent route;
            var activate=move==null?null:move.GetProperty(ActivateBehavior) as ITerminalProperty<bool>;
            if(recorder==null||!recorder.IsWorking||move==null||!move.IsWorking||activate==null||!recorder.GetComponent(out route))
                return Hold(remote,recorder,move,"Docking held: AI Recorder or AI Flight unavailable");
            if(route.IsRecording)return Hold(remote,recorder,move,"Docking held: AI Recorder is recording");

            if(pendingCount!=0)
            {
                points.Clear();route.GetWaypoints(points);
                if(points.Count!=pendingCount)
                {
                    if(ticks-started>4)return Hold(remote,recorder,move,"Docking held: native waypoints were not accepted");
                    return "Loading Scout Pad waypoints";
                }
                activate.SetValue(move,true);
                route.Play();
                pendingCount=0;
                if(!route.IsPlaying)
                    return Hold(remote,recorder,move,"Docking held: vanilla AI Recorder refused to play");
                return stage==2?"AI Flight descending to Scout Pad":"AI Flight approaching Scout Pad";
            }

            // The game records the Recorder's own world matrix, not the
            // connector's. Preserve that rigid offset at every target.
            var recorderFromDock=recorder.WorldMatrix*MatrixD.Invert(dock.WorldMatrix);
            var mate=MatrixD.CreateWorld(pad.GetPosition()+up*mateGap,-up,padMatrix.Up);
            if(stage==0)
            {
                approachHeight=PadClearance;
                var approach=mate;approach.Translation=pad.GetPosition()+up*approachHeight;
                var entry=recorder.WorldMatrix;
                entry.Translation+=up*(approachHeight-height);
                bool climb=approachHeight-height>4&&side>3;
                QueueRoute(move,route,true,5,climb?new Waypoint(entry,"CQ Pad / Clear apron"):null,
                    new Waypoint(recorderFromDock*approach,"CQ Pad / Overhead"));
                stage=1;started=ticks;deadline=ticks+(int)Math.Ceiling((Math.Abs(approachHeight-height)+side)/3+35);
                log("AI Recorder approaching Scout Pad "+pad.EntityId);
                return "AI Flight approaching Scout Pad";
            }

            bool headingAligned=Vector3D.Dot(dock.WorldMatrix.Up,padMatrix.Up)>.96;
            if(stage==1&&side<1.5&&Math.Abs(height-approachHeight)<2&&aligned&&headingAligned&&remote.GetShipSpeed()<.75)
            {
                if(!ClearLane(dock,pad,up,mateGap,padMatrix.Up,padMatrix.Right))
                    return Hold(remote,recorder,move,"Docking held: Scout Pad descent lane is obstructed");
                started=ticks;deadline=ticks+70;progressAt=ticks;bestHeight=height;quietSince=0;
                if(retryWithRemote)
                {
                    Stop(recorder,move);
                    if(route.IsPlaying||move.IsAutoPilotEnabled)
                        return Hold(remote,recorder,move,"Docking held: AI Flight did not release control");
                    // The native Remote Control definition does not apply the
                    // AI Move block's terrain-height bias. Use only in a checked lane.
                    remote.SetAutoPilotEnabled(false);remote.ClearWaypoints();
                    remote.SetDockingMode(true);
                    remote.Direction=Base6Directions.Direction.Down;
                    remote.SpeedLimit=1;
                    remote.SetCollisionAvoidance(false);
                    remote.FlightMode=FlightMode.OneWay;
                    var remoteFromDock=remote.WorldMatrix*MatrixD.Invert(dock.WorldMatrix);
                    remote.AddWaypoint((remoteFromDock*mate).Translation,RemoteCapture);
                    stage=3;remote.SetAutoPilotEnabled(true);
                    log("Keen Remote Control docking mode: precision retry to pad "+pad.EntityId);
                    return "Remote Control precision retry";
                }
                QueueRoute(move,route,false,1,null,new Waypoint(recorderFromDock*mate,"CQ Pad / Precision dock"));
                stage=2;log("AI Recorder precision descent to Scout Pad "+pad.EntityId);
                return "AI Flight descending to Scout Pad";
            }
            if(stage==1)
            {
                if(ticks>deadline)return Hold(remote,recorder,move,"Docking held: native AI did not align above pad");
                return "AI Flight approaching Scout Pad";
            }

            bool driving=stage==3?remote.IsAutoPilotEnabled:route.IsPlaying&&move.IsAutoPilotEnabled;
            if(driving)quietSince=0;
            else if(quietSince==0)quietSince=ticks;
            if(height<bestHeight-.5){bestHeight=height;progressAt=ticks;}
            var owner=stage==3?"Remote Control":"AI Flight";
            if(ticks%5==0)
            {
                var waypoint=move.CurrentWaypoint;
                var f=System.Globalization.CultureInfo.InvariantCulture;
                log("precision sample: driver="+owner+", height="+height.ToString("F1",f)+" m, lateral="+
                    side.ToString("F1",f)+" m, speed="+remote.GetShipSpeed().ToString("F1",f)+" m/s, waypoint="+
                    (stage==3?(driving?RemoteCapture:"none"):(waypoint==null?"none":waypoint.Name))+
                    ", moveAlt="+move.MinimalAltitude.ToString("F1",f)+" m, dock="+dock.Status+", pad="+pad.Status);
            }
            if(height>mateGap+1&&ticks%3==0&&!ClearLane(dock,pad,up,mateGap,padMatrix.Up,padMatrix.Right))
                return Hold(remote,recorder,move,"Docking held: Scout Pad descent lane became obstructed");

            string missed=null;
            if(side>5||height<.1||!aligned)missed="scout left the precision docking lane";
            else if(quietSince!=0&&ticks-quietSince>=2)missed=owner+" ended its waypoint without connector lock";
            else if(ticks-progressAt>13||ticks>deadline)missed=owner+" stopped closing on the pad";
            if(missed!=null)
            {
                if(!retryWithRemote&&height>mateGap+2)
                {
                    Stop(recorder,move);stage=0;pendingCount=0;quietSince=0;retryWithRemote=true;
                    log(missed+"; returning overhead for a Keen Remote Control docking retry");
                    return "Repositioning above Scout Pad for a native docking retry";
                }
                return Hold(remote,recorder,move,"Docking held: "+missed);
            }
            return stage==3?"Remote Control precision retry":"AI Flight descending to Scout Pad";
        }

        private void QueueRoute(Sandbox.ModAPI.IMyFlightMovementBlock move,Sandbox.ModAPI.IMyPathRecorderComponent route,bool avoidance,float speed,Waypoint first,Waypoint last)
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
            pendingCount=first==null?1:2;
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
