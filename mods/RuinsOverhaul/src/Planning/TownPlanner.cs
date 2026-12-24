using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.MathTools;

namespace RuinsOverhaul.Planning
{
    /// <summary>
    /// Decides where towns stand and lays each one out. Only depends on the world seed and the position. Surface towns and
    /// buried towns each have their own grid of squares with at most one town per square.
    /// </summary>
    public class TownPlanner
    {
        public const int Cell = 768, BuriedCell = 1536;

        readonly long seed;
        readonly int mapSizeX, mapSizeZ, mapSizeY;
        readonly RuinsConfig config;
        readonly Style[] styles;
        readonly Vec2i[] starts;
        readonly Func<int, int, int, bool> blocked;
        readonly ConcurrentDictionary<(bool, int, int), TownPlan> plans = new ConcurrentDictionary<(bool, int, int), TownPlan>();
        readonly object gate = new object();

        public WorldMaps Maps { get; }

        /// <param name="starts">Where players start; towns keep their distance.</param>
        /// <param name="blocked">Whether a story location or the like claims land within a radius of x, z.</param>
        public TownPlanner(long seed, Vec3i mapSize, Vec2i[] starts, WorldMaps maps, Style[] styles, RuinsConfig config, Func<int, int, int, bool> blocked)
        {
            this.seed = seed + 660107;
            mapSizeX = mapSize.X; mapSizeY = mapSize.Y; mapSizeZ = mapSize.Z;
            this.starts = starts;
            Maps = maps;
            this.styles = styles;
            this.config = config;
            this.blocked = blocked;
        }

        /// <summary>The town of one square of the grid, or null.</summary>
        public TownPlan PlanCell(bool buried, int cx, int cz)
        {
            var key = (buried, cx, cz);
            if (plans.TryGetValue(key, out var plan)) return plan;
            lock (gate)
            {
                if (plans.TryGetValue(key, out plan)) return plan;
                plan = MakePlan(buried, cx, cz);
                if (plans.Count > 5000) plans.Clear();
                plans[key] = plan;
                return plan;
            }
        }

        /// <summary>All towns whose middle lies within a distance (along x or z) of a place.</summary>
        public IEnumerable<TownPlan> Near(int x, int z, int distance)
        {
            for (int kind = 0; kind < 2; kind++)
            {
                int cell = kind == 0 ? Cell : BuriedCell;
                for (int cx = Math.Max(0, x - distance) / cell; cx <= (x + distance) / cell; cx++)
                    for (int cz = Math.Max(0, z - distance) / cell; cz <= (z + distance) / cell; cz++)
                    {
                        var plan = PlanCell(kind == 1, cx, cz);
                        if (plan != null && Math.Abs(plan.X - x) <= distance && Math.Abs(plan.Z - z) <= distance) yield return plan;
                    }
            }
        }

        IEnumerable<TownPlan> OnSurface(int x, int z, int distance)
        {
            for (int cx = Math.Max(0, x - distance) / Cell; cx <= (x + distance) / Cell; cx++)
                for (int cz = Math.Max(0, z - distance) / Cell; cz <= (z + distance) / Cell; cz++)
                    if (PlanCell(false, cx, cz) is TownPlan plan) yield return plan;
        }

        // ---------------------------------------------------------------- where

