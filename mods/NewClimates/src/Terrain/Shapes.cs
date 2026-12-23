using System;
using NewClimates.Regions;
using Vintagestory.API.MathTools;

namespace NewClimates.Terrain
{
    /// <summary>Turns the game's ground height into a climate's own. Pure functions of position, so chunks always meet.</summary>
    public abstract class Shape
    {
        protected readonly ShapeDef def;
        protected readonly int sea;
        readonly NormalizedSimplexNoise broad, fine;
        readonly int salt;

        /// <summary>Ground lowered below sea level fills with water.</summary>
        public virtual bool Fills => false;

        protected Shape(ShapeDef def, int sea, long seed)
        {
            this.def = def;
            this.sea = sea;
            salt = (int)(seed & 0xffffff);
            broad = NormalizedSimplexNoise.FromDefaultOctaves(3, 1.0 / def.Scale, 0.5, seed + 1);
            fine = NormalizedSimplexNoise.FromDefaultOctaves(2, 1 / 14.0, 0.5, seed + 2);
        }

        public abstract float Height(int x, int z, float ground, RegionMap.Cell cell);

        /// <summary>-1 to 1.</summary>
        protected float Broad(double x, double z) => (float)broad.Noise(x, z) * 2 - 1;
        protected float Fine(double x, double z) => (float)fine.Noise(x, z) * 2 - 1;

        /// <summary>The land pressed flat around the region's own level.</summary>
        protected float Plain(int x, int z, float ground, RegionMap.Cell cell)
        {
            float level = Math.Max(sea + def.Above, cell.Base);
            return Math.Max(sea + def.Above, level + (ground - level) * def.Keep);
        }

        protected float Hash(int i, int j, int k)
        {
            uint h = (uint)(i * 374761393 + j * 668265263 + k * 1274126177 + salt * 961748927);
            h = (h ^ (h >> 13)) * 1274126177;
            h ^= h >> 16;
            return (h & 0xffffff) / (float)0x1000000;
        }

        /// <summary>Distance to the closest spot of a scattered grid, relative to that spot's own radius; 2 or more when there is none near.</summary>
        protected float Spot(int x, int z, out float size, out float kind)
        {
            float s = def.Spacing, best = 2;
            size = kind = 0;
            int ci = (int)Math.Floor(x / s), cj = (int)Math.Floor(z / s);
            float wobble = 1 + 0.22f * Fine(x, z);
            for (int i = ci - 1; i <= ci + 1; i++)
                for (int j = cj - 1; j <= cj + 1; j++)
                {
                    if (Hash(i, j, 1) >= def.Chance) continue;
                    float r = GameMath.Lerp(def.Radius[0], def.Radius[1], Hash(i, j, 2));
                    float cx = (i + 0.2f + 0.6f * Hash(i, j, 3)) * s, cz = (j + 0.2f + 0.6f * Hash(i, j, 4)) * s;
                    float d = (float)Math.Sqrt((x - cx) * (x - cx) + (z - cz) * (z - cz)) / r * wobble;
                    if (d >= best) continue;
                    best = d;
                    size = Hash(i, j, 5);
                    kind = Hash(i, j, 6);
                }
            return best;
        }

        protected float SpotHeight(float size) => GameMath.Lerp(def.Height[0], def.Height[1], size);

        public static Shape Create(ShapeDef def, int sea, long seed)
        {
            switch (def.Type)
            {
                case "plain": return new PlainShape(def, sea, seed);
                case "wetland": return new WetlandShape(def, sea, seed);
                case "dunes": return new DuneShape(def, sea, seed);
                case "mesa": return new MesaShape(def, sea, seed);
                case "towers": return new TowerShape(def, sea, seed);
                case "pits": return new PitShape(def, sea, seed);
                case "mounds": return new MoundShape(def, sea, seed);
                case "glacier": return new GlacierShape(def, sea, seed);
                case "steps": return new StepShape(def, sea, seed);
                case "shelf": return new ShelfShape(def, sea, seed);
                case "ridges": return new RidgeShape(def, sea, seed);
                default: throw new ArgumentException("Unknown shape '" + def.Type + "'");
            }
        }
    }

