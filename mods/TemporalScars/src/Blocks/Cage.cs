using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace TemporalScars
{
    /// <summary>
    /// The shape of a closed cage around a heart: a hollow ball with six regulators at its poles, ribs along the three
    /// great circles between them, and panels in the openings.
    /// </summary>
    public static class Cage
    {
        public const int Radius = 5;

        public enum Part { Regulator, Rib, Panel }

        public static readonly List<(Vec3i Offset, Part Part)> Shell = MakeShell();

        private static List<(Vec3i, Part)> MakeShell()
        {
            var shell = new List<(Vec3i, Part)>();
            for (int x = -Radius; x <= Radius; x++)
                for (int y = -Radius; y <= Radius; y++)
                    for (int z = -Radius; z <= Radius; z++)
                    {
                        if ((int)Math.Round(Math.Sqrt(x * x + y * y + z * z)) != Radius) continue;
                        bool pole = Math.Abs(x) == Radius && y == 0 && z == 0 || Math.Abs(y) == Radius && x == 0 && z == 0 || Math.Abs(z) == Radius && x == 0 && y == 0;
                        shell.Add((new Vec3i(x, y, z), pole ? Part.Regulator : x == 0 || y == 0 || z == 0 ? Part.Rib : Part.Panel));
                    }
            return shell;
        }

        public static Part? PartOf(Block block) => block is BlockCage cage ? cage.Part : null;

        /// <summary>A panel opening can also be closed with a rib.</summary>
        private static bool Fits(Part wanted, Part? there) => there == wanted || wanted == Part.Panel && there == Part.Rib;

        /// <summary>Counts what is still missing of each part. Null when part of the cage isn't loaded.</summary>
        public static int[] CountMissing(IBlockAccessor blocks, BlockPos heart, List<BlockPos> missing = null, List<int> colors = null)
        {
            var count = new int[3];
            var pos = new BlockPos(heart.dimension);
            foreach (var (offset, part) in Shell)
            {
                pos.Set(heart.X + offset.X, heart.Y + offset.Y, heart.Z + offset.Z);
                if (blocks.GetChunkAtBlockPos(pos) == null) return null;
                if (Fits(part, PartOf(blocks.GetBlock(pos)))) continue;
                count[(int)part]++;
                missing?.Add(pos.Copy());
                colors?.Add(part == Part.Regulator ? ColorUtil.ToRgba(110, 60, 200, 255) : part == Part.Rib ? ColorUtil.ToRgba(90, 50, 110, 220) : ColorUtil.ToRgba(60, 220, 190, 90));
            }
            return count;
        }
    }
}
