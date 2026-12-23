using System;
using RuinsOverhaul.Building;
using RuinsOverhaul.Planning;
using Vintagestory.API.Config;

namespace RuinsOverhaul.Worldgen
{
    /// <summary>What follows the ground column by column: streets, the square, the town wall, graves and the roads between towns.</summary>
    public class GroundStamp
    {
        const int Cs = GlobalConstants.ChunkSize;

        readonly Stamper to;
        readonly int x0, z0;

        public GroundStamp(Stamper to, int x0, int z0) { this.to = to; this.x0 = x0; this.z0 = z0; }

        public void Town(TownPlan plan, Palette pal)
        {
            var rand = new Hash(plan.Seed, x0, z0, 11);
            for (int x = x0; x < x0 + Cs; x++)
                for (int z = z0; z < z0 + Cs; z++)
                {
                    int dx = x - plan.X, dz = z - plan.Z;
                    double far = Math.Sqrt(dx * dx + dz * dz);
                    if (far > plan.Radius + 8) continue;
                    if (plan.LotAt(x, z) != null) continue;
                    if (plan.Walled && far > plan.Radius - 5) Wall(plan, pal, x, z, far, ref rand);
                    var part = plan.Street(x, z);
                    if (part != StreetPart.None && far <= plan.Radius + 1) Street(plan, pal, x, z, part, ref rand);
                    else if (plan.IsGrave(x, z)) Grave(plan, pal, x, z, ref rand);
                }
            if (Here(plan.X, plan.Z)) Well(plan, pal);
        }

        bool Here(int x, int z) => x >= x0 && z >= z0 && x < x0 + Cs && z < z0 + Cs;

        bool Pave(int x, int z, Piece piece)
        {
            int y = to.Ground(x, z);
            if (piece == null || to.Wet(x, y, z) || to.Wet(x, y + 1, z) || !Stamper.Natural(to.Get(x, y, z))) return false;
            to.Put(x, y, z, piece);
            var above = to.Get(x, y + 1, z);
            if (above.Id != 0 && above.Replaceable >= 5000) to.Air(x, y + 1, z);
            return true;
        }

        void Street(TownPlan plan, Palette pal, int x, int z, StreetPart part, ref Hash rand)
        {
            // Paving goes missing in patches, more of it in older towns and in the lanes.
            double left = (part == StreetPart.Lane ? 0.85 : 1.1) - plan.Age * 0.6;
            if (Hash.Smooth(plan.Seed + 12, x, 0, z, 4) * 0.7 + rand.Next() * 0.3 > left) return;
            if (!Pave(x, z, pal.Paving(ref rand)) || part != StreetPart.Square) return;
            // What is left of the market.
            if (Math.Abs(x - plan.X) < 3 && Math.Abs(z - plan.Z) < 3 || !rand.Chance(0.02)) return;
            var things = new[] { "stall1x1-crude", "table1x1-crude", "wheel-spoked", "crate/crate-large-ruined1", "pile-trash-pottery", "barrel-metal4", "commodities1", "pillory2" };
            to.Put(x, to.Ground(x, z) + 1, z, pal.Clutter(rand.Pick(things), rand.Int(0, 3)));
        }

        void Wall(TownPlan plan, Palette pal, int x, int z, double far, ref Hash rand)
        {
            double angle = Math.Atan2(z - plan.Z, x - plan.X), off = far - plan.WallRadius(angle);
            if (Math.Abs(off) > 2.2) return;
            var (u, v) = plan.ToTown(x, z);
            double street = Math.Abs(v - plan.Curve(u));
            bool main = Math.Abs(u) > plan.Radius * 0.6;
            if (main && street <= plan.MainHalf + 1) return;
            bool gate = main && street <= plan.MainHalf + 4;
            if (!gate && Math.Abs(off) > 1.1) return;
            int ground = to.Ground(x, z);
            if (to.Wet(x, ground + 1, z) || to.Wet(x, ground, z) || !Stamper.Natural(to.Get(x, ground, z))) return;

            double run = angle * plan.Radius;
            double decay = plan.Age * 0.75 + (Hash.Smooth(plan.Seed + 13, run, 0, 0, 9) - 0.45) * 1.3;
            if (plan.Cause == Cause.Earthquake) decay += 0.3 * Math.Abs(Math.Cos(angle - plan.Heading));
            if (plan.Cause == Cause.Flood) decay += Math.Cos(angle - plan.Heading) < -0.8 ? 0.8 : 0;
            double tall = (gate ? 8 : 5.5) * (1 - Math.Clamp(decay, 0, 1)) + (Hash.At(plan.Seed + 14, x, 0, z) - 0.5) * 1.4;
            for (int y = ground - 1; y <= ground + tall; y++) to.Put(x, y, z, pal.TownWall(ref rand));
            // Battlements where the wall still has its full height.
            if (decay < 0.1 && !gate && off > 0.2 && (int)Math.Floor(run) % 3 != 0) to.Put(x, ground + (int)tall + 1, z, pal.TownWall(ref rand));
        }