    /// <summary>Gentle ground with soft swells.</summary>
    class PlainShape : Shape
    {
        public PlainShape(ShapeDef d, int sea, long seed) : base(d, sea, seed) { }
        public override float Height(int x, int z, float ground, RegionMap.Cell cell) => Plain(x, z, ground, cell) + def.Amplitude * (0.5f + 0.5f * Broad(x, z));
    }

    /// <summary>Low land and shallow lakes pressed to the water line, a maze of pools and hummocks. Higher hills stay as hills.</summary>
    class WetlandShape : Shape
    {
        public WetlandShape(ShapeDef d, int sea, long seed) : base(d, sea, seed) { }
        public override bool Fills => true;
        public override float Height(int x, int z, float ground, RegionMap.Cell cell)
        {
            int water = sea - 1;
            // Positive on hummocks, negative in pools. The noise gathers around 0, so the share is stretched to match.
            float n = 0.6f * Fine(x, z) + 0.4f * Broad(x, z) + (0.5f - def.WaterShare) * 0.9f;
            float h = water + (n > 0 ? Math.Min(1.4f, 0.6f + n * 4) : Math.Max(-def.Depth, n * 5 - 0.6f));
            float above = ground - water;
            if (above > def.Press) h += (above - def.Press) * 0.8f;
            else if (above < -def.Press) h += above + def.Press;   // deep water keeps its bed
            return h;
        }
    }

    /// <summary>A shallow sea bed: deep ground is raised to between Depth and Depth + Amplitude under the water, with a rolling top.</summary>
    class ShelfShape : Shape
    {
        public ShelfShape(ShapeDef d, int sea, long seed) : base(d, sea, seed) { }
        public override float Height(int x, int z, float ground, RegionMap.Cell cell)
            => Math.Max(ground, sea - 1 - def.Depth - def.Amplitude * GameMath.Clamp(0.5f + 0.9f * Broad(x, z), 0, 1) + Fine(x, z));
    }

    /// <summary>Long dunes across the wind, gentle on one side and steep on the other.</summary>
    class DuneShape : Shape
    {
        readonly double cos, sin;
        public DuneShape(ShapeDef d, int sea, long seed) : base(d, sea, seed)
        {
            double a = Hash(7, 7, 7) * Math.PI * 2;
            cos = Math.Cos(a); sin = Math.Sin(a);
        }
        public override float Height(int x, int z, float ground, RegionMap.Cell cell)
        {
            float along = (float)((x * cos + z * sin) / def.Scale) + 1.3f * Broad(x * 0.45, z * 0.45);
            float f = along - (float)Math.Floor(along);
            float wave = f < 0.7f ? f / 0.7f : (1 - f) / 0.3f;
            wave = wave * wave * (3 - 2 * wave);
            float size = 0.35f + 0.65f * (0.5f + 0.5f * Broad(x * 0.3 + 5000, z * 0.3));
            return Plain(x, z, ground, cell) + def.Amplitude * wave * size + 0.5f * Fine(x, z);
        }
    }

    /// <summary>Flat-topped mesas in steps, with sheer sides and flat valleys between.</summary>
    class MesaShape : Shape
    {
        public MesaShape(ShapeDef d, int sea, long seed) : base(d, sea, seed) { }
        public override float Height(int x, int z, float ground, RegionMap.Cell cell)
        {
            float n = Broad(x, z) + 0.07f * Fine(x, z), h = 0;
            h += 0.30f * RegionMap.Smooth(0.02f, 0.07f, n);
            h += 0.32f * RegionMap.Smooth(0.17f, 0.21f, n);
            h += 0.38f * RegionMap.Smooth(0.32f, 0.36f, n);
            float gully = 1 - Math.Min(1, Math.Abs(Broad(x * 1.7 + 900, z * 1.7)) * 14);
            return Plain(x, z, ground, cell) + def.Amplitude * h * (1 - 0.35f * gully) + Fine(x, z);
        }
    }

