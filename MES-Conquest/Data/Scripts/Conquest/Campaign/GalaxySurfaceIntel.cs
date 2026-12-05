using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // Saved intel is per native faction, never a copy of the authoritative campaign.
    public sealed class GalaxyFogSave
    {
        public List<GalaxyFogMemory> Worlds=new List<GalaxyFogMemory>();
    }

    public sealed class GalaxyFogMemory
    {
        public long Faction,World;
        public byte[] Chart;
        public List<GalaxyFogContact> Contacts=new List<GalaxyFogContact>();
    }

    public sealed class GalaxyFogContact
    {
        public string Key,Name,Detail;
        public int Owner,Turn,Kind;
        public Vector3D Direction;
    }

    internal sealed class GalaxyFogView
    {
        internal const int Width=256,Height=128,Size=Width*Height;
        internal const int Unknown=-2,HistoricEmpty=-3,Historic=131072;
        private static Vector3D[] directions;
        internal readonly GalaxyFogMemory Memory;
        private bool[] sampled=new bool[Size];
        private readonly List<Watch> watches=new List<Watch>();
        private readonly Dictionary<string,GalaxyFogContact> contacts=new Dictionary<string,GalaxyFogContact>();
        private bool[] live=new bool[Size];
        private struct Watch {public Vector3D Centre;public double Limit;}
        internal int Revision {get;private set;}
        internal int JournalRevision {get;private set;}
        internal GalaxyFogView(GalaxyFogMemory memory)
        {
            Memory=memory;
            if(memory.Chart==null||memory.Chart.Length!=Size)memory.Chart=new byte[Size];
            if(memory.Contacts==null)memory.Contacts=new List<GalaxyFogContact>();
            if(directions!=null)return;
            directions=new Vector3D[Size];
            for(int y=0;y<Height;y++)for(int x=0;x<Width;x++)
                directions[y*Width+x]=PlanetMapProjection.Direction((x+.5)/Width,(y+.5)/Height);
        }

        internal static int Index(Vector3D direction)
        {
            var uv=PlanetMapProjection.Coordinates(direction);
            int x=Math.Max(0,Math.Min(Width-1,(int)(uv.X*Width)));
            int y=Math.Max(0,Math.Min(Height-1,(int)(uv.Y*Height)));
            return y*Width+x;
        }
        internal static byte Encode(int owner)
        {return (byte)(owner>=0&&owner<254?owner+2:1);}
        internal int Known(Vector3D direction)
        {return Memory.Chart[Index(direction)]-2;}
        internal bool RememberSurvey(GalaxyWorld world,Vector3D direction,double metres)
        {
            var centre=Vector3D.Normalize(direction);
            double limit=Math.Cos(Math.Min(Math.PI,metres/world.Radius));
            bool changed=false;int centreIndex=Index(centre);
            for(int i=0;i<Size;i++)
            {
                if(i!=centreIndex&&Vector3D.Dot(centre,directions[i])<limit)continue;
                byte owner=Encode(world.Control[TerritorialControl.Region(i==centreIndex?centre:directions[i])]);
                if(Memory.Chart[i]==owner)continue;
                Memory.Chart[i]=owner;changed=true;
            }
            if(changed)Revision++;
            return changed;
        }
        internal bool IsLive(Vector3D direction)
        {
            if(direction.LengthSquared()<.1)return false;
            var point=Vector3D.Normalize(direction);
            foreach(var w in watches)if(Vector3D.Dot(w.Centre,point)>=w.Limit)return true;
            return false;
        }
        internal bool HasLive {get{return watches.Count!=0;}}
        internal void Begin()
        {watches.Clear();contacts.Clear();Array.Clear(sampled,0,sampled.Length);}
        internal void WatchArea(Vector3D direction,double radius,double distance)
        {
            if(radius<=0||direction.LengthSquared()<.1)return;
            var centre=Vector3D.Normalize(direction);
            double angle=Math.Min(Math.PI,distance/radius),limit=Math.Cos(angle);
            watches.Add(new Watch{Centre=centre,Limit=limit});
            double y=PlanetMapProjection.Coordinates(centre).Y;
            int first=Math.Max(0,(int)((y-angle/Math.PI)*Height)),
                last=Math.Min(Height-1,(int)((y+angle/Math.PI)*Height));
            for(int row=first;row<=last;row++)
            for(int x=0;x<Width;x++)
            {
                int i=row*Width+x;
                if(!sampled[i]&&Vector3D.Dot(centre,directions[i])>=limit)sampled[i]=true;
            }
            // A narrow footprint on a very large modded planet still discovers its own tile.
            sampled[Index(centre)]=true;
        }
        internal void Observe(string key,string name,string detail,int owner,int kind,Vector3D direction,int turn)
        {
            if(!IsLive(direction))return;
            contacts[key]=new GalaxyFogContact{Key=key,Name=name,Detail=detail,Owner=owner,Kind=kind,
                Direction=Vector3D.Normalize(direction),Turn=turn};
        }
        internal bool RecordEvent(GalaxyFogContact e)
        {
            if(!IsLive(e.Direction)||Memory.Contacts.Exists(x=>x.Key==e.Key))return false;
            Memory.Contacts.Add(e);JournalRevision++;return true;
        }

        internal bool Finish(GalaxyWorld world)
        {
            bool redraw=false,changed=false;
            for(int i=0;i<Size;i++)
            {
                if(live[i]!=sampled[i])redraw=true;
                if(!sampled[i])continue;
                int sector=TerritorialControl.Region(directions[i]);
                byte owner=Encode(world.Control[sector]);
                if(Memory.Chart[i]!=owner){Memory.Chart[i]=owner;changed=true;redraw=true;}
            }
            var prev=live;live=sampled;sampled=prev;
            // The previous observation is retained only outside current coverage.
            for(int i=Memory.Contacts.Count-1;i>=0;i--)
            {
                var old=Memory.Contacts[i];
                GalaxyFogContact next;
                if(contacts.TryGetValue(old.Key,out next))
                {
                    contacts.Remove(old.Key);
                    if(next.Turn!=old.Turn||next.Owner!=old.Owner||next.Name!=old.Name||next.Detail!=old.Detail||
                        Vector3D.DistanceSquared(next.Direction,old.Direction)>.00000001)
                    {Memory.Contacts[i]=next;changed=true;}
                }
                else if(old.Kind!=3&&IsLive(old.Direction)){Memory.Contacts.RemoveAt(i);changed=true;}
            }
            foreach(var next in contacts.Values){Memory.Contacts.Add(next);changed=true;}
            if(Memory.Contacts.Count>1024)
            {
                Memory.Contacts.Sort((a,b)=>a.Turn.CompareTo(b.Turn));
                Memory.Contacts.RemoveRange(0,Memory.Contacts.Count-1024);changed=true;
            }
            if(redraw)Revision++;
            if(changed)JournalRevision++;
            return changed;
        }

        internal int Pixel(int x,int y,int current)
        {
            int i=(y*Height/GalaxyBorderMap.Height)*Width+x*Width/GalaxyBorderMap.Width;
            if(live[i])return current;
            int stored=Memory.Chart[i];
            return stored==0?Unknown:stored==1?HistoricEmpty:Historic+stored-2;
        }
    }
}
