using System.Text;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Research
{
    /// <summary>The game's item text gives exact melting points away. Shows what the player has found out instead.</summary>
    [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.GetHeldItemInfo))]
    static class HeldInfoPatch
    {
        static void Postfix(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world)
        {
            if (world is not IClientWorldAccessor client || inSlot?.Itemstack == null) return;
            ResearchSystem system = ResearchSystem.Of(world.Api);
            if (system?.Client == null || !system.Config.HideMeltingPoints || client.Player?.WorldData.CurrentGameMode is not (EnumGameMode.Survival or EnumGameMode.Guest)) return;
            HideMeltingPoint(dsc, world, inSlot.Itemstack, system.Client.Book);
        }

        internal static void HideMeltingPoint(StringBuilder dsc, IWorldAccessor world, ItemStack stack, KnowledgeBook book)
        {
            CombustibleProperties props = stack.Collectible.GetCombustibleProperties(world, stack, null);
            // Baking, cooking and firing temperatures stay: no test measures them
            if (props == null || props.MeltingPoint <= 0 || props.SmeltingType != EnumSmeltType.Smelt) return;
            dsc.Replace(Lang.Get("game:smeltpoint-smelt", props.MeltingPoint), Known(book.Get(Subjects.Of(stack), "heat")));
        }

        static string Known(Fact heat)
        {
            if (heat?.Low != null && heat.High != null) return Lang.Get("research:held-melts-between", heat.Low, heat.High);
            if (heat?.High != null) return Lang.Get("research:held-melts-below", heat.High);
            if (heat?.Low != null) return Lang.Get("research:held-melts-above", heat.Low);
            return Lang.Get("research:held-melts-unknown");
        }
    }
}
