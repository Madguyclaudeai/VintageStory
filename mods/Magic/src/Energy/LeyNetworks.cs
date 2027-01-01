using System;
using System.Collections.Generic;
using System.Linq;
using Magic.Ley;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Magic.Energy
{
    /// <summary>A block that ley energy flows through or into.</summary>
    public interface ILeyConnectable
    {
        bool ConnectsTo(BlockFacing face);
    }

    /// <summary>Something on a network that uses energy.</summary>
    public interface ILeyConsumer
    {
        /// <summary>Energy per hour it wants right now.</summary>
        double Demand { get; }
    }

    /// <summary>Taps, conduits and devices that hang together.</summary>
    public class LeyNetwork
    {
        public readonly List<BlockEntityLeyTap> Taps = new List<BlockEntityLeyTap>();
        public readonly List<ILeyConsumer> Consumers = new List<ILeyConsumer>();
        /// <summary>Conduits between each tap and the device closest to it.</summary>
        public readonly Dictionary<BlockEntityLeyTap, int> Distance = new Dictionary<BlockEntityLeyTap, int>();
        /// <summary>False when a part of it lies in land that isn't loaded.</summary>
        public bool Complete = true;
        internal long BuiltMs;
        internal double LossPerConduit;

        public double Supply => Taps.Sum(t => t.Rate * Math.Pow(1 - LossPerConduit, Distance.TryGetValue(t, out int d) ? d : 0));
        public double Demand => Consumers.Sum(c => c.Demand);

        /// <summary>How much of what they want the devices get, 0 to 1. Too many devices slow each other down.</summary>
        public double Satisfaction { get { double d = Demand, s = Supply; return s <= 0 ? 0 : d <= s ? 1 : s / d; } }

        /// <summary>Whether this aspect flows here.</summary>
        public bool Carries(int aspect) => Taps.Any(t => t.Rate > 0 && t.Aspects.Contains(aspect));
    }

    /// <summary>Finds and remembers the networks, and shares a line between the taps on it. Server only.</summary>
    public class LeyNetworks : ModSystem
    {
        const int MaxParts = 4000;
        /// <summary>A network is looked over again after this long even if nothing seems to have changed.</summary>
        const long MaxAgeMs = 10000;

        ICoreServerAPI sapi;
        double loss;
        readonly Dictionary<BlockPos, LeyNetwork> byPos = new Dictionary<BlockPos, LeyNetwork>();
        readonly Dictionary<(long, int), int> tapsOnSource = new Dictionary<(long, int), int>();
        internal readonly HashSet<BlockEntityLeyTap> Taps = new HashSet<BlockEntityLeyTap>();
        /// <summary>Every tap in loaded land, also those that draw nothing.</summary>
        internal readonly HashSet<BlockEntityLeyTap> Loaded = new HashSet<BlockEntityLeyTap>();
        internal readonly HashSet<BlockEntityLeyWard> Wards = new HashSet<BlockEntityLeyWard>();

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            loss = GameMath.Clamp(api.ModLoader.GetModSystem<MagicModSystem>().Config.LossPerConduit, 0, 0.5);
            api.Event.OnTrySpawnEntity += OnTrySpawn;
        }

        bool OnTrySpawn(IBlockAccessor accessor, ref EntityProperties properties, Vec3d pos, long herdId)
        {
            if (Wards.Count == 0 || !BlockEntityLeyWard.Repels(properties)) return true;
            foreach (var ward in Wards) if (ward.Protects(pos)) return false;
            return true;
        }

        /// <summary>Call when a part is placed, removed, loaded or unloaded.</summary>
        public void Changed() => byPos.Clear();

        /// <summary>Energy per hour that taps draw from a nexus.</summary>
        public double DrawnFrom(Nexus n) => Taps.Where(t => t.NexusId == n.Id).Sum(t => t.Rate);

        internal void AddTap((long, int) source) { tapsOnSource[source] = TapsOn(source) + 1; }
        internal void RemoveTap((long, int) source) { if (TapsOn(source) <= 1) tapsOnSource.Remove(source); else tapsOnSource[source]--; }
        internal int TapsOn((long, int) source) => tapsOnSource.TryGetValue(source, out int n) ? n : 0;

        public LeyNetwork At(BlockPos pos)
        {
            if (byPos.TryGetValue(pos, out var known) && sapi.World.ElapsedMilliseconds - known.BuiltMs < MaxAgeMs) return known;
            var net = new LeyNetwork { BuiltMs = sapi.World.ElapsedMilliseconds, LossPerConduit = loss };
            var accessor = sapi.World.BlockAccessor;
            var seen = new HashSet<BlockPos> { pos.Copy() };
            var queue = new Queue<BlockPos>(seen);
            var devices = new List<BlockPos>();
            while (queue.Count > 0)
            {
                var at = queue.Dequeue();
                var be = accessor.GetBlockEntity(at);
                if (be is BlockEntityLeyTap tap) net.Taps.Add(tap);
                if (be is ILeyConsumer consumer) { net.Consumers.Add(consumer); devices.Add(at); }
                foreach (var next in Neighbours(at, net))
                    if (seen.Count < MaxParts && seen.Add(next)) queue.Enqueue(next);
            }

            // Out from all devices at once: the first to reach a tap is its closest.
            var steps = devices.ToDictionary(d => d, _ => 0);
            foreach (var d in devices) queue.Enqueue(d);
            while (queue.Count > 0)
            {
                var at = queue.Dequeue();
                if (accessor.GetBlockEntity(at) is BlockEntityLeyTap tap) net.Distance[tap] = Math.Max(0, steps[at] - 1);
                foreach (var next in Neighbours(at, net))
                    if (seen.Contains(next) && steps.TryAdd(next, steps[at] + 1)) queue.Enqueue(next);
            }
            foreach (var p in seen) byPos[p] = net;
            return net;
        }

        IEnumerable<BlockPos> Neighbours(BlockPos at, LeyNetwork net)
        {
            var accessor = sapi.World.BlockAccessor;
            if (!(accessor.GetBlock(at) is ILeyConnectable here)) yield break;
            foreach (var face in BlockFacing.ALLFACES)
            {
                if (!here.ConnectsTo(face)) continue;
                var next = at.AddCopy(face);
                if (accessor.GetChunkAtBlockPos(next) == null) { net.Complete = false; continue; }
                if (accessor.GetBlock(next) is ILeyConnectable other && other.ConnectsTo(face.Opposite)) yield return next;
            }
        }
    }
}
