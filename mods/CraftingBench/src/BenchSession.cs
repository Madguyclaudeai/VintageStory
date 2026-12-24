using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Common;

namespace CraftingBench
{
    /// <summary>One player working at one bench. It drives that player's own crafting grid, so other mods still see normal grid crafting.</summary>
    public class BenchSession
    {
        const int GridSlots = 9, OutputSlot = 9;

        // Client and server share this process in single player, so the side is part of the key
        static readonly ConcurrentDictionary<(EnumAppSide, string), BenchSession> sessions = new();

        public readonly IPlayer Player;
        public readonly BlockEntityCraftingBench Bench;
        public readonly InventoryCraftingGrid Grid;
        public List<BenchMatch> Matches = [];
        public BenchMatch Current;
        public string Choice;
        public event Action Changed;

        bool paused, crafting;
        ItemStack[] layout;

        ICoreAPI Api => Bench.Api;
        ItemSlot[] GridContents => Enumerable.Range(0, GridSlots).Select(i => Grid[i]).ToArray();

        BenchSession(IPlayer player, BlockEntityCraftingBench bench, InventoryCraftingGrid grid)
        {
            Player = player;
            Bench = bench;
            Grid = grid;
        }

        // ---- Opening and closing ----

        public static BenchSession Of(EnumAppSide side, string playerUid) => playerUid != null && sessions.TryGetValue((side, playerUid), out BenchSession session) ? session : null;
        public static BenchSession Of(InventoryCraftingGrid grid) => grid.Api == null || sessions.IsEmpty ? null : Of(grid.Api.Side, grid.Player?.PlayerUID);
        public static List<BenchSession> At(BlockEntityCraftingBench bench) => sessions.Values.Where(session => session.Bench == bench).ToList();
        public static List<BenchSession> OnSide(EnumAppSide side) => sessions.Where(entry => entry.Key.Item1 == side).Select(entry => entry.Value).ToList();
        public static void Forget(EnumAppSide side, string playerUid) => sessions.TryRemove((side, playerUid), out _);

        public static BenchSession Start(IPlayer player, BlockEntityCraftingBench bench)
        {
            EnumAppSide side = bench.Api.Side;
            Of(side, player.PlayerUID)?.End();
            if (player.InventoryManager.GetOwnInventory(GlobalConstants.craftingInvClassName) is not InventoryCraftingGrid grid) return null;

            var session = new BenchSession(player, bench, grid);
            sessions[(side, player.PlayerUID)] = session;
            // Creative mode keeps the grid closed
            if (!grid.HasOpened(player)) grid.Open(player);
            session.Find();
            return session;
        }

        /// <summary>Leftovers on the grid go into the bench, then to the player, then on the ground.</summary>
        public void End(bool benchGone = false)
        {
            if (!sessions.TryRemove((Api.Side, Player.PlayerUID), out _)) return;

            foreach (ItemSlot slot in GridContents)
            {
                if (slot.Empty) continue;
                // The client only empties its view. The server does the moving and sends the result.
                if (Api.Side == EnumAppSide.Server)
                {
                    if (!benchGone) Bench.Inventory.Store(slot);
                    if (!slot.Empty) Player.InventoryManager.TryGiveItemstack(slot.Itemstack, true);
                    if (!slot.Empty && slot.StackSize > 0) Api.World.SpawnItemEntity(slot.Itemstack.Clone(), Bench.Pos.ToVec3d().Add(0.5, 1.1, 0.5));
                }
                slot.Itemstack = null;
                slot.MarkDirty();
            }
            GridPatches.FindMatchingRecipe(Grid);
            Bench.MarkUsed();
            if (Player.WorldData?.CurrentGameMode == EnumGameMode.Creative) Grid.Close(Player);
        }

        public bool TooFar => Player.Entity == null || !Player.Entity.Alive || Player.Entity.Pos.Dimension != Bench.Pos.dimension
            || Player.Entity.Pos.SquareDistanceTo(Bench.Pos.ToVec3d().Add(0.5, 0.5, 0.5)) > 10 * 10;

        // ---- Crafting ----

        /// <summary>Replaces the grid's own recipe search while the player is at the bench.</summary>
        public void Find()
        {
            if (paused) return;
            Matches = BenchMatcher.FindAll(Api.World, Player, GridContents, Bench.Inventory.Tools);
            Current = Matches.FirstOrDefault(match => match.Key == Choice) ?? Matches.FirstOrDefault();

            ItemSlot output = Grid[OutputSlot];
            Grid.MatchingRecipe = Current?.Recipe;
            output.Itemstack = null;
            Current?.Recipe.GenerateOutputStack(Current.Slots, output);
            Grid.MarkSlotDirty(OutputSlot);
            if (!crafting) Changed?.Invoke();
        }

        /// <summary>A tool was hung up, taken or broken. While this player is crafting, the craft itself looks again when it is done.</summary>
        public void ToolsChanged()
        {
            if (!crafting) Find();
        }

        public void Choose(string key)
        {
            Choice = key;
            Find();
        }

        /// <summary>Replaces the grid's own use of ingredients, so that hanging tools wear down.</summary>
        public GridRecipe Consume(ItemSlot crafted)
        {
            if (Current == null || crafted.Itemstack == null) return null;
            BenchMatch match = Current;
            paused = true;
            try
            {
                if (!crafted.Itemstack.Collectible.ConsumeCraftingIngredients(match.Slots, crafted, match.Recipe)) match.Recipe.ConsumeInput(Player, match.Slots, 3);
            }
            finally { paused = false; }
            Find();
            for (int i = 0; i <= OutputSlot; i++) Grid.MarkSlotDirty(i);
            return match.Recipe;
        }

        /// <summary>The next craft of the same thing keeps the player's choice, even if it was only the first in the list.</summary>
        public void BeginCraft()
        {
            crafting = true;
            if (Current != null) Choice = Current.Key;
            layout = GridContents.Select(slot => slot.Itemstack?.Clone()).ToArray();
        }

        public void EndCraft()
        {
            try { Refill(); }
            finally
            {
                crafting = false;
                layout = null;
            }
            Find();
            Bench.MarkUsed();
        }

        /// <summary>Tops the grid up from the bench's storage to what lay there before the craft.</summary>
        void Refill()
        {
            if (layout == null) return;
            paused = true;
            try
            {
                for (int i = 0; i < GridSlots; i++)
                {
                    ItemStack before = layout[i];
                    ItemSlot slot = Grid[i];
                    if (before == null || (!slot.Empty && slot.Itemstack.Collectible != before.Collectible)) continue;
                    foreach (ItemSlot store in Bench.Inventory.Storage)
                    {
                        int missing = before.StackSize - slot.StackSize;
                        if (missing <= 0) break;
                        if (store.Empty || !store.Itemstack.Equals(Api.World, before, GlobalConstants.IgnoredStackAttributes)) continue;
                        store.TryPutInto(Api.World, slot, Math.Min(missing, store.StackSize));
                    }
                }
            }
            finally { paused = false; }

            // The client guesses the same moves. Sending every slot puts it right when two players used the storage at once.
            if (Api.Side != EnumAppSide.Server) return;
            for (int i = 0; i <= OutputSlot; i++) Grid.MarkSlotDirty(i);
            for (int i = 0; i < Bench.Inventory.Count; i++) Bench.Inventory.MarkSlotDirty(i);
        }
    }
}
