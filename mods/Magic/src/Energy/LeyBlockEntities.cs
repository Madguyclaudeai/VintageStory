using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Magic.Creatures;
using Magic.Ley;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Magic.Energy
{
    /// <summary>Knows what its place on the line gives, and shares it with other taps on the same stretch.</summary>
    public class BlockEntityLeyTap : BlockEntity
    {
        LeyNetworks networks;
        (long, int) source;
        double full;
        bool counted;
        double shownRate;

        public int[] Aspects { get; private set; } = Array.Empty<int>();
        /// <summary>The nexus it stands on is overloaded: too wild to draw from.</summary>
        public bool Wild { get; private set; }
        /// <summary>The nexus it draws from, if any. Server only.</summary>
        public long? NexusId { get; private set; }

        /// <summary>Energy per hour, right now.</summary>
        public double Rate => Api?.Side == EnumAppSide.Server ? full / Math.Max(1, networks.TapsOn(source)) : shownRate;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side != EnumAppSide.Server) return;
            networks = api.ModLoader.GetModSystem<LeyNetworks>();
            networks.Loaded.Add(this);
            Measure();
            networks.Changed();
            RegisterGameTickListener(_ => { if (Math.Abs(Rate - shownRate) > 0.5) { shownRate = Rate; MarkDirty(); } }, 3000);
        }

        void Measure()
        {
            var reading = Api.ModLoader.GetModSystem<MagicModSystem>().Read(Pos);
            Wild = reading.FromNexus && reading.Nexus.Tier == NexusTier.Overloaded && !Api.ModLoader.GetModSystem<GuardianKeeper>().IsRestored(reading.Nexus);
            bool onCrystal = Api.World.BlockAccessor.GetBlock(Pos.DownCopy()).Code?.PathStartsWith("leycrystal-") == true;
            full = Wild || !onCrystal ? 0 : reading.PowerPerHour * ((Block as BlockLeyTap)?.Efficiency ?? 0.5);
            Aspects = reading.FromNexus ? reading.Nexus.Aspects : reading.Line != null ? new[] { reading.Line.Aspect } : Array.Empty<int>();
            // A nexus is one source; a line is one source for every 64 blocks of its length.
            source = reading.FromNexus ? (reading.Nexus.Id, -1) : (reading.Line?.Id ?? 0, (int)(reading.At * LeyLine.Step / 64));
            if (reading.FromNexus) NexusId = reading.Nexus.Id;
            if (full > 0)
            {
                networks.AddTap(source);
                networks.Taps.Add(this);
                counted = true;
                if (reading.FromNexus) Api.ModLoader.GetModSystem<GuardianKeeper>().TapPlaced(reading.Nexus, Pos);
            }
            shownRate = Rate;
        }

        public override void OnBlockPlaced(ItemStack byItemStack = null)
        {
            base.OnBlockPlaced(byItemStack);
            if (Api.Side != EnumAppSide.Server || full <= 0) return;
            // Whoever stands closest has just tapped it.
            var player = Api.World.NearestPlayer(Pos.X, Pos.Y, Pos.Z);
            if (player?.Entity != null && player.Entity.Pos.DistanceTo(Pos.ToVec3d()) < 10)
                Api.ModLoader.GetModSystem<MagicModSystem>().Learn(player, "leyline:" + Ley.Aspects.Codes[Aspects[0]], "tapped", 12);
        }

        /// <summary>Looks again at what flows here, after a line was moved or a nexus repaired.</summary>
        public void MeasureAgain()
        {
            var before = NexusId;
            Gone();
            NexusId = null;
            Measure();
            if (before.HasValue && before != NexusId) Api.ModLoader.GetModSystem<GuardianKeeper>().TapRemoved(before.Value, Pos);
            networks.Changed();
            MarkDirty();
        }

        void Gone()
        {
            if (counted) { networks.RemoveTap(source); networks.Taps.Remove(this); }
            counted = false;
            networks?.Changed();
        }

        public override void OnBlockRemoved()
        {
            base.OnBlockRemoved();
            Gone();
            networks?.Loaded.Remove(this);
            if (NexusId.HasValue && Api.Side == EnumAppSide.Server) Api.ModLoader.GetModSystem<GuardianKeeper>().TapRemoved(NexusId.Value, Pos);
        }

        public override void OnBlockUnloaded() { base.OnBlockUnloaded(); Gone(); networks?.Loaded.Remove(this); }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetDouble("rate", shownRate);
            tree.SetBool("wild", Wild);
            tree["aspects"] = new IntArrayAttribute(Aspects);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
        {
            base.FromTreeAttributes(tree, world);
            shownRate = tree.GetDouble("rate");
            if (world.Side == EnumAppSide.Server) return;
            Wild = tree.GetBool("wild");
            Aspects = (tree["aspects"] as IntArrayAttribute)?.value ?? Array.Empty<int>();
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);
            dsc.AppendLine(Wild ? Lang.Get("magic:tap-wild") : shownRate <= 0 ? Lang.Get("magic:tap-nothing")
                : Lang.Get("magic:tap-rate", (int)Math.Round(shownRate), string.Join(", ", Aspects.Select(a => LeyText.Aspect(Lang.CurrentLocale, a)))));
        }
    }

    /// <summary>
    /// A device on a network. It keeps working for the time it wasn't loaded, at the rate it had before, so nobody has to
    /// stay near it.
    /// </summary>
    public abstract class BlockEntityLeyDevice : BlockEntity, ILeyConsumer
    {
        protected LeyNetworks networks;
        protected MagicConfig config;
        double lastHours = -1;

        /// <summary>Share of the energy it wants that it got last, 0 to 1.</summary>
        public double Fed { get; private set; }
        public abstract double Demand { get; }

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            config = api.ModLoader.GetModSystem<MagicModSystem>().Config;
            if (api.Side != EnumAppSide.Server) return;
            networks = api.ModLoader.GetModSystem<LeyNetworks>();
            networks.Changed();
            if (lastHours < 0) lastHours = api.World.Calendar.TotalHours;
            RegisterGameTickListener(_ => Update(), 2000);
        }

        /// <summary>Works off the time since the last update.</summary>
        public void Update()
        {
            double now = Api.World.Calendar.TotalHours, hours = Math.Max(0, now - lastHours);
            lastHours = now;
            var net = networks.At(Pos);
            // The time that has passed ran on what was there before.
            if (hours > 0) Work(hours, net);
            net = networks.At(Pos);
            double fed = net.Taps.Count == 0 && net.Complete ? 0 : net.Complete ? net.Satisfaction : Fed;
            if (Math.Abs(fed - Fed) < 0.01 && (fed > 0) == (Fed > 0)) return;
            Fed = fed;
            MarkDirty();
        }

        protected abstract void Work(double hours, LeyNetwork net);

        public override void OnBlockRemoved() { base.OnBlockRemoved(); networks?.Changed(); }
        public override void OnBlockUnloaded() { base.OnBlockUnloaded(); networks?.Changed(); }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetDouble("lastHours", lastHours);
            tree.SetDouble("fed", Fed);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
        {
            base.FromTreeAttributes(tree, world);
            lastHours = tree.GetDouble("lastHours", -1);
            Fed = tree.GetDouble("fed");
        }

        protected string FedText() => Fed <= 0 ? Lang.Get("magic:device-unfed") : Fed >= 0.99 ? Lang.Get("magic:device-fed") : Lang.Get("magic:device-slow", (int)Math.Round(Fed * 100));
    }

    /// <summary>Melts ley shards together into refined crystal. Load it with shards by hand; empty hands take the crystals out.</summary>
    public class BlockEntityRefiner : BlockEntityLeyDevice
    {
        public const int ShardsPerCrystal = 4;
        const int MaxShards = 64;
        const double PowerPerHour = 100;

        ItemStack shards, crystals;
        double energy;
        /// <summary>The network carries the shards' own aspect.</summary>
        bool matches;

        public int Shards => shards?.StackSize ?? 0;
        public int Crystals => crystals?.StackSize ?? 0;
        int Aspect => Ley.Aspects.IndexOf(shards?.Collectible?.Variant["aspect"]);
        double Cost => config.RefineEnergy * (matches ? 1 : config.OtherAspectCost);
        public override double Demand => Shards >= ShardsPerCrystal ? PowerPerHour : 0;

        protected override void Work(double hours, LeyNetwork net)
        {
            if (Demand <= 0) return;
            if (net.Complete) matches = net.Carries(Aspect);
            energy += hours * PowerPerHour * Fed;
            int made = Math.Min((int)(energy / Cost), Shards / ShardsPerCrystal);
            if (made <= 0) return;
            energy -= made * Cost;
            var item = Api.World.GetItem(new AssetLocation("magic:refinedcrystal-" + Ley.Aspects.Codes[Aspect]));
            if (item == null) return;
            if (crystals == null) crystals = new ItemStack(item, made); else crystals.StackSize += made;
            shards.StackSize -= made * ShardsPerCrystal;
            if (shards.StackSize <= 0) shards = null;
            if (Shards < ShardsPerCrystal) energy = 0;
            MarkDirty();
        }

        static bool IsShard(ItemStack stack) => stack?.Collectible.Code.Domain == "magic" && stack.Collectible.Code.PathStartsWith("leyshard-");

        /// <summary>Takes as many shards from a stack as fit. Returns how many.</summary>
        public int Load(ItemStack stack)
        {
            if (!IsShard(stack)) return 0;
            string aspect = stack.Collectible.Variant["aspect"];
            // One aspect at a time.
            if (shards != null && shards.Collectible.Variant["aspect"] != aspect || crystals != null && crystals.Collectible.Variant["aspect"] != aspect) return 0;
            int move = Math.Min(stack.StackSize, MaxShards - Shards);
            if (move <= 0) return 0;
            if (shards == null) { shards = stack.Clone(); shards.StackSize = move; } else shards.StackSize += move;
            MarkDirty();
            return move;
        }

        /// <summary>The finished crystals, or else the shards still inside.</summary>
        public ItemStack Take()
        {
            var stack = crystals ?? shards;
            if (stack == null) return null;
            if (crystals != null) crystals = null; else { shards = null; energy = 0; }
            MarkDirty();
            return stack;
        }

        public bool OnInteract(IPlayer player)
        {
            var slot = player.InventoryManager.ActiveHotbarSlot;
            if (slot == null) return false;
            if (IsShard(slot.Itemstack))
            {
                if (Api.Side != EnumAppSide.Server) return true;
                Update();
                int moved = Load(slot.Itemstack);
                if (moved == 0) (player as IServerPlayer)?.SendIngameError("refiner-full", Lang.GetL(player is IServerPlayer p ? p.LanguageCode : "en", "magic:refiner-full"));
                if (moved > 0 && player.WorldData.CurrentGameMode != EnumGameMode.Creative) { slot.TakeOut(moved); slot.MarkDirty(); }
                return true;
            }
            if (!slot.Empty) return false;
            if (Api.Side != EnumAppSide.Server) return true;
            Update();
            bool done = crystals != null;
            var stack = Take();
            if (stack == null) return true;
            if (done) Api.ModLoader.GetModSystem<MagicModSystem>().Learn(player, "leycrystal:" + stack.Collectible.Variant["aspect"], "refined", 2 * stack.StackSize);
            if (!player.InventoryManager.TryGiveItemstack(stack, true)) Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 1.1, 0.5));
            return true;
        }

        public override void OnBlockBroken(IPlayer byPlayer = null)
        {
            base.OnBlockBroken(byPlayer);
            if (Api.Side != EnumAppSide.Server) return;
            foreach (var stack in new[] { shards, crystals }) if (stack != null) Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 0.5, 0.5));
            shards = crystals = null;
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetItemstack("shards", shards);
            tree.SetItemstack("crystals", crystals);
            tree.SetDouble("energy", energy);
            tree.SetBool("matches", matches);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
        {
            base.FromTreeAttributes(tree, world);
            shards = tree.GetItemstack("shards");
            crystals = tree.GetItemstack("crystals");
            shards?.ResolveBlockOrItem(world);
            crystals?.ResolveBlockOrItem(world);
            energy = tree.GetDouble("energy");
            matches = tree.GetBool("matches");
        }

        public override void OnStoreCollectibleMappings(Dictionary<int, AssetLocation> blockIdMapping, Dictionary<int, AssetLocation> itemIdMapping)
        {
            foreach (var stack in new[] { shards, crystals }) if (stack?.Collectible != null) itemIdMapping[stack.Id] = stack.Collectible.Code;
        }

        public override void OnLoadCollectibleMappings(IWorldAccessor world, Dictionary<int, AssetLocation> oldBlockIdMapping, Dictionary<int, AssetLocation> oldItemIdMapping, int schematicSeed, bool resolveImports)
        {
            if (shards?.FixMapping(oldBlockIdMapping, oldItemIdMapping, world) == false) shards = null;
            if (crystals?.FixMapping(oldBlockIdMapping, oldItemIdMapping, world) == false) crystals = null;
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);
            dsc.AppendLine(FedText());
            if (shards != null) dsc.AppendLine(shards.StackSize + "x " + shards.GetName());
            if (crystals != null) dsc.AppendLine(Lang.Get("magic:refiner-done", crystals.StackSize, crystals.GetName()));
            if (Demand > 0 && Fed > 0) dsc.AppendLine(Lang.Get(matches ? "magic:refiner-matches" : "magic:refiner-foreign"));
            if (shards == null && crystals == null) dsc.AppendLine(Lang.Get("magic:refiner-empty", ShardsPerCrystal));
        }
    }

    /// <summary>While it has energy, no rust creature appears near it.</summary>
    public class BlockEntityLeyWard : BlockEntityLeyDevice
    {
        static readonly string[] repelled = { "drifter", "bowtorn", "shiver", "locust" };

        public override double Demand => config?.WardPowerPerHour ?? 0;
        /// <summary>It reaches less far when it gets too little.</summary>
        public double Radius => config.WardRadius * Math.Sqrt(Fed);

        public static bool Repels(EntityProperties properties) => properties?.Code != null && repelled.Any(r => properties.Code.Path.StartsWith(r, StringComparison.Ordinal));

        public bool Protects(Vec3d pos) => Fed > 0 && pos.SquareDistanceTo(Pos.X + 0.5, Pos.Y + 0.5, Pos.Z + 0.5) < Radius * Radius;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            networks?.Wards.Add(this);
        }

        protected override void Work(double hours, LeyNetwork net) { }

        public override void OnBlockRemoved() { networks?.Wards.Remove(this); base.OnBlockRemoved(); }
        public override void OnBlockUnloaded() { networks?.Wards.Remove(this); base.OnBlockUnloaded(); }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);
            dsc.AppendLine(FedText());
            if (Fed > 0) dsc.AppendLine(Lang.Get("magic:ward-reach", (int)Radius));
        }
    }
}
