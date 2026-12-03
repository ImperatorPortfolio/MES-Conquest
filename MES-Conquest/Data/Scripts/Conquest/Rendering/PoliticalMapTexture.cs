using System;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    // Fixed spherical region raster, recoloured only when the effective ownership changes.
    // Two pixels at the native texture resolution form each shared border, filtered on display.
    internal sealed class PoliticalMapTexture : IDisposable
    {
        public const int Width=2048,Height=1024;
        private const int Count=Width*Height;
        private readonly CampaignData data;
        private readonly SphericalTerritories geometry;
        private readonly FactionRegistry factions;
        private readonly byte[] regions=new byte[Count];
        private readonly double[] areas=new double[SphericalTerritories.Count];
        private readonly Relation[] snapshot=new Relation[SphericalTerritories.Count];
        private readonly Color[] fill=new Color[SphericalTerritories.Count],edge=new Color[SphericalTerritories.Count];
        private byte[] pixels;
        private int classified,painted;
        private bool painting,failed,ready;
        public IMyGeneratedTexture Texture { get; private set; }
        public bool Ready { get { return ready && Texture!=null && Texture.IsValid; } }
        public string Status
        {
            get
            {
                if(failed)return Ready?"Political layer stale; see log":"Political layer unavailable";
                if(classified<Count)return "Political survey "+(classified*100/Count)+"%";
                if(painting)return "Updating political layer";
                return Ready?"Political layer ready":"Preparing political layer";
            }
        }
        public PoliticalMapTexture(CampaignData data,SphericalTerritories geometry,FactionRegistry factions)
        {this.data=data;this.geometry=geometry;this.factions=factions;}
        public double AreaFraction(int region) {return classified==Count?areas[region]/(4*Math.PI):0;}
        public bool AreasReady { get {return classified==Count;} }

        public void Step()
        {
            if(failed)return;
            try
            {
                var service=MyAPIGateway.GeneratedTextures;
                if(service==null||!service.IsSupported||service.MaxTextureSide<Width)
                    throw new InvalidOperationException("Political texture service unavailable");
                // Work in complete rows; integrate exact spherical strip areas, not pixel counts.
                if(classified<Count)
                {
                    int end=Math.Min(Count,classified+Width*8);
                    while(classified<end)
                    {
                        int y=classified/Width;
                        double area=(Math.Sin(Math.PI/2-y*Math.PI/Height)-Math.Sin(Math.PI/2-(y+1)*Math.PI/Height))*2*Math.PI/Width;
                        for(int x=0;x<Width;x++)
                        {
                            int region=geometry.Classify(PlanetMapProjection.Direction((x+.5)/Width,(y+.5)/Height));
                            regions[classified++]=(byte)region;areas[region]+=area;
                        }
                    }
                    if(classified<Count)return;
                }
                bool changed=!Ready;
                for(int i=0;i<snapshot.Length;i++) if(snapshot[i]!=factions.Relationship(data.Territories[i]))changed=true;
                if(!painting && changed)
                {
                    for(int i=0;i<snapshot.Length;i++)
                    {
                        snapshot[i]=factions.Relationship(data.Territories[i]);
                        Color c=FactionRegistry.PoliticalColor(snapshot[i]);
                        // Explicit premultiplied RGBA bytes, as required by generated sprites.
                        fill[i]=Premultiply(c,snapshot[i]==Relation.Unassigned?26:120);
                        edge[i]=Premultiply(c,235);
                    }
                    pixels=new byte[Count*4];painted=0;painting=true;
                }
                if(!painting)return;
                int limit=Math.Min(Count,painted+32768);
                for(;painted<limit;painted++)
                {
                    int x=painted%Width,y=painted/Width,r=regions[painted];
                    bool border=regions[y*Width+(x+Width-1)%Width]!=r ||
                        regions[y*Width+(x+1)%Width]!=r ||
                        (y>0&&regions[painted-Width]!=r) || (y<Height-1&&regions[painted+Width]!=r);
                    Color c=border?edge[r]:fill[r];int p=painted*4;
                    pixels[p]=c.R;pixels[p+1]=c.G;pixels[p+2]=c.B;pixels[p+3]=c.A;
                }
                if(painted<Count)return;
                if(Texture==null)Texture=service.Create("MES-Conquest political overlay",new Vector2I(Width,Height),MyGeneratedTextureFormat.Srgb);
                if(Texture==null||!Texture.IsValid)throw new InvalidOperationException("Political texture allocation failed");
                byte[] buffer=Texture.BeginUpdate();
                if(buffer==null||buffer.Length!=pixels.Length)throw new InvalidOperationException("Political texture buffer unavailable");
                Array.Copy(pixels,buffer,pixels.Length);Texture.EndUpdate(buffer);
                pixels=null;painting=false;ready=true;
            }
            catch(Exception ex)
            {
                failed=true;pixels=null;
                VRage.Utils.MyLog.Default.WriteLineAndConsole("[MES-Conquest] POLITICAL MAP FAILED "+ex);
            }
        }
        private static Color Premultiply(Color c,int a)
        {return new Color((byte)(c.R*a/255),(byte)(c.G*a/255),(byte)(c.B*a/255),(byte)a);}
        public void Dispose()
        {if(Texture!=null){Texture.Dispose();Texture=null;}pixels=null;ready=false;}
    }
}
