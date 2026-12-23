using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;

namespace RiverPanning
{
    /// <summary>
    /// Works out which ores lie upstream of a place: follows the current back through the loaded water and asks
    /// about the ground along the way. Another mod can answer with its real deposits (see <see cref="EventName"/>);
    /// otherwise the game's own ore maps and rock layers do.
    /// </summary>
    public class UpstreamOres
    {
        /// <summary>
        /// Pushed on the server event bus once per point upstream, with ints "x", "z" and "radius". A mod that knows
        /// the deposits there sets a sub-tree "ores": key = ore code as in nugget-(ore), float = amount from 0 to 1.
        /// </summary>
        public const string EventName = "riverpanning:upstreamores";

        private const int StepLength = 24;      // blocks of river between two points
        private const int MaxPoints = 24;
        private const int PointRadius = 48;
        private const int CellSize = 16;
        private const long CacheMs = 5 * 60 * 1000;
        private const float FadePerPoint = 0.93f;

        private readonly ICoreServerAPI sapi;
        private readonly Dictionary<Vec3i, Reading> cache = new Dictionary<Vec3i, Reading>();

        public class Reading
        {
            public readonly Dictionary<string, float> Ores = new Dictionary<string, float>();
            public readonly List<BlockPos> Points = new List<BlockPos>();
            public bool FromDeposits;       // answered by another mod, not by the ore maps
            public long MadeAt;

            /// <summary>0 to 1: how rich the ground upstream is as a whole.</summary>
            public float Richness => GameMath.Clamp(Ores.Values.Sum(), 0, 1);

            public string Pick(Random rand)
            {
                double roll = rand.NextDouble() * Ores.Values.Sum();
                foreach (var ore in Ores)
                {
                    roll -= ore.Value;
                    if (roll <= 0) return ore.Key;
                }
                return null;
            }
        }

        public UpstreamOres(ICoreServerAPI sapi)
        {
            this.sapi = sapi;
        }

        public Reading At(BlockPos pos)
        {
            var cell = new Vec3i(pos.X / CellSize, pos.Y / CellSize, pos.Z / CellSize);
            long now = sapi.World.ElapsedMilliseconds;
            if (cache.TryGetValue(cell, out Reading known) && now - known.MadeAt < CacheMs) return known;
            if (cache.Count > 500) cache.Clear();

            Reading reading = Read(pos);
            reading.MadeAt = now;
            cache[cell] = reading;
            return reading;
        }

        public void ClearCache() => cache.Clear();

        private Reading Read(BlockPos pos)
        {
            var reading = new Reading();
            reading.Points.AddRange(Trace(pos));

            float weight = 1, total = 0;
            foreach (BlockPos point in reading.Points)
            {
                var here = AskOtherMods(point);
                if (here != null) reading.FromDeposits = true;
                else here = FromOreMaps(point);

                foreach (var ore in here)
                {
                    if (sapi.World.GetItem(new AssetLocation("nugget-" + ore.Key)) == null) continue;
                    reading.Ores[ore.Key] = reading.Ores.Get(ore.Key) + ore.Value * weight;
                }
                total += weight;
                weight *= FadePerPoint;
            }
            foreach (string ore in reading.Ores.Keys.ToArray())
            {
                reading.Ores[ore] /= total;
                if (reading.Ores[ore] < 0.005f) reading.Ores.Remove(ore);
            }
            return reading;
        }

        /// <summary>The place itself, then a point every few blocks against the current. Still water gives just the place.</summary>
        private List<BlockPos> Trace(BlockPos start)
        {
            var points = new List<BlockPos> { start.Copy() };
            IBlockAccessor ba = sapi.World.BlockAccessor;
            BlockPos at = NearestCurrent(ba, start, 6);
            if (at == null) return points;

            int sinceLast = 0;
            var visited = new HashSet<BlockPos>();
            for (int i = 0; i < StepLength * MaxPoints && points.Count < MaxPoints; i++)
            {
                if (!visited.Add(at.Copy())) break;
                Vec2i step = Current.Step(Current.PushAt(ba, at));
                var next = new BlockPos(at.X - step.X, at.Y, at.Z - step.Y, at.dimension);
                // Up a fall the river goes on a few blocks higher; round a bend it is a block or two to the side.
                next = NearestCurrent(ba, next, 2, visited);
                if (next == null) break;
                at = next;
                if (++sinceLast < StepLength) continue;
                sinceLast = 0;
                points.Add(at.Copy());
            }
            return points;
        }

        private static BlockPos NearestCurrent(IBlockAccessor ba, BlockPos around, int radius, HashSet<BlockPos> except = null)
        {
            BlockPos best = null;
            int bestDist = int.MaxValue;
            var pos = new BlockPos(around.dimension);
            for (int dx = -radius; dx <= radius; dx++)
            {
                for (int dz = -radius; dz <= radius; dz++)
                {
                    for (int dy = -2; dy <= 6; dy++)
                    {
                        int dist = dx * dx + dz * dz + dy * dy;
                        if (dist >= bestDist) continue;
                        pos.Set(around.X + dx, around.Y + dy, around.Z + dz);
                        if (except?.Contains(pos) == true || Current.Strength(Current.PushAt(ba, pos)) <= 0) continue;
                        best = pos.Copy();
                        bestDist = dist;
                    }
                }
            }
            return best;
        }

        private Dictionary<string, float> AskOtherMods(BlockPos point)
        {
            var tree = new TreeAttribute();
            tree.SetInt("x", point.X);
            tree.SetInt("z", point.Z);
            tree.SetInt("radius", PointRadius);
            sapi.Event.PushEvent(EventName, tree);
            if (tree["ores"] is not ITreeAttribute ores) return null;

            var found = new Dictionary<string, float>();
            foreach (var ore in ores)
            {
                float amount = GameMath.Clamp(ores.GetFloat(ore.Key), 0, 1);
                if (amount > 0) found[ore.Key] = amount;
            }
            return found;
        }

        private Dictionary<string, float> FromOreMaps(BlockPos point)
        {
            var found = new Dictionary<string, float>();
            const int size = GlobalConstants.ChunkSize;
            // The same rock layers the prospecting pick uses. It only exists once a pick item has loaded.
            var workspace = ObjectCacheUtil.TryGet<ProPickWorkSpace>(sapi, "propickworkspace");
            IMapChunk mapChunk = sapi.World.BlockAccessor.GetMapChunk(point.X / size, point.Z / size);
            if (workspace?.depositsByCode == null || mapChunk == null) return found;

            int[] column;
            try { column = workspace.GetRockColumn(point.X, point.Z); }
            catch (NullReferenceException) { return found; }    // still being set up on its own thread

            foreach (var deposit in workspace.depositsByCode)
            {
                float map = deposit.Value.GetOreMapFactor(point.X / size, point.Z / size);
                if (map <= 0) continue;
                deposit.Value.GetPropickReading(point, (int)(map * 255), column, out _, out double factor);
                if (factor > 0.05) found[deposit.Key] = (float)Math.Min(1, factor);
            }
            return found;
        }
    }
}
