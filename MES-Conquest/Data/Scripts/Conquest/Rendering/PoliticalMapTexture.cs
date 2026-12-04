using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.Utils;
using VRageMath;

namespace Conquest
{
    // One political model. Its baseline raster is also the allocation-independent
    // presentation, so a failed texture never removes ownership or region areas.
    internal sealed class PoliticalMapTexture : IDisposable
    {
        private const int BaselineWidth=512, MaxWidth=2048;
        private const byte Boundary=128;
        private readonly CampaignData data;
        private readonly SphericalTerritories geometry;
        private readonly FactionRegistry factions;
        private readonly PoliticalSimulation forecast;
        private int OwnershipRevision {get{return forecast==null?geometry.Revision:forecast.OwnershipRevision;}}
        private Raster baseline;
        private ForecastBorderAtlas forecastBorders;
        private CampaignState paintedForecast;
        private int baselineRevision=-1;
        private Raster raster;
        private readonly List<Run> runs=new List<Run>();
        private readonly Relation[] snapshot;
        private readonly Color[] fill,edge,directFill,directEdge;
        private int candidateWidth=MaxWidth,painted;
        private bool painting,ready,exhausted;
        private byte[] pixels;
        public IMyGeneratedTexture Texture {get;private set;}

        private sealed class Raster
        {
            public readonly int Width,Height;
            public readonly byte[] Cells;
            public readonly double[] Areas;
            public int Classified;
            public Raster(int width,int slots)
            {Width=width;Height=width/2;Cells=new byte[Width*Height];Areas=new double[slots];}
            public bool Complete {get{return Classified==Cells.Length;}}
            public void Classify(Func<int,int,int> classify,int rows)
            {
                int end=Math.Min(Cells.Length,Classified+Width*rows);
                while(Classified<end)
                {
                    int y=Classified/Width;
                    double area=(Math.Sin(Math.PI/2-y*Math.PI/Height)-Math.Sin(Math.PI/2-(y+1)*Math.PI/Height))*2*Math.PI/Width;
                    for(int x=0;x<Width;x++)
                    {
                        int region=classify(x,y);
                        Cells[Classified++]=(byte)(region+1);Areas[region+1]+=area;
                    }
                }
            }
            public byte Sample(int x,int y)
            {
                int i=y*Width+x;byte r=Cells[i];
                bool border=Cells[y*Width+(x+Width-1)%Width]!=r ||
                    Cells[y*Width+(x+1)%Width]!=r ||
                    (y>0&&Cells[i-Width]!=r)||(y<Height-1&&Cells[i+Width]!=r);
                return border?(byte)(r|Boundary):r;
            }
        }

        private struct Run
        {
            public int X,Y,Length;
            public byte Value;
        }

        public PoliticalMapTexture(CampaignData data,SphericalTerritories geometry,FactionRegistry factions,PoliticalSimulation forecast=null)
        {
            this.data=data;this.geometry=geometry;this.factions=factions;this.forecast=forecast;
            int slots=data.Territories.Count+1;
            snapshot=new Relation[slots];fill=new Color[slots];edge=new Color[slots];
            directFill=new Color[slots];directEdge=new Color[slots];
            if(forecast==null)EnsureBaseline();
        }

        private void EnsureBaseline()
        {
            var state=forecast==null?null:forecast.Current;
            if(baselineRevision==OwnershipRevision&&!FrontiersChanged(state))return;
            paintedForecast=state;
            baselineRevision=OwnershipRevision;
            baseline=new Raster(BaselineWidth,snapshot.Length);
            raster=null;pixels=null;painted=0;painting=false;ready=false;
            runs.Clear();
            // At most 131,072 cheap spherical classifications; no voxel reads or GPU allocation.
            if(state!=null)
            {
                if(forecastBorders==null)forecastBorders=new ForecastBorderAtlas(baseline.Width,baseline.Height);
                baseline.Classify((x,y)=>forecastBorders.Classify(state,x,y,baseline.Width),baseline.Height);
            }
            else if(forecast==null)
                baseline.Classify((x,y)=>geometry.Classify(PlanetMapProjection.Direction((x+.5)/baseline.Width,(y+.5)/baseline.Height)),baseline.Height);
            for(int y=0;y<baseline.Height;y++)
            {
                int x=0;
                while(x<baseline.Width)
                {
                    byte value=baseline.Sample(x,y);int end=x+1;
                    while(end<baseline.Width&&baseline.Sample(end,y)==value)end++;
                    if((value&127)!=0)runs.Add(new Run{X=x,Y=y,Length=end-x,Value=value});x=end;
                }
            }
        }