        TownPlan MakePlan(bool buried, int cx, int cz)
        {
            int cell = buried ? BuriedCell : Cell;
            var rand = new Hash(seed, cx, cz, buried ? 1 : 0);
            if (!rand.Chance(buried ? config.BuriedTownChance : config.TownChance)) return null;

            int wanted = buried ? rand.Int(38, 52) : rand.Pick(new[] { 42, 50, 58, 66, 74, 88 });
            int margin = 100, bestX = 0, bestZ = 0;
            double best = double.MaxValue, bestHeight = 0, bestLow = 0;
            // Nothing gets buried under a town that still stands.
            var above = buried ? OnSurface(cx * cell + cell / 2, cz * cell + cell / 2, cell / 2 + 400).ToArray() : Array.Empty<TownPlan>();
            for (int i = 0; i < 24; i++)
            {
                int x = cx * cell + rand.Int(margin, cell - margin), z = cz * cell + rand.Int(margin, cell - margin);
                if (x < 300 || z < 300 || x > mapSizeX - 300 || z > mapSizeZ - 300) continue;
                if (Array.Exists(starts, s => Math.Sqrt(Sq(x - s.X) + Sq(z - s.Y)) < config.MinSpawnDistance + (buried ? 0 : wanted))) continue;
                if (blocked(x, z, wanted + 60)) continue;
                if (Array.Exists(above, t => Math.Max(Math.Abs(t.X - x), Math.Abs(t.Z - z)) < t.Reach + wanted + 20)) continue;
                double score = SiteScore(x, z, wanted, buried, out double height, out double low);
                if (score < best) { best = score; bestX = x; bestZ = z; bestHeight = height; bestLow = low; }
            }
            if (best > (buried ? 40 : 18)) return null;

            var climate = Maps.Climate(bestX, bestZ);
            var style = PickStyle(bestX, bestZ, climate.temp, climate.rain, ref rand);
            if (style == null) return null;

            var plan = new TownPlan
            {
                Seed = rand.Long(), X = bestX, Z = bestZ, Buried = buried, Radius = wanted, Style = style,
                Age = GameMath.Clamp(rand.Range(0, 1), 0.05, 1), Heading = rand.Range(0, Math.PI * 2),
                AlongX = rand.Chance(0.5), Bend = rand.Range(-6, 6), BendLength = rand.Range(16, 26), BendPhase = rand.Range(0, 6.28),
                MainHalf = wanted > 60 ? 2 : 1, SquareHalf = buried ? 7 : wanted > 60 ? 11 : 9,
                Name = TownNames.Make(ref rand)
            };
            plan.Cause = buried ? Cause.Landslide : PickCause(ref rand, climate.rain, bestHeight - Maps.SeaLevel);
            plan.Walled = !buried && wanted > 55 && rand.Chance(0.75);
            // Deep enough for a roof over it at the lowest corner of the town, too.
            // High land is cut by valleys the estimate cannot see, so the higher the town, the deeper it digs.
            double cut = Math.Max(0, bestHeight - Maps.SeaLevel - 6) * 0.6;
            plan.UnderY = Math.Max(20, (int)(Math.Min(bestHeight - (buried ? rand.Int(26, 32) : rand.Int(19, 23)), bestLow - (buried ? 20 : 12)) - cut));

            LayOut(plan, ref rand);
            if (buried) DigBuried(plan, ref rand); else DigBelow(plan, ref rand);

            plan.Reach = plan.Radius + 16;
            foreach (var room in plan.Rooms)
                plan.Reach = Math.Max(plan.Reach, Math.Max(Math.Max(Math.Abs(room.X1 - plan.X), Math.Abs(room.X2 - plan.X)), Math.Max(Math.Abs(room.Z1 - plan.Z), Math.Abs(room.Z2 - plan.Z))) + 2);
            return plan;
        }

        static double Sq(double a) => a * a;

        /// <summary>Lower is better: level, dry, calm land.</summary>
        double SiteScore(int x, int z, int radius, bool buried, out double height, out double low)
        {
            height = low = 0;
            double min = double.MaxValue, max = double.MinValue, sum = 0, rough = 0, wet = 0;
            const int n = 17;
            for (int i = 0; i < n; i++)
            {
                // The middle, a ring halfway out and a ring at the edge.
                double a = i * Math.PI / 4, r = i == 16 ? 0 : i < 8 ? radius : radius / 2.0;
                double px = x + Math.Cos(a) * r, pz = z + Math.Sin(a) * r;
                if (Maps.IsOcean(px, pz)) return double.MaxValue;
                var (h, swing) = Maps.Ground(px, pz);
                min = Math.Min(min, h); max = Math.Max(max, h);
                sum += h; rough += swing;
                // Ground that dips to sea level here and there is marsh: no building would stand on it.
                wet += Math.Max(0, 3 + swing * 0.5 - (h - Maps.SeaLevel));
            }
            height = sum / n;
            low = min;
            double above = height - Maps.SeaLevel;
            double score = (max - min) + rough / n * 0.8;
            if (!buried) score += wet / n * 6 + Math.Max(0, above - 35) * 0.5;
            else score += Math.Max(0, 4 - above) * 3;
            return score;
        }

