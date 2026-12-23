using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace RoomsAndCellars
{
    /// <summary>
    /// Plants and hives get the bonus of where they stand: 5 degrees in a greenhouse as before, more with water jars,
    /// less under glass without walls.
    /// </summary>
    public static class GreenhousePatches
    {
        public const float GameBonus = 5f;

        /// <summary>Puts our bonus where the game adds its fixed 5 degrees.</summary>
        public static IEnumerable<CodeInstruction> ReplaceBonus(IEnumerable<CodeInstruction> code, MethodBase original)
        {
            int replaced = 0;
            var instructions = new List<CodeInstruction>(code);
            for (int i = 0; i < instructions.Count; i++)
            {
                CodeInstruction instruction = instructions[i];
                bool isAdded = i + 1 < instructions.Count && instructions[i + 1].opcode == OpCodes.Add;
                if (isAdded && instruction.opcode == OpCodes.Ldc_R4 && instruction.operand is GameBonus)
                {
                    replaced++;
                    yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction);
                    yield return CodeInstruction.Call(typeof(GreenhousePatches), nameof(BonusFor));
                    continue;
                }
                yield return instruction;
            }
            if (replaced != 1) throw new InvalidOperationException($"Expected one greenhouse bonus in {original.Name}, found {replaced}");
        }

        public static float BonusFor(BlockEntity be)
        {
            // The plants' room is the air above the soil.
            float bonus = RoomsSystem.Of(be.Api).GreenhouseBonus(be is BlockEntityBeehive ? be.Pos : be.Pos.UpCopy());
            return bonus > 0 ? bonus : GameBonus;
        }

        internal static void CorrectText(BlockEntity be, StringBuilder text)
        {
            string game = Lang.Get("greenhousetempbonus");
            float bonus = BonusFor(be);
            if (bonus != GameBonus) text.Replace(game, Lang.Get("roomsandcellars:glass-bonus", bonus));
        }
    }

    [HarmonyPatch(typeof(BlockEntityFastForwardGrowth))]
    public static class PlantPatch
    {
        [HarmonyPatch("Update"), HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Bonus(IEnumerable<CodeInstruction> code, MethodBase original) => GreenhousePatches.ReplaceBonus(code, original);

        [HarmonyPatch("GetRoomness"), HarmonyPostfix]
        public static void Roomness(BlockEntityFastForwardGrowth __instance, ref int __result)
        {
            __result = RoomsSystem.Of(__instance.Api).GreenhouseBonus(__instance.Pos.UpCopy()) > 0 ? 1 : __result;
        }
    }

    [HarmonyPatch(typeof(BlockEntityBeehive))]
    public static class BeehivePatch
    {
        [HarmonyPatch("TestHarvestable"), HarmonyTranspiler]
        public static IEnumerable<CodeInstruction> Bonus(IEnumerable<CodeInstruction> code, MethodBase original) => GreenhousePatches.ReplaceBonus(code, original);

        [HarmonyPatch("OnScanForEmptySkep"), HarmonyPostfix]
        public static void Roomness(BlockEntityBeehive __instance, ref float ___roomness)
        {
            if (RoomsSystem.Of(__instance.Api).GreenhouseBonus(__instance.Pos) > 0) ___roomness = 1;
        }

        [HarmonyPatch(nameof(BlockEntityBeehive.GetBlockInfo)), HarmonyPostfix]
        public static void Text(BlockEntityBeehive __instance, StringBuilder dsc) => GreenhousePatches.CorrectText(__instance, dsc);
    }

    [HarmonyPatch(typeof(FruitTreeRootBH), "getGreenhouseTempBonus")]
    public static class FruitTreePatch
    {
        public static void Postfix(FruitTreeRootBH __instance, ref float __result)
        {
            float bonus = RoomsSystem.Of(__instance.Api).GreenhouseBonus(__instance.Pos);
            if (bonus > 0) __result = bonus;
        }
    }

    [HarmonyPatch]
    public static class PlantTextPatch
    {
        public static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(BlockEntitySoilNutrition), nameof(BlockEntity.GetBlockInfo));
            yield return AccessTools.Method(typeof(BlockEntityWildFruitingBush), nameof(BlockEntity.GetBlockInfo));
        }

        public static void Postfix(BlockEntity __instance, StringBuilder dsc) => GreenhousePatches.CorrectText(__instance, dsc);
    }
}
