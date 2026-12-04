using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace Conquest
{
    internal sealed class EarthPlanet
    {
        public readonly MyPlanet Entity;
        public readonly Vector3D Centre;
        public readonly double Radius, MinimumRadius, MaximumRadius;

        internal EarthPlanet(MyPlanet entity)
        {
            Entity = entity;
            Centre = entity.PositionComp.WorldAABB.Center;
            Radius = entity.AverageRadius;
            MinimumRadius = entity.MinimumRadius;
            MaximumRadius = entity.MaximumRadius;
            if (!(MinimumRadius > 0) || !(Radius > 0) || !(MaximumRadius >= MinimumRadius))
                throw new InvalidOperationException("Invalid EarthLike radii.");
        }

        public static EarthPlanet Discover(long requiredId,Vector3D? spawn=null)
        {
            var entities = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(entities, e => e is MyPlanet);
            MyPlanet found = null;
            double closest=double.MaxValue;
            foreach (var e in entities)
            {
                var planet = e as MyPlanet;
                if(planet==null||planet.MarkedForClose||planet.Generator==null)continue;
                if(requiredId!=0)
                {if(planet.EntityId==requiredId)return new EarthPlanet(planet);continue;}
                var position=spawn??Vector3D.Zero;
                double surface=Math.Abs(Vector3D.Distance(position,planet.PositionComp.WorldAABB.Center)-planet.AverageRadius);
                // Old callers without a spawn coordinate still prefer EarthLike.
                if(!spawn.HasValue&&planet.Generator.Id.SubtypeName=="EarthLike")surface=-1;
                if(found==null||surface<closest||surface==closest&&planet.EntityId<found.EntityId)
                {found=planet;closest=surface;}
            }
            return found == null ? null : new EarthPlanet(found);
        }

        public bool Contains(Vector3D world)
        {
            double r = (world - Centre).Length();
            return r > 1 && r <= MaximumRadius + 10000;
        }

        public Vector3D ProjectSurface(Vector3D world)
        {
            return Entity.GetClosestSurfacePointGlobal(world);
        }

        public Vector3D Surface(Vector3D direction)
        {
            Vector3D point = Entity.GetClosestSurfacePointGlobal(Centre + direction * Radius);
            double distance = (point - Centre).Length();
            if (!(distance >= MinimumRadius - 10 && distance <= MaximumRadius + 10))
                throw new InvalidOperationException("Planet surface query returned an invalid point.");
            return Centre + direction * distance;
        }
    }
}
