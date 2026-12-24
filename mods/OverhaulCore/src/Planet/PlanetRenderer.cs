using System;
using System.Threading.Tasks;

namespace OverhaulCore.Planet
{
    public enum PlanetMapMode { Land, Climate, Temperature, Rain, Plates }

    /// <summary>Draws a planet from its plan alone, before any land exists.</summary>
    public static class PlanetRenderer
    {
        struct Rgb
        {
            public float R, G, B;
            public Rgb(float r, float g, float b) { R = r; G = g; B = b; }
            public static Rgb Hex(int v) => new Rgb((v >> 16) & 255, (v >> 8) & 255, v & 255);
            public Rgb To(Rgb o, float t) { t = Math.Clamp(t, 0, 1); return new Rgb(R + (o.R - R) * t, G + (o.G - G) * t, B + (o.B - B) * t); }
            public Rgb Times(float f) => new Rgb(R * f, G * f, B * f);
        }

        static readonly Rgb Ice = Rgb.Hex(0xEEF4F8), Tundra = Rgb.Hex(0xA9AF9A), Taiga = Rgb.Hex(0x5C7D5E), Grass = Rgb.Hex(0x9DB56A), Forest = Rgb.Hex(0x4F8A45),
            Steppe = Rgb.Hex(0xC9BE7E), Desert = Rgb.Hex(0xE6CF93), Savanna = Rgb.Hex(0xBDB75B), Jungle = Rgb.Hex(0x2C7A3A), Rock = Rgb.Hex(0x7C6A5A), Snow = Rgb.Hex(0xFFFFFF),
            Shelf = Rgb.Hex(0x8CC3D8), Deep = Rgb.Hex(0x2A5C8C), Abyss = Rgb.Hex(0x1A3F68);

        static Rgb ClimateColor(float t, float rain)
        {
            Rgb hot = rain < 0.45f ? Desert.To(Savanna, (rain - 0.2f) / 0.25f) : Savanna.To(Jungle, (rain - 0.45f) / 0.25f);
            Rgb mild = rain < 0.35f ? Steppe : rain < 0.6f ? Steppe.To(Grass, (rain - 0.35f) / 0.12f) : Grass.To(Forest, (rain - 0.55f) / 0.12f);
            Rgb cold = rain < 0.3f ? Tundra : Tundra.To(Taiga, (rain - 0.3f) / 0.15f);
            if (t > 14) return mild.To(hot, (t - 14) / 7);
            if (t > 2) return cold.To(mild, (t - 2) / 5);
            if (t > -7) return Tundra.To(cold, (t + 7) / 6);
            return Ice.To(Tundra, (t + 14) / 7);
        }

        static Rgb Ramp(float t, params int[] stops)
        {
            t = Math.Clamp(t, 0, 0.9999f) * (stops.Length - 1);
            int i = (int)t;
            return Rgb.Hex(stops[i]).To(Rgb.Hex(stops[i + 1]), t - i);
        }

        static Rgb Color(IPlanet planet, in PlanetSpot p, PlanetMapMode mode)
        {
            if (!p.IsLand)
            {
                Rgb sea = p.Ocean < 60 ? Shelf.To(Deep, (p.Ocean - 25) / 60f) : Shelf.To(Deep, (p.Ocean - 25) / 60f).To(Abyss, (p.Ocean - 110) / 100f);
                return mode == PlanetMapMode.Land || mode == PlanetMapMode.Climate ? sea : sea.To(Rgb.Hex(0x808890), 0.55f);
            }
            switch (mode)
            {
                case PlanetMapMode.Temperature: return Ramp((p.Temperature + 22) / 54, 0x5B3A8E, 0x3C6FB6, 0x7DB8D8, 0xF1EFC0, 0xF0A85A, 0xC23B2E);
                case PlanetMapMode.Rain: return Ramp(p.Rain, 0xE8D7A5, 0xC9D08A, 0x6DB58A, 0x2D7FA8, 0x1C3E82);
                case PlanetMapMode.Plates:
                    int h = p.Plate * 97 % 360;
                    float a = h / 60f;
                    var plate = new Rgb(150 + 70 * (float)Math.Cos(a), 150 + 70 * (float)Math.Cos(a - 2.1), 150 + 70 * (float)Math.Cos(a + 2.1));
                    return plate.To(Rgb.Hex(0x40302A), p.Mountain < 0.5f ? 0 : 0.35f + p.Mountain * 0.5f).To(Rgb.Hex(0xE03020), p.Rift * 1.5f);
            }
            var c = ClimateColor(p.Temperature, p.Rain);
            if (mode == PlanetMapMode.Climate) return c;
            if (planet.Landmasses.Length >= p.Landmass && p.Landmass > 0 && planet.Landmasses[p.Landmass - 1].Type == LandType.Polar) c = Ice;
            // Ranges: bare rock, white where it is cold up there.
            float m = Math.Clamp((p.Mountain - 0.42f) / 0.45f, 0, 1);
            return c.To(Rock.To(Snow, (4 - (p.Temperature - p.Mountain * 10)) / 7), m * 0.8f);
        }

