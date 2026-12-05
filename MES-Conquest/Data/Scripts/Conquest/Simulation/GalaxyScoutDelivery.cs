using System;
using System.Collections.Generic;
using Sandbox.Common.ObjectBuilders;
using Sandbox.Definitions;
using Sandbox.ModAPI;
using Sandbox.ModAPI.Ingame;
using VRage.Game;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed partial class GalaxyPhysicalAssets
    {
        private const double ScoutDeliveryClearance=10;
        private const double ScoutArrivalDistance=500;
        internal const double ScoutApproachHeight=80;

        internal static double ScoutArrivalRadius(EarthPlanet planet,Vector3D from,Vector3D to)
        {
            var a=Vector3D.Normalize(from-planet.Centre);
            var b=Vector3D.Normalize(to-planet.Centre);
            double high=(to-planet.Centre).Length();
            for(int i=0;i<=24;i++)
            {
                var point=Vector3D.Normalize(a*(24-i)+b*i);
                high=Math.Max(high,(planet.Surface(point)-planet.Centre).Length());
            }
            return high+ScoutApproachHeight;
        }

        private bool TryScoutPadDelivery(GalaxyWorld world,EarthPlanet planet,GalaxyOperation scout,MyObjectBuilder_CubeGrid builder,
            long faction,out MatrixD pose,out string waiting)
        {
            pose=MatrixD.Identity;
            var pad=GalaxyScoutField.FindPad(scout.ScoutPad,12,faction,scout.ScoutPadEntity);
            waiting="Delivery waiting: assigned Scout Pad is unavailable";
            if(pad==null)return false;
            var center=pad.GetPosition();
            var frame=pad.WorldMatrix;
            var axis=frame.Forward;
            if(Vector3D.Dot(axis,Vector3D.Normalize(center-world.Centre))<.90)
            {waiting="Delivery waiting: Scout Pad must face up";return false;}
            if(pad.Status!=MyShipConnectorStatus.Unconnected)
            {waiting="Delivery waiting: Scout Pad is occupied";return false;}

            const double cell=.5; // Custom Mk I is a small grid.
            MatrixD connector=MatrixD.Identity,recorder=MatrixD.Identity;
            bool hasConnector=false,hasRecorder=false;
            var min=new Vector3D(double.MaxValue);
            var max=new Vector3D(double.MinValue);
            waiting="Delivery waiting: Scout Mk I prefab geometry could not be resolved";
            foreach(var block in builder.CubeBlocks)
            {
                MyCubeBlockDefinition def;
                if(!MyDefinitionManager.Static.TryGetCubeBlockDefinition(new MyDefinitionId(block.TypeId,block.SubtypeName),out def))
                    return false;
                Matrix orientation;
                ((MyBlockOrientation)block.BlockOrientation).GetMatrix(out orientation);
                MatrixD local=(MatrixD)orientation;
                var cellMin=new Vector3D(block.Min.X,block.Min.Y,block.Min.Z);
                var extent=Vector3D.TransformNormal(new Vector3D(def.Size.X-1,def.Size.Y-1,def.Size.Z-1),local);
                var anchor=Vector3D.TransformNormal(new Vector3D(def.Center.X,def.Center.Y,def.Center.Z),local);
                var absExtent=new Vector3D(Math.Abs(extent.X),Math.Abs(extent.Y),Math.Abs(extent.Z));
                min=Vector3D.Min(min,(cellMin-new Vector3D(.5))*cell);
                max=Vector3D.Max(max,(cellMin+absExtent+new Vector3D(.5))*cell);
                // Object builders store the minimum occupied cell, not a
                // multi-cell connector's pivot. Apply its rotated center.
                local.Translation=(cellMin+anchor+(absExtent-extent)*.5)*cell;
                var terminal=block as MyObjectBuilder_FunctionalBlock;
                if(terminal==null)continue;
                if(terminal.CustomName=="CQ Scout | Dock"){connector=local;hasConnector=true;}
                if(terminal.CustomName=="CQ Scout | Recorder / mission route"){recorder=local;hasRecorder=true;}
            }
            if(!hasConnector||!hasRecorder)return false;

            var fromDock=recorder*MatrixD.Invert(connector);
            double mateGap=.5*(pad.CubeGrid.GridSize+cell)+.05;
            double padHeight=Vector3D.Dot(center-planet.ProjectSurface(center),axis);
            double deliveryHeight=GalaxyScoutDocking.LowPad(padHeight)?
                GalaxyScoutDocking.HandoffFromPad(padHeight,mateGap):mateGap+ScoutDeliveryClearance;
            var target=GalaxyScoutDocking.ConnectorPose(frame,center,true,fromDock,deliveryHeight);
            pose=MatrixD.Invert(connector)*target;
            double loRight=double.MaxValue,hiRight=double.MinValue,loAlong=double.MaxValue,hiAlong=double.MinValue,top=0;
            for(int i=0;i<8;i++)
            {
                var corner=new Vector3D((i&1)==0?min.X:max.X,(i&2)==0?min.Y:max.Y,(i&4)==0?min.Z:max.Z);
                var offset=Vector3D.Transform(corner,pose)-target.Translation;
                var x=Vector3D.Dot(offset,frame.Right);var z=Vector3D.Dot(offset,frame.Up);
                loRight=Math.Min(loRight,x);hiRight=Math.Max(hiRight,x);
                loAlong=Math.Min(loAlong,z);hiAlong=Math.Max(hiAlong,z);
                top=Math.Max(top,Vector3D.Dot(offset,axis));
            }
            // Test the actual swept footprint instead of rejecting an entire
            // station because its world bounds happen to surround the pad.
            var low=center+axis*(mateGap+.15);
            var high=target.Translation+axis*(top+.5);
            double reach=Math.Max(Math.Max(Math.Abs(loRight),Math.Abs(hiRight)),Math.Max(Math.Abs(loAlong),Math.Abs(hiAlong)));
            var midpoint=(low+high)*.5;
            var nearLane=new BoundingSphereD(midpoint,(high-low).Length()*.5+2*reach+2);
            nearby.Clear();
            MyAPIGateway.Entities.GetEntities(nearby,e=>e is IMyCharacter&&!e.MarkedForClose&&e.WorldAABB.Intersects(nearLane));
            foreach(var e in nearby)
            {
                var person=e.WorldAABB.Center-low;
                double x=Vector3D.Dot(person,frame.Right),z=Vector3D.Dot(person,frame.Up),h=Vector3D.Dot(person,axis);
                const double margin=1.25;
                if(x>=loRight-margin&&x<=hiRight+margin&&z>=loAlong-margin&&z<=hiAlong+margin&&
                    h>=-margin&&h<=(high-low).Length()+margin)
                {waiting="Delivery waiting: someone is in the Scout Pad landing lane";return false;}
            }

            // Sample the voxel/grid collision geometry across the full hull
            // from above the spawn point down to the mating plane.
            int across=Math.Min(24,Math.Max(4,(int)Math.Ceiling((hiRight-loRight)/.65)));
            int along=Math.Min(24,Math.Max(4,(int)Math.Ceiling((hiAlong-loAlong)/.65)));
            var hits=new List<IHitInfo>();
            for(int x=0;x<=across;x++)for(int z=0;z<=along;z++)
            {
                var shift=frame.Right*(loRight+(hiRight-loRight)*x/across)+frame.Up*(loAlong+(hiAlong-loAlong)*z/along);
                hits.Clear();
                MyAPIGateway.Physics.CastRay(high+shift,low+shift,hits,0);
                if(hits.Count>0)
                {waiting="Delivery waiting: clear the space directly above the Scout Pad";return false;}
            }
            waiting="Delivery waiting: no clear approach near 500 m";
            for(int i=0;i<8;i++)
            {
                var angle=i*Math.PI/4;
                var bearing=frame.Up*Math.Cos(angle)+frame.Right*Math.Sin(angle);
                var from=center+bearing*ScoutArrivalDistance;
                var radial=Vector3D.Normalize(from-planet.Centre);
                var pos=planet.Centre+radial*ScoutArrivalRadius(planet,from,center);
                if(Vector3D.DistanceSquared(pos,center)>575*575||Blocked(pos,20))continue;
                var toward=center-pos;
                var forward=Vector3D.Normalize(toward-radial*Vector3D.Dot(toward,radial));
                pose=GalaxyFieldFlight.Orient(builder,MatrixD.CreateWorld(pos,forward,radial));
                waiting=null;
                return true;
            }
            return false;
        }
    }
}
