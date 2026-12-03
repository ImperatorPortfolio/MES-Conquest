using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRageMath;

namespace Conquest
{
    // One session-owned raster of the actual planet's procedural surface.
    // No disk asset, cubemap rotation assumptions, or per-frame pixel sprites.
    internal sealed class PlanetGeography : IDisposable
    {
        public const int Width = 512, Height = 256;
        private const int Count = Width * Height;
        private readonly EarthPlanet planet;
        private readonly Action<string> log;
        private readonly double[] heights = new double[Count];
        private readonly Color[] materials = new Color[Count];
        private readonly Dictionary<byte, Color> palette = new Dictionary<byte, Color>();
        private int cursor, unknown;
        private double min = double.MaxValue, max = double.MinValue;
        private bool failed;
        public IMyGeneratedTexture Texture { get; private set; }
        public bool Ready { get { return Texture != null && Texture.IsValid; } }
        public bool Pending { get { return !failed && !Ready; } }
        public string Status
        {
            get
            {
                if (Ready) return "Terrain + surface materials";
                if (failed) return "Geography unavailable; see log";
                return "Geography survey " + (cursor * 100 / Count) + "%";
            }
        }

        public PlanetGeography(EarthPlanet planet, Action<string> log)
        { this.planet = planet; this.log = log; }

        // Only called on the simulation thread. Bound terrain/material reads per frame.
        public void Step(int budget)
        {
            if (!Pending) return;
            try
            {
                var service = MyAPIGateway.GeneratedTextures;
                if (service == null || !service.IsSupported || service.MaxTextureSide < Width)
                    throw new InvalidOperationException("generated texture service unavailable or too small");
                while (budget-- > 0 && cursor < Count)
                {
                    int x = cursor % Width, y = cursor / Width;
                    Vector3D direction = PlanetMapProjection.Direction((x + .5) / Width, (y + .5) / Height);
                    Vector3D surface = planet.Surface(direction);
                    double height = (surface - planet.Centre).Length() - planet.Radius;
                    heights[cursor] = height;
                    min = Math.Min(min, height); max = Math.Max(max, height);
                    // Read just inside the surface, rather than the air voxel above it.
                    Vector3D sample = surface - direction * 1.0;
                    var material = planet.Entity.GetMaterialAt(ref sample);
                    Color color;
                    if (material == null)
                    { color = new Color(128, 132, 124); unknown++; }
                    else if (!palette.TryGetValue(material.Index, out color))
                    {
                        color = MaterialColor(material.Id.SubtypeName);
                        palette[material.Index] = color;
                    }
                    materials[cursor++] = color;
                }
                if (cursor != Count) return;
                Texture = service.Create("MES-Conquest EarthLike geography",
                    new Vector2I(Width, Height), MyGeneratedTextureFormat.Srgb);
                if (Texture == null || !Texture.IsValid)
                    throw new InvalidOperationException("generated texture allocation failed");
                byte[] pixels = Texture.BeginUpdate();
                if (pixels == null || pixels.Length != Count * 4)
                    throw new InvalidOperationException("generated texture buffer unavailable");
                double range = Math.Max(1, max - min);
                for (int y = 0; y < Height; y++)
                for (int x = 0; x < Width; x++)
                {
                    int i = y * Width + x;
                    int west = y * Width + (x + Width - 1) % Width;
                    int east = y * Width + (x + 1) % Width;
                    int north = Math.Max(0, y - 1) * Width + x;
                    int south = Math.Min(Height - 1, y + 1) * Width + x;
                    double relief = (heights[west] - heights[east] + heights[north] - heights[south]) / range;
                    double light = .83 + .28 * (heights[i] - min) / range +
                        Math.Max(-.24, Math.Min(.24, relief * 2));
                    Color c = materials[i];
                    int p = i * 4;
                    pixels[p] = Channel(c.R * light);
                    pixels[p + 1] = Channel(c.G * light);
                    pixels[p + 2] = Channel(c.B * light);
                    pixels[p + 3] = 255;
                }
                Texture.EndUpdate(pixels);
                log("GEOGRAPHY READY " + Width + "x" + Height + " | material types=" +
                    palette.Count + " | missing material samples=" + unknown +
                    " | radial elevation=" + min.ToString("F0") + ".." + max.ToString("F0") + " m");
            }
            catch (Exception ex)
            {
                failed = true;
                Dispose();
                log("GEOGRAPHY FAILED " + ex);
            }
        }

        private static byte Channel(double value)
        { return (byte)Math.Max(0, Math.Min(255, value)); }

        // Cartographic material palette, not the game's diffuse/vegetation textures.
        // Ice is ice, not an invented ocean. Unknown materials are neutral.
        private static Color MaterialColor(string name)
        {
            string s = (name ?? "").ToLowerInvariant();
            if (s.Contains("snow")) return new Color(232, 238, 241);
            if (s.Contains("ice")) return new Color(146, 198, 218);
            if (s.Contains("grass")) return new Color(92, 136, 74);
            if (s.Contains("sand") || s.Contains("desert")) return new Color(198, 165, 109);
            if (s.Contains("soil") || s.Contains("dirt")) return new Color(143, 111, 77);
            if (s.Contains("stone") || s.Contains("rock") || s.Contains("cliff"))
                return new Color(133, 129, 123);
            return new Color(128, 132, 124);
        }

        public void Dispose()
        {
            if (Texture != null) { Texture.Dispose(); Texture = null; }
        }
    }
}
