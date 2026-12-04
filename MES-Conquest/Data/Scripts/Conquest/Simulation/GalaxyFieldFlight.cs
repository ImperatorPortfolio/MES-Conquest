using System;
using System.Collections.Generic;
using Sandbox.Common.ObjectBuilders;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Ingame;
using VRage.Game;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    // Native flight is only active near observers. Campaign-owned waypoint
    // targets are local, terrain-cleared segments, not the global straight chord.
    internal sealed class GalaxyFieldFlight
    {
        private const string Controller="CQ / Flight controller";
                private const double Leg=550, Clearance=65;
        internal const string RouteBlocked="Route blocked after three clearance retries";
        private sealed class Route
        {
            public long Grid;
            public int Target,Depart,Retry,ProgressCheck,Stalls;public Vector3D LastProgress,Goal;
            public bool Returning;
        }
        private readonly Dictionary<long,Route> routes=new Dictionary<long,Route>();
        private readonly List<IMySlimBlock> controllers=new List<IMySlimBlock>();
        internal static bool IsAircraft(GalaxyOperation op)
        {return op.Kind==GalaxyOperations.Scout||op.Kind==GalaxyOperations.Prospector||GalaxyAirPatrol.AirWing(op);}
        internal static void Prepare(MyObjectBuilder_CubeGrid builder)
        {
            int replace=-1;
            for(int i=0;i<builder.CubeBlocks.Count;i++)
            {
                var block=builder.CubeBlocks[i];
                if(block is MyObjectBuilder_RemoteControl)return;
                if(block.SubtypeName=="SmallFlightMovement")replace=i;
            }
            if(replace<0)return;
            var prior=builder.CubeBlocks[replace];
            // Reuse a native single-cell flight-block position. Disable the
            // stock automation controllers so they do not seize this new route.
            for(int i=0;i<builder.CubeBlocks.Count;i++)
            {
                var b=builder.CubeBlocks[i];
                if(b.SubtypeName.StartsWith("Small",StringComparison.Ordinal)&&
                    (b.SubtypeName.IndexOf("Behavior",StringComparison.OrdinalIgnoreCase)>=0||
                    b.SubtypeName.IndexOf("Combat",StringComparison.OrdinalIgnoreCase)>=0||
                    b.SubtypeName.IndexOf("Mission",StringComparison.OrdinalIgnoreCase)>=0||
                    b.SubtypeName.IndexOf("PathRecorder",StringComparison.OrdinalIgnoreCase)>=0||
                    b.SubtypeName.IndexOf("EventController",StringComparison.OrdinalIgnoreCase)>=0))
                {
                    var terminal=b as MyObjectBuilder_FunctionalBlock;if(terminal!=null)terminal.Enabled=false;
                }
            }
            builder.CubeBlocks[replace]=new MyObjectBuilder_RemoteControl{
                SubtypeName="SmallBlockRemoteControl",EntityId=prior.EntityId,Min=prior.Min,BlockOrientation=prior.BlockOrientation,
                ColorMaskHSV=prior.ColorMaskHSV,Owner=prior.Owner,BuiltBy=prior.BuiltBy,ShareMode=prior.ShareMode,
                CustomName=Controller
            };
        }
        internal void Forget(long id){routes.Remove(id);}
        internal string Follow(GalaxyOperation op,IMyCubeGrid grid,EarthPlanet planet,int ticks,Vector3D? escortContact=null)
        {
            if(!IsAircraft(op)||planet==null)return null;
            Route route;
            if(!routes.TryGetValue(op.Id,out route)||route.Grid!=grid.EntityId)
            {route=new Route{Grid=grid.EntityId,Target=int.MinValue};routes[op.Id]=route;}
            if(ticks<route.Retry)return null;
            route.Retry=ticks+6;
            controllers.Clear();grid.GetBlocks(controllers,b=>b.FatBlock is Sandbox.ModAPI.IMyRemoteControl);
            Sandbox.ModAPI.IMyRemoteControl remote=null;
            foreach(var b in controllers)
            {
                var item=b.FatBlock as Sandbox.ModAPI.IMyRemoteControl;
                if(item!=null&&item.CustomName==Controller){remote=item;break;}
            }
            if(remote==null)return "Flight controller missing; stream out and return";
            if(remote.IsUnderControl)return "Manual control";
            if(!remote.IsWorking)return "Flight controller offline";
            remote.DampenersOverride=true;
            if(op.Target<0)
            {
                if(remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);
                route.Target=-1;return "Holding at home";
            }
            var here=grid.GetPosition();
            var up=Vector3D.Normalize(here-planet.Centre);
            var toward=op.Kind==GalaxyOperations.Scout?(op.Returning?GalaxyScout.Home(op):GalaxyScout.Objective(op)):
                GalaxyEscort.Is(op)&&escortContact.HasValue?escortContact.Value:
                GalaxyAirPatrol.AirWing(op)&&op.ResponseDirection.LengthSquared()>.5?op.ResponseDirection:TerritorialControl.Centre(op.Returning?op.Home:op.Target);
            double distance=ForecastFrontier.Distance(up,toward,planet.Radius);
            if(distance<(op.Kind==GalaxyOperations.Scout?15:120)&&!remote.IsAutoPilotEnabled)return op.Returning?"Over home site":GalaxyInterceptor.Is(op)?"On interceptor station":GalaxyAirPatrol.Is(op)?"Providing air cover":GalaxyEscort.Is(op)?"On escort station":op.Kind==GalaxyOperations.Prospector?"Over survey site":"Over scout objective";
            bool scout=op.Kind==GalaxyOperations.Scout;
            bool same=route.Target==op.Target&&route.Returning==op.Returning&&route.Depart==op.Depart&&
                (!GalaxyEscort.Is(op)||Vector3D.DistanceSquared(route.Goal,toward)*planet.Radius*planet.Radius<160*160);
            if(!same){route.Stalls=0;route.ProgressCheck=ticks+18;route.LastProgress=here;}
            if(scout&&same&&route.Stalls>=3)
            {if(remote.IsAutoPilotEnabled)remote.SetAutoPilotEnabled(false);return RouteBlocked;}
            if(same&&remote.IsAutoPilotEnabled)
            {
                if(!scout||ticks<route.ProgressCheck)return "Flying campaign route";
                bool moving=Vector3D.DistanceSquared(here,route.LastProgress)>=10*10;
                route.LastProgress=here;route.ProgressCheck=ticks+18;
                if(moving){route.Stalls=0;return "Flying campaign route";}
                if(++route.Stalls>=3){remote.SetAutoPilotEnabled(false);return RouteBlocked;}
            }
            route.Target=op.Target;route.Returning=op.Returning;route.Depart=op.Depart;route.Goal=toward;
            var from=planet.Surface(up);double high=(from-planet.Centre).Length();
            Vector3D step=up, mid=up;
            if(distance>=.1)
            {
                step=ForecastFrontier.AtDistance(up,toward,Math.Min(distance,Leg),planet.Radius);
                for(int i=1;i<=5;i++)
                {
                    var dir=ForecastFrontier.AtDistance(up,toward,Math.Min(distance,Leg)*i/5,planet.Radius);
                    high=Math.Max(high,(planet.Surface(dir)-planet.Centre).Length());
                    if(i==3)mid=dir;
                }
            }
            double clearance=Clearance+(scout?route.Stalls*28:0);double radial=Math.Max(high+clearance,(here-planet.Centre).Length());
            remote.SetAutoPilotEnabled(false);remote.ClearWaypoints();
            remote.Direction=Base6Directions.Direction.Forward;
            remote.SpeedLimit=GalaxyAirPatrol.Bomber(op)?10:GalaxyAirPatrol.Heavy(op)?12:16;remote.SetCollisionAvoidance(true);
            remote.FlightMode=FlightMode.OneWay;
            if((here-planet.Centre).Length()<high+clearance*.8)
                remote.AddWaypoint(planet.Centre+up*radial,"CQ climb");
            if(distance>=120)remote.AddWaypoint(planet.Centre+mid*radial,"CQ clearance");
            remote.AddWaypoint(planet.Centre+step*radial,"CQ mission leg");
            remote.SetAutoPilotEnabled(true);
            return "Flying campaign route";
        }

        internal static MatrixD Orient(MyObjectBuilder_CubeGrid builder,MatrixD pose)
        {
            foreach(var b in builder.CubeBlocks)
            {
                var c=b as MyObjectBuilder_RemoteControl;
                if(c==null||c.CustomName!=Controller)continue;
                Matrix local;
                ((MyBlockOrientation)c.BlockOrientation).GetMatrix(out local);
                return MatrixD.Invert((MatrixD)local)*pose;
            }
            return pose;
        }
    }
}