        Style PickStyle(int x, int z, float temp, int rain, ref Hash rand)
        {
            var fit = styles.Where(s => s.Fits(temp, rain)).ToArray();
            if (fit.Length == 0) return null;
            // Neighbouring towns were mostly built by the same people: the choice changes slowly over the land.
            double pick = rand.Chance(0.15) ? rand.Next() : new Hash(seed + 5, (int)Math.Floor(x / 3000.0 + 0.5), (int)Math.Floor(z / 3000.0 + 0.5)).Next();
            pick *= fit.Sum(s => s.Weight);
            foreach (var s in fit) if ((pick -= s.Weight) <= 0) return s;
            return fit[fit.Length - 1];
        }

        static Cause PickCause(ref Hash rand, int rain, double aboveSea)
        {
            double roll = rand.Next();
            if (roll < 0.28) return Cause.Fire;
            if (roll < 0.52) return Cause.Earthquake;
            if (roll < 0.70) return rain > 90 && aboveSea < 25 ? Cause.Flood : Cause.Abandoned;
            if (roll < 0.86) return Cause.Rust;
            return Cause.Abandoned;
        }

        // ---------------------------------------------------------------- streets and plots

        static (int w, int d) Size(BuildingKind kind, ref Hash rand) => kind switch
        {
            BuildingKind.Cottage => (rand.Int(6, 8), rand.Int(6, 7)),
            BuildingKind.House => (rand.Int(8, 10), rand.Int(7, 9)),
            BuildingKind.Farmhouse => (rand.Int(11, 14), rand.Int(7, 8)),
            BuildingKind.Workshop => (rand.Int(8, 10), rand.Int(7, 8)),
            BuildingKind.Smithy => (rand.Int(9, 10), rand.Int(8, 9)),
            BuildingKind.Granary => (rand.Int(7, 8), rand.Int(8, 10)),
            BuildingKind.Tavern => (rand.Int(11, 13), rand.Int(9, 10)),
            BuildingKind.Hall => (rand.Int(14, 16), rand.Int(11, 12)),
            BuildingKind.Temple => (11, rand.Int(18, 20)),
            _ => (8, 8)
        };

