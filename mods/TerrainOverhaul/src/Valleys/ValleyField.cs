using System;
using System.Collections.Generic;
using OverhaulCore.Routing;
using TerrainOverhaul.Water;
using Vintagestory.API.MathTools;

namespace TerrainOverhaul.Valleys
{
    /// <summary>
    /// Valleys as a field: for any column, how its height changes. Built from the planned river network only, so it is the
    /// same whichever chunk asks. Centre lines follow the exact curves River Currents digs its rivers along.
    /// </summary>
    public class ValleyField
    {
        const int Region = 512;
        const int PiecesPerCurve = 8;
        /// <summary>Canyons without water may cut this much deeper than ones with a river.</summary>
        const float DryCanyonExtra = 16;
        /// <summary>How far a curve can lie from the node that owns it, plus the widest valley.</summary>
        const int Reach = 180 + (int)(ValleyShape.MaxHalfWidth * FadeEnd);

        public struct Segment
        {
            public float Ax, Az, Bx, Bz, FloorA, FloorB, WidthA, WidthB, FlatA, FlatB, RiverA, RiverB;
            public ValleyMix MixA, MixB;
            public bool Dry;
            public float MaxWidth => Math.Max(WidthA, WidthB);
        }

        class NodeShape
        {
            public float Relief;
            public ValleyMix Mix;
        }

        /// <summary>What a valley does at one column.</summary>
        public struct Hit
        {
            public bool Any;
            public float Floor, U;
            /// <summary>Position on the flat floor: 0 at the river, 1 at its edge and beyond.</summary>
            public float Across;
            /// <summary>Blocks the floor has climbed since the river bank.</summary>
            public float Rise;
            public ValleyMix Mix;
        }

        readonly RiverPlanner planner;
        readonly IRoutingTerrain terrain;
        readonly ValleyClimate climate;
        readonly Hydrology hydro;
        readonly TerrainOverhaulConfig config;
        readonly bool stepped;
        readonly NormalizedSimplexNoise edgeNoise, floorNoise;
        readonly SimplexNoise wobbleNoise;
        readonly Land.LandNoise spurs;
        readonly Dictionary<long, NodeShape> shapes = new Dictionary<long, NodeShape>(PlaceKeys.Comparer);
        readonly Dictionary<long, List<Segment>> regions = new Dictionary<long, List<Segment>>(PlaceKeys.Comparer);
        readonly object sync = new object();

        /// <param name="stepped">
        /// True when River Currents fills the valleys: its water drops in steps between planner nodes, so the floor steps
        /// with it. Without water the floor slopes evenly instead.
        /// </param>
        /// <param name="hydro">Which low ground is dry; null when the game floods all of it.</param>
        public ValleyField(RiverPlanner planner, IRoutingTerrain terrain, ValleyClimate climate, Hydrology hydro, TerrainOverhaulConfig config, long seed, bool stepped)
        {
            this.hydro = hydro;
            this.planner = planner;
            this.terrain = terrain;
            this.climate = climate;
            this.config = config;
            this.stepped = stepped;
            edgeNoise = NormalizedSimplexNoise.FromDefaultOctaves(3, 1 / 70.0, 0.55, seed + 51201);
            floorNoise = NormalizedSimplexNoise.FromDefaultOctaves(3, 1 / 45.0, 0.5, seed + 51205);
            spurs = new Land.LandNoise(seed, 321);
            wobbleNoise = new SimplexNoise(new[] { 0.7, 0.3 }, new[] { 1 / 22.0, 1 / 9.0 }, seed + 51202);
        }

        /// <summary>
        /// Valley floor at a node: one above the water, like the river's own bank. Far from any water, dry channels aren't
        /// held up by the water they lead to and cut down to their full depth, below sea level if need be.
        /// </summary>
        float Floor(RiverPlanner.NodeInfo n)
        {
            if (n.Sea) return terrain.SeaLevel;
            float floor = planner.WaterY(n) + 1;
            float inland = hydro?.Inland(n.X, n.Z) ?? 0;
            if (inland <= 0) return floor;
            float full = n.Height + 1 - RiverPlanner.BelowGround - climate.ExtraDepth(n) - DryCanyonExtra * climate.Canyon(n.X, n.Z);
            full = Math.Max(hydro.LowestDry, full);
            return full < floor ? floor + (full - floor) * inland : floor;
        }

