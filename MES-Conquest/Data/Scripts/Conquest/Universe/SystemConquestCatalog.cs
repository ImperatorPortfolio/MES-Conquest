using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    // Read-only inventory of actual world planets/moons. No inferred orbits or ownership.
    internal sealed class SystemConquestCatalog
    {
        internal sealed class Body
        {
            public long Id;
            public MyPlanet Entity;
            public string Name;
            public Vector3D Centre;
            public double Radius;
        }
        public readonly List<Body> Bodies=new List<Body>();
        public void Refresh()
        {
            Bodies.Clear();
            var entities=new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(entities,e=>e is MyPlanet);
            foreach(var entity in entities)
            {
                var p=entity as MyPlanet;
                if(p==null||p.MarkedForClose||p.Generator==null)continue;
                Bodies.Add(new Body{Id=p.EntityId,Entity=p,Name=p.Generator.Id.SubtypeName,
                    Centre=p.PositionComp.WorldAABB.Center,Radius=p.AverageRadius});
            }
            Bodies.Sort((a,b)=>{int c=string.CompareOrdinal(a.Name,b.Name);return c!=0?c:a.Id.CompareTo(b.Id);});
        }
    }
}