        void LayOut(TownPlan plan, ref Hash rand)
        {
            int r = plan.Radius;
            // Side lanes on both sides of the square, wide enough apart for two rows of houses back to back.
            for (int side = -1; side <= 1; side += 2)
                for (int u = side * (plan.SquareHalf + rand.Int(14, 18)); Math.Abs(u) < r - 14; u += side * rand.Int(26, 32))
                {
                    int reach = (int)Math.Sqrt(Math.Max(0, Sq(r - 6) - Sq(u))), c = (int)Math.Round(plan.Curve(u));
                    int from = rand.Chance(0.85) ? -reach : c, to = rand.Chance(0.85) || from == c ? reach : c;
                    if (to - from > 14) plan.Lanes.Add((u, from, to));
                }

            // The great buildings face the square.
            int front = plan.SquareHalf + 2;
            int templeSide = rand.Chance(0.5) ? 1 : -1;
            Place(plan, BuildingKind.Temple, 0, templeSide * front, templeSide, true, ref rand);
            var temple = plan.Lots.Find(l => l.Kind == BuildingKind.Temple);
            if (temple != null && !plan.Buried)
            {
                var a = temple.ToWorld(0, temple.Depth + 1);
                var b = temple.ToWorld(temple.Width - 1, temple.Depth + 9);
                plan.GraveX = Math.Min(a.x, b.x); plan.GraveSizeX = Math.Abs(a.x - b.x) + 1;
                plan.GraveZ = Math.Min(a.z, b.z); plan.GraveSizeZ = Math.Abs(a.z - b.z) + 1;
            }
            Place(plan, BuildingKind.Hall, 0, -templeSide * front, -templeSide, true, ref rand);

            var needed = new Queue<BuildingKind>(new[] { BuildingKind.Tavern, BuildingKind.Smithy, BuildingKind.Granary, BuildingKind.Workshop });
            // Along the main street, from the square outward.
            for (int end = -1; end <= 1; end += 2)
                for (int side = -1; side <= 1; side += 2)
                {
                    int u = end * (plan.SquareHalf + 2);
                    while (Math.Abs(u) < r - 10)
                    {
                        var kind = needed.Count > 0 && rand.Chance(0.45) ? needed.Dequeue() : PickHouse(Math.Abs(u) / (double)r, ref rand);
                        int w = Size(kind, ref rand).w;
                        int mid = u + end * (w / 2 + 1), v = side > 0 ? int.MinValue : int.MaxValue;
                        for (int k = mid - w / 2 - 1; k <= mid + w / 2 + 1; k++)
                        {
                            int c = (int)Math.Round(plan.Curve(k)) + side * (plan.MainHalf + 2);
                            v = side > 0 ? Math.Max(v, c) : Math.Min(v, c);
                        }
                        bool placed = Place(plan, kind, mid, v, side, true, ref rand);
                        u += end * (placed ? w + rand.Int(2, 4) : 3);
                    }
                }
            // Along the lanes.
            foreach (var lane in plan.Lanes)
                for (int end = -1; end <= 1; end += 2)
                    for (int side = -1; side <= 1; side += 2)
                    {
                        int start = (int)Math.Round(plan.Curve(lane.u)), v = start + end * (plan.MainHalf + 4), limit = end > 0 ? lane.to : lane.from;
                        while (end > 0 ? v < limit - 6 : v > limit + 6)
                        {
                            double outward = Math.Sqrt(Sq(lane.u) + Sq(v)) / r;
                            var kind = needed.Count > 0 && rand.Chance(0.3) ? needed.Dequeue() : PickHouse(outward, ref rand);
                            int w = Size(kind, ref rand).w;
                            bool placed = Place(plan, kind, v + end * (w / 2 + 1), lane.u + side * 3, side, false, ref rand);
                            v += end * (placed ? w + rand.Int(2, 4) : 3);
                        }
                    }

            if (!plan.Buried && rand.Chance(config.MineChance))
            {
                // The pit head stands just inside the edge, at the end of a street.
                for (int i = 0; i < 24; i++)
                {
                    double a = rand.Range(0, Math.PI * 2);
                    int u = (int)(Math.Cos(a) * (r - 10)), v = (int)(Math.Sin(a) * (r - 10));
                    if (Place(plan, BuildingKind.Minehead, u, v, rand.Chance(0.5) ? 1 : -1, rand.Chance(0.5), ref rand)) break;
                }
            }

            // How hard each building was hit.
            double windU = Math.Cos(plan.Heading), windV = Math.Sin(plan.Heading);
            foreach (var lot in plan.Lots)
            {
                double along = ((lot.CenterX - plan.X) * windU + (lot.CenterZ - plan.Z) * windV) / r;
                double hit = plan.Cause switch
                {
                    Cause.Fire => 0.75 + 0.45 * along,             // the wind carried it this way
                    Cause.Earthquake => 0.9 - 0.7 * Math.Abs(along - 0.2),   // worst along the fault
                    Cause.Flood => 0.65 - 0.4 * along,             // the side the water came from
                    Cause.Rust => 0.95 - 0.8 * Math.Sqrt(Sq(lot.CenterX - plan.X) + Sq(lot.CenterZ - plan.Z)) / r,
                    Cause.Landslide => 0.12,
                    _ => 0.3
                };
                lot.Damage = GameMath.Clamp(hit + new Hash(lot.Seed, 1).Range(-0.22, 0.22), 0.05, 1);
            }
        }