        private bool FrontiersChanged(CampaignState state)
        {
            if(paintedForecast==state)return false;
            if(paintedForecast==null||state==null||paintedForecast.Colonies.Count!=state.Colonies.Count)return true;
            for(int i=0;i<state.Colonies.Count;i++)
                if(paintedForecast.Colonies[i].Holding!=state.Colonies[i].Holding||
                    paintedForecast.Colonies[i].Defeated!=state.Colonies[i].Defeated)return true;
            return false;
        }

        private bool MatchesOwnership()
        {
            if(baselineRevision!=OwnershipRevision)return false;
            if(data.Starter)return true;
            for(int i=1;i<snapshot.Length;i++)
                if(snapshot[i]!=factions.Relationship(data.Territories[i-1]))return false;
            return true;
        }

        public bool Ready {get{return ready&&Texture!=null&&Texture.IsValid&&MatchesOwnership();}}
        public string Status
        {
            get
            {
                if(Ready)return Texture.Size.X+"x"+Texture.Size.Y+" territorial overlay";
                if(forecast!=null)return "Forecast / simulated holdings";
                if(exhausted)return "Territorial overlay / native sprites";
                if(raster!=null&&!raster.Complete)return "Territorial overlay / refining "+(raster.Classified*100/raster.Cells.Length)+"%";
                return "Territorial overlay / preparing texture";
            }
        }
        public bool AreasReady {get{return true;}}
        public double AreaFraction(int region)
        {
            if(data.Starter)return geometry.Claimed(region)?geometry.StarterAreaFraction:0;
            Raster source=raster!=null&&raster.Complete?raster:baseline;
            return source.Areas[region+1]/(4*Math.PI);
        }

        public void Step()
        {
            EnsureBaseline();
            if(exhausted||forecast!=null)return; // Forecast uses the shared native-run renderer without another GPU allocation.
            try
            {
                if(raster==null)
                {
                    var service=MyAPIGateway.GeneratedTextures;
                    if(service==null||!service.IsSupported)
                    {
                        exhausted=true;
                        MyLog.Default.WriteLineAndConsole("[MES-Conquest] POLITICAL MAP native sprites: generated textures unsupported");
                        return;
                    }
                    while(candidateWidth>service.MaxTextureSide)candidateWidth/=2;
                    if(candidateWidth<BaselineWidth)
                    {
                        exhausted=true;
                        MyLog.Default.WriteLineAndConsole("[MES-Conquest] POLITICAL MAP native sprites: maximum texture side="+service.MaxTextureSide);
                        return;
                    }
                    // Allocate before classifying a large raster. Null is a documented size/budget rejection.
                    if(Texture==null)Texture=service.Create("MES-Conquest political "+candidateWidth,
                        new Vector2I(candidateWidth,candidateWidth/2),MyGeneratedTextureFormat.Srgb);
                    if(Texture==null||!Texture.IsValid)
                    {
                        RejectTexture("allocation rejected; max side="+service.MaxTextureSide);
                        return;
                    }
                    raster=candidateWidth==BaselineWidth?baseline:new Raster(candidateWidth,snapshot.Length);
                    MyLog.Default.WriteLineAndConsole("[MES-Conquest] POLITICAL MAP allocated "+candidateWidth+"x"+(candidateWidth/2)+" | max side="+service.MaxTextureSide);
                }
                if(!Texture.IsValid){RejectTexture("texture invalidated");return;}
                if(!raster.Complete)
                {
                    raster.Classify((x,y)=>geometry.Classify(PlanetMapProjection.Direction((x+.5)/raster.Width,(y+.5)/raster.Height)),8);
                    if(!raster.Complete)return;
                }
                // Do not publish a stale ownership image; a live sprite layer covers all transitions.
                if(!painting&&Ready)return;
                if(!painting||!MatchesOwnership())
                {
                    for(int i=1;i<snapshot.Length;i++)
                    {
                        var record=data.Territories[i-1];
                        snapshot[i]=factions.Relationship(record);
                        fill[i]=TerritoryColor(record,false);
                        edge[i]=TerritoryColor(record,true);
                    }
                    if(pixels==null)pixels=new byte[raster.Cells.Length*4];
                    painted=0;painting=true;ready=false;
                }
                int limit=Math.Min(raster.Cells.Length,painted+32768);
                for(;painted<limit;painted++)
                {
                    byte value=raster.Sample(painted%raster.Width,painted/raster.Width);
                    int region=value&127;
                    Color c=(value&Boundary)!=0?edge[region]:fill[region];int p=painted*4;
                    pixels[p]=c.R;pixels[p+1]=c.G;pixels[p+2]=c.B;pixels[p+3]=c.A;
                }
                if(painted<raster.Cells.Length)return;
                byte[] buffer=Texture.BeginUpdate();
                if(buffer==null)return; // The renderer can still own the update buffers; retry on the next update.
                if(buffer.Length!=pixels.Length){RejectTexture("unexpected update buffer size");return;}
                Array.Copy(pixels,buffer,pixels.Length);Texture.EndUpdate(buffer);
                pixels=null;painting=false;ready=true;
                MyLog.Default.WriteLineAndConsole("[MES-Conquest] POLITICAL MAP READY "+raster.Width+"x"+raster.Height);
            }
            catch(Exception ex){RejectTexture(ex.ToString());}
        }

