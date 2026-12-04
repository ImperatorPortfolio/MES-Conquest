using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    internal enum SightingKind { Installation, Formation, Scout }
    // Observed information contains no reference to mutable foreign state.
    internal sealed class Sighting
    {
        public readonly long Id,OwnerId;
        public readonly int Slot,Hour,Level;
        public readonly string Tag,Name;
        public readonly SightingKind Kind;
        public readonly bool Command;
        public bool Mobile {get{return Kind!=SightingKind.Installation;}}
        public readonly Vector3D Direction;
        public Sighting(long id,long owner,int slot,string tag,string name,SightingKind kind,int level,Vector3D direction,int hour,bool command=false)
        {Command=command;Id=id;OwnerId=owner;Slot=slot;Tag=tag;Name=name;Kind=kind;Level=level;Direction=direction;Hour=hour;}
    }
    // Sharded copy-on-write memory. Unmodified rows and object shards are shared
    // with history; only this new snapshot can replace its pages.
    internal sealed class FactionKnowledge
    {
        public const int Width=64,Height=32,Shards=32,FreshHours=24;
        private readonly int[][] rows=new int[Height][];
        private readonly Dictionary<long,Sighting>[] objects=new Dictionary<long,Sighting>[Shards];
        private readonly bool[] rowOwned=new bool[Height],shardOwned=new bool[Shards];
        public int Count {get;private set;}
        public FactionKnowledge Copy()
        {
            var k=new FactionKnowledge();Array.Copy(rows,k.rows,Height);Array.Copy(objects,k.objects,Shards);k.Count=Count;return k;
        }
        public int Cell(int x,int y){return rows[y]==null?0:rows[y][x];}
        public static int Slot(int encoded){return (encoded%16)-2;}
        public static int Hour(int encoded){return encoded/16;}
        public void Mark(int x,int y,int slot,int hour)
        {
            int old=Cell(x,y),value=hour*16+slot+2;
            if(old==value)return;
            if(!rowOwned[y]){rows[y]=rows[y]==null?new int[Width]:(int[])rows[y].Clone();rowOwned[y]=true;}
            rows[y][x]=value;
        }
        private int Shard(long id){return (int)(id%Shards);}
        public Sighting Find(long id)
        {
            var page=objects[Shard(id)];Sighting s;
            return page!=null&&page.TryGetValue(id,out s)?s:null;
        }
        public void Put(Sighting s)
        {
            int i=Shard(s.Id);
            if(!shardOwned[i]){objects[i]=objects[i]==null?new Dictionary<long,Sighting>():new Dictionary<long,Sighting>(objects[i]);shardOwned[i]=true;}
            if(!objects[i].ContainsKey(s.Id))Count++;
            objects[i][s.Id]=s;
        }
        public IEnumerable<Sighting> Observations()
        {
            foreach(var shard in objects)if(shard!=null)foreach(var pair in shard)yield return pair.Value;
        }
    }
}