        static BuildingKind PickHouse(double outward, ref Hash rand)
        {
            double roll = rand.Next();
            if (outward > 0.6) return roll < 0.35 ? BuildingKind.Farmhouse : roll < 0.8 ? BuildingKind.Cottage : roll < 0.9 ? BuildingKind.Granary : BuildingKind.House;
            return roll < 0.5 ? BuildingKind.House : roll < 0.8 ? BuildingKind.Cottage : BuildingKind.Workshop;
        }

        /// <param name="alongMain">The building stands along the main street direction (its width runs along u), else along a lane.</param>
        /// <param name="mid">Middle of the front, along the street.</param>
        /// <param name="front">Line of the front, across the street.</param>
        /// <param name="side">1 when the building lies on the higher side of the street.</param>
        bool Place(TownPlan plan, BuildingKind kind, int mid, int front, int side, bool alongMain, ref Hash rand)
        {
            var (w, d) = Size(kind, ref rand);
            int a1 = mid - w / 2, b1 = side > 0 ? front : front - d + 1;
            var corner = alongMain ? plan.ToWorld(a1, b1) : plan.ToWorld(b1, a1);
            bool widthOnX = alongMain == plan.AlongX;
            var lot = new Lot { Kind = kind, X = corner.x, Z = corner.z, SizeX = widthOnX ? w : d, SizeZ = widthOnX ? d : w, Seed = rand.Long() };
            // Front to the north is no turn, west one, south two, east three.
            lot.Turn = widthOnX ? (side > 0 ? 0 : 2) : (side > 0 ? 1 : 3);

            for (int cx = 0; cx < 2; cx++)
                for (int cz = 0; cz < 2; cz++)
                    if (Math.Sqrt(Sq(lot.X + cx * lot.SizeX - plan.X) + Sq(lot.Z + cz * lot.SizeZ - plan.Z)) > plan.Radius - (plan.Walled ? 5 : 0)) return false;
            foreach (var other in plan.Lots)
                if (other.Overlaps(lot.X, lot.Z, lot.X + lot.SizeX, lot.Z + lot.SizeZ, 2)) return false;
            for (int x = lot.X - 1; x <= lot.X + lot.SizeX; x++)
                for (int z = lot.Z - 1; z <= lot.Z + lot.SizeZ; z++)
                    if (plan.Street(x, z) != StreetPart.None || plan.IsGrave(x, z)) return false;
            plan.Lots.Add(lot);
            return true;
        }

        // ---------------------------------------------------------------- below ground

        /// <summary>Side of a building's back wall: the front is at Turn, counter-clockwise from north.</summary>
        static int BackSide(Lot lot) => lot.Turn switch { 0 => 2, 1 => 1, 2 => 0, _ => 3 };
        static readonly int[] DirX = { 0, 1, 0, -1 }, DirZ = { -1, 0, 1, 0 };

