using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace RiverFishing
{
    /// <summary>
    /// Catches fish by game time, so it goes on while nobody is near and is caught up when the chunk loads. It stops when
    /// full, and the fish keep fresh in the water: nothing is lost by coming back late.
    /// </summary>
    public class BlockEntityFishTrap : BlockEntityContainer
    {
        private const int Slots = 8, TickMs = 5000;
        private const int MaxWeirPanels = 8, CrowdReach = 6;
        private const double RefreshMs = 60000;

        private readonly InventoryGeneric inventory;
        private double lastHours = -1;
        private double wait = -1;               // catches still to go, counted down by hours * rate
        private long readMs = -1;
        private RiverSpot spot;
        private FishRun run;

        // Synced for the block info.
        private float fishPerDay;
        private int weirPanels, crowd;
        private string[] kinds = Array.Empty<string>();
        private string runCode = "";

        public override InventoryBase Inventory => inventory;
        public override string InventoryClassName => "fishtrap";
        public bool Empty => inventory.Empty;
        public int Count => inventory.Sum(slot => slot.StackSize);
        public float FishPerDay => fishPerDay;
        public int WeirPanels => weirPanels;

        private int Capacity => Math.Clamp(RiverFishingModSystem.Config.TrapCapacity, 1, Slots);

        public BlockEntityFishTrap()
        {
            inventory = new InventoryGeneric(Slots, null, null, (_, inv) => new ItemSlotOutput(inv));
            inventory.OnAcquireTransitionSpeed += (type, _, mul) => type == EnumTransitionType.Perish && fishPerDay > 0 ? 0 : mul;
            inventory.OnGetAutoPullFromSlot = _ => inventory.FirstOrDefault(slot => !slot.Empty);
        }

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side != EnumAppSide.Server) return;
            if (lastHours < 0) lastHours = api.World.Calendar.TotalHours;
            RegisterGameTickListener(_ => Work(), TickMs);
        }

        public void Work(bool lookAgain = false)
        {
            double now = Api.World.Calendar.TotalHours;
            double hours = Math.Max(0, now - lastHours);
            lastHours = now;

            bool changed = false;
            if (spot == null || lookAgain || Api.World.ElapsedMilliseconds - readMs > RefreshMs) changed = Look();
            if (fishPerDay > 0)
            {
                if (wait < 0) wait = NextWait();
                wait -= hours / Api.World.Calendar.HoursPerDay * fishPerDay;
                while (wait <= 0 && Count < Capacity)
                {
                    ItemStack fish = Api.ModLoader.GetModSystem<RiverFishingModSystem>().Stock.PickForTrap(Pos, spot, run);
                    if (fish == null) break;
                    ItemSlot slot = inventory.First(s => s.Empty);
                    slot.Itemstack = fish;
                    slot.MarkDirty();
                    changed = true;
                    wait += NextWait();
                }
                // Time spent full does not count towards the next fish.
                if (wait < 0) wait = NextWait();
            }
            if (changed) MarkDirty(true);
        }

        /// <summary>Somewhere between a half and one and a half, one on average.</summary>
        private double NextWait() => 0.5 + Api.World.Rand.NextDouble();

        private bool Look()
        {
            FishingConfig config = RiverFishingModSystem.Config;
            readMs = Api.World.ElapsedMilliseconds;
            spot = RiverSpot.IsWater(Api.World.BlockAccessor, Pos) ? RiverSpot.Read(Api.World.BlockAccessor, Pos) : new RiverSpot();
            bool river = spot.River && spot.Fresh;
            run = river ? Api.ModLoader.GetModSystem<RiverFishingModSystem>().Stock.RunAt(Pos) : null;
            int panels = spot.River ? CountWeir() : 0, others = CountOtherTraps();

            float rate = !spot.InWater ? 0 : config.TrapFishPerDay * (spot.River ? 1 : 0.5f) * spot.Bonus
                * (run?.Abundance ?? 1) * (1 + panels * config.WeirBonusPerPanel) / (1 + others * 0.5f);
            bool changed = rate != fishPerDay || panels != weirPanels || others != crowd || (run?.Code ?? "") != runCode || !spot.Kinds.SequenceEqual(kinds);
            fishPerDay = rate;
            weirPanels = panels;
            crowd = others;
            runCode = run?.Code ?? "";
            kinds = spot.Kinds.ToArray();
            return changed;
        }

        /// <summary>Panels joined to the trap side by side, on its own level.</summary>
        private int CountWeir()
        {
            var seen = new HashSet<BlockPos> { Pos.Copy() };
            var queue = new Queue<BlockPos>(seen);
            int found = 0;
            while (queue.Count > 0 && found < MaxWeirPanels)
            {
                BlockPos at = queue.Dequeue();
                foreach (BlockFacing face in BlockFacing.HORIZONTALS)
                {
                    BlockPos next = at.AddCopy(face);
                    if (found >= MaxWeirPanels || Api.World.BlockAccessor.GetBlock(next) is not BlockWeir || !seen.Add(next)) continue;
                    found++;
                    queue.Enqueue(next);
                }
            }
            return found;
        }

        private int CountOtherTraps()
        {
            int found = 0;
            Api.World.BlockAccessor.WalkBlocks(Pos.AddCopy(-CrowdReach, -2, -CrowdReach), Pos.AddCopy(CrowdReach, 2, CrowdReach), (block, x, y, z) =>
            {
                if (block is BlockFishTrap) found++;
            });
            return Math.Max(0, found - 1);
        }

        public void GiveTo(IPlayer player)
        {
            if (Api.Side != EnumAppSide.Server) return;
            foreach (ItemSlot slot in inventory.Where(s => !s.Empty))
            {
                ItemStack stack = slot.TakeOutWhole();
                if (!player.InventoryManager.TryGiveItemstack(stack, true)) Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 0.5, 0.5));
                slot.MarkDirty();
            }
            Api.World.PlaySoundAt(new AssetLocation("sounds/environment/smallsplash"), Pos, 0, null);
            MarkDirty(true);
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            if (fishPerDay <= 0)
            {
                dsc.AppendLine(Lang.Get("riverfishing:trap-nowater"));
            }
            else
            {
                dsc.AppendLine(Lang.Get("riverfishing:trap-rate", fishPerDay.ToString("0.#")));
                foreach (string kind in kinds) dsc.AppendLine(Lang.Get("riverfishing:spot-" + kind));
                if (runCode != "") dsc.AppendLine(Lang.Get("riverfishing:run-" + runCode));
                if (weirPanels > 0) dsc.AppendLine(Lang.Get("riverfishing:trap-weir", weirPanels));
                if (crowd > 0) dsc.AppendLine(Lang.Get("riverfishing:trap-crowd"));
            }
            foreach (var fish in inventory.Where(s => !s.Empty).GroupBy(s => s.Itemstack.GetName())) dsc.AppendLine(fish.Count() + "x " + fish.Key);
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetDouble("lastHours", lastHours);
            tree.SetDouble("wait", wait);
            tree.SetFloat("fishPerDay", fishPerDay);
            tree.SetInt("weirPanels", weirPanels);
            tree.SetInt("crowd", crowd);
            tree.SetString("kinds", string.Join(",", kinds));
            tree.SetString("run", runCode);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            // Before the contents: they ask at once whether they are in water.
            fishPerDay = tree.GetFloat("fishPerDay");
            base.FromTreeAttributes(tree, worldForResolving);
            lastHours = tree.GetDouble("lastHours", -1);
            wait = tree.GetDouble("wait", -1);
            weirPanels = tree.GetInt("weirPanels");
            crowd = tree.GetInt("crowd");
            kinds = tree.GetString("kinds", "").Split(',', StringSplitOptions.RemoveEmptyEntries);
            runCode = tree.GetString("run", "");
        }
    }
}