        NodeShape ShapeOf(RiverPlanner.NodeInfo n)
        {
            long key = RiverPlanner.Key(n.I, n.J);
            if (shapes.TryGetValue(key, out var s)) return s;

            // The land the river cuts through: the average of the nodes around it, so one peak or hole doesn't decide.
            float sum = 0;
            for (int di = -1; di <= 1; di++)
                for (int dj = -1; dj <= 1; dj++)
                    sum += Math.Max(terrain.SeaLevel, planner.Node(n.I + di, n.J + dj).Height);
            float mean = sum / 9;
            float relief = Math.Max(0, mean - Floor(n));

            float canyon = climate.Canyon(n.X, n.Z);
            float mountain = ValleyClimate.Smooth(9, 28, relief);
            float cold = climate.Cold(n.X, n.Z, mean);
            s = new NodeShape
            {
                Relief = relief,
                Mix = new ValleyMix
                {
                    Canyon = canyon,
                    Lowland = (1 - canyon) * (1 - mountain),
                    U = (1 - canyon) * mountain * cold,
                    V = (1 - canyon) * mountain * (1 - cold)
                }
            };
            if (shapes.Count > 100000) shapes.Clear();
            shapes[key] = s;
            return s;
        }

        List<Segment> RegionSegments(int rx, int rz)
        {
            long key = RiverPlanner.Key(rx, rz);
            if (regions.TryGetValue(key, out var list)) return list;
            list = new List<Segment>();

            int g = RiverPlanner.Grid, per = Region / g;
            int i0 = rx * per, j0 = rz * per;
            var plan = planner.PlanFor(i0, j0, i0 + per - 1, j0 + per - 1, config.DryValleys);
            foreach (var e in plan.Edges)
            {
                // Each piece belongs to the region of its upstream node, so no piece is used twice.
                if (e.From.I < i0 || e.From.I >= i0 + per || e.From.J < j0 || e.From.J >= j0 + per) continue;
                AddEdge(list, plan, e);
            }
            if (regions.Count > 512) regions.Clear();
            regions[key] = list;
            return list;
        }

        static float RiverWidth(RiverPlanner.Edge e) => Math.Max(3, e.Width);

        void AddEdge(List<Segment> list, RiverPlanner.RegionPlan plan, RiverPlanner.Edge e)
        {
            var u = e.From;
            var n = e.To;
            var su = ShapeOf(u);
            var sn = ShapeOf(n);
            float fu = Floor(u), fn = Floor(n);
            float w = RiverWidth(e);
            bool dry = e.Discharge == 0;
            bool steps = stepped && !dry;
            float mx = (u.X + n.X) / 2f, mz = (u.Z + n.Z) / 2f;
            var midMix = ValleyMix.Lerp(su.Mix, sn.Mix, 0.5f);
            float midRelief = (su.Relief + sn.Relief) / 2;
            float midFloor = (fu + fn) / 2;

            // The planner's Into and OutOf lists include dry channels in dry plans; a wet river still starts at its spring.
            bool head = !plan.Into.TryGetValue(RiverPlanner.Key(u.I, u.J), out var into) || (!dry && !into.Exists(x => x.Discharge > 0));
            if (head)
            {
                list.Add(Make(u.X, u.Z, mx, mz, fu, steps ? fu : midFloor, 3, w, su.Mix, midMix, su.Relief, midRelief, dry, true));
            }

            if (n.Sea || !plan.OutOf.TryGetValue(RiverPlanner.Key(n.I, n.J), out var next))
            {
                list.Add(Make(mx, mz, n.X, n.Z, steps ? fn : midFloor, fn, w, w, midMix, sn.Mix, midRelief, sn.Relief, dry));
                return;
            }

            var m = next.To;
            var sm = ShapeOf(m);
            float wOut = RiverWidth(next);
            float ox = (n.X + m.X) / 2f, oz = (n.Z + m.Z) / 2f;
            var outMix = ValleyMix.Lerp(sn.Mix, sm.Mix, 0.5f);
            float outRelief = (sn.Relief + sm.Relief) / 2;
            float outFloor = steps ? fn : (fn + Floor(m)) / 2;
            float inFloor = steps ? fn : midFloor;

            float px = mx, pz = mz;
            for (int k = 1; k <= PiecesPerCurve; k++)
            {
                float t0 = (k - 1) / (float)PiecesPerCurve, t = k / (float)PiecesPerCurve, v = 1 - t;
                float x = v * v * mx + 2 * v * t * n.X + t * t * ox;
                float z = v * v * mz + 2 * v * t * n.Z + t * t * oz;
                list.Add(Make(px, pz, x, z,
                    Along(inFloor, fn, outFloor, t0), Along(inFloor, fn, outFloor, t), w + (wOut - w) * t0, w + (wOut - w) * t,
                    MixAlong(midMix, sn.Mix, outMix, t0), MixAlong(midMix, sn.Mix, outMix, t),
                    Along(midRelief, sn.Relief, outRelief, t0), Along(midRelief, sn.Relief, outRelief, t), dry));
                px = x; pz = z;
            }
        }

