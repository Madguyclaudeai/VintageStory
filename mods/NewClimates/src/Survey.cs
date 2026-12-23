using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NewClimates.Regions;
using NewClimates.Terrain;
using OverhaulCore;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace NewClimates
{
    /// <summary>Checks finished land: what it is made of, how high it is, whether water stands beside a drop, and pictures from above and from the side.</summary>
    static class Survey
    {
        public static void Write(ICoreServerAPI api, ClimateWorldgen gen, string code, RegionMap.Cell cell, int cx, int cz, int r)
        {
            var ba = api.World.BlockAccessor;
            int size = (2 * r + 1) * 32, x0 = (cx - r) * 32, z0 = (cz - r) * 32, top = ba.MapSizeY - 1, sea = gen.SeaLevel;
            var surface = new Dictionary<string, int>();
            var all = new Dictionary<string, int>();
            var heights = new int[size, size];
            var colours = new int[size, size];
            int leaks = 0, min = 999, max = 0, wet = 0;
            string firstLeak = null;
            var leaky = new Dictionary<string, int>();
            var pos = new BlockPos(0);
            var capi = new Dictionary<int, int>();

            for (int i = 0; i < size; i++)
                for (int j = 0; j < size; j++)
                {
                    pos.Set(x0 + i, 0, z0 + j);
                    int y = Math.Min(top, ba.GetRainMapHeightAt(pos) + 2);
                    Block block = null;
                    bool seenTop = false, under = false;
                    for (; y > 1; y--)
                    {
                        pos.Y = y;
                        var fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                        var solid = ba.GetBlock(pos, BlockLayersAccess.Solid);
                        if (solid.Code.Domain == "newclimates") Count(all, solid.Code.ToString());
                        if (!seenTop && (solid.Id != 0 || fluid.Id != 0)) { seenTop = true; heights[i, j] = y; colours[i, j] = Colour(solid.Id != 0 ? solid : fluid, y - sea); }
                        // Water shows what stands on its bed.
                        if (under && solid.Id != 0) { under = false; colours[i, j] = Mix(colours[i, j], Colour(solid, y - sea), Math.Max(0.25f, 0.8f - 0.025f * (heights[i, j] - y))); }
                        else if (heights[i, j] == y && solid.Id == 0 && fluid.IsLiquid()) under = true;
                        if (fluid.IsLiquid() && y > 1)
                        {
                            wet++;
                            if (i > 0 && j > 0 && i < size - 1 && j < size - 1 && fluid.LiquidLevel == 7)
                                foreach (var f in BlockFacing.HORIZONTALS)
                                {
                                    var side = pos.AddCopy(f);
                                    if (ba.GetBlock(side, BlockLayersAccess.Fluid).Id == 0 && ba.GetBlock(side, BlockLayersAccess.Solid).Id == 0 && y >= sea - 1)
                                    {
                                        leaks++;
                                        Count(leaky, fluid.Code.ToString() + (gen.Regions.At(x0 + i, z0 + j).Def == null ? " outside" : ""));
                                        firstLeak ??= $"{fluid.Code} at {x0 + i - ba.MapSizeX / 2},{y},{z0 + j - ba.MapSizeZ / 2}";
                                        break;
                                    }
                                }
                        }
                        if (solid.SideSolid[BlockFacing.UP.Index] && solid.BlockMaterial != EnumBlockMaterial.Leaves && solid.BlockMaterial != EnumBlockMaterial.Wood && block == null)
                        {
                            block = solid;
                            min = Math.Min(min, y); max = Math.Max(max, y);
                        }
                        if (block != null && y < sea - 20) break;
                    }
                    if (block != null) Count(surface, block.Code.ToString());
                }
            string List(Dictionary<string, int> d, int n) => string.Join(", ", d.OrderByDescending(k => k.Value).Take(n).Select(k => k.Key + " " + k.Value));
            int entities = api.World.LoadedEntities.Values.Count(e => e.Code.Domain == "newclimates" && Math.Abs(e.Pos.X - cell.X) < r * 32 && Math.Abs(e.Pos.Z - cell.Z) < r * 32);
            api.Logger.Notification("[newclimates] TEST {0} at {1},{2}: ground {3} to {4} above sea, wet {5}, open water sides {6} {7}, own creatures {8}\n  open water: {11}\n  top: {9}\n  own blocks: {10}",
                code, (int)cell.X - ba.MapSizeX / 2, (int)cell.Z - ba.MapSizeZ / 2, min - sea, max - sea, wet, leaks, firstLeak, entities, List(surface, 9), List(all, 14), List(leaky, 6));

            // Seen from the south-east at an angle: columns drawn back to front.
            int w = size, h = size / 2 + 170;
            var px = new byte[w * h * 3];
            for (int k = 0; k < px.Length; k += 3) { px[k] = 170; px[k + 1] = 200; px[k + 2] = 225; }
            for (int j = 0; j < size; j++)
                for (int i = 0; i < size; i++)
                {
                    int bottom = 150 + j / 2 + 18;
                    int c = colours[i, j], slope = i > 0 ? heights[i, j] - heights[i - 1, j] : 0;
                    int ground = heights[i, j];
                    for (int y = Math.Max(sea - 18, ground - 60); y <= ground; y++)
                    {
                        int row = bottom - (y - sea);
                        if (row < 0 || row >= h) continue;
                        int col = c;
                        if (y < ground)
                        {
                            pos.Set(x0 + i, y, z0 + j);
                            var b = ba.GetBlock(pos, BlockLayersAccess.Solid);
                            if (b.Id == 0) { var fl = ba.GetBlock(pos, BlockLayersAccess.Fluid); if (fl.Id == 0) continue; b = fl; }
                            col = Shade(Colour(b, y - sea), 0.8f);
                        }
                        else col = Shade(c, 1 + GameMath.Clamp(slope, -3, 3) * 0.06f);
                        int at = (row * w + i) * 3;
                        px[at] = (byte)(col >> 16); px[at + 1] = (byte)(col >> 8); px[at + 2] = (byte)col;
                    }
                }
            string dir = Path.Combine(GamePaths.DataPath, "newclimates");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, code + ".png"), PngWriter.Encode(w, h, px));
        }

        static void Count(Dictionary<string, int> d, string key) { d.TryGetValue(key, out int n); d[key] = n + 1; }

        static int Mix(int a, int b, float t)
        {
            int Part(int shift) => (int)(((a >> shift) & 255) * (1 - t) + ((b >> shift) & 255) * t) << shift;
            return Part(16) | Part(8) | Part(0);
        }

        static int Shade(int c, float f)
        {
            int R = GameMath.Clamp((int)(((c >> 16) & 255) * f), 0, 255), G = GameMath.Clamp((int)(((c >> 8) & 255) * f), 0, 255), B = GameMath.Clamp((int)((c & 255) * f), 0, 255);
            return R << 16 | G << 8 | B;
        }

        /// <summary>A rough colour; own blocks name theirs in the attribute "surveyColor".</summary>
        static int Colour(Block b, int above)
        {
            string own = b.Attributes?["surveyColor"].AsString();
            if (own != null) return Convert.ToInt32(own, 16);
            string p = b.Code.Path;
            if (p.StartsWith("lava")) return 0xff6a10;
            if (p.StartsWith("boiling")) return 0x58c0d8;
            if (p.StartsWith("saltwater")) return 0x35708c;
            if (b.IsLiquid()) return 0x3f6fae;
            if (p.StartsWith("coral") || p.StartsWith("reefblock"))
                foreach (var (name, rgb) in new[] { ("blue", 0x4a6ad0), ("red", 0xd04848), ("purple", 0x9a50c0), ("yellow", 0xe0c040), ("green", 0x58b060), ("tan", 0xd8b890), ("brown", 0x906848) }) if (p.Contains(name)) return rgb;
            if (p.StartsWith("aquatic")) return 0x5a8a20;
            if (p.Contains("ice")) return 0xb8dcf0;
            if (p.StartsWith("snow")) return 0xf4f6fa;
            if (p.StartsWith("sand")) return 0xdcc890;
            if (p.StartsWith("peat")) return 0x4a3a28;
            if (p.StartsWith("rock-basalt")) return 0x3c3c42;
            if (p.StartsWith("rock-obsidian")) return 0x1c1a26;
            if (p.StartsWith("rock-scoria")) return 0x6a3a34;
            if (p.StartsWith("rock-tuff")) return 0x7a6e60;
            if (p.StartsWith("rock-limestone") || p.StartsWith("rock-chalk")) return 0xc8c4b0;
            switch (b.BlockMaterial)
            {
                case EnumBlockMaterial.Leaves: return 0x3e6b2c;
                case EnumBlockMaterial.Wood: return 0x6a5038;
                case EnumBlockMaterial.Plant: return 0x739a48;
                case EnumBlockMaterial.Soil: return p.EndsWith("none") ? 0x75583c : 0x6f8f44;
                case EnumBlockMaterial.Stone: return 0x8a8a88;
                case EnumBlockMaterial.Gravel: return 0x9a948a;
                default: return 0xa09080;
            }
        }
    }
}
