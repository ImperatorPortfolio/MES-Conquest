using System;
using System.Collections.Generic;
using VRageMath;

namespace Conquest
{
    // Cartesian buckets on the unit sphere: seam/pole independent, exact chord
    // filtering, bounded neighbourhood queries. Derived, never owns campaign state.
    internal sealed class SphericalIndex<T>
    {
        private struct Entry {public Vector3D Direction;public T Value;}
        private readonly Dictionary<Vector3I,List<Entry>> buckets=new Dictionary<Vector3I,List<Entry>>();
        private readonly Stack<List<Entry>> pool=new Stack<List<Entry>>();
        private readonly double size,cos;
        public SphericalIndex(double radius,double range)
        {double angle=Math.Min(Math.PI,range/radius);size=2*Math.Sin(angle/2);cos=Math.Cos(angle);}
        private Vector3I Key(Vector3D d)
        {return new Vector3I((int)Math.Floor(d.X/size),(int)Math.Floor(d.Y/size),(int)Math.Floor(d.Z/size));}
        public void Clear(){foreach(var pair in buckets){pair.Value.Clear();pool.Push(pair.Value);}buckets.Clear();}
        public void Add(Vector3D d,T value)
        {
            var key=Key(d);List<Entry> entries;
            if(!buckets.TryGetValue(key,out entries)){entries=pool.Count>0?pool.Pop():new List<Entry>();buckets.Add(key,entries);}
            entries.Add(new Entry{Direction=d,Value=value});
        }
        public void Query(Vector3D d,List<T> result)
        {
            result.Clear();var k=Key(d);
            for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++)
            {
                List<Entry> entries;
                if(!buckets.TryGetValue(new Vector3I(k.X+x,k.Y+y,k.Z+z),out entries))continue;
                foreach(var e in entries)if(Vector3D.Dot(d,e.Direction)>=cos-1e-12)result.Add(e.Value);
            }
        }
    }
}