        static float Along(float a, float mid, float b, float t) => t < 0.5f ? a + (mid - a) * 2 * t : mid + (b - mid) * (2 * t - 1);

        static ValleyMix MixAlong(in ValleyMix a, in ValleyMix mid, in ValleyMix b, float t)
            => t < 0.5f ? ValleyMix.Lerp(a, mid, 2 * t) : ValleyMix.Lerp(mid, b, 2 * t - 1);

        Segment Make(float ax, float az, float bx, float bz, float fa, float fb, float ra, float rb, in ValleyMix ma, in ValleyMix mb, float reliefA, float reliefB, bool dry, bool head = false)
        {
            float flatA = ValleyShape.FloorHalfWidth(ma, ra), flatB = ValleyShape.FloorHalfWidth(mb, rb);
            // A valley begins narrow, as a notch in the slope, instead of as a wide round scoop.
            float begin = head ? 0.4f : 1;
            return new Segment
            {
                Ax = ax, Az = az, Bx = bx, Bz = bz, FloorA = fa, FloorB = fb, RiverA = ra, RiverB = rb, MixA = ma, MixB = mb,
                FlatA = flatA, FlatB = flatB, Dry = dry,
                WidthA = flatA + (ValleyShape.HalfWidth(ma, flatA, reliefA, config.ValleyWidth) - flatA) * begin,
                WidthB = ValleyShape.HalfWidth(mb, flatB, reliefB, config.ValleyWidth)
            };
        }

        /// <summary>All valley pieces that can touch a block area (inclusive).</summary>
        public List<Segment> Collect(int x0, int z0, int x1, int z1)
        {
            var result = new List<Segment>();
            lock (sync)
            {
                int rx1 = (x1 + Reach) / Region, rz1 = (z1 + Reach) / Region;
                for (int rx = Math.Max(0, x0 - Reach) / Region; rx <= rx1; rx++)
                    for (int rz = Math.Max(0, z0 - Reach) / Region; rz <= rz1; rz++)
                        foreach (var s in RegionSegments(rx, rz))
                        {
                            float w = s.MaxWidth * FadeEnd + 1;
                            if (Math.Max(s.Ax, s.Bx) + w < x0 || Math.Min(s.Ax, s.Bx) - w > x1 + 1) continue;
                            if (Math.Max(s.Az, s.Bz) + w < z0 || Math.Min(s.Az, s.Bz) - w > z1 + 1) continue;
                            result.Add(s);
                        }
            }
            return result;
        }

        /// <summary>Whether a column lies in the bed of a river or a dry channel, or right beside it.</summary>
        public static Springs.Bed BedAt(List<Segment> segments, int x, int z)
        {
            var bed = Springs.Bed.None;
            foreach (var s in segments)
            {
                if (s.Dry && bed != Springs.Bed.None) continue;
                float dx = s.Bx - s.Ax, dz = s.Bz - s.Az, px = x + 0.5f - s.Ax, pz = z + 0.5f - s.Az;
                float t = GameMath.Clamp((px * dx + pz * dz) / Math.Max(0.01f, dx * dx + dz * dz), 0, 1);
                float ex = px - t * dx, ez = pz - t * dz, reach = (s.RiverA + (s.RiverB - s.RiverA) * t) / 2 + 1.5f;
                if (ex * ex + ez * ez >= reach * reach) continue;
                if (!s.Dry) return Springs.Bed.River;
                bed = Springs.Bed.Wash;
            }
            return bed;
        }

