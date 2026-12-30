using System;
using System.Collections.Generic;
using System.Linq;
using Magic.Items;
using Magic.Ley;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Magic.Spells
{
    /// <summary>
    /// Fills foci as time passes: slowly anywhere, faster on a leyline, and faster still near a spell table that has energy.
    /// Server only.
    /// </summary>
    public class FocusCharger : ModSystem
    {
        ICoreServerAPI sapi;
        MagicModSystem magic;
        internal readonly HashSet<BlockEntitySpellTable> Tables = new HashSet<BlockEntitySpellTable>();

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            magic = api.ModLoader.GetModSystem<MagicModSystem>();
            api.Event.RegisterGameTickListener(_ => ChargeAll(), 2000);
        }

        /// <summary>Charge per hour at a place. Asks a spell table nearby to send energy if one stands there.</summary>
        public double RateAt(BlockPos pos)
        {
            double rate = magic.Config.FocusChargePerHour + magic.Read(pos).PowerPerHour;
            BlockEntitySpellTable best = null;
            foreach (var table in Tables)
            {
                if (table.Pos.dimension != pos.dimension || table.Pos.DistanceTo(pos) > BlockEntitySpellTable.Radius) continue;
                table.Ask();
                if (best == null || table.Fed > best.Fed) best = table;
            }
            return rate + (best?.Fed ?? 0) * magic.Config.SpellTablePowerPerHour;
        }

        void ChargeAll()
        {
            foreach (var player in sapi.World.AllOnlinePlayers)
            {
                // A changed item would end the cast its holder is in the middle of.
                if (player.Entity == null || player.Entity.Controls.HandUse != EnumHandInteract.None) continue;
                var slots = player.InventoryManager.GetHotbarInventory()?.Where(s => s?.Itemstack?.Collectible is ItemFocus).ToList();
                if (slots == null || slots.Count == 0) continue;
                double rate = RateAt(player.Entity.Pos.AsBlockPos) * player.Entity.Stats.GetBlended("magicRecharge");
                foreach (var slot in slots) if (ItemFocus.Charge(slot.Itemstack, sapi.World.Calendar.TotalHours, rate, magic.Config.FocusChargePerHour)) slot.MarkDirty();
            }
        }
    }
}
