using System;
using VRageMath;

namespace Conquest
{
    // World-radial equirectangular projection used by geography, territory cells and markers.
    internal static class PlanetMapProjection
    {
        public static Vector3D Direction(double u, double v)
        {
            double lat = Math.PI / 2 - v * Math.PI;
            double lon = u * 2 * Math.PI - Math.PI;
            double c = Math.Cos(lat);
            return new Vector3D(c * Math.Cos(lon), Math.Sin(lat), c * Math.Sin(lon));
        }

        public static Vector2 Coordinates(Vector3D direction)
        {
            Vector3D d = Vector3D.Normalize(direction);
            return new Vector2((float)((Math.Atan2(d.Z, d.X) + Math.PI) / (2 * Math.PI)),
                (float)((Math.PI / 2 - Math.Asin(Math.Max(-1, Math.Min(1, d.Y)))) / Math.PI));
        }
    }
}
