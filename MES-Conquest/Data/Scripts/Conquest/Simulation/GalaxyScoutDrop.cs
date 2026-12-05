using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Ingame;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    // Final descent only. No pathfinding, teleporting, or free fall.
    internal sealed class GalaxyScoutDrop
    {
        private readonly Sandbox.ModAPI.IMyRemoteControl remote;
        private readonly Sandbox.ModAPI.IMyShipConnector dock,pad;
        private readonly List<Sandbox.ModAPI.Ingame.IMyThrust> jets;
        private readonly Vector3D padPosition,axis;
        private readonly double gap;
        private readonly Action<string> log;
        private int steps;
        private bool stopped;
        private bool connecting,descentStarted;
        internal const double MaxHandoffOffset=1.4;
        private const double CenteredOffset=.65;

        private GalaxyScoutDrop(Sandbox.ModAPI.IMyRemoteControl remote,Sandbox.ModAPI.IMyShipConnector dock,
            Sandbox.ModAPI.IMyShipConnector pad,double gap,List<Sandbox.ModAPI.Ingame.IMyThrust> jets,Action<string> log)
        {
            this.remote=remote;this.dock=dock;this.pad=pad;this.gap=gap;this.jets=jets;this.log=log;
            padPosition=pad.GetPosition();axis=pad.WorldMatrix.Forward;
        }

        internal static GalaxyScoutDrop TryStart(Sandbox.ModAPI.IMyRemoteControl remote,Sandbox.ModAPI.IMyShipConnector dock,
            Sandbox.ModAPI.IMyShipConnector pad,double gap,Action<string> log)
        {
            var jets=new List<Sandbox.ModAPI.Ingame.IMyThrust>();
            var blocks=new List<IMySlimBlock>();
            dock.CubeGrid.GetBlocks(blocks);
            double lift=0;
            foreach(var b in blocks)
            {
                var j=b.FatBlock as Sandbox.ModAPI.Ingame.IMyThrust;
                if(j==null)continue;
                if(j.ThrustOverridePercentage>.001f)return null; // Leave manual overrides alone.
                if(j.IsWorking)lift+=Math.Max(0,Vector3D.Dot(j.WorldMatrix.Backward,pad.WorldMatrix.Forward))*j.MaxEffectiveThrust;
                jets.Add(j);
            }
            double weight=remote.CalculateShipMass().PhysicalMass*remote.GetNaturalGravity().Length();
            return weight>1&&lift>weight*1.12?new GalaxyScoutDrop(remote,dock,pad,gap,jets,log):null;
        }

        internal void Stop()
        {
            if(stopped)return;
            stopped=true;
            Suspend();
        }

        internal void Suspend()
        {
            foreach(var j in jets)
                if(!((VRage.ModAPI.IMyEntity)j).Closed&&j.ThrustOverridePercentage!=0)j.ThrustOverridePercentage=0;
            if(!remote.Closed)remote.DampenersOverride=true;
        }

        // Called every six simulation frames while this scout is in the drop.
        // Returns a failure only after normal damping has been restored by the owner.
        internal string Step()
        {
            if(remote.Closed||dock.Closed||pad.Closed||!remote.IsWorking||!dock.IsWorking||!pad.IsWorking)
                return "pad, connector or flight controller became unavailable";
            if(remote.IsUnderControl||remote.IsAutoPilotEnabled)return "flight controls were taken over";
            if((pad.GetPosition()-padPosition).LengthSquared()>.01||Vector3D.Dot(axis,pad.WorldMatrix.Forward)<.999)
                return "assigned connector moved";
            if(dock.Status==MyShipConnectorStatus.Connected)
                return dock.OtherConnector!=null&&dock.OtherConnector.EntityId==pad.EntityId?null:"connected to a different grid";
            if(pad.Status==MyShipConnectorStatus.Connected)return "assigned Scout Pad became occupied";

            var offset=dock.GetPosition()-padPosition;
            double height=Vector3D.Dot(offset,axis);
            var lateral=offset-axis*height;
            var v=(Vector3D)remote.GetShipVelocities().LinearVelocity;
            if(lateral.LengthSquared()>2.25||-Vector3D.Dot(dock.WorldMatrix.Forward,axis)<.975)
                return "scout drifted out of the landing lane";
            if(v.LengthSquared()>9)return "scout exceeded the descent speed limit";
            if(dock.Status==MyShipConnectorStatus.Connectable&&pad.Status==MyShipConnectorStatus.Connectable&&
                dock.OtherConnector!=null&&dock.OtherConnector.EntityId==pad.EntityId&&v.LengthSquared()<1)
            {
                Stop();
                if(!connecting){log("Controlled drop reached the assigned connector; locking");connecting=true;}
                dock.Connect();
                if(++steps>900)return "connector would not lock";
                return null;
            }
            if(connecting)return "connector lost capture before locking";
            if(height<gap-.2)return "scout reached mating height without connector lock";
            int step=++steps;
            if(step>750)return "controlled drop timed out";
            if(step%5==1&&height>gap+.65&&!GalaxyScoutDocking.ClearLane(dock,pad,axis,gap,pad.WorldMatrix.Up,pad.WorldMatrix.Right,!descentStarted))
                return "the descent lane became obstructed";

            double above=height-gap;
            if(!descentStarted&&lateral.LengthSquared()<=CenteredOffset*CenteredOffset)
            {
                descentStarted=true;
                log("Scout centered over the assigned connector; descending");
            }
            double down=!descentStarted?0:above>2.5?1.35:above>.8?.55:.25;
            var correction=-lateral*.85;
            double length=correction.Length();
            if(length>.45)correction*=.45/length;
            var acceleration=(correction-axis*down-v)*2.5;
            var gravity=(Vector3D)remote.GetNaturalGravity();
            double mass=remote.CalculateShipMass().PhysicalMass;
            var needed=(acceleration-gravity)*mass;
            var frame=remote.WorldMatrix;
            double fx=Vector3D.Dot(needed,frame.Right),fy=Vector3D.Dot(needed,frame.Up),fz=Vector3D.Dot(needed,frame.Forward);
            double cx=0,cy=0,cz=0,upForce=0;
            foreach(var j in jets)
            {
                if(((VRage.ModAPI.IMyEntity)j).Closed||!j.IsWorking)continue;
                var dir=j.WorldMatrix.Backward;double force=j.MaxEffectiveThrust;
                upForce+=Math.Max(0,Vector3D.Dot(dir,axis))*force;
                if(Vector3D.Dot(dir,frame.Right)*Math.Sign(fx)>.9)cx+=force;
                if(Vector3D.Dot(dir,frame.Up)*Math.Sign(fy)>.9)cy+=force;
                if(Vector3D.Dot(dir,frame.Forward)*Math.Sign(fz)>.9)cz+=force;
            }
            if(upForce<mass*gravity.Length()*1.08)
                return "not enough lift to brake";
            remote.DampenersOverride=false;
            foreach(var j in jets)
            {
                if(((VRage.ModAPI.IMyEntity)j).Closed)continue;
                double amount=0;
                if(j.IsWorking)
                {
                    var dir=j.WorldMatrix.Backward;
                    if(cx>0&&Vector3D.Dot(dir,frame.Right)*Math.Sign(fx)>.9)amount=Math.Abs(fx)/cx;
                    else if(cy>0&&Vector3D.Dot(dir,frame.Up)*Math.Sign(fy)>.9)amount=Math.Abs(fy)/cy;
                    else if(cz>0&&Vector3D.Dot(dir,frame.Forward)*Math.Sign(fz)>.9)amount=Math.Abs(fz)/cz;
                }
                float command=(float)Math.Min(1,amount);
                if(Math.Abs(j.ThrustOverridePercentage-command)>.001f)j.ThrustOverridePercentage=command;
            }
            return null;
        }
    }
}
