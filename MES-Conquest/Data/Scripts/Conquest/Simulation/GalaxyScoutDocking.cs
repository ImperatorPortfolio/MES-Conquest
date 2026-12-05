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
    // blocks fly it; no thrust, gyro, or Remote Control docking overrides.
    internal sealed class GalaxyScoutDocking
    {
        private const string ActivateBehavior="ActivateBehavior";
        private const double PadClearance=36;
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
        private int stage,started,deadline,pendingCount,corrections;
        private double approachHeight;
        private string reason;

        internal bool Active{get{return stage>0;}}
        internal void Cancel(Sandbox.ModAPI.IMyPathRecorderBlock recorder,Sandbox.ModAPI.IMyFlightMovementBlock move)
        {
            Stop(recorder,move);
            stage=0;padId=0;reason=null;pendingCount=0;corrections=0;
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
            Stop(recorder,move);stage=-1;reason=why;pendingCount=0;return why;
        }

        internal string Follow(Sandbox.ModAPI.IMyRemoteControl remote,Sandbox.ModAPI.IMyPathRecorderBlock recorder,
            Sandbox.ModAPI.IMyFlightMovementBlock move,Sandbox.ModAPI.IMyShipConnector dock,Sandbox.ModAPI.IMyShipConnector pad,
            int ticks,Action<string> log)
        {
            if(remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);
            if(padId!=pad.EntityId){Cancel(recorder,move);padId=pad.EntityId;}
            if(pad.Status==MyShipConnectorStatus.Connected)
            {Cancel(recorder,move);return "Home Scout Pad is occupied";}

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
                Cancel(recorder,move);
                dock.Connect();
                return "Connecting to Scout Pad";
            }
            if(stage<0)return reason;
            if(side>350||height>650)
            {Cancel(recorder,move);return "Waiting outside automatic docking range";}

            Sandbox.ModAPI.IMyPathRecorderComponent route;
            var activate=move==null?null:move.GetProperty(ActivateBehavior) as ITerminalProperty<bool>;
            if(recorder==null||!recorder.IsWorking||move==null||!move.IsWorking||activate==null||!recorder.GetComponent(out route))
                return Hold(recorder,move,"Docking held: AI Recorder or AI Flight unavailable");
            if(route.IsRecording)return "Docking held: AI Recorder is recording";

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
                // Refuse to disable avoidance if the installed docking lane is blocked.
                if(!ClearLane(dock,pad,up,height,mateGap,padMatrix.Up,padMatrix.Right))
                    return Hold(recorder,move,"Docking held: Scout Pad descent lane is obstructed");
                QueueRoute(move,route,false,1,null,new Waypoint(recorderFromDock*mate,"CQ Pad / Precision dock"));
                stage=2;started=ticks;deadline=ticks+70;log("AI Recorder precision descent to Scout Pad "+pad.EntityId);
            }
            if(stage==2&&ticks%5==0)
            {
                var waypoint=move.CurrentWaypoint;
                var f=System.Globalization.CultureInfo.InvariantCulture;
                log("precision sample: height="+height.ToString("F1",f)+" m, lateral="+side.ToString("F1",f)+
                    " m, speed="+remote.GetShipSpeed().ToString("F1",f)+" m/s, waypoint="+(waypoint==null?"none":waypoint.Name));
            }
            if(stage==2&&(side>5||height<.1||!aligned))
            {
                if(height>8&&corrections==0)
                {
                    Stop(recorder,move);stage=0;pendingCount=0;corrections++;
                    log("precision approach drifted; returning overhead once with avoidance enabled");
                    return "Re-aligning above Scout Pad";
                }
                return Hold(recorder,move,"Docking held: scout left the precision docking lane");
            }
            if(stage==2&&height>mateGap+2&&ticks%3==0&&
                !ClearLane(dock,pad,up,height,mateGap,padMatrix.Up,padMatrix.Right))
                return Hold(recorder,move,"Docking held: Scout Pad descent lane became obstructed");
            if(ticks>deadline)
                return Hold(recorder,move,"Docking held: native AI did not reach the pad");
            return stage==2?"AI Flight descending to Scout Pad":"AI Flight approaching Scout Pad";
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
            Vector3D up,double height,double mateGap,Vector3D forward,Vector3D right)
        {
            var bottom=pad.GetPosition()+up*Math.Max(1.65,mateGap+.15);
            var top=dock.GetPosition(); // Check the actual diagonal back to the pad if the craft drifts.
            var hits=new List<IHitInfo>();
            for(int i=0;i<5;i++)
            {
                var shift=i==1?forward*1.5:i==2?-forward*1.5:i==3?right*1.5:i==4?-right*1.5:Vector3D.Zero;
                hits.Clear();MyAPIGateway.Physics.CastRay(top+shift,bottom+shift,hits,0);
                foreach(var hit in hits)
                    if(hit.HitEntity!=null&&hit.HitEntity.EntityId!=dock.CubeGrid.EntityId&&hit.HitEntity.EntityId!=dock.EntityId)
                        return false;
            }
            return true;
        }
    }
}
