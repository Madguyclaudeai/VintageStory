using System;
using RuinsOverhaul.Building;
using RuinsOverhaul.Planning;

namespace RuinsOverhaul.Worldgen
{
    /// <summary>
    /// A winding stair in a 3 by 3 shaft: steps on the four sides, landings in the corners, one block up per quarter turn.
    /// It is always built whole, so there is a way down and back up.
    /// </summary>
    public static class ShaftStamp
    {
        // Clockwise from the north side, seen from above.
        static readonly int[] RingX = { 0, 1, 1, 1, 0, -1, -1, -1 }, RingZ = { -1, -1, 0, 1, 1, 1, 0, -1 };
        // The side a step rises toward when walked clockwise, in the counter-clockwise numbering of pieces: 0 north, 1 west, 2 south, 3 east.
        static readonly int[] Rise = { 3, 3, 2, 2, 1, 1, 0, 0 };

        /// <param name="floor">Height of the floor block it comes out through.</param>
        /// <param name="tower">Stands by itself, with walls of its own above ground.</param>
        public static bool Place(Stamper to, TownPlan plan, Shaft shaft, int floor, Palette pal, bool tower)
        {
            int bottom = shaft.Bottom, climb = floor + 1 - bottom;
            if (climb < 6) return false;
            var rand = new Hash(plan.Seed, shaft.X, shaft.Z, 9);
            int top = tower ? floor + 5 + rand.Int(0, 3) : floor + 2;

            for (int y = bottom - 1; y <= top + 2; y++)
                for (int dx = -2; dx <= 2; dx++)
                    for (int dz = -2; dz <= 2; dz++)
                    {
                        int x = shaft.X + dx, z = shaft.Z + dz;
                        if (Math.Abs(dx) == 2 || Math.Abs(dz) == 2)
                        {
                            if (y > floor && !tower || y == floor && !tower) continue;
                            if (y <= floor && (plan.OpenBelow(x, y, z) || plan.Buried && plan.LotAt(x, z) != null)) continue;
                            // Above ground the tower ends in a ragged edge.
                            if (y > floor && Hash.Smooth(plan.Seed, x, 0, z, 2.5) * 6 + floor + 1 < y) continue;
                            to.Put(x, y, z, pal.TownWall(ref rand));
                        }
                        else if (y == bottom - 1) to.Put(x, y, z, pal.Paving(ref rand));
                        else if (dx == 0 && dz == 0 && y <= floor) to.Put(x, y, z, pal.TownWall(ref rand));
                        else if (y <= top) to.Air(x, y, z);
                    }

            int start = shaft.Door * 2;   // ring place right behind the doorway: level ground
            for (int level = 1; level <= climb; level++)
            {
                int step = (start + level * 2) % 8, corner = (step + 1) % 8, y = bottom + level - 1;
                to.Put(shaft.X + RingX[step], y, shaft.Z + RingZ[step], pal.Stair(Rise[step]));
                to.Put(shaft.X + RingX[corner], y, shaft.Z + RingZ[corner], pal.TownWall(ref rand));
                if (level < climb) continue;
                // One more level place, with the way out beside it.
                int last = (step + 2) % 8;
                to.Put(shaft.X + RingX[last], y, shaft.Z + RingZ[last], pal.TownWall(ref rand));
                if (tower)
                    // Out through the wall.
                    for (int far = 2; far <= 3; far++)
                        for (int h = 1; h <= 3; h++) to.Air(shaft.X + RingX[last] * far, floor + h, shaft.Z + RingZ[last] * far);
            }
            return true;
        }

        /// <summary>
        /// Floor height for a tower that stands by itself. The way out moves a quarter round with every block, so on a slope the
        /// tower ends where it meets the ground outside.
        /// </summary>
        public static int TowerFloor(Stamper to, Shaft shaft)
        {
            int ground = to.AboveWater(shaft.X, shaft.Z);
            for (int away = 0; away <= 14; away++)
                for (int sign = 1; sign >= -1; sign -= 2)
                {
                    if (away > 3 && sign < 0) continue;
                    int floor = ground + away * sign, last = (shaft.Door * 2 + (floor + 1 - shaft.Bottom) * 2 + 2) % 8;
                    if (Math.Abs(to.AboveWater(shaft.X + RingX[last] * 3, shaft.Z + RingZ[last] * 3) - floor) <= 1) return floor;
                }
            return ground;
        }
    }
}
