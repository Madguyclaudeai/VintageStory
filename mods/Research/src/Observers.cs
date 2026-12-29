using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>Watches the vanilla systems on the server and turns what players do and see into facts.</summary>
    public class Observers
    {
        readonly ICoreServerAPI sapi;
        readonly ResearchServer server;
        readonly ConditionalWeakTable<BlockEntity, StrongBox<long>> lastReading = new();

        /// <summary>Stand-in observers for tests without a player.</summary>
        public readonly Dictionary<string, BlockPos> TestObservers = new();

        public Observers(ICoreServerAPI sapi, ResearchServer server)
        {
            this.sapi = sapi;
            this.server = server;
            PrecisionOf = PrecisionFromStats;
            sapi.Event.PlayerNowPlaying += WatchInventory;
            sapi.Event.DidBreakBlock += OnBlockBroken;
            sapi.Event.OnEntityDeath += OnCreatureDied;
            sapi.Event.RegisterEventBusListener(OnKnapped, 0.5, "onitemknapped");
        }

        /// <summary>Players close enough to see what happens at a position.</summary>
        public IEnumerable<string> Near(BlockPos pos)
        {
            int range = server.Config.ObserveRange;
            foreach (IPlayer player in sapi.World.AllOnlinePlayers)
            {
                if (player.Entity?.Alive != true || player.WorldData.CurrentGameMode == EnumGameMode.Spectator) continue;
                if (player.Entity.Pos.Dimension == pos.dimension && player.Entity.Pos.SquareDistanceTo(pos.X + 0.5, pos.Y + 0.5, pos.Z + 0.5) <= range * range) yield return player.PlayerUID;
            }
            foreach (var (uid, at) in TestObservers)
            {
                if (at.DistanceTo(pos) <= range) yield return uid;
            }
        }

        /// <summary>True at most once every two seconds for each fire, so that readings stay cheap.</summary>
        public bool TimeForReading(BlockEntity be)
        {
            var last = lastReading.GetValue(be, _ => new StrongBox<long>(long.MinValue));
            long now = sapi.World.ElapsedMilliseconds;
            if (last.Value != long.MinValue && now - last.Value < 2000) return false;
            last.Value = now;
            return true;
        }

        // ---- Handling things ----

        void WatchInventory(IServerPlayer player)
        {
            foreach (string name in new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName })
            {
                if (player.InventoryManager.GetOwnInventory(name) is not InventoryBase inventory) continue;
                inventory.SlotModified += slotId =>
                {
                    if (slotId >= 0 && slotId < inventory.Count) OnHandled(player, inventory[slotId].Itemstack);
                };
                foreach (ItemSlot slot in inventory) OnHandled(player, slot.Itemstack);
            }
        }

        void OnHandled(IServerPlayer player, ItemStack stack)
        {
            if (stack?.Collectible?.Code == null || player.WorldData.CurrentGameMode == EnumGameMode.Creative) return;
            Handle(player.PlayerUID, stack.Collectible);
            // Carrying a bucket of water is as close as anyone gets to holding water
            if (stack.Collectible is BlockLiquidContainerBase container && container.GetContent(stack)?.Collectible is { Code: not null } liquid) Handle(player.PlayerUID, liquid);
        }

        readonly HashSet<string> noticed = new();
        /// <summary>After losing knowledge, things can strike a player anew.</summary>
        public void ForgetNoticed() => noticed.Clear();

        /// <summary>Picking something up gives a first idea of it.</summary>
        public void Handle(string uid, CollectibleObject thing)
        {
            // Bags change all the time, so each thing is only looked at once a session
            string subject = Subjects.Of(thing);
            if (!noticed.Add(uid + "|" + subject)) return;
            server.Learn(uid, new Fact(subject, "handled"));
            server.Notice(uid, thing);
        }

        // ---- Creatures ----

        void OnCreatureDied(Entity creature, DamageSource source)
        {
            if (creature is EntityPlayer || source?.GetCauseEntity() is not EntityPlayer player || player.Player?.WorldData.CurrentGameMode == EnumGameMode.Creative) return;
            Hunted(player.PlayerUID, creature.Code.ToString());
        }

        public void Hunted(string uid, string creature)
        {
            server.Learn(uid, new Fact(Subjects.Creature(creature), Subjects.Met));
            server.Learn(uid, new Fact(Subjects.Creature(creature), Subjects.Hunted));
        }

        // ---- Which tool suits what ----

        readonly Dictionary<EnumBlockMaterial, string> suited = new();
        /// <summary>A tool has to be at least this fast, and about as fast as the best, to be worth a thought.</summary>
        const float WorthwhileSpeed = 1.5f, NearBest = 0.8f;
        const int MaxTools = 2;

        /// <summary>The kinds of tool that break a material fastest, comma separated, or null if tools hardly matter.</summary>
        public string ToolsFor(EnumBlockMaterial material)
        {
            if (suited.TryGetValue(material, out string tools)) return tools;
            var best = sapi.World.Items.Where(item => item?.Tool != null && item.MiningSpeed != null && item.MiningSpeed.ContainsKey(material))
                .GroupBy(item => item.Tool.Value).Select(items => (tool: items.Key, speed: items.Max(item => item.MiningSpeed[material])))
                .Where(entry => entry.speed >= WorthwhileSpeed).OrderByDescending(entry => entry.speed).ToList();
            return suited[material] = best.Count == 0 ? null : string.Join(",", best.Where(entry => entry.speed >= best[0].speed * NearBest).Take(MaxTools).Select(entry => entry.tool.ToString().ToLowerInvariant()));
        }

        /// <summary>Breaking something gives an idea of the tool for it.</summary>
        public void NoticeTool(string uid, Block block)
        {
            // Some things only come loose with one tool, such as grass with a knife. Other plants break as fast by hand.
            string needed = block.Drops?.FirstOrDefault(drop => drop.Tool != null)?.Tool?.ToString().ToLowerInvariant();
            if ((needed ?? (block.BlockMaterial == EnumBlockMaterial.Plant ? null : ToolsFor(block.BlockMaterial))) is string tools) server.Learn(uid, new Fact(Subjects.Of(block), "suits", tools));
        }

        void OnBlockBroken(IServerPlayer player, int oldBlockId, BlockSelection blockSel)
        {
            if (player == null || player.WorldData.CurrentGameMode == EnumGameMode.Creative) return;
            Block block = sapi.World.GetBlock(oldBlockId);
            if (block?.Code == null) return;

            server.Notice(player.PlayerUID, block);
            NoticeTool(player.PlayerUID, block);

            EnumTool? tool = player.InventoryManager.ActiveTool;
            var drops = (block.Drops ?? Array.Empty<BlockDropItemStack>())
                .Where(drop => drop.ResolvedItemstack?.Collectible != null && (drop.Tool == null || drop.Tool == tool))
                .Select(drop => Subjects.Of(drop.ResolvedItemstack))
                .Distinct()
                .ToList();
            if (drops.Count == 0) return;

            // What needs a tool to come loose is noted separately, so breaking it by hand teaches nothing about it
            bool needsTool = block.Drops.Any(drop => drop.Tool != null && drop.Tool == tool);
            string property = needsTool ? "drops/" + tool.ToString().ToLowerInvariant() : "drops";
            server.Learn(player.PlayerUID, new Fact(Subjects.Of(block), property, string.Join(",", drops)));
        }

        // ---- Making things ----

        void OnKnapped(string eventName, ref EnumHandling handling, IAttribute data)
        {
            var tree = data as ITreeAttribute;
            ItemStack made = tree?.GetItemstack("itemstack");
            made?.ResolveBlockOrItem(sapi.World);
            if (made?.Collectible == null) return;
            if (sapi.World.GetEntityById(tree.GetLong("byentityid")) is EntityPlayer player) LearnShape(player.PlayerUID, made);
        }

        public void LearnShape(string uid, ItemStack made)
        {
            server.Learn(uid, new Fact(Subjects.KnapShape(made.Collectible.FirstCodePart()), "known", Subjects.Of(made)));
            server.Learn(uid, new Fact(Subjects.Of(made), "knapped"));
        }

        public void OnCrafted(string uid, ItemStack output, IEnumerable<ItemStack> ingredients)
        {
            // Sorted, so the same things laid out differently are one entry
            string used = string.Join(",", ingredients.Select(Subjects.Of).Distinct().OrderBy(code => code, StringComparer.Ordinal));
            if (used.Length == 0) return;

            string subject = Subjects.Of(output);
            KnowledgeBook book = server.BookOf(uid);
            string property = "crafted/" + ((uint)GameMath.DotNetStringHash(used)).ToString("x8");
            if (book.Knows(subject, property) || book.Facts.Values.Count(fact => fact.Subject == subject && fact.Property.StartsWith("crafted/", StringComparison.Ordinal)) >= 5) return;
            server.Learn(uid, new Fact(subject, property, used));
        }

        public void OnEaten(string uid, ItemStack food, FoodNutritionProperties nutrition)
        {
            server.Learn(uid, new Fact(Subjects.Of(food), "eaten", nutrition.FoodCategory + "/" + (nutrition.Satiety < 80 ? "little" : nutrition.Satiety < 200 ? "some" : "much")));
            if (nutrition.Health < 0) server.Learn(uid, new Fact(Subjects.Of(food), "harmful"));
        }

        // ---- Heat ----

        /// <summary>
        /// Notes that something at this temperature has or hasn't changed. Readings are judged by eye, so they are rounded
        /// outward, and are held on the correct side of the real point: a player never records something false.
        /// </summary>
        public void ReadHeat(BlockPos pos, ItemStack stack, float temperature, float changesAt, bool changed)
        {
            if (stack?.Collectible == null || changesAt <= 0) return;
            string subject = Subjects.Of(stack);
            foreach (string uid in Near(pos))
            {
                Fact fact = HeatReading(subject, temperature, changesAt, changed, HeatStepFor(PrecisionOf(uid)));
                if (fact != null) server.Learn(uid, fact);
            }
        }

        /// <summary>Player stat other mods can raise for sharper readings; 1 is normal, 2 halves the steps.</summary>
        public const string PrecisionStat = "researchPrecision";

        /// <summary>Replaced by the self test, which has no players.</summary>
        internal System.Func<string, double> PrecisionOf;

        double PrecisionFromStats(string uid) => sapi.World.PlayerByUid(uid)?.Entity?.Stats.GetBlended(PrecisionStat) ?? 1;

        double HeatStepFor(double precision)
        {
            double step = Math.Max(1, server.Config.HeatStep);
            if (precision <= 1) return step;
            // Whole fives keep the notes readable
            return Math.Min(step, Math.Max(5, Math.Round(step / precision / 5) * 5));
        }

        static Fact HeatReading(string subject, float temperature, float changesAt, bool changed, double step)
        {
            var fact = new Fact(subject, "heat");
            if (changed)
            {
                fact.High = Math.Ceiling(Math.Max(temperature, changesAt) / step) * step;
            }
            else
            {
                double low = Math.Floor(Math.Min(temperature, changesAt - 1) / step) * step;
                if (low < 100) return null;
                fact.Low = low;
            }
            return fact;
        }

        public void OnTransformed(BlockPos pos, ItemStack from, ItemStack to, string method)
        {
            if (from?.Collectible == null || to?.Collectible == null) return;
            foreach (string uid in Near(pos))
            {
                server.Learn(uid, new Fact(Subjects.Of(from), "becomes/" + method, Subjects.Of(to)));
                server.Learn(uid, new Fact(Subjects.Of(to), "madefrom/" + method, Subjects.Of(from)));
            }
        }

        public void OnAlloyed(BlockPos pos, ItemStack alloy, IEnumerable<(ItemStack metal, double units)> parts)
        {
            var shares = parts.GroupBy(part => Subjects.Of(part.metal)).Select(group => (subject: group.Key, units: group.Sum(part => part.units))).OrderByDescending(part => part.units).ToList();
            double total = shares.Sum(part => part.units);
            if (total <= 0) return;
            string mix = string.Join(",", shares.Select(part => part.subject + "=" + Math.Round(part.units / total * 100)));
            foreach (string uid in Near(pos)) server.Learn(uid, new Fact(Subjects.Of(alloy), "alloyed", mix));
        }

        public void OnFuelLit(BlockPos pos, ItemStack fuel, float temperature, float seconds)
        {
            string hot = temperature < 650 ? "low" : temperature < 1000 ? "medium" : "high";
            string lasts = seconds < 10 ? "short" : seconds < 60 ? "medium" : "long";
            foreach (string uid in Near(pos)) server.Learn(uid, new Fact(Subjects.Of(fuel), "fuel", hot + "/" + lasts));
        }

        // ---- Slow processes ----

        /// <summary>Records how an attempt went for whoever started it, wherever they are now, and anyone watching.</summary>
        public void OnProcess(BlockPos pos, string starterUid, string process, string stage, params string[] args)
        {
            var uids = new HashSet<string>(Near(pos));
            if (!string.IsNullOrEmpty(starterUid)) uids.Add(starterUid);
            foreach (string uid in uids)
            {
                server.Learn(uid, new Fact(Subjects.Process(process), stage));
                server.Record(uid, new ExperimentEntry { Process = process, Outcome = "research:log-" + process + "-" + stage, Args = args });
            }
        }
    }

    static class Watch
    {
        /// <summary>The observers for this block entity's world, or null on the client.</summary>
        public static Observers On(BlockEntity be) => be.Api?.Side == EnumAppSide.Server ? ResearchSystem.Of(be.Api)?.Server?.Observers : null;
    }

    [HarmonyPatch(typeof(GridRecipe), nameof(GridRecipe.ConsumeInput))]
    static class GridCraftPatch
    {
        static void Prefix(IPlayer byPlayer, ItemSlot[] inputSlots, out List<ItemStack> __state)
        {
            __state = byPlayer?.Entity?.Api.Side != EnumAppSide.Server ? null
                : inputSlots.Where(slot => slot?.Itemstack != null).Select(slot => slot.Itemstack.Clone()).ToList();
        }

        static void Postfix(GridRecipe __instance, IPlayer byPlayer, bool __result, List<ItemStack> __state)
        {
            ItemStack output = __instance.Output?.ResolvedItemStack;
            if (!__result || __state == null || output == null) return;
            ResearchSystem.Of(byPlayer.Entity.Api).Server.Observers.OnCrafted(byPlayer.PlayerUID, output, __state);
        }
    }

    [HarmonyPatch(typeof(CollectibleObject), "tryEatStop")]
    static class EatPatch
    {
        static void Prefix(CollectibleObject __instance, float secondsUsed, ItemSlot slot, EntityAgent byEntity)
        {
            if (byEntity is not EntityPlayer player || byEntity.World.Side != EnumAppSide.Server || secondsUsed < 0.95f || slot.Empty) return;
            FoodNutritionProperties nutrition = __instance.GetNutritionProperties(byEntity.World, slot.Itemstack, byEntity);
            if (nutrition != null) ResearchSystem.Of(byEntity.Api).Server.Observers.OnEaten(player.PlayerUID, slot.Itemstack, nutrition);
        }
    }

    [HarmonyPatch(typeof(BlockEntityFirepit))]
    static class FirepitPatches
    {
        static IEnumerable<ItemStack> Heated(BlockEntityFirepit firepit)
        {
            if (firepit.inputStack.Collectible is BlockSmeltingContainer crucible)
            {
                return crucible.GetIngredients(firepit.Api.World, (InventorySmelting)firepit.Inventory).Where(stack => stack != null);
            }
            return Open(firepit).Where(slot => !slot.Empty).Select(slot => slot.Itemstack).Prepend(firepit.inputStack);
        }

        /// <summary>The slots of something that food cooks on in the open, such as a spit or a pan. Nobody sees into a pot.</summary>
        static ItemSlot[] Open(BlockEntityFirepit firepit) => firepit.inputStack?.Collectible is null or BlockSmeltingContainer or BlockCookingContainer ? Array.Empty<ItemSlot>() : ((InventorySmelting)firepit.Inventory).CookingSlots;

        /// <summary>What the fire is about to change.</summary>
        class Heating
        {
            public List<ItemStack> Stacks;
            public float Temperature;
            public BlockSmeltingContainer Crucible;
            /// <summary>What lies on the spit or in the pan, slot by slot, and the finished food beside it.</summary>
            public ItemStack[] Open;
            public ItemStack Output;
        }

        static float ChangesAt(ItemStack stack) => stack.Collectible.CombustibleProps?.SmeltedStack == null ? 0 : stack.Collectible.CombustibleProps.MeltingPoint;

        [HarmonyPostfix, HarmonyPatch("heatInput")]
        static void AfterHeating(BlockEntityFirepit __instance)
        {
            Observers watch = Watch.On(__instance);
            if (watch == null || __instance.inputStack == null || !watch.TimeForReading(__instance)) return;
            float temperature = __instance.InputStackTemp;
            foreach (ItemStack stack in Heated(__instance)) watch.ReadHeat(__instance.Pos, stack, temperature, ChangesAt(stack), false);
        }

        [HarmonyPrefix, HarmonyPatch("smeltItems")]
        static void BeforeSmelting(BlockEntityFirepit __instance, out Heating __state)
        {
            __state = null;
            if (Watch.On(__instance) == null || __instance.inputStack == null) return;
            ItemSlot[] open = Open(__instance);
            __state = new Heating
            {
                Stacks = open.Length > 0 ? new() : Heated(__instance).Select(stack => stack.Clone()).ToList(),
                Temperature = __instance.InputStackTemp,
                Crucible = __instance.inputStack.Collectible as BlockSmeltingContainer,
                Open = open.Select(slot => slot.Itemstack?.Clone()).ToArray(),
                Output = __instance.outputStack?.Clone()
            };
        }

        [HarmonyPostfix, HarmonyPatch("smeltItems")]
        static void AfterSmelting(BlockEntityFirepit __instance, Heating __state)
        {
            Observers watch = Watch.On(__instance);
            if (watch == null || __state == null) return;
            if (__state.Open.Length > 0) AfterCooking(__instance, watch, __state);
            if (__instance.outputStack == null) return;

            var melted = new List<(ItemStack metal, double units)>();
            foreach (ItemStack stack in __state.Stacks)
            {
                CombustibleProperties props = stack.Collectible.CombustibleProps;
                ItemStack product = props?.SmeltedStack?.ResolvedItemstack;
                if (product == null) continue;
                watch.ReadHeat(__instance.Pos, stack, __state.Temperature, props.MeltingPoint, true);
                watch.OnTransformed(__instance.Pos, stack, product, __state.Crucible == null ? "fire" : "crucible");
                melted.Add((product, (double)stack.StackSize * product.StackSize / Math.Max(1, props.SmeltedRatio)));
            }

            AlloyRecipe alloy = __state.Crucible?.GetMatchingAlloy(__instance.Api.World, __state.Stacks.ToArray());
            if (alloy != null) watch.OnAlloyed(__instance.Pos, alloy.Output.ResolvedItemstack, melted);
        }

        /// <summary>On a spit or in a pan, every slot cooks for itself, or all of them together become a dish.</summary>
        static void AfterCooking(BlockEntityFirepit firepit, Observers watch, Heating before)
        {
            ItemSlot[] open = Open(firepit);
            var used = new List<ItemStack>();
            for (int i = 0; i < before.Open.Length; i++)
            {
                ItemStack raw = before.Open[i], now = i < open.Length ? open[i].Itemstack : null;
                if (raw == null) continue;
                CombustibleProperties props = raw.Collectible.CombustibleProps;
                if (now != null && now.Collectible != raw.Collectible && props?.SmeltedStack?.ResolvedItemstack?.Collectible == now.Collectible)
                {
                    watch.ReadHeat(firepit.Pos, raw, before.Temperature, props.MeltingPoint, true);
                    watch.OnTransformed(firepit.Pos, raw, now, "fire");
                }
                else if (now == null || now.Collectible == raw.Collectible && now.StackSize < raw.StackSize) used.Add(raw);
            }
            ItemStack dish = firepit.outputStack;
            if (used.Count == 0 || dish == null || before.Output?.Collectible == dish.Collectible && before.Output.StackSize >= dish.StackSize) return;
            foreach (string uid in watch.Near(firepit.Pos)) watch.OnCrafted(uid, dish, used);
        }

        [HarmonyPostfix, HarmonyPatch("igniteWithFuel")]
        static void AfterFuel(BlockEntityFirepit __instance, IItemStack stack)
        {
            Observers watch = Watch.On(__instance);
            if (watch != null && stack is ItemStack fuel) watch.OnFuelLit(__instance.Pos, fuel, __instance.maxTemperature, __instance.maxFuelBurnTime);
        }
    }

    [HarmonyPatch(typeof(BlockEntityForge), "OnCommonTick200ms")]
    static class ForgePatch
    {
        static void Postfix(BlockEntityForge __instance)
        {
            Observers watch = Watch.On(__instance);
            ItemStack work = __instance.WorkItemStack;
            if (watch == null || !__instance.IsBurning || work == null || !watch.TimeForReading(__instance)) return;
            CombustibleProperties props = work.Collectible.CombustibleProps;
            watch.ReadHeat(__instance.Pos, work, work.Collectible.GetTemperature(__instance.Api.World, work), props?.MeltingPoint ?? 0, false);
        }
    }

    [HarmonyPatch(typeof(BlockEntityPitKiln))]
    static class PitKilnPatches
    {
        const string Process = "pitkiln";
        static readonly MethodInfo IsValid = AccessTools.Method(typeof(BlockEntityPitKiln), "IsValidPitKiln");
        static readonly FieldInfo StartedBy = AccessTools.Field(typeof(BEBehaviorBurning), "startedByPlayerUid");

        static string Starter(BlockEntityPitKiln kiln) => (string)StartedBy.GetValue(kiln.GetBehavior<BEBehaviorBurning>());

        [HarmonyPrefix, HarmonyPatch("OnFired")]
        static void BeforeFired(BlockEntityPitKiln __instance)
        {
            Observers watch = Watch.On(__instance);
            if (watch == null) return;
            if (!(bool)IsValid.Invoke(__instance, null))
            {
                watch.OnProcess(__instance.Pos, Starter(__instance), Process, "exposed");
                return;
            }

            int fired = 0;
            for (int i = 0; i < 4; i++)
            {
                ItemStack raw = __instance.Inventory[i].Itemstack;
                ItemStack product = raw?.Collectible.CombustibleProps?.SmeltedStack?.ResolvedItemstack;
                if (product == null) continue;
                fired += raw.StackSize;
                watch.OnTransformed(__instance.Pos, raw, product, Process);
            }
            watch.OnProcess(__instance.Pos, Starter(__instance), Process, "fired", fired.ToString());
        }

        [HarmonyPrefix, HarmonyPatch("KillFire")]
        static void BeforeFireDies(BlockEntityPitKiln __instance, bool consumefuel)
        {
            if (!consumefuel && __instance.Lit) Watch.On(__instance)?.OnProcess(__instance.Pos, Starter(__instance), Process, "wentout");
        }
    }

    [HarmonyPatch(typeof(BlockEntityCharcoalPit))]
    static class CharcoalPitPatches
    {
        const string Process = "charcoalpit";
        static readonly AccessTools.FieldRef<BlockEntityCharcoalPit, EnumCharcoalPitState> State = AccessTools.FieldRefAccess<BlockEntityCharcoalPit, EnumCharcoalPitState>("state");
        static readonly AccessTools.FieldRef<BlockEntityCharcoalPit, string> StartedBy = AccessTools.FieldRefAccess<BlockEntityCharcoalPit, string>("startedByPlayerUid");
        static readonly MethodInfo WalkPit = AccessTools.Method(typeof(BlockEntityCharcoalPit), "WalkPit");
        static readonly FieldInfo DefaultCheck = AccessTools.Field(typeof(BlockEntityCharcoalPit), "defaultCheckAction");

        [HarmonyPrefix, HarmonyPatch("OnServerTick")]
        static void BeforeTick(BlockEntityCharcoalPit __instance, out EnumCharcoalPitState __state) => __state = State(__instance);

        [HarmonyPostfix, HarmonyPatch("OnServerTick")]
        static void AfterTick(BlockEntityCharcoalPit __instance, EnumCharcoalPitState __state)
        {
            EnumCharcoalPitState now = State(__instance);
            if (now == __state) return;
            string stage = now == EnumCharcoalPitState.Sealed ? "sealed" : "leaking";
            Watch.On(__instance)?.OnProcess(__instance.Pos, StartedBy(__instance), Process, stage);
        }

        [HarmonyPrefix, HarmonyPatch("ConvertPit")]
        static void BeforeConvert(BlockEntityCharcoalPit __instance, out (List<BlockPos> pile, int wood) __state)
        {
            var pile = new List<BlockPos>();
            int wood = 0;
            IBlockAccessor blocks = __instance.Api.World.BlockAccessor;
            WalkPit.Invoke(__instance, new object[]
            {
                (Action<BlockPos>)(pos =>
                {
                    pile.Add(pos.Copy());
                    wood += blocks.GetBlockEntity<BlockEntityGroundStorage>(pos)?.Inventory[0]?.StackSize ?? 0;
                }),
                DefaultCheck.GetValue(__instance)
            });
            __state = (pile, wood);
        }

        [HarmonyPostfix, HarmonyPatch("ConvertPit")]
        static void AfterConvert(BlockEntityCharcoalPit __instance, (List<BlockPos> pile, int wood) __state)
        {
            // The pit block itself turns into charcoal; if nothing changed, part of the pile wasn't loaded yet
            IBlockAccessor blocks = __instance.Api.World.BlockAccessor;
            if (blocks.GetBlock(__instance.Pos).Id == __instance.charcoalPitId) return;

            int charcoal = 0;
            foreach (BlockPos pos in __state.pile)
            {
                Block block = blocks.GetBlock(pos);
                if (block.Code.Path.StartsWith("charcoalpile-", StringComparison.Ordinal)) charcoal += block.LastCodePart().ToInt();
            }
            Watch.On(__instance)?.OnProcess(__instance.Pos, StartedBy(__instance), Process, "done", __state.wood.ToString(), charcoal.ToString());
        }
    }
}
