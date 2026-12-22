using System;
using System.Collections.Generic;
using OverhaulCore.Routing;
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
        /// <summary>How far a curve can lie from the node that owns it, plus the widest valley.</summary>
        const int Reach = 180 + (int)ValleyShape.MaxHalfWidth;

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
            public ValleyMix Mix;
        }

        readonly RiverPlanner planner;
        readonly IRoutingTerrain terrain;
        readonly ValleyClimate climate;
        readonly TerrainOverhaulConfig config;
        readonly bool stepped;
        readonly NormalizedSimplexNoise edgeNoise;
        readonly SimplexNoise wobbleNoise;
        readonly Dictionary<long, NodeShape> shapes = new Dictionary<long, NodeShape>();
        readonly Dictionary<long, List<Segment>> regions = new Dictionary<long, List<Segment>>();
        readonly object sync = new object();

        /// <param name="stepped">
        /// True when River Currents fills the valleys: its water drops in steps between planner nodes, so the floor steps
        /// with it. Without water the floor slopes evenly instead.
        /// </param>
        public ValleyField(RiverPlanner planner, IRoutingTerrain terrain, ValleyClimate climate, TerrainOverhaulConfig config, long seed, bool stepped)
        {
            this.planner = planner;
            this.terrain = terrain;
            this.climate = climate;
            this.config = config;
            this.stepped = stepped;
            edgeNoise = NormalizedSimplexNoise.FromDefaultOctaves(3, 1 / 70.0, 0.55, seed + 51201);
            wobbleNoise = new SimplexNoise(new[] { 0.7, 0.3 }, new[] { 1 / 22.0, 1 / 9.0 }, seed + 51202);
        }

        /// <summary>Valley floor at a node: one above the water, like the river's own bank.</summary>
        float Floor(RiverPlanner.NodeInfo n) => (n.Sea ? terrain.SeaLevel - 1 : planner.WaterY(n)) + 1;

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

        static float RiverWidth(RiverPlanner.Edge e) => RiverPlanner.WidthFor(e.Discharge > 0 ? e.Discharge : e.DryDischarge);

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
                list.Add(Make(u.X, u.Z, mx, mz, fu, steps ? fu : midFloor, 3, w, su.Mix, midMix, su.Relief, midRelief, dry));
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

        Segment Make(float ax, float az, float bx, float bz, float fa, float fb, float ra, float rb, in ValleyMix ma, in ValleyMix mb, float reliefA, float reliefB, bool dry)
        {
            float flatA = ValleyShape.FloorHalfWidth(ma, ra), flatB = ValleyShape.FloorHalfWidth(mb, rb);
            return new Segment
            {
                Ax = ax, Az = az, Bx = bx, Bz = bz, FloorA = fa, FloorB = fb, RiverA = ra, RiverB = rb, MixA = ma, MixB = mb,
                FlatA = flatA, FlatB = flatB, Dry = dry,
                WidthA = ValleyShape.HalfWidth(ma, flatA, reliefA, config.ValleyWidth),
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
                            // The edge noise in At can make a valley up to a quarter wider.
                            float w = s.MaxWidth * 1.25f + 1;
                            if (Math.Max(s.Ax, s.Bx) + w < x0 || Math.Min(s.Ax, s.Bx) - w > x1 + 1) continue;
                            if (Math.Max(s.Az, s.Bz) + w < z0 || Math.Min(s.Az, s.Bz) - w > z1 + 1) continue;
                            result.Add(s);
                        }
            }
            return result;
        }

        /// <summary>
        /// The valley at a column. Where valleys meet or run side by side, the nearest (for its width) sets how far up the
        /// side we are, and floor height and kind are averaged with weights that go to zero at each valley's rim, so the
        /// ground has no seams.
        /// </summary>
        public Hit At(List<Segment> segments, int x, int z)
        {
            var hit = new Hit();
            if (segments.Count == 0) return hit;
            float wx = x + 0.5f, wz = z + 0.5f;
            float edge = 0.8f + 0.4f * (float)edgeNoise.Noise(x, z);   // 0.8 to 1.2: winding rims
            float best = 1, sum = 0, floor = 0, flat = 0;
            foreach (var s in segments)
            {
                float dx = s.Bx - s.Ax, dz = s.Bz - s.Az;
                float len2 = dx * dx + dz * dz;
                float p = len2 < 1e-4f ? 0 : GameMath.Clamp(((wx - s.Ax) * dx + (wz - s.Az) * dz) / len2, 0, 1);
                float ex = wx - (s.Ax + dx * p), ez = wz - (s.Az + dz * p);
                float width = s.WidthA + (s.WidthB - s.WidthA) * p;
                float d2 = ex * ex + ez * ez, reach = width / 0.8f;
                if (d2 >= reach * reach) continue;
                float t = (float)Math.Sqrt(d2) / width;
                // Noise only moves the side, never the flat floor next to the river.
                float flatShare = (s.FlatA + (s.FlatB - s.FlatA) * p) / width;
                if (t > flatShare) t = flatShare + (t - flatShare) * edge;
                if (t >= 1) continue;
                if (t < best) best = t;
                float q = (1 - t) * (1 - t) / (t * t + 0.0004f);
                q *= q;
                sum += q;
                floor += (s.FloorA + (s.FloorB - s.FloorA) * p) * q;
                flat += flatShare * q;
                hit.Mix.Add(ValleyMix.Lerp(s.MixA, s.MixB, p), q);
            }
            if (sum <= 0) return hit;
            float inv = 1 / sum;
            var mix = new ValleyMix();
            mix.Add(hit.Mix, inv);
            hit.Mix = mix;
            hit.Any = true;
            hit.Floor = floor * inv;
            float fl = Math.Min(0.95f, flat * inv);
            hit.U = GameMath.Clamp((best - fl) / (1 - fl), 0, 1);
            return hit;
        }

        /// <summary>Ground height (top solid block) a column should have, given what the game made. Never below sea level for land.</summary>
        public int NewHeight(List<Segment> segments, int x, int z, int ground, float strength = 1)
        {
            int sea = terrain.SeaLevel;
            if (ground < sea || strength <= 0) return ground;   // lakes and sea keep their beds
            var hit = At(segments, x, z);
            if (!hit.Any) return ground;
            float h = ValleyShape.Height(ground, Math.Max(sea, hit.Floor), hit.Mix, hit.U, climate.Terrace(x, z), GameMath.Clamp((float)wobbleNoise.Noise(x, z), -1, 1));
            h = ground + (h - ground) * strength;
            return Math.Max(sea, (int)Math.Round(h));
        }
    }
}