        void DigBelow(TownPlan plan, ref Hash rand)
        {
            int y = plan.UnderY;
            var temple = plan.Lots.Find(l => l.Kind == BuildingKind.Temple);
            var hall = plan.Lots.Find(l => l.Kind == BuildingKind.Hall);
            bool cistern = rand.Chance(0.8);
            int half = plan.SquareHalf > 9 ? 7 : 5;
            if (cistern) plan.Rooms.Add(new Room(RoomKind.Cistern, plan.X - half, y - 3, plan.Z - half, plan.X + half, y + 3, plan.Z + half));

            if (temple != null)
            {
                int back = BackSide(temple);
                var (sx, sz) = temple.ToWorld(temple.Width / 2, temple.Depth - 5);
                temple.Shaft = AddShaft(plan, sx, sz, y, back);
                // The crypt lies behind the foot of the stairs.
                int dx = DirX[back], dz = DirZ[back], len = rand.Int(12, 17);
                plan.Rooms.Add(new Room(RoomKind.Tunnel, sx + dx * 2, y, sz + dz * 2, sx + dx * 3, y + 2, sz + dz * 3));
                plan.Rooms.Add(new Room(RoomKind.Crypt, sx + dx * 4 - dz * 4, y, sz + dz * 4 - dx * 4, sx + dx * (4 + len) + dz * 4, y + 3, sz + dz * (4 + len) + dx * 4));
                if (cistern)
                {
                    // Out of the side of the crypt and round to the cistern.
                    int side = rand.Chance(0.5) ? 1 : -1;
                    Tunnel(plan, sx + dx * 8 + dz * side * 5, sz + dz * 8 + dx * side * 5, sx + dx * 8 + dz * side * 10, sz + dz * 8 + dx * side * 10);
                    Tunnel(plan, sx + dx * 8 + dz * side * 10, sz + dz * 8 + dx * side * 10, plan.X + dz * side * 10, plan.Z + dx * side * 10);
                    Tunnel(plan, plan.X + dz * side * 10, plan.Z + dx * side * 10, plan.X, plan.Z, half);
                }
            }
            if (hall != null)
            {
                int back = BackSide(hall);
                var (sx, sz) = hall.ToWorld(hall.Width - 5, hall.Depth - 5);
                hall.Shaft = AddShaft(plan, sx, sz, y, back);
                int dx = DirX[back], dz = DirZ[back];
                plan.Rooms.Add(new Room(RoomKind.Tunnel, sx + dx * 2, y, sz + dz * 2, sx + dx * 4, y + 2, sz + dz * 4));
                plan.Rooms.Add(new Room(RoomKind.Vault, sx + dx * 5 - dz * 3, y, sz + dz * 5 - dx * 3, sx + dx * 11 + dz * 3, y + 3, sz + dz * 11 + dx * 3));
                if (rand.Chance(0.55))
                {
                    // A way out for bad days: from the vault to a tower outside the town.
                    int len = plan.Radius + rand.Int(10, 24);
                    var (ex, ez) = (dx != 0 ? plan.X + dx * len : sx, dz != 0 ? plan.Z + dz * len : sz);
                    Tunnel(plan, sx + dx * 12, sz + dz * 12, ex, ez);
                    var tower = AddShaft(plan, ex + dx * 3, ez + dz * 3, y, (back + 2) % 4);
                    tower.Tower = true;
                    plan.Rooms.Add(new Room(RoomKind.Tunnel, ex + dx, y, ez + dz, ex + dx, y + 2, ez + dz));
                }
            }

            var pit = plan.Lots.Find(l => l.Kind == BuildingKind.Minehead);
            if (pit != null) DigMine(plan, pit, ref rand);
        }

        static Shaft AddShaft(TownPlan plan, int x, int z, int bottom, int door)
        {
            var shaft = new Shaft { X = x, Z = z, Bottom = bottom, Door = door };
            plan.Shafts.Add(shaft);
            return shaft;
        }

        /// <summary>A straight passage, 3 wide and 3 high. <paramref name="stopShort"/> ends it that far before its end.</summary>
        static void Tunnel(TownPlan plan, int x1, int z1, int x2, int z2, int stopShort = 0)
        {
            int dx = Math.Sign(x2 - x1), dz = Math.Sign(z2 - z1);
            x2 -= dx * stopShort; z2 -= dz * stopShort;
            int wx = dz != 0 ? 1 : 0, wz = dx != 0 ? 1 : 0;
            plan.Rooms.Add(new Room(RoomKind.Tunnel, Math.Min(x1, x2) - Math.Max(wx, wz == 1 ? 1 : 0), plan.UnderY, Math.Min(z1, z2) - Math.Max(wz, wx == 1 ? 1 : 0),
                Math.Max(x1, x2) + Math.Max(wx, wz == 1 ? 1 : 0), plan.UnderY + 2, Math.Max(z1, z2) + Math.Max(wz, wx == 1 ? 1 : 0)));
        }

