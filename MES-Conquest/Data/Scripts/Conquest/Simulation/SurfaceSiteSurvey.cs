using System;
using VRageMath;

namespace Conquest
{
    internal enum SiteSurveyResult { Ready, Pending, Unavailable }

    // One deterministic terrain survey for both waypointing and spawning.
    // The survey can yield between candidates. A coordinate is never published
    // until the complete footprint, site spacing and jurisdiction have passed.
    internal static class SurfaceSiteSurvey
    {
        private static readonly double[] Rings={160,320,500,750,1050,1450,1900,2450,3150,3950,4800,5800,6900,8000,9600};
        private const double MaxSlope=.115,MaxRelief=9,MaxRoughness=3.5;
        public const double Reach=9600;
        public static int Count {get{return 1+Rings.Length*16;}}
        public static Vector3D Direction(Vector3D anchor,int candidate,double radius)
        {
            if(candidate==0)return anchor;
            int local=candidate-1,ring=local/16;
            double azimuth=(local%16)*Math.PI/8+(ring%2)*Math.PI/16;
            var u=Vector3D.Normalize(Vector3D.Cross(Math.Abs(anchor.Y)<.92?Vector3D.Up:Vector3D.Right,anchor));
            var v=Vector3D.Cross(anchor,u);
            double distance=Rings[ring]/radius;
            return Vector3D.Normalize(anchor*Math.Cos(distance)+(u*Math.Cos(azimuth)+v*Math.Sin(azimuth))*Math.Sin(distance));
        }

        public static bool Allowed(int owner,int plannedOwner,int candidateOwner)
        {return candidateOwner==owner||candidateOwner<0&&(plannedOwner<0||plannedOwner==owner);}

        public static Vector3D Forward(Vector3D up)
        {return Vector3D.CalculatePerpendicularVector(up);}

        public static bool Fit(Vector3D direction,double radius,Func<Vector3D,Vector3D> surface,double halfX,double halfZ,
            out Vector3D centre)
        {
            centre=Vector3D.Zero;
            var f=Forward(direction);var right=Vector3D.Normalize(Vector3D.Cross(f,direction));
            centre=surface(direction);
            double lo=0,hi=0,dx=0,dz=0,sum=0;
            // Centre and opposing cross-sections reject tilted ground before
            // sampling the 5x5 footprint for humps, shelves and missing support.
            dx=Height(direction,centre,radius,surface,right*halfX)-Height(direction,centre,radius,surface,-right*halfX);
            dz=Height(direction,centre,radius,surface,f*halfZ)-Height(direction,centre,radius,surface,-f*halfZ);
            double gx=dx/(2*halfX),gz=dz/(2*halfZ);
            if(gx*gx+gz*gz>MaxSlope*MaxSlope)return false;
            for(int x=-2;x<=2;x++)for(int z=-2;z<=2;z++)
            {
                double east=x*.5*halfX,north=z*.5*halfZ;
                double height=Height(direction,centre,radius,surface,right*east+f*north);
                if(double.IsNaN(height)||double.IsInfinity(height)||Math.Abs(height-gx*east-gz*north)>MaxRoughness)return false;
                lo=Math.Min(lo,height);hi=Math.Max(hi,height);sum+=height;
            }
            if(hi-lo>MaxRelief||hi-sum/25>4.5)return false;
            return true;
        }

        // Vanilla planetary encounters use the grid pivot at the projected surface.
        // Economy outposts use the same frame but are set 0.25 m into the terrain.
        public static MatrixD Placement(Vector3D surface,Vector3D centre,string prefab)
        {
            var up=Vector3D.Normalize(surface-centre);
            double offset=0;
            if(prefab.StartsWith("Economy_Outpost_",StringComparison.Ordinal))offset=-.25;
            // This racetrack template is not authored as a planetary encounter.
            // Its armor floor is at local y=2 and rests on its underside at 3.75 m.
            if(prefab=="ScrapRaceGarage")offset=-3.75;
            return MatrixD.CreateWorld(surface+up*offset,Forward(up),up);
        }

        // Pads on custom platforms have purpose-authored contact geometry.
        // Do not infer this plane from unrelated low blocks, stairs or thrusters.
        internal static bool FitAuthoredFoundation(Vector3D ground,string prefab,ref MatrixD frame,
            Func<Vector3D,Vector3D,Vector3D?> voxel)
        {
            double x,nose,tail,depth,embed;
            switch(prefab)
            {
                case "CQ_VehicleFactory":x=11.25;nose=-11.25;tail=8.75;depth=3.75;embed=.25;break;
                case "CQ_DroneFactory":x=8.75;nose=-6.25;tail=6.25;depth=6.25;embed=6.25;break;
                case "CQ_SpecialOperationsWing":x=5;nose=-5;tail=5;depth=1.25;embed=.25;break;
                case "CQ_OrbitalLaunchComplex":x=7.5;nose=-5;tail=5;depth=1.25;embed=.25;break;
                case "CQ_SurfaceShipyard":x=7.5;nose=-7.5;tail=7.5;depth=1.25;embed=.25;break;
                default:return true;
            }
            double low=double.MaxValue,high=double.MinValue;
            for(int side=-1;side<=1;side+=2)
            for(int row=0;row<2;row++)
            {
                var point=ground+frame.Right*(side*x)-frame.Forward*(row==0?nose:tail);
                var actual=voxel(point,frame.Up);
                if(!actual.HasValue)return false;
                double h=Vector3D.Dot(actual.Value-ground,frame.Up);
                if(double.IsNaN(h)||double.IsInfinity(h)||Math.Abs(h)>3)return false;
                low=Math.Min(low,h);high=Math.Max(high,h);
            }
            if(high-low>1.8)return false;
            frame.Translation=ground+frame.Up*(depth+low-embed);
            return true;
        }

        // Real voxel geometry can veto a location for ordinary prefabs.
        public static bool ClearFootprint(Vector3D surface,Vector3D up,Vector3D forward,double halfX,double halfZ,
            Func<Vector3D,Vector3D,Vector3D?> voxel)
        {
            var right=Vector3D.Normalize(Vector3D.Cross(forward,up));
            double lo=double.MaxValue,hi=double.MinValue,sum=0;
            for(int x=-2;x<=2;x++)for(int z=-2;z<=2;z++)
            {
                var point=surface+right*(x*.5*halfX)+forward*(z*.5*halfZ);
                var hit=voxel(point,up);
                if(!hit.HasValue)return false;
                double height=Vector3D.Dot(hit.Value-surface,up);
                if(double.IsNaN(height)||Math.Abs(height)>4.5)return false;
                lo=Math.Min(lo,height);hi=Math.Max(hi,height);sum+=height;
            }
            return hi-lo<=6&&Math.Abs(sum/25)<=2.5;
        }

        private static double Height(Vector3D d,Vector3D centre,double radius,Func<Vector3D,Vector3D> surface,Vector3D offset)
        {return Vector3D.Dot(surface(Vector3D.Normalize(d+offset/radius))-centre,d);}
    }
}
