using System;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace TechWeb
{
    /// <summary>What a device does to the space around it. Read from the block's "field" attribute.</summary>
    public class FieldProps
    {
        public float StabilityRadius;
        /// <summary>Added to temporal stability (vanilla's surface is about 1, drain starts below 1).</summary>
        public float StabilityBonus;
        public float PreserveRadius;
        /// <summary>How fast food in containers spoils, 1 being normal.</summary>
        public float SpoilRate = 1;
    }

    /// <summary>All working devices of one side. The game asks for stability off the main thread, so changes swap the array.</summary>
    public class FieldRegistry
    {
        BlockEntityField[] fields = Array.Empty<BlockEntityField>();

        public void Add(BlockEntityField field)
        {
            if (!fields.Contains(field)) fields = fields.Append(field).ToArray();
        }

        public void Remove(BlockEntityField field) => fields = fields.Where(other => other != field).ToArray();

        /// <summary>The strongest device counts; they don't add up.</summary>
        public float StabilityBonusAt(double x, double y, double z)
        {
            float best = 0;
            foreach (BlockEntityField field in fields)
            {
                float bonus = field.Props.StabilityBonus * field.Strength;
                if (bonus > best && field.Reaches(x, y, z, field.Props.StabilityRadius)) best = bonus;
            }
            return best;
        }

        public float SpoilRateAt(BlockPos pos)
        {
            float best = 1;
            foreach (BlockEntityField field in fields)
            {
                float rate = GameMath.Mix(1, field.Props.SpoilRate, field.Strength);
                if (rate < best && field.Reaches(pos.X + 0.5, pos.InternalY + 0.5, pos.Z + 0.5, field.Props.PreserveRadius)) best = rate;
            }
            return best;
        }
    }

    /// <summary>A device with a field that is always on, such as the stillness lamp.</summary>
    public class BlockEntityField : BlockEntity
    {
        public FieldProps Props { get; private set; } = new();

        /// <summary>0 to 1.</summary>
        public virtual float Strength => 1;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            Props = Block.Attributes?["field"].AsObject<FieldProps>() ?? new FieldProps();
            TechWebSystem.Of(api).Fields.Add(this);
        }

        public bool Reaches(double x, double y, double z, float radius)
        {
            double dx = x - Pos.X - 0.5, dy = y - Pos.InternalY - 0.5, dz = z - Pos.Z - 0.5;
            return dx * dx + dy * dy + dz * dz <= radius * radius;
        }

        void Leave()
        {
            if (Api != null) TechWebSystem.Of(Api)?.Fields.Remove(this);
        }

        public override void OnBlockRemoved()
        {
            base.OnBlockRemoved();
            Leave();
        }

        public override void OnBlockUnloaded()
        {
            base.OnBlockUnloaded();
            Leave();
        }
    }

    /// <summary>
    /// Comes after anything else that changes stability, such as temporal scars. A patch instead of the
    /// OnGetTemporalStability event, because only the last subscriber's answer counts there and vanilla uses it itself.
    /// </summary>
    [HarmonyPatch(typeof(SystemTemporalStability), nameof(SystemTemporalStability.GetTemporalStability), typeof(double), typeof(double), typeof(double))]
    static class StabilityPatch
    {
        static readonly AccessTools.FieldRef<SystemTemporalStability, ICoreAPI> Api = AccessTools.FieldRefAccess<SystemTemporalStability, ICoreAPI>("api");

        [HarmonyPriority(Priority.Low)]
        static void Postfix(SystemTemporalStability __instance, double x, double y, double z, ref float __result)
        {
            if (Api(__instance) is not ICoreAPI api) return;
            float bonus = TechWebSystem.Of(api)?.Fields.StabilityBonusAt(x, y, z) ?? 0;
            // Never above what vanilla itself can reach
            if (bonus > 0) __result = Math.Max(__result, Math.Min(1.5f, __result + bonus));
        }
    }

    [HarmonyPatch]
    static class SpoilPatch
    {
        static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.DeclaredMethod(typeof(InventoryBase), nameof(InventoryBase.GetTransitionSpeedMul));
            yield return AccessTools.DeclaredMethod(typeof(InventoryGeneric), nameof(InventoryBase.GetTransitionSpeedMul));
        }

        static void Postfix(InventoryBase __instance, EnumTransitionType transType, ref float __result)
        {
            // Only food standing in the world: a player's own inventories have no position
            if (transType != EnumTransitionType.Perish || __instance.Pos == null || __instance.Api == null) return;
            __result *= TechWebSystem.Of(__instance.Api)?.Fields.SpoilRateAt(__instance.Pos) ?? 1;
        }
    }
}