        private void RejectTexture(string reason)
        {
            MyLog.Default.WriteLineAndConsole("[MES-Conquest] POLITICAL MAP "+candidateWidth+" rejected: "+reason);
            if(Texture!=null){Texture.Dispose();Texture=null;}
            raster=null;pixels=null;painted=0;painting=false;ready=false;
            candidateWidth/=2;
            if(candidateWidth<BaselineWidth)
            {
                exhausted=true;
                MyLog.Default.WriteLineAndConsole("[MES-Conquest] POLITICAL MAP native sprites retained");
            }
        }

        private Color TerritoryColor(TerritoryRecord record,bool boundary)
        {
            Relation relation=factions.Relationship(record);
            Color c=data.Starter?factions.StarterColor(record):FactionRegistry.PoliticalColor(relation);
            int a=boundary?250:data.Starter?180:relation==Relation.Unassigned?72:relation==Relation.Missing?100:156;
            return new Color((byte)(c.R*a/255),(byte)(c.G*a/255),(byte)(c.B*a/255),(byte)a);
        }

        // Uses the same classifier, seam handling and palette as the generated image.
        // Runs are cached once; crop and clip against the exact shared viewport domain.
        public void Draw(ConquestCanvas canvas,ConquestRect map,PlanetMapViewport viewport)
        {
            EnsureBaseline();
            if(Ready)
            {
                canvas.Texture(Texture.MaterialId,map,viewport.Crop(Texture.Size.X,Texture.Size.Y));
                return;
            }
            for(int i=1;i<snapshot.Length;i++)
            {
                var record=data.Territories[i-1];
                directFill[i]=TerritoryColor(record,false);
                directEdge[i]=TerritoryColor(record,true);
            }
            Rectangle crop=viewport.Crop(baseline.Width,baseline.Height);
            Rectangle destination=map.Pixels;
            int right=crop.X+crop.Width,bottom=crop.Y+crop.Height;
            foreach(Run run in runs)
            {
                if(run.Y<crop.Y||run.Y>=bottom)continue;
                int left=Math.Max(run.X,crop.X),end=Math.Min(run.X+run.Length,right);
                if(left>=end)continue;
                int x0=destination.X+(left-crop.X)*destination.Width/crop.Width;
                int x1=destination.X+(end-crop.X)*destination.Width/crop.Width;
                int y0=destination.Y+(run.Y-crop.Y)*destination.Height/crop.Height;
                int y1=destination.Y+(run.Y+1-crop.Y)*destination.Height/crop.Height;
                if(x1<=x0||y1<=y0)continue;
                int region=run.Value&127;
                canvas.FillPixels(new Rectangle(x0,y0,x1-x0,y1-y0),
                    (run.Value&Boundary)!=0?directEdge[region]:directFill[region]);
            }
        }

        public int PickForecastOwner(PlanetMapViewport viewport,Vector2 local)
        {
            EnsureBaseline();
            Rectangle crop=viewport.Crop(baseline.Width,baseline.Height);
            int x=crop.X+Math.Max(0,Math.Min(crop.Width-1,(int)(local.X*crop.Width)));
            int y=crop.Y+Math.Max(0,Math.Min(crop.Height-1,(int)(local.Y*crop.Height)));
            return baseline.Cells[y*baseline.Width+x]-1;
        }

        public void Dispose()
        {
            if(Texture!=null){Texture.Dispose();Texture=null;}
            raster=null;pixels=null;ready=false;exhausted=true;
        }
    }
}
