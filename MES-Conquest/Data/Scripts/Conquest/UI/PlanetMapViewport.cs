using System;
using VRageMath;

namespace Conquest
{
    // Zoom and pan in one shared UV rectangle; raster crops and hit testing use exactly this domain.
    internal sealed class PlanetMapViewport
    {
        private int zoom=1;
        private double u,v,horizontalFactor=1;
        private double HorizontalSpan {get{return Span*horizontalFactor;}}
        public void SetHorizontalFactor(double factor){horizontalFactor=Math.Max(.15,Math.Min(1,factor));Clamp();}
        public int Zoom {get{return zoom;}}
        public double Span {get{return 1.0/zoom;}}
        public void Reset(){zoom=1;u=v=0;}
        private void Clamp()
        {
            // Snap to preview texel boundaries so preview and detailed texture crops coincide.
            u=Math.Round(Math.Max(0,Math.Min(1-HorizontalSpan,u))*512)/512;
            v=Math.Round(Math.Max(0,Math.Min(1-Span,v))*256)/256;
        }
        public void ChangeZoom(int step,Vector2 anchor)
        {
            double pu=u+anchor.X*HorizontalSpan,pv=v+anchor.Y*Span;
            zoom=step>0?Math.Min(8,zoom*2):Math.Max(1,zoom/2);
            u=pu-anchor.X*HorizontalSpan;v=pv-anchor.Y*Span;Clamp();
        }
        // Retain sub-texel drag movement between input frames through absolute drag origin.
        public Vector2 Origin {get{return new Vector2((float)u,(float)v);}}
        public void Pan(Vector2 origin,Vector2 delta){u=origin.X-delta.X*HorizontalSpan;v=origin.Y-delta.Y*Span;Clamp();}
        public void Centre(Vector2 uv){u=uv.X-HorizontalSpan/2;v=uv.Y-Span/2;Clamp();}
        public void Focus(Vector2 uv){zoom=Math.Max(4,zoom);Centre(uv);}
        public Vector3D Direction(Vector2 local){return PlanetMapProjection.Direction(u+local.X*HorizontalSpan,v+local.Y*Span);}
        public Rectangle Crop(int width,int height)
        {return new Rectangle((int)Math.Round(u*width),(int)Math.Round(v*height),Math.Max(1,Math.Min(width-(int)Math.Round(u*width),(int)Math.Round(width*HorizontalSpan))),height/zoom);}
        public bool Project(Vector2 uv,ConquestRect bounds,out Vector2 p)
        {
            double x=(uv.X-u)/HorizontalSpan,y=(uv.Y-v)/Span;
            p=new Vector2(bounds.X+bounds.W*(float)x,bounds.Y+bounds.H*(float)y);
            return x>=0&&x<=1&&y>=0&&y<=1;
        }
    }
}