        void Grave(TownPlan plan, Palette pal, int x, int z, ref Hash rand)
        {
            if ((x - plan.GraveX) % 3 != 1 || (z - plan.GraveZ) % 3 != 1 || !rand.Chance(0.8)) return;
            int y = to.Ground(x, z);
            if (to.Wet(x, y + 1, z) || !to.Get(x, y, z).SideSolid[4] || to.Get(x, y + 1, z).Replaceable < 5000) return;
            to.Put(x, y + 1, z, pal.Clutter("gravestone-" + rand.Int(1, 5), 0));
        }

        /// <summary>The town well. With a cistern below, it drops into it and has a ladder.</summary>
        void Well(TownPlan plan, Palette pal)
        {
            var rand = new Hash(plan.Seed, 15);
            int ground = to.Ground(plan.X, plan.Z);
            if (to.Flooded(plan.X, plan.Z)) return;
            var cistern = plan.Rooms.Find(r => r.Kind == RoomKind.Cistern);
            int bottom = cistern != null ? cistern.Y2 + 1 : ground - 6;
            if (bottom > ground - 3) return;
            for (int y = bottom; y <= ground + 1; y++)
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                        if (dx == 0 && dz == 0) to.Air(plan.X, y, plan.Z);
                        else to.Put(plan.X + dx, y, plan.Z + dz, pal.TownWall(ref rand));
            var ladder = pal.Blocks.Dir("ladder-wood-aged-{dir}", 1);
            // Inside the cistern the ladder leans on the pillar beside it.
            for (int y = cistern != null ? plan.UnderY - 1 : bottom; y <= ground + 1; y++) to.Put(plan.X, y, plan.Z, ladder);
            for (int side = -1; side <= 1; side += 2)
                for (int y = 2; y <= 3; y++)
                    if (rand.Chance(1 - plan.Age * 0.8)) to.Put(plan.X + side, ground + y, plan.Z, pal.Blocks.Get("debarkedlog-aged-ud"));
        }

        public void Road(Road road, BlockSource blocks)
        {
            var rand = new Hash(road.Seed, x0, z0, 16);
            var paving = road.From.Style.Paving;
            for (int i = 0; i < road.Points.Length - 1; i++)
            {
                var a = road.Points[i];
                var b = road.Points[i + 1];
                if (Math.Max(a.x, b.x) < x0 - 3 || Math.Min(a.x, b.x) > x0 + Cs + 3 || Math.Max(a.z, b.z) < z0 - 3 || Math.Min(a.z, b.z) > z0 + Cs + 3) continue;
                int minX = Math.Max(x0, (int)Math.Min(a.x, b.x) - 3), maxX = Math.Min(x0 + Cs - 1, (int)Math.Max(a.x, b.x) + 3);
                int minZ = Math.Max(z0, (int)Math.Min(a.z, b.z) - 3), maxZ = Math.Min(z0 + Cs - 1, (int)Math.Max(a.z, b.z) + 3);
                for (int x = minX; x <= maxX; x++)
                    for (int z = minZ; z <= maxZ; z++)
                    {
                        if (road.DistanceSq(i, x + 0.5, z + 0.5) > 1.7 * 1.7 || InTown(road.From, x, z) || InTown(road.To, x, z)) continue;
                        // Long stretches are lost under the grass; enough shows to follow it.
                        if (Hash.Smooth(road.Seed + 17, x, 0, z, 7) * 0.75 + rand.Next() * 0.3 > 0.72 - road.Age * 0.3) continue;
                        Pave(x, z, blocks.Get(rand.Pick(paving)));
                    }
                if (i % 9 == 4) Milestone(road, i, blocks);
            }
        }

        static bool InTown(TownPlan plan, int x, int z) => (double)(x - plan.X) * (x - plan.X) + (double)(z - plan.Z) * (z - plan.Z) < plan.Radius * plan.Radius;

        void Milestone(Road road, int i, BlockSource blocks)
        {
            var (ax, az) = road.Points[i];
            double bx = road.Points[i + 1].x - ax, bz = road.Points[i + 1].z - az, l = Math.Sqrt(bx * bx + bz * bz);
            int x = (int)Math.Floor(ax - bz / l * 3.5), z = (int)Math.Floor(az + bx / l * 3.5);
            if (!Here(x, z) || InTown(road.From, x, z) || InTown(road.To, x, z)) return;
            int y = to.Ground(x, z);
            if (to.Wet(x, y + 1, z) || !Stamper.Natural(to.Get(x, y, z))) return;
            to.Put(x, y + 1, z, blocks.Get("cobblestone-{rock}"));
            if (Hash.At(road.Seed, i, 1, 0) > road.Age * 0.6) to.Put(x, y + 2, z, blocks.Get("cobblestoneslab-{rock}-down-free"));
        }
    }
}
