using System;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Common;
using Vintagestory.GameContent;

namespace ModularGear
{
    /// <summary>
    /// Adds the piece slots to the end of the vanilla character inventory. Saving, sending to other players, drawing and the walk speed
    /// sums then work as they are, and without this mod the game skips the extra slots.
    /// </summary>
    public static class ArmorPatches
    {
        /// <summary>Which side the piece being drawn is on. Drawing doesn't tell the item its slot.</summary>
        [ThreadStatic] private static EnumBodySide drawnSide;
        public static EnumBodySide DrawnSide => drawnSide == EnumBodySide.None ? EnumBodySide.Right : drawnSide;

        private static readonly AccessTools.FieldRef<InventoryCharacter, ItemSlot[]> slotsOf = AccessTools.FieldRefAccess<InventoryCharacter, ItemSlot[]>("slots");

        private static void AddSlots(InventoryCharacter inventory)
        {
            ItemSlot[] old = slotsOf(inventory);
            if (old.Length >= ItemSlotArmor.FirstId + ItemSlotArmor.Count) return;

            ItemSlot[] slots = inventory.GenEmptySlots(ItemSlotArmor.FirstId + ItemSlotArmor.Count);
            Array.Copy(old, slots, old.Length);
            slotsOf(inventory) = slots;
        }

        [HarmonyPatch(typeof(InventoryCharacter), MethodType.Constructor, typeof(string), typeof(string), typeof(ICoreAPI))]
        private static class SlotsOnCreate
        {
            private static void Postfix(InventoryCharacter __instance) => AddSlots(__instance);
        }

        [HarmonyPatch(typeof(InventoryCharacter), MethodType.Constructor, typeof(string), typeof(ICoreAPI))]
        private static class SlotsOnCreateById
        {
            private static void Postfix(InventoryCharacter __instance) => AddSlots(__instance);
        }

        [HarmonyPatch(typeof(InventoryCharacter), nameof(InventoryCharacter.FromTreeAttributes))]
        private static class SlotsOnLoad
        {
            private static void Postfix(InventoryCharacter __instance) => AddSlots(__instance);
        }

        [HarmonyPatch(typeof(InventoryCharacter), "NewSlot")]
        private static class SlotType
        {
            private static void Postfix(InventoryCharacter __instance, int slotId, ref ItemSlot __result)
            {
                int index = slotId - ItemSlotArmor.FirstId;
                if (index >= 0 && index < ItemSlotArmor.Count) __result = new ItemSlotArmor((EnumArmorSlot)index, __instance);
            }
        }

        [HarmonyPatch]
        private static class DrawSide
        {
            private static MethodBase TargetMethod()
            {
                return AccessTools.GetDeclaredMethods(typeof(EntityBehaviorContainer)).Find(m =>
                    m.Name == "addGearToShape" && m.GetParameters().Length > 1 && m.GetParameters()[1].ParameterType == typeof(ItemSlot));
            }

            private static bool Prefix(Shape entityShape, ItemSlot gearslot, ref Shape __result)
            {
                drawnSide = gearslot is ItemSlotArmor armor ? ArmorZones.SideOf(armor.ArmorSlot) : EnumBodySide.None;

                // A coif and a helmet have the same shape and would show through each other
                if (gearslot is ItemSlotCharacter { Type: EnumCharacterDressType.ArmorHead } coif
                    && coif.Inventory is InventoryCharacter worn && worn[ItemSlotArmor.FirstId + (int)EnumArmorSlot.Helmet]?.Empty == false)
                {
                    __result = entityShape;
                    return false;
                }
                return true;
            }

            private static void Finalizer() => drawnSide = EnumBodySide.None;
        }

        /// <summary>Replaces the vanilla choice between head, body and legs. Shields and everything that isn't an attack stay vanilla.</summary>
        [HarmonyPatch(typeof(ModSystemWearableStats), "handleDamaged")]
        private static class HitZones
        {
            private static readonly MethodInfo shield = AccessTools.Method(typeof(ModSystemWearableStats), "applyShieldProtection");

            private static bool Prefix(ModSystemWearableStats __instance, ICoreAPI ___api, IPlayer player, float damage, DamageSource dmgSource, ref float __result)
            {
                if (___api.Side == EnumAppSide.Client) return true;
                if (dmgSource.Type != EnumDamageType.BluntAttack && dmgSource.Type != EnumDamageType.PiercingAttack && dmgSource.Type != EnumDamageType.SlashingAttack) return true;
                if (dmgSource.Source == EnumDamageSource.Internal || dmgSource.Source == EnumDamageSource.Suicide) return true;

                __result = 0;
                damage = (float)shield.Invoke(__instance, new object[] { player, damage, dmgSource });
                if (damage > 0) __result = ___api.ModLoader.GetModSystem<ArmorSystem>().OnHit(player, damage, dmgSource);
                return false;
            }
        }
    }
}