    /// <summary>Steep rock towers and sinkholes that open onto water.</summary>
    class TowerShape : Shape
    {
        public TowerShape(ShapeDef d, int sea, long seed) : base(d, sea, seed) { }
        public override bool Fills => true;
        public override float Height(int x, int z, float ground, RegionMap.Cell cell)
        {
            float h = Plain(x, z, ground, cell) + def.Amplitude * (0.5f + 0.5f * Broad(x, z));
            float d = Spot(x, z, out float size, out float kind);
            if (d >= 1.25f) return h;
            if (kind < 0.72f) return h + SpotHeight(size) * (1 - RegionMap.Smooth(0.62f, 1.1f, d)) * (1 + 0.08f * Fine(x * 2, z * 2));
            float bottom = Math.Max(sea - 9, h - SpotHeight(size) * 0.8f);
            return GameMath.Lerp(bottom, h, RegionMap.Smooth(0.72f, 0.95f, d));
        }
    }

    /// <summary>Huge open pits with sheer walls and pillars left standing in them.</summary>
    class PitShape : Shape
    {
        public PitShape(ShapeDef d, int sea, long seed) : base(d, sea, seed) { }
        public override float Height(int x, int z, float ground, RegionMap.Cell cell)
        {
            float h = Plain(x, z, ground, cell) + def.Amplitude * (0.5f + 0.5f * Broad(x, z));
            float d = Spot(x, z, out float size, out float _);
            if (d >= 1.1f) return h;
            float bottom = Math.Max(sea + 2, h - SpotHeight(size)) + 2 * Broad(x * 2, z * 2);
            float pillar = Fine(x * 1.3 + 300, z * 1.3);
            if (pillar > 0.56f && d < 0.85f) return GameMath.Lerp(bottom, h, RegionMap.Smooth(0.56f, 0.72f, pillar));
            return GameMath.Lerp(bottom, h, RegionMap.Smooth(0.9f, 1.02f, d));
        }
    }

    /// <summary>Flat ground with round mounds, like the frozen peat hills of the tundra.</summary>
    class MoundShape : Shape
    {
        public MoundShape(ShapeDef d, int sea, long seed) : base(d, sea, seed) { }
        public override float Height(int x, int z, float ground, RegionMap.Cell cell)
        {
            float h = Plain(x, z, ground, cell) + def.Amplitude * Broad(x, z) * 0.5f;
            float d = Spot(x, z, out float size, out float _);
            return d >= 1 ? h : h + SpotHeight(size) * RegionMap.Smooth(0, 0.8f, 1 - d);
        }
    }

    /// <summary>A high, smooth sheet cut by narrow crevasses.</summary>
    class GlacierShape : Shape
    {
        public GlacierShape(ShapeDef d, int sea, long seed) : base(d, sea, seed) { }
        public override float Height(int x, int z, float ground, RegionMap.Cell cell)
        {
            float h = Plain(x, z, ground, cell) + def.Amplitude * (1.1f + Broad(x * 0.5, z * 0.5));
            float crack = Math.Abs(Broad(x * 1.4, z * 1.4 + 4000)), where = Broad(x * 0.35 + 800, z * 0.35);
            if (where < 0) return h;
            return h - def.Depth * RegionMap.Smooth(0, 0.2f, where) * (1 - RegionMap.Smooth(0.012f, 0.045f, crack));
        }
    }

    /// <summary>Broad shallow terraces.</summary>
    class StepShape : Shape
    {
        public StepShape(ShapeDef d, int sea, long seed) : base(d, sea, seed) { }
        public override float Height(int x, int z, float ground, RegionMap.Cell cell)
            => 2 * (float)Math.Round((Plain(x, z, ground, cell) + def.Amplitude * (0.5f + 0.5f * Broad(x, z))) / 2);
    }

    /// <summary>Sharp broken ridges.</summary>
    class RidgeShape : Shape
    {
        public RidgeShape(ShapeDef d, int sea, long seed) : base(d, sea, seed) { }
        public override float Height(int x, int z, float ground, RegionMap.Cell cell)
        {
            float ridge = 1 - Math.Abs(Broad(x, z));
            return Plain(x, z, ground, cell) + def.Amplitude * ridge * ridge * ridge + Fine(x, z);
        }
    }
}