        /// <summary>RGB picture of the whole planet, north up, 3 bytes per pixel.</summary>
        public static byte[] Draw(IPlanet planet, int width, int height, PlanetMapMode mode, bool grid = true)
            => Draw(planet, width, height, mode, 0, 0, planet.SizeX, planet.SizeZ, grid);

        /// <summary>RGB picture of a part of the planet, in block coordinates.</summary>
        public static byte[] Draw(IPlanet planet, int width, int height, PlanetMapMode mode, double x0, double z0, double x1, double z1, bool grid)
        {
            var rgb = new byte[width * height * 3];
            double sx = (x1 - x0) / width, sz = (z1 - z0) / height;
            Parallel.For(0, height, j =>
            {
                double z = z0 + (j + 0.5) * sz;
                float previous = 0;
                for (int i = 0; i < width; i++)
                {
                    var p = planet.At(x0 + (i + 0.5) * sx, z);
                    var c = Color(planet, p, mode);
                    // Light from the west brings the ranges out.
                    if (mode == PlanetMapMode.Land && p.IsLand && i > 0) c = c.Times(Math.Clamp(1 + (p.Mountain - previous) * 0.9f, 0.72f, 1.22f));
                    previous = p.Mountain;
                    if (grid && OnGrid(planet, z, sz)) c = c.To(Rgb.Hex(0xFFFFFF), 0.35f);
                    int o = (j * width + i) * 3;
                    rgb[o] = Byte(c.R); rgb[o + 1] = Byte(c.G); rgb[o + 2] = Byte(c.B);
                }
            });
            return rgb;
        }

        /// <summary>Draws a ringed dot on a picture from <see cref="Draw(IPlanet, int, int, PlanetMapMode, bool)"/>.</summary>
        public static void Mark(byte[] rgb, int width, int height, double x, double y, int color)
        {
            var dot = Rgb.Hex(color);
            for (int j = (int)y - 7; j <= y + 7; j++)
                for (int i = (int)x - 7; i <= x + 7; i++)
                {
                    if (i < 0 || j < 0 || i >= width || j >= height) continue;
                    double d = Math.Sqrt((i - x) * (i - x) + (j - y) * (j - y));
                    if (d > 6.5) continue;
                    var c = d < 3.6 ? dot : d < 5 ? Rgb.Hex(0xFFFFFF) : Rgb.Hex(0x202020);
                    int o = (j * width + i) * 3;
                    rgb[o] = Byte(c.R); rgb[o + 1] = Byte(c.G); rgb[o + 2] = Byte(c.B);
                }
        }

        /// <summary>The equator, the edges of the tropics and the edges of the polar regions.</summary>
        static bool OnGrid(IPlanet planet, double z, double step)
        {
            if (!planet.IsPlanned) return false;
            foreach (double lat in new[] { 0, 0.26, -0.26, 0.74, -0.74 })
            {
                double line = (1 - lat) / 2 * planet.SizeZ;
                if (Math.Abs(z - line) <= step * 0.5) return true;
            }
            return false;
        }

        static byte Byte(float v) => (byte)Math.Clamp(v, 0, 255);
    }
}