        void DigMine(TownPlan plan, Lot pit, ref Hash rand)
        {
            int y = Math.Max(10, plan.UnderY - rand.Int(8, 34));
            var (sx, sz) = pit.ToWorld(pit.Width / 2, pit.Depth / 2);
            // Away from the town.
            int ax = sx - plan.X, az = sz - plan.Z;
            int dir = Math.Abs(ax) > Math.Abs(az) ? (ax > 0 ? 1 : 3) : (az > 0 ? 2 : 0);
            pit.Shaft = AddShaft(plan, sx, sz, y, dir);
            plan.Mine = new List<Vec3i>();
            int x = sx + DirX[dir] * 2, z = sz + DirZ[dir] * 2, total = 0, length = rand.Int(90, 150);
            plan.Mine.Add(new Vec3i(x, y, z));
            int heading = dir;
            while (total < length)
            {
                int step = rand.Int(14, 30);
                x += DirX[heading] * step; z += DirZ[heading] * step;
                total += step;
                plan.Mine.Add(new Vec3i(x, y, z));
                // Turns, but never back toward the town.
                heading = heading == dir ? (rand.Chance(0.6) ? (dir + (rand.Chance(0.5) ? 1 : 3)) % 4 : dir) : dir;
            }
            for (int i = 1; i < plan.Mine.Count; i++)
            {
                Vec3i a = plan.Mine[i - 1], b = plan.Mine[i];
                int wx = a.X == b.X ? 1 : 0, wz = 1 - wx, endX = Math.Sign(b.X - a.X), endZ = Math.Sign(b.Z - a.Z);
                plan.Rooms.Add(new Room(RoomKind.Gallery, a.X - wx, y, a.Z - wz, b.X + wx + endX, y + 2, b.Z + wz + endZ));
            }
        }

        /// <summary>The streets of a buried town are passages through what slid over it, and broken towers lead down.</summary>
        void DigBuried(TownPlan plan, ref Hash rand)
        {
            int y = plan.UnderY, r = plan.Radius;
            var square = new Room(RoomKind.Street, plan.X - plan.SquareHalf, y, plan.Z - plan.SquareHalf, plan.X + plan.SquareHalf, y + 5, plan.Z + plan.SquareHalf);
            plan.Rooms.Add(square);
            // The main street in short straight pieces along its curve.
            for (int u = -r; u < r; u += 4)
            {
                int c1 = (int)Math.Round(plan.Curve(u)), c2 = (int)Math.Round(plan.Curve(u + 4));
                var a = plan.ToWorld(u, Math.Min(c1, c2) - plan.MainHalf);
                var b = plan.ToWorld(u + 4, Math.Max(c1, c2) + plan.MainHalf);
                plan.Rooms.Add(new Room(RoomKind.Street, a.x, y, a.z, b.x, y + 3, b.z));
            }
            foreach (var lane in plan.Lanes)
            {
                var a = plan.ToWorld(lane.u - 1, lane.from);
                var b = plan.ToWorld(lane.u + 1, lane.to);
                plan.Rooms.Add(new Room(RoomKind.Street, a.x, y, a.z, b.x, y + 2, b.z));
            }
            // The gap between street and front doors.
            foreach (var lot in plan.Lots)
            {
                var a = lot.ToWorld(lot.Width / 2 - 1, -1);
                var b = lot.ToWorld(lot.Width / 2 + 1, -4);
                plan.Rooms.Add(new Room(RoomKind.Street, a.x, y, a.z, b.x, y + 2, b.z));
            }
            for (int end = -1; end <= 1; end += 2)
            {
                if (end == 1 && rand.Chance(0.4)) continue;
                var (x, z) = plan.ToWorld(end * (r + 3), (int)Math.Round(plan.Curve(end * r)));
                int door = plan.AlongX ? (end > 0 ? 3 : 1) : (end > 0 ? 0 : 2);
                AddShaft(plan, x, z, y, door).Tower = true;
                plan.Rooms.Add(new Room(RoomKind.Street, x + DirX[door] * 2, y, z + DirZ[door] * 2, x + DirX[door] * 4, y + 2, z + DirZ[door] * 4));
            }
        }
    }
}
