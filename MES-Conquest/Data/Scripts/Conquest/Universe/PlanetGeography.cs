using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    // One session-owned raster of the actual planet's procedural surface.
    // Publish a quick preview first; refine independently without hiding the usable preview.
    internal sealed class PlanetGeography : IDisposable
    {
        public const int Width=2048,Height=1024;
        private const int PreviewWidth=512,PreviewHeight=256;
        private readonly EarthPlanet planet;
        private readonly Action<string> log;
        private readonly bool refine;
        private readonly Dictionary<byte,Color> palette=new Dictionary<byte,Color>();
        private float[] heights;
        private Color[] materials;
        private byte[] pixels;
        private int width=PreviewWidth,height=PreviewHeight,cursor,shaded,unknown;
        private double min,max;
        private bool failed,complete;
        public IMyGeneratedTexture Texture {get;private set;}
        public bool Ready {get{return Texture!=null&&Texture.IsValid;}}
        public bool Pending {get{return !failed&&!complete;}}
        public string Status
        {
            get
            {
                if(complete)return Texture.Size.X+"x"+Texture.Size.Y+" terrain";
                if(failed)return Ready?"Preview retained; detail unavailable":"Geography unavailable; see log";
                return (Ready?"Detail survey ":"Terrain survey ")+(cursor*100/(width*height))+"%"+(pixels!=null?" / shading":"");
            }
        }
        public PlanetGeography(EarthPlanet planet,Action<string> log,bool refine=true)
        {this.planet=planet;this.log=log;this.refine=refine;}

        // Called by either the world update or focused paused screen, never both.
        public void Step(int budget)
        {
            if(!Pending)return;
            IMyGeneratedTexture next=null;
            try
            {
                var service=MyAPIGateway.GeneratedTextures;
                if(service==null||!service.IsSupported||service.MaxTextureSide<width)
                    throw new InvalidOperationException("generated texture service unavailable or too small");
                int count=width*height;
                if(heights==null)
                {
                    heights=new float[count];materials=new Color[count];
                    min=double.MaxValue;max=double.MinValue;cursor=shaded=unknown=0;
                }
                while(budget-->0&&cursor<count)
                {
                    int x=cursor%width,y=cursor/width;
                    Vector3D direction=PlanetMapProjection.Direction((x+.5)/width,(y+.5)/height);
                    Vector3D surface=planet.Surface(direction);
                    double h=(surface-planet.Centre).Length()-planet.Radius;
                    heights[cursor]=(float)h;min=Math.Min(min,h);max=Math.Max(max,h);
                    Vector3D sample=surface-direction*1.0;
                    var material=planet.Entity.GetMaterialAt(ref sample);Color color;
                    if(material==null){color=new Color(128,132,124);unknown++;}
                    else if(!palette.TryGetValue(material.Index,out color))
                    {color=MaterialColor(material.Id.SubtypeName);palette[material.Index]=color;}
                    materials[cursor++]=color;
                }
                if(cursor<count)return;
                if(pixels==null)pixels=new byte[count*4];
                double range=Math.Max(1,max-min);
                int limit=Math.Min(count,shaded+32768);
                for(;shaded<limit;shaded++)
                {
                    int i=shaded,x=i%width,y=i/width;
                    int west=y*width+(x+width-1)%width,east=y*width+(x+1)%width;
                    int north=Math.Max(0,y-1)*width+x,south=Math.Min(height-1,y+1)*width+x;
                    // Scale finite-difference relief to the original preview's angular spacing.
                    double relief=((heights[west]-heights[east]+heights[north]-heights[south])/range)*width/PreviewWidth;
                    double light=.83+.28*(heights[i]-min)/range+Math.Max(-.24,Math.Min(.24,relief*2));
                    Color c=materials[i];int p=i*4;
                    pixels[p]=Channel(c.R*light);pixels[p+1]=Channel(c.G*light);
                    pixels[p+2]=Channel(c.B*light);pixels[p+3]=255;
                }
                if(shaded<count)return;
                next=service.Create("MES-Conquest "+planet.Entity.EntityId+" "+width+"x"+height,new Vector2I(width,height),MyGeneratedTextureFormat.Srgb);
                if(next==null||!next.IsValid)throw new InvalidOperationException("generated texture allocation failed");
                byte[] buffer=next.BeginUpdate();
                if(buffer==null||buffer.Length!=pixels.Length)throw new InvalidOperationException("generated texture buffer unavailable");
                Array.Copy(pixels,buffer,pixels.Length);next.EndUpdate(buffer);
                var previous=Texture;Texture=next;next=null;
                if(previous!=null)previous.Dispose();
                log("GEOGRAPHY READY "+width+"x"+height+" | material types="+palette.Count+
                    " | missing material samples="+unknown+" | radial elevation="+min.ToString("F0")+".."+max.ToString("F0")+" m");
                heights=null;materials=null;pixels=null;
                if(refine&&width==PreviewWidth&&service.MaxTextureSide>=Width)
                {width=Width;height=Height;cursor=shaded=0;}
                else complete=true;
            }
            catch(Exception ex)
            {
                if(next!=null)next.Dispose();
                failed=true;heights=null;materials=null;pixels=null;
                log("GEOGRAPHY FAILED "+ex);
            }
        }
        private static byte Channel(double value){return (byte)Math.Max(0,Math.Min(255,value));}
        internal static Color MaterialColor(string name)
        {
            string s=(name??"").ToLowerInvariant();
            if(s.Contains("snow"))return new Color(232,238,241);
            if(s.Contains("ice"))return new Color(146,198,218);
            if(s.Contains("grass"))return new Color(92,136,74);
            if(s.Contains("sand")||s.Contains("desert"))return new Color(198,165,109);
            if(s.Contains("soil")||s.Contains("dirt"))return new Color(143,111,77);
            if(s.Contains("stone")||s.Contains("rock")||s.Contains("cliff"))return new Color(133,129,123);
            return new Color(128,132,124);
        }
        public void Dispose()
        {
            if(Texture!=null){Texture.Dispose();Texture=null;}
            heights=null;materials=null;pixels=null;complete=true;
        }
    }
}
