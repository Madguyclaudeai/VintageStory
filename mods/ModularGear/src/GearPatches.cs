using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace ModularGear
{
    /// <summary>The few places where vanilla has no hook for a tool that is there but doesn't work.</summary>
    public static class GearPatches
    {
        private const string HarmonyId = "modulargear";
        /// <summary>In singleplayer the client and the server load the mod in one process and share the patches.</summary>
        private static int users;
        private static readonly object patchLock = new object();

        public static void Apply()
        {
            lock (patchLock)
            {
                if (users++ == 0) new Harmony(HarmonyId).PatchAll(typeof(GearPatches).Assembly);
            }
        }

        public static void Remove()
        {
            lock (patchLock)
            {
                if (users > 0 && --users == 0) new Harmony(HarmonyId).UnpatchAll(HarmonyId);
            }
        }

        private static CollectibleBehaviorModularTool ModularOf(ItemStack stack)
        {
            return stack?.Collectible?.GetBehavior<CollectibleBehaviorModularTool>();
        }

        private static bool IsBroken(ItemSlot slot)
        {
            return ModularOf(slot?.Itemstack)?.IsUsable(slot.Itemstack) == false;
        }

        [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.GetTool))]
        private static class BrokenIsNoTool
        {
            private static void Postfix(ItemSlot slot, ref EnumTool? __result)
            {
                if (__result != null && IsBroken(slot)) __result = null;
            }
        }

        [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.GetToolTier))]
        private static class BrokenHasNoTier
        {
            private static void Postfix(ItemSlot slot, ref int __result)
            {
                if (__result > 0 && IsBroken(slot)) __result = 0;
            }
        }

        [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.MatchesForCrafting))]
        private static class BrokenCannotCraft
        {
            private static void Postfix(ItemStack inputStack, IRecipeBase recipe, IRecipeIngredient ingredient, ref bool __result)
            {
                if (!__result) return;
                if (inputStack.Collectible is ItemArmorPiece piece && GearRecipes.GetOp(recipe) == GearOp.MendArmor)
                {
                    __result = piece.GetRemainingDurability(inputStack) < piece.GetMaxDurability(inputStack);
                }
                if (ModularOf(inputStack) is not { } modular) return;

                if (!ingredient.ConsumeProperties.Consume) __result = modular.IsUsable(inputStack);
                else if (GearRecipes.GetOp(recipe) == GearOp.Sharpen) __result = modular.CanSharpen(inputStack);
            }
        }

        [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.OnHeldUseStart))]
        private static class BrokenCannotBeUsed
        {
            private static bool Prefix(ItemSlot slot, EntityAgent byEntity, EnumHandInteract useType, bool firstEvent)
            {
                // Ctrl and shift still put it down
                if (useType != EnumHandInteract.HeldItemInteract || byEntity.Controls.CtrlKey || byEntity.Controls.ShiftKey) return true;
                if (ModularOf(slot?.Itemstack) is not { } modular) return true;

                EnumGearFault faults = modular.GetFaults(slot.Itemstack);
                if ((faults & EnumGearFault.Unusable) == 0) return true;

                if (firstEvent && byEntity.Api is ICoreClientAPI capi)
                {
                    string key = CollectibleBehaviorModularTool.FaultKey(faults);
                    capi.TriggerIngameError(modular, "modulargear-" + key, Lang.Get("modulargear:fix-" + key));
                }
                return false;
            }
        }

        // --- Shields and arrows ---

        /// <summary>Gives back part of the damage a split shield would have stopped.</summary>
        [HarmonyPatch(typeof(ModSystemWearableStats), "applyShieldProtection")]
        private static class SplitShieldBlocksLess
        {
            /// <summary>Counted before the hit, which may be the one that splits the shield.</summary>
            private static void Prefix(IPlayer player, out float __state) => __state = Protection(player);

            private static void Postfix(float damage, ref float __result, float __state)
            {
                if (__state < 1f) __result = damage - (damage - __result) * __state;
            }

            /// <summary>Vanilla doesn't say which of two shields stopped the blow, so they share the loss.</summary>
            private static float Protection(IPlayer player)
            {
                float sum = 0f;
                int shields = 0;
                foreach (ItemSlot slot in new[] { player.Entity.LeftHandItemSlot, player.Entity.RightHandItemSlot })
                {
                    ItemStack stack = slot?.Itemstack;
                    if (stack?.ItemAttributes?["shield"].Exists != true) continue;

                    shields++;
                    var modular = ModularOf(stack);
                    bool split = modular != null && (modular.GetFaults(stack) & EnumGearFault.Split) != 0;
                    sum += split ? modular.Setup.Tuning.SplitShieldProtection : 1f;
                }
                return shields == 0 ? 1f : sum / shields;
            }
        }

        /// <summary>A broken arrow leaves its head behind, to be put on a new shaft.</summary>
        [HarmonyPatch(typeof(EntityProjectileBase), "DamageProjectile")]
        private static class BrokenArrowLeavesHead
        {
            private static void Prefix(EntityProjectileBase __instance, out bool __state) => __state = __instance.Alive;

            private static void Postfix(EntityProjectileBase __instance, bool __state)
            {
                if (!__state || __instance.Alive || __instance.World.Side != EnumAppSide.Server) return;
                // Not for archers in the ruins, who would hand out metal with every hit
                if (__instance.FiredBy is not EntityPlayer) return;

                string code = __instance.ProjectileStack?.ItemAttributes?[ModularGearSystem.BrokenArrowAttribute].AsString();
                Item head = code == null ? null : __instance.World.GetItem(new AssetLocation(code));
                if (head != null) __instance.World.SpawnItemEntity(new ItemStack(head), __instance.Pos.XYZ);
            }
        }

        // --- Grinding wheel ---

        /// <summary>
        /// Vanilla blades also use the wheel, to trade a little edge for a critical hit bonus. They are only sharpened once
        /// clearly worn, or that trade would grind the blade away in circles.
        /// </summary>
        private static bool WantsWheel(ItemStack stack)
        {
            if (ModularOf(stack) is not { } modular || !modular.CanSharpen(stack)) return false;
            return !stack.Collectible.HasBehavior<CollectibleBehaviorSharpenable>() || modular.GetEdge(stack) < 0.9f;
        }

        /// <summary>A plain right click grinds any worn tool; vanilla only reaches the wheel with shift and a sword.</summary>
        [HarmonyPatch(typeof(BlockGrindingWheel), nameof(BlockGrindingWheel.OnBlockInteractStart))]
        private static class WheelAcceptsTools
        {
            private static bool Prefix(BlockGrindingWheel __instance, IPlayer byPlayer, BlockSelection blockSel, ref bool __result)
            {
                if (!WantsWheel(byPlayer.InventoryManager.ActiveHotbarSlot?.Itemstack)) return true;

                __result = __instance.GetBlockEntity<BlockEntityGrindingWheel>(blockSel.Position)?.OnInteractStart(byPlayer, blockSel) == true;
                return false;
            }
        }

        [HarmonyPatch(typeof(BlockEntityGrindingWheel), "canBuff")]
        private static class WheelKnowsTools
        {
            private static void Postfix(ItemSlot slot, ref bool __result)
            {
                ItemStack stack = slot?.Itemstack;
                if (ModularOf(stack) == null) return;

                if (WantsWheel(stack)) __result = true;
                else if (!stack.Collectible.HasBehavior<CollectibleBehaviorSharpenable>()) __result = false;
            }
        }

        /// <summary>
        /// Grinds the edge back on instead of vanilla's critical hit bonus, for the players whose tool needs it.
        /// They are hidden from the vanilla tick, which only knows swords.
        /// </summary>
        [HarmonyPatch(typeof(BlockEntityGrindingWheel), "checkIsGrinding")]
        private static class WheelSharpens
        {
            private static bool Prefix(BlockEntityGrindingWheel __instance, float dt, out Dictionary<string, float> __state)
            {
                __state = null;
                ICoreAPI api = __instance.Api;
                if (api.Side != EnumAppSide.Server || __instance.PlayersGrinding.Count == 0) return true;

                float speed = Math.Abs(__instance.GetBehavior<Vintagestory.GameContent.Mechanics.BEBehaviorMPConsumer>()?.TrueSpeed ?? 0f);
                foreach (string uid in __instance.PlayersGrinding.Keys.ToArray())
                {
                    IPlayer player = api.World.PlayerByUid(uid);
                    ItemSlot slot = player?.InventoryManager.ActiveHotbarSlot;
                    ItemStack stack = slot?.Itemstack;
                    if (ModularOf(stack) is not { } modular) continue;

                    bool sword = stack.Collectible.HasBehavior<CollectibleBehaviorSharpenable>();
                    if (sword && !WantsWheel(stack)) continue;

                    if (!modular.CanSharpen(stack) || !Equals(player.CurrentBlockSelection?.Position, __instance.Pos))
                    {
                        __instance.PlayersGrinding.Remove(uid);
                        continue;
                    }

                    GearTuning tuning = modular.Setup.Tuning;
                    // A sword would stop halfway, where it counts as sharp enough, so it is finished in one go
                    float share = sword && modular.GetEdge(stack) > 0.8f ? 1f : tuning.GrindingWheelPerSecond * speed * dt;
                    modular.Sharpen(stack, tuning.GrindingWheelLoss, share);
                    slot.MarkDirty();

                    __state ??= new Dictionary<string, float>();
                    __state[uid] = __instance.PlayersGrinding[uid] + dt;
                    __instance.PlayersGrinding.Remove(uid);
                }

                // With only tools at the wheel vanilla would take it for idle
                return __state == null || __instance.PlayersGrinding.Count > 0;
            }

            private static void Postfix(BlockEntityGrindingWheel __instance, Dictionary<string, float> __state)
            {
                if (__state == null) return;

                foreach (var (uid, seconds) in __state) __instance.PlayersGrinding[uid] = seconds;
                if (!__instance.Grinding)
                {
                    __instance.Grinding = true;
                    __instance.MarkDirty(true);
                }
            }
        }
    }
}
