using System;
using System.Collections.Generic;
using NewClimates.Regions;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace NewClimates.Features
{
    /// <summary>One method per feature type. (x, y, z) is the top solid block of the ground.</summary>
    public static class Builders
    {
        public static readonly Dictionary<string, Action<Brush, FeatureDef, FeatureBlocks, int, int, int>> ByName = new Dictionary<string, Action<Brush, FeatureDef, FeatureBlocks, int, int, int>>
        {
            ["trees"] = Trees, ["plants"] = Plants, ["weeds"] = Weeds, ["gianttree"] = GiantTree, ["deadtree"] = DeadTree, ["mangrove"] = Mangrove,
            ["fallenlog"] = FallenLog, ["giantmushroom"] = GiantMushroom, ["ribcage"] = RibCage, ["bonetree"] = BoneTree, ["hoodoo"] = Hoodoo,
            ["spire"] = Spire, ["island"] = Island, ["pool"] = Pool, ["vent"] = Vent, ["columns"] = Columns, ["boulder"] = Boulder, ["nest"] = Nest,
            ["patch"] = Patch, ["gas"] = Gas, ["coral"] = Coral, ["arch"] = Arch, ["pillar"] = Pillar
        };

        const float Tau = GameMath.TWOPI;

        /// <summary>The game's own trees; Radius is the size range.</summary>
        static void Trees(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            if (blocks.Trees.Length == 0) return;
            var ground = b.At(x, y, z);
            if (ground.Fertility <= 0) return;
            var tree = blocks.Trees[b.Rand.NextInt(blocks.Trees.Length)];
            tree.GrowTree(b.Ba, new BlockPos(x, y, z, 0), new TreeGenParams { size = b.Range(f.Radius), skipForestFloor = true, vinesGrowthChance = f.Chance, mossGrowthChance = f.Chance }, b.Rand);
            b.Placed++;
        }

        /// <summary>A patch of small plants on fitting ground.</summary>
        static void Plants(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            var block = b.Any(blocks.Main);
            if (block == null) return;
            int count = (int)b.Range(f.Count);
            var pos = new BlockPos(0);
            for (int i = 0; i < count; i++)
            {
                int px = x + (int)((b.Rand.NextFloat() - b.Rand.NextFloat()) * f.Spread), pz = z + (int)((b.Rand.NextFloat() - b.Rand.NextFloat()) * f.Spread);
                int g = b.Ground(px, y, pz, 5);
                if (g < 0) continue;
                pos.Set(px, g + 1, pz);
                bool wet = b.FluidAt(px, g + 1, pz).IsLiquid();
                if (f.On == "land" && wet || f.On == "water" && !wet || b.At(px, g + 1, pz).Id != 0 && !b.Open(px, g + 1, pz)) continue;
                int before = b.At(px, g + 1, pz).Id;
                if (wet)
                {
                    if (block.TryPlaceBlockForWorldGenUnderwater(b.Ba, pos, BlockFacing.UP, b.Rand, f.MinDepth, f.MaxDepth)) b.Placed++;
                }
                else if (block.TryPlaceBlockForWorldGen(b.Ba, pos, BlockFacing.UP, b.Rand)) b.Placed++;
            }
        }

        /// <summary>Tall water plants in columns: Blocks = section, top.</summary>
        static void Weeds(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            if (blocks.Main.Length < 2) return;
            int count = (int)b.Range(f.Count);
            for (int i = 0; i < count; i++)
            {
                int px = x + (int)((b.Rand.NextFloat() - b.Rand.NextFloat()) * f.Spread), pz = z + (int)((b.Rand.NextFloat() - b.Rand.NextFloat()) * f.Spread);
                int g = b.Ground(px, y, pz, 6);
                if (g < 0) continue;
                int depth = 0;
                while (depth < 60 && b.FluidAt(px, g + 1 + depth, pz).IsLiquid()) depth++;
                int height = Math.Min(depth - 1, (int)b.Range(f.Height));
                if (height < 2) continue;
                for (int k = 1; k < height; k++) b.Put(px, g + k, pz, blocks.Main[0]);
                b.Put(px, g + height, pz, blocks.Main[1]);
            }
        }

        static void Crown(Brush b, FeatureBlocks blocks, double x, double y, double z, double r)
        {
            var leaves = blocks.Leaves;
            if (leaves.Length == 0) return;
            if (leaves.Length > 1) b.Ball(x, y, z, r * 0.55, leaves[1], 1.5);
            b.Ball(x, y, z, r, leaves[0], 1.6, false, 0.12f);
        }

        static void Roots(Brush b, Block[] log, int x, int y, int z, float r)
        {
            int n = 4 + b.Rand.NextInt(4);
            float turn = b.Rand.NextFloat() * Tau;
            for (int i = 0; i < n; i++)
            {
                double a = turn + i * Tau / n + (b.Rand.NextFloat() - 0.5) * 0.5, len = r * (1.8 + b.Rand.NextFloat() * 1.2);
                double ex = x + 0.5 + Math.Cos(a) * len, ez = z + 0.5 + Math.Sin(a) * len;
                int g = b.Ground((int)Math.Floor(ex), y, (int)Math.Floor(ez), 7);
                b.Line(x + 0.5 + Math.Cos(a) * r * 0.6, y + r * 1.6, z + 0.5 + Math.Sin(a) * r * 0.6, ex, (g < 0 ? y : g) + 0.5, ez, Math.Max(0.9, r * 0.4), 0.5, new[] { log[0] });
            }
        }

        /// <summary>A trunk several blocks thick with roots, big branches and a layered crown. Blocks = log, or log ud, ns, we.</summary>
        static void GiantTree(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            if (blocks.Main.Length == 0) return;
            float r = b.Range(f.Radius);
            int height = (int)Math.Min(b.Range(f.Height), b.Ba.MapSizeY - y - 14);
            if (height < 14) return;
            var log = blocks.Main;
            double lean = (b.Rand.NextFloat() - 0.5) * 0.06, lean2 = (b.Rand.NextFloat() - 0.5) * 0.06;
            for (int k = -3; k <= height; k++)
            {
                double t = Math.Max(0, k) / (double)height, w = r * (1 - 0.6 * t) + (k < 5 ? (5 - Math.Max(0, k)) * 0.18 : 0), cx = x + lean * k, cz = z + lean2 * k;
                int n = (int)Math.Ceiling(w);
                for (int dx = -n; dx <= n; dx++)
                    for (int dz = -n; dz <= n; dz++)
                        if (dx * dx + dz * dz <= w * w + 0.4) b.Put((int)Math.Round(cx) + dx, y + k, (int)Math.Round(cz) + dz, log[0], k <= 0);
            }
            Roots(b, log, x, y, z, r);

            int branches = 9 + (int)(height / 5f);
            for (int i = 0; i < branches; i++)
            {
                double t = 0.42 + 0.56 * i / branches, a = i * 2.4 + b.Rand.NextFloat() * 0.7, len = Math.Min(20, height * 0.32) * (1.15 - t) + 3;
                double sx = x + lean * t * height + 0.5, sz = z + lean2 * t * height + 0.5, sy = y + t * height;
                double ex = sx + Math.Cos(a) * len, ez = sz + Math.Sin(a) * len, ey = sy + 1 + b.Rand.NextFloat() * 4;
                b.Line(sx, sy, sz, ex, ey, ez, Math.Max(0.5, r * 0.3), 0.5, log);
                Crown(b, blocks, ex, ey + 0.5, ez, 3 + b.Rand.NextFloat() * 1.8);
                if (len > 9) Crown(b, blocks, sx + (ex - sx) * 0.6, sy + (ey - sy) * 0.6 + 1, sz + (ez - sz) * 0.6, 2.6 + b.Rand.NextFloat());
            }
            Crown(b, blocks, x + lean * height, y + height, z + lean2 * height, 5);
        }

        /// <summary>A bare trunk with a few broken branches. Blocks = log ud, ns, we. Extra hangs from branches.</summary>
        static void DeadTree(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            if (blocks.Main.Length == 0) return;
            int height = (int)b.Range(f.Height);
            float r = b.Range(f.Radius);
            double lx = (b.Rand.NextFloat() - 0.5) * 0.25, lz = (b.Rand.NextFloat() - 0.5) * 0.25;
            b.Line(x + 0.5, y, z + 0.5, x + 0.5 + lx * height, y + height, z + 0.5 + lz * height, r, Math.Min(r, 0.5), new[] { blocks.Main[0] });
            if (r > 1.2) Roots(b, blocks.Main, x, y, z, r);
            int branches = 2 + (int)(height / 3.5);
            for (int i = 0; i < branches; i++)
            {
                double t = 0.4 + 0.58 * b.Rand.NextFloat(), a = b.Rand.NextFloat() * Tau, len = (1.3 - t) * height * 0.45 + 1;
                double sx = x + 0.5 + lx * t * height, sz = z + 0.5 + lz * t * height, sy = y + t * height;
                double ex = sx + Math.Cos(a) * len, ey = sy + len * (0.2 + 0.7 * b.Rand.NextFloat()), ez = sz + Math.Sin(a) * len;
                b.Line(sx, sy, sz, ex, ey, ez, 0.5, 0.5, blocks.Main);
                if (blocks.Leaves.Length > 0 && b.Rand.NextFloat() < f.Chance) Crown(b, blocks, ex, ey, ez, 2 + b.Rand.NextFloat());
            }
        }

        /// <summary>A tree on stilts: arching roots in the water, low spreading crown.</summary>
        static void Mangrove(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            if (blocks.Main.Length == 0) return;
            int water = y;
            while (b.FluidAt(x, water + 1, z).IsLiquid()) water++;
            int collar = water + 2 + b.Rand.NextInt(2), height = (int)b.Range(f.Height);
            int roots = 4 + b.Rand.NextInt(4);
            for (int i = 0; i < roots; i++)
            {
                double a = i * Tau / roots + b.Rand.NextFloat() * 0.6, len = 2 + b.Rand.NextFloat() * 2.5;
                double mx = x + 0.5 + Math.Cos(a) * len * 0.7, mz = z + 0.5 + Math.Sin(a) * len * 0.7;
                int px = (int)Math.Floor(x + 0.5 + Math.Cos(a) * len), pz = (int)Math.Floor(z + 0.5 + Math.Sin(a) * len);
                b.Line(x + 0.5, collar, z + 0.5, mx, collar - 1, mz, 0.5, 0.5, blocks.Main);
                for (int k = collar - 1; k > y - 6 && b.Open(px, k, pz); k--) b.Put(px, k, pz, blocks.Main[0]);
            }
            for (int k = 0; k < height; k++) b.Put(x, collar + k, z, blocks.Main[0]);
            for (int i = 0; i < 4; i++)
            {
                double a = i * Tau / 4 + b.Rand.NextFloat(), len = 2 + b.Rand.NextFloat() * 2, top = collar + height - 1 - i % 2;
                double ex = x + 0.5 + Math.Cos(a) * len, ez = z + 0.5 + Math.Sin(a) * len;
                b.Line(x + 0.5, top - 1, z + 0.5, ex, top + 1, ez, 0.5, 0.5, blocks.Main);
                Crown(b, blocks, ex, top + 1.5, ez, 2.2 + b.Rand.NextFloat());
            }
            Crown(b, blocks, x, collar + height, z, 2.5);
        }

        /// <summary>A log on the ground. Blocks = log ud, ns, we; Extra are rare blocks inside it.</summary>
        static void FallenLog(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            if (blocks.Main.Length < 3) return;
            int len = (int)b.Range(f.Height);
            float r = b.Range(f.Radius);
            bool alongX = b.Rand.NextInt(2) == 0;
            var log = blocks.Main[alongX ? 2 : 1];
            int n = (int)Math.Floor(r);
            for (int k = 0; k < len; k++)
            {
                if (len > 7 && b.Rand.NextFloat() < 0.07f) continue;   // broken into pieces
                int cx = alongX ? x + k : x, cz = alongX ? z : z + k, g = b.Ground(cx, y, cz, 4);
                if (g < 0) continue;
                for (int u = -n; u <= n; u++)
                    for (int v = 0; v <= 2 * n; v++)
                        if (u * u + (v - n) * (v - n) <= r * r)
                            b.Put(alongX ? cx : cx + u, g + 1 + v - (r > 1.4f ? 1 : 0), alongX ? cz + u : cz,
                                blocks.Extra.Length > 0 && b.Rand.NextFloat() < f.Chance ? b.Any(blocks.Extra) : log, r > 1.4f && v == 0);
            }
        }

        /// <summary>Blocks = stem; Extra = caps, one kind per mushroom; Leaves = glowing gills under the cap (optional).</summary>
        static void GiantMushroom(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            var stem = b.Any(blocks.Main);
            var cap = b.Any(blocks.Extra);
            var gills = b.Any(blocks.Leaves);
            if (stem == null || cap == null) return;
            int height = (int)b.Range(f.Height);
            float r = Math.Min(b.Range(f.Radius), height * 0.8f);
            double lx = (b.Rand.NextFloat() - 0.5) * 0.3, lz = (b.Rand.NextFloat() - 0.5) * 0.3;
            for (int k = 0; k <= height; k++)
            {
                double t = k / (double)height;
                b.Ball(x + 0.5 + lx * k * t, y + k, z + 0.5 + lz * k * t, r > 5 ? 1.6 - 0.6 * t : r > 3 ? 1 : 0.4, stem, 3);
            }
            double cx = Math.Floor(x + 0.5 + lx * height), cz = Math.Floor(z + 0.5 + lz * height);
            int style = b.Rand.NextInt(3), n = (int)Math.Ceiling(r);
            double tall = style == 0 ? r * 0.75 : style == 1 ? r * 0.35 : r * 1.2;
            for (int dx = -n; dx <= n; dx++)
                for (int dz = -n; dz <= n; dz++)
                {
                    double d = Math.Sqrt(dx * dx + dz * dz) / r;
                    if (d > 1.02) continue;
                    double outer = style == 2 ? tall * (1 - d) : tall * Math.Sqrt(Math.Max(0, 1 - d * d));
                    int px = (int)cx + dx, pz = (int)cz + dz, top = y + height + (int)Math.Round(outer);
                    int bottom = Math.Max(y + height, top - (d > 0.75 ? 3 : 1));
                    for (int k = bottom; k <= top; k++) b.Put(px, k, pz, cap);
                    if (d > 0.9 && style != 1) b.Put(px, y + height - 1, pz, cap);
                    if (gills != null && d < 0.9 && d > 0.25) b.Put(px, y + height, pz, gills);
                }
        }

        /// <summary>A giant's spine and ribs, half sunk in the ground. Blocks = bone ud, ns, we.</summary>
        static void RibCage(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            if (blocks.Main.Length < 3) return;
            var bone = blocks.Main;
            bool alongX = b.Rand.NextInt(2) == 0;
            float r = b.Range(f.Radius);
            int ribs = (int)b.Range(f.Count), gap = 3, len = ribs * gap;
            if (len > 26) { ribs = 8; len = ribs * gap; }
            void Set(int along, int side, int up, Block block) => b.Put(alongX ? x + along : x + side, y + up, alongX ? z + side : z + along, block);
            for (int i = 0; i < ribs; i++)
            {
                double size = r * (0.55 + 0.45 * Math.Sin(Math.PI * (i + 0.7) / ribs));
                if (b.Rand.NextFloat() < 0.12f) continue;
                double stop = b.Rand.NextFloat() < 0.25f ? 0.5 + 0.4 * b.Rand.NextFloat() : 1.25;
                for (int s = -1; s <= 1; s += 2)
                    for (double a = 0; a < Math.PI / 2 * stop + 0.4; a += 0.7 / size)
                    {
                        int side = (int)Math.Round(s * Math.Sin(a) * size), up = (int)Math.Round((Math.Cos(a) + 0.75) * size * 0.95);
                        if (up >= -1) Set(i * gap, side, up, a > 0.5 ? bone[0] : bone[alongX ? 1 : 2]);
                    }
            }
            for (int k = -4; k < len + 4; k++)
            {
                double size = r * (0.55 + 0.45 * Math.Sin(Math.PI * GameMath.Clamp((k / (double)gap + 0.7) / ribs, 0, 1)));
                int up = (int)Math.Round(1.75 * size * 0.95) - (k < 0 ? -k : k >= len ? k - len + 1 : 0);
                Set(k, 0, up, bone[alongX ? 2 : 1]);
                if (k % 2 == 0) Set(k, 0, up + 1, bone[0]);
            }
            // The skull: a blunt box with two eye holes and a jaw.
            int s0 = -5 - (int)(r * 0.9), wide = Math.Max(2, (int)(r * 0.45)), tall = wide + 1;
            for (int k = s0; k < s0 + (int)(r * 0.9) + 2; k++)
                for (int u = -wide; u <= wide; u++)
                    for (int v = 0; v <= tall; v++)
                    {
                        if (Math.Abs(u) == wide && v == tall) continue;
                        if (v == tall - 1 && Math.Abs(u) == wide - 1 && k <= s0 + 1) continue;
                        if (v == 1 && k < s0 + 2) continue;
                        if (Math.Abs(u) < wide && v > 0 && v < tall && k > s0 + 1) continue;
                        Set(k, u, v, bone[0]);
                    }
        }

        /// <summary>Bones stacked like a branching tree. Blocks = bone ud, ns, we.</summary>
        static void BoneTree(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z) => DeadTree(b, f, blocks, x, y, z);

        /// <summary>A banded rock pillar with a harder, wider cap. Blocks = bands; Extra = cap.</summary>
        static void Hoodoo(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            if (blocks.Main.Length == 0) return;
            int height = (int)b.Range(f.Height), phase = b.Rand.NextInt(97);
            float r = b.Range(f.Radius);
            for (int k = -2; k <= height; k++)
            {
                double t = Math.Max(0, k) / (double)height, w = r * (1.15 - 0.55 * t + 0.18 * Math.Sin((k + phase) * 1.3)) * (t > 0.86 ? 1.6 : 1);
                var block = t > 0.86 && blocks.Extra.Length > 0 ? blocks.Extra[0] : blocks.Main[GameMath.Mod(y + k, blocks.Main.Length * 2) / 2];
                Disc(b, x, y + k, z, w, block);
            }
        }

        static void Disc(Brush b, int x, int y, int z, double r, Block block, bool dig = false)
        {
            int n = (int)Math.Ceiling(r);
            for (int dx = -n; dx <= n; dx++)
                for (int dz = -n; dz <= n; dz++)
                    if (dx * dx + dz * dz <= r * r + 0.2) b.Put(x + dx, y, z + dz, block, dig);
        }

        /// <summary>A leaning shard of rock, ice or glass, often in a cluster.</summary>
        static void Spire(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            int count = Math.Max(1, (int)b.Range(f.Count));
            var block = b.Any(blocks.Main);
            for (int i = 0; i < count; i++)
            {
                double a = b.Rand.NextFloat() * Tau, off = i == 0 ? 0 : 1 + b.Rand.NextFloat() * f.Spread, h = b.Range(f.Height) * (i == 0 ? 1 : 0.6), lean = i == 0 ? 0.15 : 0.45;
                int px = (int)(x + Math.Cos(a) * off), pz = (int)(z + Math.Sin(a) * off), g = b.Ground(px, y, pz, 6);
                if (g < 0) continue;
                b.Line(px + 0.5, g - 1, pz + 0.5, px + 0.5 + Math.Cos(a) * h * lean, g + h, pz + 0.5 + Math.Sin(a) * h * lean, b.Range(f.Radius) * (i == 0 ? 1 : 0.7), 0.4, new[] { block });
            }
        }

        /// <summary>A rock island hanging in the air, flat and green on top. Blocks = rock; Extra = topsoil, soil; Height = height above ground.</summary>
        static void Island(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            var rock = b.Any(blocks.Main);
            if (rock == null) return;
            int top = Math.Min(b.Ba.MapSizeY - 30, y + (int)b.Range(f.Height));
            float r = b.Range(f.Radius);
            if (top - r * 1.6 < y + 6) top = (int)(y + 6 + r * 1.6);
            if (top > b.Ba.MapSizeY - 25) return;
            float p1 = b.Rand.NextFloat() * Tau, p2 = b.Rand.NextFloat() * Tau;
            int n = (int)Math.Ceiling(r * 1.25f);
            for (int dx = -n; dx <= n; dx++)
                for (int dz = -n; dz <= n; dz++)
                {
                    double a = Math.Atan2(dz, dx), d = Math.Sqrt(dx * dx + dz * dz) / (r * (1 + 0.14 * Math.Sin(a * 3 + p1) + 0.09 * Math.Sin(a * 5 + p2)));
                    if (d > 1) continue;
                    int up = (int)Math.Round((1 - d * d) * r * 0.16), down = (int)Math.Round(Math.Pow(1 - d, 0.8) * r * 1.35 + b.Rand.NextFloat() * 2);
                    for (int k = -down; k <= up; k++)
                    {
                        var block = blocks.Extra.Length > 1 && k == up ? blocks.Extra[0] : blocks.Extra.Length > 1 && k >= up - 2 && k >= -down + 1 ? blocks.Extra[1] : rock;
                        b.Put(x + dx, top + k, z + dz, block);
                    }
                }
            if (blocks.Trees.Length > 0 && b.Rand.NextFloat() < f.Chance)
                blocks.Trees[b.Rand.NextInt(blocks.Trees.Length)].GrowTree(b.Ba, new BlockPos(x, top + (int)Math.Round(r * 0.16), z, 0), new TreeGenParams { size = 0.7f, skipForestFloor = true }, b.Rand);
        }

        /// <summary>A round pool with a rim one block high at its own level. Blocks = rim and bed; Extra = rings around it; Liquid fills it.</summary>
        static void Pool(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            if (blocks.Main.Length == 0) return;
            float r = b.Range(f.Radius), p = b.Rand.NextFloat() * Tau;
            int n = (int)Math.Ceiling(r) + 3, low = y;
            for (int i = 0; i < 8; i++)
            {
                int g = b.Ground(x + (int)(Math.Cos(i * Tau / 8) * r), y, z + (int)(Math.Sin(i * Tau / 8) * r), 6);
                if (g < 0 || Math.Abs(g - y) > 3) return;
                low = Math.Min(low, g);
            }
            for (int dx = -n; dx <= n; dx++)
                for (int dz = -n; dz <= n; dz++)
                {
                    double d = Math.Sqrt(dx * dx + dz * dz) - r * (1 + 0.15 * Math.Sin(Math.Atan2(dz, dx) * 3 + p));
                    int px = x + dx, pz = z + dz;
                    if (d < 0)
                    {
                        int depth = d < -1.6 ? 2 : 1;
                        for (int k = low - depth - 1; k <= low - depth; k++) b.Put(px, k, pz, blocks.Main[0], true);
                        for (int k = low - depth + 1; k <= low; k++) b.Clear(px, k, pz, blocks.Liquid);
                        for (int k = low + 1; k <= y + 5; k++) if (b.At(px, k, pz).Id != 0) b.Clear(px, k, pz);
                    }
                    else if (d < 1.5) { for (int k = low - 3; k <= low; k++) b.Put(px, k, pz, blocks.Main[0], true); }
                    else if (d < 3 && blocks.Extra.Length > 0)
                    {
                        int g = b.Ground(px, y, pz, 4);
                        if (g > 0) b.Put(px, g, pz, blocks.Extra[Math.Min(blocks.Extra.Length - 1, (int)((d - 1.5) / 1.5 * blocks.Extra.Length))], true);
                    }
                }
        }

        /// <summary>A small cone with a vent block on top. Blocks = cone; Extra = the vent; Leaves = crust around it (used as ground cover); Liquid unused.</summary>
        static void Vent(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            if (blocks.Main.Length == 0 || blocks.Extra.Length == 0) return;
            float r = b.Range(f.Radius);
            int height = (int)b.Range(f.Height), n = (int)Math.Ceiling(r) + 2;
            for (int dx = -n; dx <= n; dx++)
                for (int dz = -n; dz <= n; dz++)
                {
                    double d = Math.Sqrt(dx * dx + dz * dz);
                    int g = b.Ground(x + dx, y, z + dz, 5);
                    if (g < 0) continue;
                    if (d <= r)
                    {
                        int top = y + (int)Math.Round(height * (1 - d / (r + 0.5)));
                        for (int k = g; k <= top; k++) b.Put(x + dx, k, z + dz, b.Any(blocks.Main), true);
                    }
                    else if (d <= n && blocks.Leaves.Length > 0 && b.Rand.NextFloat() < 0.6f && !b.FluidAt(x + dx, g + 1, z + dz).IsLiquid()) b.Put(x + dx, g, z + dz, b.Any(blocks.Leaves), true);
                }
            int crown = b.Ground(x, y + height, z, 4);
            if (crown > 0) b.Put(x, crown, z, blocks.Extra[0], true);
        }

        /// <summary>A crowd of upright columns of different height, like cooled basalt.</summary>
        static void Columns(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            if (blocks.Main.Length == 0) return;
            float r = b.Range(f.Radius), h = b.Range(f.Height);
            int n = (int)(r / 2);
            for (int i = -n; i <= n; i++)
                for (int j = -n; j <= n; j++)
                {
                    double d = Math.Sqrt(i * i + j * j) * 2 / r;
                    if (d > 1) continue;
                    int px = x + i * 2 + (j & 1), pz = z + j * 2, tall = (int)Math.Round(h * (1 - d * d) * (0.55 + 0.45 * b.Rand.NextFloat()));
                    for (int u = 0; u < 2; u++)
                        for (int v = 0; v < 2; v++)
                        {
                            int g = b.Ground(px + u, y, pz + v, 6);
                            if (g < 0) continue;
                            for (int k = g - 1; k <= y + tall; k++) b.Put(px + u, k, pz + v, blocks.Main[0], k <= g);
                        }
                }
        }

        static void Boulder(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            var block = b.Any(blocks.Main);
            float r = b.Range(f.Radius);
            b.Ball(x, y + r * 0.3, z, r, block, 1 + 0.4 * b.Rand.NextFloat(), false);
            if (r > 1.5f && blocks.Extra.Length > 0 && b.Rand.NextFloat() < f.Chance) b.Ball(x, y + r * 0.3, z, r * 0.5, blocks.Extra[0], 1, true);
        }

        /// <summary>A hollow dome with openings and combs inside. Blocks = wall; Extra = membrane; Leaves = floor.</summary>
        static void Nest(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            if (blocks.Main.Length == 0) return;
            float r = b.Range(f.Radius);
            int n = (int)Math.Ceiling(r);
            float door = b.Rand.NextFloat() * Tau;
            for (int dx = -n; dx <= n; dx++)
                for (int dz = -n; dz <= n; dz++)
                    for (int dy = -2; dy <= n; dy++)
                    {
                        double d = Math.Sqrt(dx * dx + dz * dz + dy * dy * 0.75) + 0.6 * Math.Sin(dx * 0.9) * Math.Sin(dz * 0.8 + dy);
                        if (d > r) continue;
                        int px = x + dx, py = y + dy, pz = z + dz;
                        double turn = Math.Abs(GameMath.AngleRadDistance(door, (float)Math.Atan2(dz, dx)));
                        if (dy > 0 && dy < 4 && turn < 1.6 / r && dx * dx + dz * dz > 4) { if (b.At(px, py, pz).Id != 0) b.Clear(px, py, pz); continue; }
                        if (d > r - 1.5)
                        {
                            bool window = blocks.Extra.Length > 0 && dy > 2 && Math.Sin(dx * 1.7 + dy) * Math.Cos(dz * 1.7 - dy) > 0.55;
                            b.Put(px, py, pz, window ? blocks.Extra[0] : blocks.Main[0], true);
                        }
                        else if (dy <= 0) b.Put(px, py, pz, blocks.Leaves.Length > 0 ? blocks.Leaves[0] : blocks.Main[0], true);
                        else if (GameMath.Mod(dx, 4) == 0 && GameMath.Mod(dz, 4) == 0 && dx * dx + dz * dz > 5) b.Put(px, py, pz, blocks.Main[0], true);
                        else if (b.At(px, py, pz).Id != 0) b.Clear(px, py, pz);
                    }
        }

        /// <summary>A round patch of other ground.</summary>
        static void Patch(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            float r = b.Range(f.Radius);
            int n = (int)Math.Ceiling(r);
            for (int dx = -n; dx <= n; dx++)
                for (int dz = -n; dz <= n; dz++)
                {
                    if (dx * dx + dz * dz > r * r * (0.6 + 0.4 * b.Rand.NextFloat())) continue;
                    int g = b.Ground(x + dx, y, z + dz, 4);
                    if (g < 0) continue;
                    if (f.On == "land" && b.FluidAt(x + dx, g + 1, z + dz).IsLiquid()) continue;
                    for (int k = 0; k < Math.Max(1, (int)f.Height[0]); k++) b.Put(x + dx, g - k, z + dz, b.Any(blocks.Main), true);
                }
        }

        /// <summary>A natural arch. Blocks = bands.</summary>
        static void Arch(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            if (blocks.Main.Length == 0) return;
            float r = b.Range(f.Radius), turn = b.Rand.NextFloat() * Tau;
            double thick = 1.2 + r * 0.12;
            for (double a = -0.25; a <= Math.PI + 0.25; a += 0.6 / r)
            {
                double side = Math.Cos(a) * r, up = Math.Sin(a) * r * 1.1;
                int n = (int)Math.Ceiling(thick);
                for (int i = -n; i <= n; i++) for (int j = -n; j <= n; j++) for (int k = -n; k <= n; k++)
                {
                    if (i * i + j * j + k * k > thick * thick) continue;
                    int py = (int)Math.Round(y + up) + k;
                    b.Put((int)Math.Round(x + Math.Cos(turn) * side) + i, py, (int)Math.Round(z + Math.Sin(turn) * side) + j, blocks.Main[GameMath.Mod(py, blocks.Main.Length * 2) / 2]);
                }
            }
        }

        /// <summary>Stalagmites: tapering pillars standing in groups.</summary>
        static void Pillar(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            int count = Math.Max(1, (int)b.Range(f.Count));
            for (int i = 0; i < count; i++)
            {
                int px = x + (int)((b.Rand.NextFloat() * 2 - 1) * f.Spread), pz = z + (int)((b.Rand.NextFloat() * 2 - 1) * f.Spread), g = b.Ground(px, y, pz, 5);
                if (g < 0) continue;
                float h = b.Range(f.Height), r = b.Range(f.Radius);
                var block = b.Any(blocks.Main);
                for (int k = -1; k <= h; k++) Disc(b, px, g + k, pz, r * (1 - k / (h + 1)) * (1 - 0.3 * k / (h + 1)), block);
            }
        }

        /// <summary>Gas lying in a hollow: a shallow dip lined with Extra and filled with Blocks.</summary>
        static void Gas(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            if (blocks.Main.Length == 0) return;
            float r = b.Range(f.Radius);
            int n = (int)Math.Ceiling(r);
            for (int dx = -n; dx <= n; dx++)
                for (int dz = -n; dz <= n; dz++)
                {
                    double d = Math.Sqrt(dx * dx + dz * dz) / r;
                    int g = b.Ground(x + dx, y, z + dz, 4), bottom = y - 1 - (d < 0.6 ? 1 : 0);
                    if (d > 1 || g < 0 || g > y + 2 || b.FluidAt(x + dx, g + 1, z + dz).Id != 0) continue;
                    for (int k = bottom + 1; k <= g; k++) b.Clear(x + dx, k, z + dz);
                    b.Put(x + dx, bottom, z + dz, blocks.Extra.Length > 0 ? blocks.Extra[0] : b.At(x + dx, bottom - 1, z + dz), true);
                    for (int k = bottom + 1; k <= y; k++) b.Put(x + dx, k, z + dz, blocks.Main[0]);
                }
        }

        /// <summary>Single corals on the sea bed, left standing in the water.</summary>
        static void Coral(Brush b, FeatureDef f, FeatureBlocks blocks, int x, int y, int z)
        {
            int count = (int)b.Range(f.Count);
            for (int i = 0; i < count; i++)
            {
                int px = x + (int)((b.Rand.NextFloat() - b.Rand.NextFloat()) * f.Spread), pz = z + (int)((b.Rand.NextFloat() - b.Rand.NextFloat()) * f.Spread), g = b.Ground(px, y, pz, 6);
                if (g < 0 || !b.At(px, g, pz).SideSolid[BlockFacing.UP.Index] || !b.FluidAt(px, g + 2, pz).IsLiquid()) continue;
                b.Put(px, g + 1, pz, b.Any(blocks.Main));
            }
        }
    }
}
