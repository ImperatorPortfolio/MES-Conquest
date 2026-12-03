using System;
using VRageMath;

namespace Conquest
{
    // Immutable convex spherical holding. The initial HQ cap is the sole
    // exception to the explicit, ordered commissioned fort vertices.
    internal sealed class ForecastFrontier
    {
        public readonly Vector3D Centre;
        public readonly Vector3D[] Points,Normals;
        public readonly double Radius, CosRadius, Area;
        public bool IsEmpty {get{return Radius==0;}}
        public bool IsCap {get{return Points.Length==0&&!IsEmpty;}}
        private ForecastFrontier(Vector3D centre,Vector3D[] points,Vector3D[] normals,double radius,double area,double planetRadius)
        {
            Centre=centre;Points=points;Normals=normals;Radius=radius;Area=area;
            CosRadius=Math.Cos(radius/planetRadius);
        }
        public static ForecastFrontier Empty(Vector3D centre,double radius){return new ForecastFrontier(centre,new Vector3D[0],new Vector3D[0],0,0,radius);}
        public static ForecastFrontier Starter(Vector3D centre,double radius)
        {
            double claim=CampaignData.StarterRadius;
            return new ForecastFrontier(centre,new Vector3D[0],new Vector3D[0],claim,
                2*Math.PI*radius*radius*(1-Math.Cos(claim/radius))/1000000,radius);
        }
        public static double Distance(Vector3D a,Vector3D b,double radius)
        {return Math.Acos(Math.Max(-1,Math.Min(1,Vector3D.Dot(a,b))))*radius;}
        public static Vector3D AtDistance(Vector3D centre,Vector3D direction,double distance,double radius)
        {
            Vector3D tangent=Vector3D.Normalize(direction-centre*Vector3D.Dot(direction,centre));
            double a=distance/radius;
            return centre*Math.Cos(a)+tangent*Math.Sin(a);
        }
        public static ForecastFrontier Create(Vector3D centre,Vector3D[] points,double radius,double maxLink)
        {
            if(points.Length<3)return null;
            var normals=new Vector3D[points.Length];double extent=0,area=0;
            for(int i=0;i<points.Length;i++)
            {
                Vector3D a=points[i],b=points[(i+1)%points.Length];
                extent=Math.Max(extent,Distance(centre,a,radius));
                double link=Distance(a,b,radius);
                if(link<250||link>maxLink)return null;
                Vector3D cross=Vector3D.Cross(a,b);
                if(cross.LengthSquared()<1e-14)return null;
                Vector3D n=Vector3D.Normalize(cross);
                if(Vector3D.Dot(n,centre)<0)n=-n;
                if(Vector3D.Dot(n,centre)<1e-7)return null;
                normals[i]=n;
                for(int j=0;j<points.Length;j++)
                    if(Vector3D.Dot(n,points[j])< -1e-8)return null;
                area+=2*Math.Atan2(Math.Abs(Vector3D.Dot(centre,cross)),1+Vector3D.Dot(centre,a)+Vector3D.Dot(a,b)+Vector3D.Dot(b,centre));
            }
            // Restrict each polygon to a local hemisphere, with no long-way edges.
            if(extent>=radius*Math.PI/2-250)return null;
            return new ForecastFrontier(centre,points,normals,extent,area*radius*radius/1000000,radius);
        }
        public bool Contains(Vector3D d)
        {
            if(IsEmpty)return false;
            if(Vector3D.Dot(Centre,d)<CosRadius-1e-9)return false;
            foreach(var n in Normals)if(Vector3D.Dot(n,d)< -1e-9)return false;
            return true;
        }
        public bool Encloses(ForecastFrontier old,double radius)
        {
            if(Area<=old.Area+.1)return false;
            if(old.IsEmpty)return true;
            if(old.IsCap)
            {
                double threshold=Math.Sin(old.Radius/radius);
                foreach(var n in Normals)if(Vector3D.Dot(n,old.Centre)<threshold-1e-9)return false;
            }
            else foreach(var p in old.Points)if(!Contains(p))return false;
            return true;
        }
        private bool Separates(ForecastFrontier other,double radius,double clearance)
        {
            double threshold=-Math.Sin(clearance/radius);
            foreach(var n in Normals)
            {
                if(other.IsCap)
                {
                    if(Vector3D.Dot(n,other.Centre)<=-Math.Sin((other.Radius+clearance)/radius))return true;
                }
                else
                {
                    bool separated=true;
                    foreach(var p in other.Points)
                        if(Vector3D.Dot(n,p)>threshold){separated=false;break;}
                    if(separated)return true;
                }
            }
            return false;
        }
        public bool Disjoint(ForecastFrontier other,double radius,double clearance)
        {
            if(IsEmpty||other.IsEmpty)return true;
            if(Distance(Centre,other.Centre,radius)>=Radius+other.Radius+clearance)return true;
            // Conservative spherical separating-plane test. Never grant a claim
            // merely because its vertices miss another polygon.
            return Separates(other,radius,clearance)||other.Separates(this,radius,clearance);
        }
    }
}
