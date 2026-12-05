using System;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    // Display raster only. Campaign authority stays in the curved border atlas.
    internal sealed class GalaxyCommandTerritoryRaster
    {
        private IMyGeneratedTexture texture;
        private int[] owners;
        private Color[] palette;
        private byte[] pixels;
        private int at,width,height;
        private bool uploaded,rejected;

        internal bool Ready {get{return uploaded&&texture!=null&&texture.IsValid;}}

        internal void Update(int[] source,Color[] colours)
        {
            if(rejected||source==null||colours==null)return;
            try
            {
                if(texture==null)
                {
                    var service=MyAPIGateway.GeneratedTextures;
                    if(service==null||!service.IsSupported||service.MaxTextureSide<GalaxyBorderMap.Width)
                    {rejected=true;return;}
                    width=service.MaxTextureSide>=GalaxyBorderMap.Width*2?GalaxyBorderMap.Width*2:GalaxyBorderMap.Width;
                    height=width/2;
                    texture=service.Create("MES-Conquest Faction Command overlay",new Vector2I(width,height),MyGeneratedTextureFormat.Srgb);
                    if(texture==null||!texture.IsValid){Clear();rejected=true;return;}
                    pixels=new byte[width*height*4];
                }
                if(!texture.IsValid){Clear();rejected=true;return;}
                if(owners!=source||palette!=colours)
                {
                    bool changed=owners==null||palette==null||palette.Length!=colours.Length||owners.Length!=source.Length;
                    if(!changed)for(int i=0;i<colours.Length&&!changed;i++)changed=palette[i]!=colours[i];
                    if(!changed&&owners!=source)for(int i=0;i<source.Length&&!changed;i++)changed=owners[i]!=source[i];
                    owners=source;palette=colours;
                    if(changed){at=0;uploaded=false;}
                }
                if(uploaded)return;
                int end=Math.Min(width*height,at+32768);
                for(;at<end;at++)Paint(at%width,at/width,at*4);
                if(at<width*height)return;
                byte[] buffer=texture.BeginUpdate();
                if(buffer==null)return;
                if(buffer.Length!=pixels.Length){Clear();rejected=true;return;}
                Array.Copy(pixels,buffer,pixels.Length);texture.EndUpdate(buffer);uploaded=true;
            }
            catch(Exception){Clear();rejected=true;}
        }

        private void Paint(int x,int y,int p)
        {
            const int w=GalaxyBorderMap.Width,h=GalaxyBorderMap.Height;
            float sx=(x+.5f)*w/width-.5f,sy=(y+.5f)*h/height-.5f;
            int ix=(int)Math.Floor(sx),iy=(int)Math.Floor(sy);
            float fx=sx-ix,fy=sy-iy;
            int left=(ix+w)%w,right=(ix+1)%w;
            int top=Math.Max(0,iy)*w,bottom=Math.Min(h-1,iy+1)*w;
            int a=owners[top+left],b=owners[top+right],c=owners[bottom+left],d=owners[bottom+right];
            int owner=fy<.5f?(fx<.5f?a:b):(fx<.5f?c:d);
            float weight=(a==owner?(1-fx)*(1-fy):0)+(b==owner?fx*(1-fy):0)+
                (c==owner?(1-fx)*fy:0)+(d==owner?fx*fy:0);
            if(owner==GalaxyFogView.Unknown||owner==GalaxyFogView.HistoricEmpty||owner>=GalaxyFogView.Historic)
            {
                int old=owner-GalaxyFogView.Historic;
                Color fog=FogColour(owner,old>=0&&old<palette.Length?palette[old]:Color.Black,weight);
                pixels[p]=fog.R;pixels[p+1]=fog.G;pixels[p+2]=fog.B;pixels[p+3]=fog.A;return;
            }
            bool influence=owner>=GalaxyBorderMap.Influence;
            int slot=influence?owner-GalaxyBorderMap.Influence:owner;
            if(slot<0||slot>=palette.Length)
            {pixels[p]=pixels[p+1]=pixels[p+2]=pixels[p+3]=0;return;}
            var tint=palette[slot];
            float edge=MathHelper.Clamp((.9f-weight)*3,0,1);
            edge=edge*edge*(3-2*edge);
            float opacity=influence?(.12f+.10f*edge):(.30f+.57f*edge);
            var coloured=Color.Lerp(tint,new Color(216,243,250),influence?0:.23f*edge);
            pixels[p]=(byte)(coloured.R*opacity);pixels[p+1]=(byte)(coloured.G*opacity);
            pixels[p+2]=(byte)(coloured.B*opacity);pixels[p+3]=(byte)(255*opacity);
        }

        internal static Color FogColour(int value,Color tint,float weight)
        {
            bool unknown=value==GalaxyFogView.Unknown;
            var colour=unknown||value==GalaxyFogView.HistoricEmpty?new Color(10,18,29):
                Color.Lerp(new Color(20,30,42),tint,.29f);
            float alpha=(unknown?.78f:.49f)*(.72f+.28f*MathHelper.Clamp(weight,0,1));
            return new Color((int)(colour.R*alpha),(int)(colour.G*alpha),(int)(colour.B*alpha),(int)(255*alpha));
        }

        internal void Draw(ConquestCanvas canvas,ConquestRect chart,PlanetMapViewport view)
        {canvas.Texture(texture.MaterialId,chart,view.Crop(width,height));}

        internal void Clear()
        {
            if(texture!=null){texture.Dispose();texture=null;}
            owners=null;palette=null;pixels=null;at=0;uploaded=false;
        }
    }
}
