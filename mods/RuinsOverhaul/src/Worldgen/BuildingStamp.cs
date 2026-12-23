using System;
using System.Linq;
using RuinsOverhaul.Building;
using RuinsOverhaul.Planning;
using Vintagestory.API.MathTools;

namespace RuinsOverhaul.Worldgen
{
    /// <summary>Puts one building on (or in) the ground, all at once, from the chunk that holds its middle.</summary>
    public static class BuildingStamp
    {
        /// <summary>Steepest ground to build on: height difference within the building.</summary>
        const int MaxSlope = 8;

        /// <returns>The space the building takes, or null when the ground doesn't allow it.</returns>
        public static Cuboidi Place(Stamper to, TownPlan plan, Lot lot, Palette pal, out bool wet)
        {
            wet = false;
            int floor;
            if (plan.Buried)
            {
                floor = plan.UnderY - 1;
            }
            else
            {
                var heights = new int[lot.SizeX * lot.SizeZ];
                for (int x = 0, i = 0; x < lot.SizeX; x++)
                    for (int z = 0; z < lot.SizeZ; z++, i++)
                    {
                        heights[i] = to.Ground(lot.X + x, lot.Z + z);
                        if ((x % 3 == 0 || z % 3 == 0) && to.Flooded(lot.X + x, lot.Z + z)) { wet = true; return null; }
                    }
                Array.Sort(heights);
                // Leave out the odd hole or boulder when judging the slope.
                int cut = heights.Length / 12, low = heights[cut], high = heights[heights.Length - 1 - cut];
                if (high - low > MaxSlope) return null;
                // Level with the street at the door; the back is dug into the slope or stands on a footing.
                var (doorX, doorZ) = lot.ToWorld(lot.Width / 2, -2);
                floor = Math.Clamp(to.Ground(doorX, doorZ), Math.Max(low, high - 6), high);
                // Old ruins have sunk into the soil that gathered around them.
                if (plan.Age > 0.65) floor--;
            }

            var v = Architect.Build(plan, lot, pal);
            if (plan.Buried)
                for (int x = 0; x < lot.SizeX; x += 2)
                    for (int z = 0; z < lot.SizeZ; z += 2)
                        if (to.Ground(lot.X + x, lot.Z + z) < floor + v.Top + 3) return null;
            Collapse.Apply(plan, lot, v, pal);

            var rand = new Hash(lot.Seed, 4);
            for (int lx = -1; lx <= v.W; lx++)
                for (int lz = -1; lz <= v.D; lz++)
                {
                    var (x, z) = lot.ToWorld(lx, lz);
                    bool inside = lx >= 0 && lz >= 0 && lx < v.W && lz < v.D;
                    int ground = plan.Buried ? int.MaxValue : to.Ground(x, z);
                    if (inside && !plan.Buried)
                    {
                        for (int y = ground; y > floor + v.Top; y--) to.Air(x, y, z);
                        // A footing down to the ground where it falls away.
                        for (int y = floor - 1; y > ground - 1 && y > floor - 8; y--) to.Put(x, y, z, pal.Foundation(ref rand));
                    }
                    for (int y = -v.Deep; y <= v.Top; y++)
                    {
                        var cell = v[lx, y, lz];
                        if (cell.Part == Part.Keep) continue;
                        if (cell.Part == Part.Air) to.Air(x, floor + y, z);
                        else to.Put(x, floor + y, z, cell.Piece, lot.Turn);
                    }
                }

            if (!plan.Buried)
            {
                Overgrow(to, plan, lot, v, floor, ref rand);
                Spill(to, plan, lot, v, pal, ref rand);
                Approach(to, plan, lot, v, floor, pal, ref rand);
            }
            if (lot.Shaft != null) ShaftStamp.Place(to, plan, lot.Shaft, floor, pal, false);
            return new Cuboidi(lot.X - 1, floor - v.Deep, lot.Z - 1, lot.X + lot.SizeX + 1, floor + v.Top, lot.Z + lot.SizeZ + 1);
        }

        /// <summary>Where the ground in front stands higher than the door, a ramp is cut down to it.</summary>
        static void Approach(Stamper to, TownPlan plan, Lot lot, Volume v, int floor, Palette pal, ref Hash rand)
        {
            for (int away = 1; away <= 8; away++)
                for (int side = -1; side <= 1; side++)
                {
                    var (x, z) = lot.ToWorld(v.W / 2 + side, -away);
                    var other = plan.LotAt(x, z, 1);
                    if (other != null && other != lot) continue;
                    int ground = to.Ground(x, z), most = floor + away - 1;
                    if (ground <= most || to.Wet(x, ground + 1, z)) continue;
                    for (int y = ground + 1; y > most; y--) to.Air(x, y, z);
                    to.Put(x, most, z, pal.Paving(ref rand));
                }
        }

        /// <summary>Where the rain gets in, floors turn to soil and grass.</summary>
        static void Overgrow(Stamper to, TownPlan plan, Lot lot, Volume v, int floor, ref Hash rand)
        {
            if (plan.Age < 0.3) return;
            var soil = to.Find("soil-low-normal");
            var bare = to.Find("soil-low-none");
            var grass = new[] { "tallgrass-short-free", "tallgrass-medium-free", "tallgrass-tall-free" }.Select(to.Find).ToArray();
            for (int lx = 1; lx < v.W - 1; lx++)
                for (int lz = 1; lz < v.D - 1; lz++)
                {
                    int y = v.Top;
                    while (y > 0 && v.Open(lx, y, lz)) y--;
                    var part = v.At(lx, y, lz);
                    if (y > 2 || part != Part.Floor && part != Part.Debris) continue;
                    if (v.Open(lx, y - 1, lz) || !rand.Chance((plan.Age - 0.2) * 1.1)) continue;
                    var (x, z) = lot.ToWorld(lx, lz);
                    bool green = plan.Style.MinRain > 0 || !plan.Style.Fits(30, 20);
                    to.Set(x, floor + y, z, (green ? soil : bare)?.Id ?? 0);
                    var tuft = rand.Pick(grass);
                    if (green && tuft != null && rand.Chance(0.5)) to.Set(x, floor + y + 1, z, tuft.Id);
                }
        }

        /// <summary>What fell outside the walls, on whatever ground is there.</summary>
        static void Spill(Stamper to, TownPlan plan, Lot lot, Volume v, Palette pal, ref Hash rand)
        {
            for (int lx = -Volume.Rim; lx < v.W + Volume.Rim; lx++)
                for (int lz = -Volume.Rim; lz < v.D + Volume.Rim; lz++)
                {
                    if (lx >= 0 && lz >= 0 && lx < v.W && lz < v.D) continue;
                    // Keep the way to the door open.
                    if (lz < 0 && Math.Abs(lx - v.W / 2) <= 1) continue;
                    var (x, z) = lot.ToWorld(lx, lz);
                    var other = plan.LotAt(x, z, 1);
                    if (other != null && other != lot) continue;
                    int c = v.Column(lx, lz), ground = to.Ground(x, z);
                    if (to.Wet(x, ground + 1, z)) continue;
                    double heap = (v.Stone[c] + v.Wood[c]) * 0.3 + (rand.Chance(0.06) ? 0.45 : 0);
                    for (int y = ground + 1; heap > 0; y++, heap--)
                    {
                        if (to.Get(x, y, z).Id != 0) break;
                        to.Put(x, y, z, Collapse.Rubble(pal, v.Wood[c] > v.Stone[c], heap, ref rand), lot.Turn);
                    }
                }
        }
    }
}
