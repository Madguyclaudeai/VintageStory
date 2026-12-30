using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Skills
{
    /// <summary>
    /// Watches the vanilla systems on the server and reports finished work. The activities and their codes:
    /// break, harvest (ripe crop on farmland), forage (wild crop or bush), place, craft, smith, knap, clayform (item or block code);
    /// fire, smelt, cook, bake, barrel (what was made; pots of food are meal:recipe); charcoal (code "pit");
    /// kill, skin (wild), butcher (raised by players), milk (entity code); pan (block panned); prospect ("density" or "node"); explore ("land").
    /// </summary>
    public class Activities
    {
        /// <summary>Side of the squares of land that count as one new place.</summary>
        const int AreaSize = 128;
        const double NearbyRange = 12;

        readonly ICoreServerAPI sapi;
        readonly SkillsServer server;
        readonly ConditionalWeakTable<BlockEntity, string> lastUser = new();

        public Activities(ICoreServerAPI sapi, SkillsServer server, SkillsContent content)
        {
            this.sapi = sapi;
            this.server = server;
            sapi.Event.DidBreakBlock += OnBlockBroken;
            sapi.Event.DidPlaceBlock += OnBlockPlaced;
            sapi.Event.OnEntityDeath += OnEntityDeath;
            sapi.Event.RegisterGameTickListener(_ => Explore(), 3000);
            sapi.Event.RegisterEventBusListener(OnKnapped, 0.5, "onitemknapped");

            foreach (var rules in content.Rules.Where(rules => rules.Key.Contains(':')))
            {
                sapi.Event.RegisterEventBusListener((string name, ref EnumHandling handling, IAttribute data) => OnBusEvent(rules, data), 0.5, rules.Key);
            }
        }

        public static Activities On(ICoreAPI api) => api?.Side == EnumAppSide.Server ? SkillsSystem.Of(api)?.Server?.Activities : null;

        public void Did(string uid, string activity, CollectibleObject what, double quantity = 1)
        {
            if (what?.Code != null) server.Did(uid, activity, what.Code.ToString(), quantity);
        }

        public void Did(string uid, string activity, string code, double quantity = 1) => server.Did(uid, activity, code, quantity);

        public float Stat(string uid, string stat) => server.Stat(uid, stat);

        // ---- Who did it ----

        public void Used(BlockEntity be, IPlayer player)
        {
            if (player != null) lastUser.AddOrUpdate(be, player.PlayerUID);
        }

        /// <summary>Whoever last used this fire. After a restart nobody is known, so then it is the nearest player.</summary>
        public string UserOf(BlockEntity be)
        {
            if (lastUser.TryGetValue(be, out string uid)) return uid;
            var middle = be.Pos.ToVec3d().Add(0.5, 0.5, 0.5);
            return sapi.World.AllOnlinePlayers
                .Where(player => player.Entity != null && player.Entity.Pos.Dimension == be.Pos.dimension && player.Entity.Pos.SquareDistanceTo(middle) <= NearbyRange * NearbyRange)
                .MinBy(player => player.Entity.Pos.SquareDistanceTo(middle))?.PlayerUID;
        }

        // ---- Events ----

        void OnBlockBroken(IServerPlayer player, int oldBlockId, BlockSelection blockSel)
        {
            Block block = sapi.World.GetBlock(oldBlockId);
            if (player != null && block?.Code != null) Broke(player.PlayerUID, block, blockSel.Position);
        }

        public void Broke(string uid, Block block, BlockPos pos)
        {
            if (block is BlockCrop crop)
            {
                if (crop.CropProps == null || crop.CurrentStage() < crop.CropProps.GrowthStages) return;
                bool farmed = sapi.World.BlockAccessor.GetBlockEntity(pos.DownCopy()) is BlockEntityFarmland;
                Did(uid, farmed ? "harvest" : "forage", block);
                return;
            }
            Did(uid, "break", block);
        }

        void OnBlockPlaced(IServerPlayer player, int oldBlockId, BlockSelection blockSel, ItemStack withItemStack)
        {
            if (player != null) Did(player.PlayerUID, "place", sapi.World.BlockAccessor.GetBlock(blockSel.Position));
        }

        void OnEntityDeath(Entity entity, DamageSource damageSource)
        {
            if (entity is EntityPlayer or null || damageSource?.GetCauseEntity() is not EntityPlayer killer || IsRaised(entity)) return;
            // Tougher creatures are worth more
            float health = entity.GetBehavior<EntityBehaviorHealth>()?.MaxHealth ?? 0;
            if (health > 0) server.Did(killer.PlayerUID, "kill", entity.Code.ToString(), GameMath.Clamp(health / 10, 0.2f, 10));
        }

        /// <summary>Born from animals that players bred.</summary>
        public static bool IsRaised(Entity entity) => entity.WatchedAttributes.GetInt("generation") > 0;

        void OnKnapped(string eventName, ref EnumHandling handling, IAttribute data)
        {
            var tree = data as ITreeAttribute;
            ItemStack made = tree?.GetItemstack("itemstack");
            made?.ResolveBlockOrItem(sapi.World);
            if (made != null && sapi.World.GetEntityById(tree.GetLong("byentityid")) is EntityPlayer player) Did(player.PlayerUID, "knap", made.Collectible);
        }

        void OnBusEvent(IEnumerable<XpRule> rules, IAttribute data)
        {
            if (data is not ITreeAttribute tree) return;
            string uid = tree.GetString("playerUid");
            if (string.IsNullOrEmpty(uid)) return;
            foreach (XpRule rule in rules)
            {
                string code = string.Join("|", rule.CodeFrom.Select(key => tree.GetString(key, "")));
                bool wanted = rule.WhenAny.Length == 0 || rule.WhenAny.Any(key => tree.GetBool(key));
                if (wanted && rule.Fit(code) >= 0) server.Earn(uid, rule.Category, rule.Xp, rule.Task ?? rule.Activity + ":" + code, 1, rule.Free);
            }
        }

        void Explore()
        {
            foreach (IPlayer player in sapi.World.AllOnlinePlayers)
            {
                if (player.Entity?.Alive == true && player.Entity.Pos.Dimension == 0) Arrive(player.PlayerUID, player.Entity.Pos.AsBlockPos);
            }
        }

        public void Arrive(string uid, BlockPos pos)
        {
            SkillBook book = server.BookOf(uid);
            bool start = book.Visited.Count == 0;
            if (!book.Visited.Add(((long)(pos.X / AreaSize) << 32) | (uint)(pos.Z / AreaSize))) return;
            book.Dirty = true;
            if (!start) server.Did(uid, "explore", "land");
        }
    }

    // ---- Forming ----

    [HarmonyPatch(typeof(BlockEntityAnvil), nameof(BlockEntityAnvil.CheckIfFinished))]
    static class AnvilFinishPatch
    {
        const float VoxelsPerIngot = 42;

        static void Prefix(BlockEntityAnvil __instance, IPlayer byPlayer, out (SmithingRecipe recipe, ItemStack work) __state) =>
            __state = byPlayer == null || Activities.On(__instance.Api) == null ? default : (__instance.SelectedRecipe, __instance.WorkItemStack);

        static void Postfix(BlockEntityAnvil __instance, IPlayer byPlayer, (SmithingRecipe recipe, ItemStack work) __state)
        {
            ItemStack made = __state.recipe?.Output.ResolvedItemstack;
            if (made == null || __state.work == null || __instance.WorkItemStack != null) return;
            int voxels = __state.recipe.Voxels.Cast<bool>().Count(filled => filled);
            Activities activities = Activities.On(__instance.Api);
            activities.Did(byPlayer.PlayerUID, "smith", made.Collectible, Math.Max(0.5, voxels / VoxelsPerIngot));
            PerkEffects.RecoverMetal(__instance, byPlayer, __state.work, activities);
        }
    }

    [HarmonyPatch(typeof(BlockEntityClayForm), nameof(BlockEntityClayForm.CheckIfFinished))]
    static class ClayFinishPatch
    {
        static void Prefix(BlockEntityClayForm __instance, out ClayFormingRecipe __state) => __state = __instance.SelectedRecipe;

        static void Postfix(BlockEntityClayForm __instance, IPlayer byPlayer, ClayFormingRecipe __state)
        {
            if (__state == null || byPlayer == null || __instance.SelectedRecipe != null) return;
            Activities.On(__instance.Api)?.Did(byPlayer.PlayerUID, "clayform", __state.Output.ResolvedItemstack?.Collectible);
        }
    }

    [HarmonyPatch(typeof(GridRecipe), nameof(GridRecipe.ConsumeInput))]
    static class GridCraftPatch
    {
        static void Postfix(GridRecipe __instance, IPlayer byPlayer, bool __result)
        {
            if (__result) Activities.On(byPlayer?.Entity?.Api)?.Did(byPlayer.PlayerUID, "craft", __instance.Output?.ResolvedItemStack?.Collectible);
        }
    }

    [HarmonyPatch]
    static class BarrelPatch
    {
        // The game has a newer and an older form of this method. The barrel only has its own version of one of them.
        internal static System.Reflection.MethodBase TargetMethod() =>
            AccessTools.GetDeclaredMethods(typeof(BlockEntityBarrel)).Single(method => method.Name == nameof(BlockEntityBarrel.OnReceivedClientPacket));

        static void Prefix(BlockEntityBarrel __instance, out bool __state) => __state = __instance.Sealed;

        static void Postfix(BlockEntityBarrel __instance, IPlayer player, bool __state)
        {
            if (!__state && __instance.Sealed) Activities.On(__instance.Api)?.Did(player.PlayerUID, "barrel", __instance.CurrentRecipe?.Output?.ResolvedItemstack?.Collectible);
        }
    }

    // ---- Fire ----

    [HarmonyPatch(typeof(BlockEntityFirepit))]
    static class FirepitPatches
    {
        [HarmonyPostfix, HarmonyPatch(nameof(BlockEntityFirepit.OnPlayerRightClick))]
        static void AfterUse(BlockEntityFirepit __instance, IPlayer byPlayer) => Activities.On(__instance.Api)?.Used(__instance, byPlayer);

        [HarmonyPrefix, HarmonyPatch(nameof(BlockEntityFirepit.smeltItems))]
        static void BeforeSmelting(BlockEntityFirepit __instance, out ItemStack[] __state) =>
            __state = __instance.otherCookingSlots.Select(slot => slot.Itemstack).Prepend(__instance.outputStack).Prepend(__instance.inputStack).Select(stack => stack?.Clone()).ToArray();

        [HarmonyPostfix, HarmonyPatch(nameof(BlockEntityFirepit.smeltItems))]
        static void AfterSmelting(BlockEntityFirepit __instance, ItemStack[] __state)
        {
            Activities activities = Activities.On(__instance.Api);
            string uid = activities?.UserOf(__instance);
            ItemStack input = __state?[0], output = __instance.outputStack;
            if (uid == null || input == null) return;

            if (input.Collectible is BlockCookingContainer)
            {
                if (output?.Collectible is BlockCookedContainerBase)
                {
                    double servings = output.Attributes.GetDecimal("quantityServings");
                    activities.Did(uid, "cook", "meal:" + output.Attributes.GetString("recipeCode"), servings);
                    PerkEffects.AddServings(__instance.Api.World, output, activities.Stat(uid, SkillStats.MealServings));
                }
                else
                {
                    // Recipes such as glue leave their product in the pot
                    ItemStack product = ((InventorySmelting)__instance.Inventory).CookingSlots.FirstOrDefault(slot => !slot.Empty)?.Itemstack;
                    activities.Did(uid, "cook", product?.Collectible);
                }
            }
            else if (input.Collectible is BlockSmeltingContainer)
            {
                ItemStack metal = output?.Attributes.GetItemstack("output");
                metal?.ResolveBlockOrItem(__instance.Api.World);
                activities.Did(uid, "smelt", metal?.Collectible, (output?.Attributes.GetInt("units") ?? 0) / 100.0);
            }
            else
            {
                ItemStack product = input.Collectible.CombustibleProps?.SmeltedStack?.ResolvedItemstack;
                if (product != null) Made(activities, uid, product.Collectible, product.StackSize);
                else WithTool(activities, uid, __instance, __state);
            }
        }

        static void Made(Activities activities, string uid, CollectibleObject what, double quantity) =>
            activities.Did(uid, what.NutritionProps != null ? "cook" : "smelt", what, quantity);

        /// <summary>
        /// Something of another mod that stays on the fire and cooks what is in the cooking slots, such as the spit and the pan of Food and Cooking.
        /// What it made is either in the output slot or lies where the raw food was.
        /// </summary>
        static void WithTool(Activities activities, string uid, BlockEntityFirepit firepit, ItemStack[] before)
        {
            ItemStack output = firepit.outputStack, outputBefore = before[1];
            int added = (output?.StackSize ?? 0) - (output?.Collectible == outputBefore?.Collectible ? outputBefore?.StackSize ?? 0 : 0);
            if (added > 0) Made(activities, uid, output.Collectible, added);

            ItemSlot[] slots = firepit.otherCookingSlots;
            for (int i = 0; i < slots.Length && i + 2 < before.Length; i++)
            {
                ItemStack now = slots[i].Itemstack, raw = before[i + 2];
                if (now != null && raw != null && now.Collectible != raw.Collectible) Made(activities, uid, now.Collectible, now.StackSize);
            }
        }
    }

    [HarmonyPatch(typeof(BlockEntityOven))]
    static class OvenPatches
    {
        [HarmonyPostfix, HarmonyPatch(nameof(BlockEntityOven.OnInteract))]
        static void AfterUse(BlockEntityOven __instance, IPlayer byPlayer) => Activities.On(__instance.Api)?.Used(__instance, byPlayer);

        [HarmonyPrefix, HarmonyPatch("IncrementallyBake")]
        static void BeforeBaking(BlockEntityOven __instance, int slotIndex, out CollectibleObject __state) => __state = __instance.Inventory[slotIndex].Itemstack?.Collectible;

        [HarmonyPostfix, HarmonyPatch("IncrementallyBake")]
        static void AfterBaking(BlockEntityOven __instance, int slotIndex, CollectibleObject __state)
        {
            CollectibleObject now = __instance.Inventory[slotIndex].Itemstack?.Collectible;
            if (now == null || now == __state) return;
            Activities activities = Activities.On(__instance.Api);
            activities?.Did(activities.UserOf(__instance), "bake", now);
        }
    }

    [HarmonyPatch(typeof(BlockEntityPitKiln), nameof(BlockEntityPitKiln.OnFired))]
    static class PitKilnPatch
    {
        static readonly FieldInfo StartedBy = AccessTools.Field(typeof(BEBehaviorBurning), "startedByPlayerUid");

        static void Prefix(BlockEntityPitKiln __instance, out CollectibleObject[] __state) =>
            __state = __instance.Inventory.Select(slot => slot.Itemstack?.Collectible).ToArray();

        static void Postfix(BlockEntityPitKiln __instance, CollectibleObject[] __state)
        {
            Activities activities = Activities.On(__instance.Api);
            // The fire is out by now, and the block may have become ground storage that took over the pots
            InventoryBase inventory = __instance.Api.World.BlockAccessor.GetBlockEntity<BlockEntityGroundStorage>(__instance.Pos)?.Inventory ?? __instance.Inventory;
            string uid = (string)StartedBy.GetValue(__instance.GetBehavior<BEBehaviorBurning>());
            if (activities == null || string.IsNullOrEmpty(uid)) return;
            for (int i = 0; i < Math.Min(__state.Length, inventory.Count); i++)
            {
                ItemStack now = inventory[i].Itemstack;
                if (now != null && now.Collectible != __state[i]) activities.Did(uid, "fire", now.Collectible, now.StackSize);
            }
        }
    }

    [HarmonyPatch(typeof(BlockEntityCharcoalPit), "ConvertPit")]
    static class CharcoalPitPatch
    {
        const int Reach = 11;
        const double FullPile = 8;
        static readonly AccessTools.FieldRef<BlockEntityCharcoalPit, string> StartedBy = AccessTools.FieldRefAccess<BlockEntityCharcoalPit, string>("startedByPlayerUid");
        static readonly MethodInfo SetEfficiency = AccessTools.PropertySetter(typeof(BlockEntityCharcoalPit), "PitEfficiency");
        static readonly MethodInfo GetEfficiency = AccessTools.PropertyGetter(typeof(BlockEntityCharcoalPit), "PitEfficiency");

        static int CharcoalNear(BlockEntityCharcoalPit pit)
        {
            int layers = 0;
            pit.Api.World.BlockAccessor.WalkBlocks(pit.Pos.AddCopy(-Reach, -Reach, -Reach), pit.Pos.AddCopy(Reach, Reach, Reach), (block, x, y, z) =>
            {
                if (block.Id != 0 && block.Code.Path.StartsWith("charcoalpile-", StringComparison.Ordinal) && int.TryParse(block.LastCodePart(), out int height)) layers += height;
            });
            return layers;
        }

        static void Prefix(BlockEntityCharcoalPit __instance, out (string uid, int before) __state)
        {
            __state = default;
            Activities activities = Activities.On(__instance.Api);
            string uid = StartedBy(__instance);
            if (activities == null || string.IsNullOrEmpty(uid)) return;
            __state = (uid, CharcoalNear(__instance));
            float efficiency = (float)GetEfficiency.Invoke(__instance, null);
            SetEfficiency.Invoke(__instance, new object[] { efficiency * activities.Stat(uid, SkillStats.CharcoalYield) });
        }

        static void Postfix(BlockEntityCharcoalPit __instance, (string uid, int before) __state)
        {
            if (__state.uid == null) return;
            // Nothing changes while part of the pile isn't loaded; the pit then tries again
            float bonus = Activities.On(__instance.Api).Stat(__state.uid, SkillStats.CharcoalYield);
            SetEfficiency.Invoke(__instance, new object[] { (float)GetEfficiency.Invoke(__instance, null) / bonus });
            Activities.On(__instance.Api).Did(__state.uid, "charcoal", "pit", (CharcoalNear(__instance) - __state.before) / FullPile);
        }
    }

    // ---- Land and animals ----

    [HarmonyPatch(typeof(BlockBehaviorHarvestable), nameof(BlockBehaviorHarvestable.OnBlockInteractStop))]
    static class HarvestablePatch
    {
        static void Prefix(IWorldAccessor world, BlockSelection blockSel, out Block __state) => __state = blockSel == null ? null : world.BlockAccessor.GetBlock(blockSel.Position);

        static void Postfix(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, Block __state)
        {
            if (__state != null && world.BlockAccessor.GetBlock(blockSel.Position) != __state) Activities.On(world.Api)?.Did(byPlayer.PlayerUID, "forage", __state);
        }
    }

    [HarmonyPatch(typeof(BEBehaviorFruitingBush), nameof(BEBehaviorFruitingBush.OnBlockInteractStop))]
    static class FruitingBushPatch
    {
        static void Prefix(BEBehaviorFruitingBush __instance, out bool __state) => __state = __instance.BState.Growthstate == EnumFruitingBushGrowthState.Ripe;

        static void Postfix(BEBehaviorFruitingBush __instance, IPlayer byPlayer, bool __state)
        {
            if (__state && __instance.BState.Growthstate != EnumFruitingBushGrowthState.Ripe) Activities.On(__instance.Api)?.Did(byPlayer.PlayerUID, "forage", __instance.Block);
        }
    }

    [HarmonyPatch(typeof(EntityBehaviorHarvestable), nameof(EntityBehaviorHarvestable.SetHarvested))]
    static class SkinPatch
    {
        static void Prefix(EntityBehaviorHarvestable __instance, out bool __state) => __state = __instance.IsHarvested;

        static void Postfix(EntityBehaviorHarvestable __instance, IPlayer byPlayer, bool __state)
        {
            Entity animal = __instance.entity;
            if (__state || byPlayer == null || animal.Alive) return;
            Activities.On(animal.Api)?.Did(byPlayer.PlayerUID, Activities.IsRaised(animal) ? "butcher" : "skin", animal.Code.ToString());
        }
    }

    [HarmonyPatch(typeof(ItemProspectingPick))]
    static class ProspectingPatches
    {
        [HarmonyPostfix, HarmonyPatch("PrintProbeResults")]
        static void AfterDensity(IWorldAccessor world, IServerPlayer splr) => Activities.On(world.Api)?.Did(splr.PlayerUID, "prospect", "density");

        [HarmonyPrefix, HarmonyPatch("ProbeBlockNodeMode")]
        static void BeforeNode(IWorldAccessor world, BlockSelection blockSel, out bool __state) =>
            __state = world.BlockAccessor.GetBlock(blockSel.Position).Attributes?["propickable"].AsBool() == true;

        [HarmonyPostfix, HarmonyPatch("ProbeBlockNodeMode")]
        static void AfterNode(IWorldAccessor world, Entity byEntity, bool __state)
        {
            if (__state && byEntity is EntityPlayer player) Activities.On(world.Api)?.Did(player.PlayerUID, "prospect", "node");
        }
    }

    [HarmonyPatch(typeof(BlockPan), "CreateDrop")]
    static class PanPatch
    {
        static void Postfix(EntityAgent byEntity, string fromBlockCode)
        {
            if (byEntity is EntityPlayer player) Activities.On(player.Api)?.Did(player.PlayerUID, "pan", fromBlockCode);
        }
    }
}
