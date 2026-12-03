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

        private EarthPlanet(MyPlanet entity)
        {
            Entity = entity;
            Centre = entity.PositionComp.WorldAABB.Center;
            Radius = entity.AverageRadius;
            MinimumRadius = entity.MinimumRadius;
            MaximumRadius = entity.MaximumRadius;
            if (!(MinimumRadius > 0) || !(Radius > 0) || !(MaximumRadius >= MinimumRadius))
                throw new InvalidOperationException("Invalid EarthLike radii.");
        }

        public static EarthPlanet Discover(long requiredId)
        {
            var entities = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(entities, e => e is MyPlanet);
            MyPlanet found = null;
            foreach (var e in entities)
            {
                var planet = e as MyPlanet;
                if (planet == null || planet.MarkedForClose || planet.Generator == null ||
                    planet.Generator.Id.SubtypeName != "EarthLike") continue;
                if (requiredId != 0 && planet.EntityId != requiredId) continue;
                if (found != null) throw new InvalidOperationException("Multiple EarthLike planets; Stage 01 requires exactly one.");
                found = planet;
            }
            return found == null ? null : new EarthPlanet(found);
        }

        public bool Contains(Vector3D world)
        {
            double r = (world - Centre).Length();
            return r > 1 && r <= MaximumRadius + 10000;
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