        /// <summary>
        /// The valley at a column. A plain "distance to the nearest river" leaves creases wherever two stretches are
        /// equally near (inside bends, between tributaries). Instead every piece of river adds up over its length,
        /// weighted by 1 / distance^4 (distance measured in valley half widths). For a straight river that sum gives back
        /// the plain distance exactly; at bends, confluences and springs it is smooth. The same weights average the floor
        /// height and the kind of valley.
        /// </summary>
        public Hit At(List<Segment> segments, int x, int z)
        {
            var hit = new Hit();
            if (segments.Count == 0) return hit;
            double wx = x + 0.5, wz = z + 0.5;
            double sum = 0, floor = 0, flat = 0, widths = 0, banks = 0;
            foreach (var s in segments)
            {
                double dx = s.Bx - s.Ax, dz = s.Bz - s.Az;
                double len = Math.Sqrt(dx * dx + dz * dz);
                if (len < 0.01) continue;
                dx /= len; dz /= len;
                double along = (wx - s.Ax) * dx + (wz - s.Az) * dz;
                double p = GameMath.Clamp(along / len, 0, 1);
                double ex = wx - (s.Ax + dx * len * p), ez = wz - (s.Az + dz * len * p);
                double width = s.WidthA + (s.WidthB - s.WidthA) * p;
                double t = Math.Sqrt(ex * ex + ez * ez) / width;
                if (t >= FadeEnd) continue;

                // Integral of ds / (d^2 + s^2)^2 along the piece, d = distance to its line.
                double d = Math.Max(0.5, Math.Abs((wx - s.Ax) * dz - (wz - s.Az) * dx));
                double q = width * width * width * (Primitive(len - along, d) - Primitive(-along, d));
                q *= ValleyClimate.Smooth(FadeEnd, FadeStart, (float)t);
                if (!(q > 0)) continue;
                sum += q;
                floor += (s.FloorA + (s.FloorB - s.FloorA) * p) * q;
                widths += width * q;
                banks += (s.RiverA + (s.RiverB - s.RiverA) * p) / 2 * q;
                flat += (s.FlatA + (s.FlatB - s.FlatA) * p) / width * q;
                hit.Mix.Add(ValleyMix.Lerp(s.MixA, s.MixB, (float)p), (float)q);
            }
            if (sum <= 0) return hit;

            // An endless straight river at distance t sums to (pi / 2) / t^3.
            float dist = (float)Math.Pow(Math.PI / 2 / sum, 1 / 3.0);
            float fl = (float)Math.Min(0.95, flat / sum);
            // Noise makes the rims wind; it only moves the side, never the flat floor next to the river.
            var mix = new ValleyMix();
            mix.Add(hit.Mix, (float)(1 / sum));
            hit.Mix = mix;
            if (dist > fl)
            {
                float wind = 0.8f + 0.4f * (float)edgeNoise.Noise(x, z);
                // Mountain valleys have spurs that reach toward the river, with side gullies between them.
                float steep = mix.V + 0.6f * mix.U;
                if (steep > 0.05f) wind += steep * (0.38f * spurs.Fbm(x / 75.0, z / 75.0, 3) + 0.05f);
                dist = fl + (dist - fl) * wind;
            }
            if (dist >= 1) return hit;
            hit.Any = true;
            hit.Floor = (float)(floor / sum);
            hit.U = GameMath.Clamp((dist - fl) / (1 - fl), 0, 1);
            hit.Across = Math.Min(1, dist / fl);
            hit.Rise = Math.Max(0, Math.Min(dist, fl) * (float)(widths / sum) - (float)(banks / sum) - 1) / ValleyShape.FloorRun;
            return hit;
        }

        /// <summary>Rivers stop counting between these distances (in valley half widths).</summary>
        const float FadeStart = 1.3f, FadeEnd = 2f;

        static double Primitive(double s, double d) => s / (2 * d * d * (s * s + d * d)) + Math.Atan(s / d) / (2 * d * d * d);

        /// <summary>More than 0: low ground at this column is under water. 1 where the game's own flooding is kept.</summary>
        public float Wetness(int x, int z, float strength = 1) => hydro == null ? 1 : 1 + (hydro.Wetness(x, z) - 1) * strength;

        /// <summary>Ground height (top solid block) a column should have, given what the game made and the column's <see cref="Wetness"/>.</summary>
        public int NewHeight(List<Segment> segments, int x, int z, int ground, float wetness, float strength = 1)
            => (int)Math.Round(FineHeight(segments, x, z, ground, wetness, strength));

        /// <summary>The same, between whole blocks.</summary>
        public float FineHeight(List<Segment> segments, int x, int z, float ground, float wetness, float strength = 1)
        {
            float h = ValleyHeight(segments, x, z, ground, wetness, strength);
            if (hydro != null) h = hydro.LowGround(x, z, h, wetness);
            return h;
        }

        float ValleyHeight(List<Segment> segments, int x, int z, float ground, float wetness, float strength)
        {
            bool dry = wetness < 0;
            int sea = terrain.SeaLevel;
            if (!config.Valleys || strength <= 0 || ground < sea && !dry) return ground;   // lakes and sea keep their beds
            var hit = At(segments, x, z);
            if (!hit.Any) return ground;
            // Below sea level the floor climbs back to sea level before it reaches land that belongs to water.
            float floor = hit.Floor >= sea ? hit.Floor : sea + (hit.Floor - sea) * ValleyClimate.Smooth(0, 0.9f, -wetness);
            // The floor climbs steadily away from the river, and rolls by about a block on top of that.
            floor += hit.Rise;
            float bumps = ValleyClimate.Smooth(0.4f, 1, hit.Across) * GameMath.Clamp(((float)floorNoise.Noise(x, z) - 0.25f) * 3, 0, 1.5f);
            float h = ValleyShape.Height(ground, floor, bumps, hit.Mix, hit.U, climate.Terrace(x, z), GameMath.Clamp((float)wobbleNoise.Noise(x, z), -1, 1));
            h = ground + (h - ground) * strength;
            return dry ? h : Math.Max(sea, h);
        }
    }
}
