using System;
using System.Collections.Generic;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace RiverPanning
{
    /// <summary>What comes out of a pan of gravel: the game's own list, plus nuggets from upstream.</summary>
    public static class PanLoot
    {
        private const string BarPrefix = "riverpanning:bargravel-";

        private static readonly AccessTools.FieldRef<BlockPan, Dictionary<string, PanningDrop[]>> DropsOf =
            AccessTools.FieldRefAccess<BlockPan, Dictionary<string, PanningDrop[]>>("dropsBySourceMat");

        /// <summary>Bar gravel is ordinary gravel of its rock as far as the game's panning list goes.</summary>
        public static bool IsBar(string materialCode) => materialCode?.StartsWith(BarPrefix) == true;

        public static string VanillaMaterial(string materialCode)
        {
            if (!IsBar(materialCode)) return materialCode;
            string rest = materialCode.Substring(BarPrefix.Length);      // "granite-8"
            return "gravel-" + rest.Substring(0, rest.LastIndexOf('-'));
        }

        /// <summary>One pan's worth, for a sluice box: everything a player would get from the same gravel.</summary>
        public static IEnumerable<ItemStack> Roll(ICoreAPI api, string materialCode, BlockPos pos, UpstreamOres upstream)
        {
            var pan = api.World.GetBlock(new AssetLocation("pan-wooden")) as BlockPan;
            string material = VanillaMaterial(materialCode);
            bool bar = IsBar(materialCode);

            ItemStack stack = RollVanilla(api, pan, material);
            if (stack != null) yield return stack;
            if (bar && api.World.Rand.NextDouble() < RiverPanningModSystem.Config.BarSecondRollChance)
            {
                stack = RollVanilla(api, pan, material);
                if (stack != null) yield return stack;
            }
            stack = RollUpstream(api, bar, pos, upstream);
            if (stack != null) yield return stack;
        }

        public static ItemStack RollUpstream(ICoreAPI api, bool bar, BlockPos pos, UpstreamOres upstream)
        {
            var config = RiverPanningModSystem.Config;
            UpstreamOres.Reading reading = upstream.At(pos);
            double chance = config.UpstreamNuggetChance * reading.Richness * (bar ? config.BarNuggetFactor : 1);
            if (api.World.Rand.NextDouble() >= chance) return null;
            string ore = reading.Pick(api.World.Rand);
            Item nugget = ore == null ? null : api.World.GetItem(new AssetLocation("nugget-" + ore));
            return nugget == null ? null : new ItemStack(nugget);
        }

        /// <summary>The same roll as BlockPan.CreateDrop, without a player: shuffled list, first hit wins.</summary>
        private static ItemStack RollVanilla(ICoreAPI api, BlockPan pan, string material)
        {
            if (pan == null) return null;
            PanningDrop[] drops = null;
            foreach (var entry in DropsOf(pan))
            {
                if (WildcardUtil.Match(entry.Key, material)) drops = entry.Value;
            }
            if (drops == null) return null;

            Random rand = api.World.Rand;
            drops = (PanningDrop[])drops.Clone();
            drops.Shuffle(rand);
            foreach (PanningDrop drop in drops)
            {
                if (rand.NextDouble() >= drop.Chance.nextFloat()) continue;
                if (!drop.Code.Path.Contains("{rocktype}")) return drop.ResolvedItemstack?.Clone();

                string rock = api.World.GetBlock(new AssetLocation(material))?.Variant["rock"];
                var code = new AssetLocation(drop.Code.Domain, drop.Code.Path.Replace("{rocktype}", rock));
                CollectibleObject found = drop.Type == EnumItemClass.Block ? api.World.GetBlock(code) : api.World.GetItem(code);
                if (found != null) return new ItemStack(found);
            }
            return null;
        }
    }

    /// <summary>Remember where a pan was filled: the gravel tells about the river it came from, not where it is washed.</summary>
    [HarmonyPatch(typeof(BlockPan), "TryTakeMaterial")]
    public static class PanFilledPatch
    {
        public static void Postfix(BlockPan __instance, ItemSlot slot, BlockPos position)
        {
            if (slot.Itemstack == null || __instance.GetBlockMaterialCode(slot.Itemstack) == null) return;
            slot.Itemstack.Attributes.SetBlockPos("riverpanningPos", position);
        }
    }

    [HarmonyPatch(typeof(BlockPan), "RemoveMaterial")]
    public static class PanEmptiedPatch
    {
        public static void Postfix(ItemSlot slot)
        {
            foreach (string axis in new[] { "X", "Y", "Z" }) slot.Itemstack?.Attributes.RemoveAttribute("riverpanningPos" + axis);
        }
    }

    [HarmonyPatch(typeof(BlockPan), "CreateDrop")]
    public static class PanDropPatch
    {
        [ThreadStatic] private static bool rollingAgain;

        public static void Prefix(ref string fromBlockCode, out bool __state)
        {
            __state = PanLoot.IsBar(fromBlockCode);
            fromBlockCode = PanLoot.VanillaMaterial(fromBlockCode);
        }

        public static void Postfix(BlockPan __instance, EntityAgent byEntity, string fromBlockCode, bool __state)
        {
            if (rollingAgain) return;
            ICoreAPI api = byEntity.World.Api;
            var upstream = api.ModLoader.GetModSystem<RiverPanningModSystem>()?.Upstream;
            if (upstream == null) return;

            if (__state && api.World.Rand.NextDouble() < RiverPanningModSystem.Config.BarSecondRollChance)
            {
                rollingAgain = true;
                try { AccessTools.Method(typeof(BlockPan), "CreateDrop").Invoke(__instance, new object[] { byEntity, fromBlockCode }); }
                finally { rollingAgain = false; }
            }

            // Bony soil is a grave, not river gravel.
            if (fromBlockCode.StartsWith("bonysoil")) return;
            BlockPos filledAt = byEntity.ActiveHandItemSlot?.Itemstack?.Attributes.GetBlockPos("riverpanningPos") ?? byEntity.Pos.AsBlockPos;
            ItemStack nugget = PanLoot.RollUpstream(api, __state, filledAt, upstream);
            if (nugget != null && !byEntity.TryGiveItemStack(nugget)) api.World.SpawnItemEntity(nugget, byEntity.Pos.XYZ);
        }
    }
}
