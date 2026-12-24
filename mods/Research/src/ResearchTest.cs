using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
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
    /// <summary>/research test: runs from the server console without a player. PASS/FAIL lines are tagged [researchtest] in the server log.</summary>
    public class ResearchTest
    {
        const string Uid = "research-selftest", FarUid = "research-selftest-away";
        const int Height = 40;

        readonly ICoreServerAPI sapi;
        readonly ResearchSystem system;
        readonly BlockPos origin;
        int passed, failed;

        ResearchServer Server => system.Server;
        KnowledgeBook Book => Server.BookOf(Uid);

        public ResearchTest(ICoreServerAPI sapi, ResearchSystem system)
        {
            this.sapi = sapi;
            this.system = system;
            origin = sapi.World.DefaultSpawnPosition.AsBlockPos.AddCopy(0, Height, 0);
        }

        public TextCommandResult Start()
        {
            // With no player online, the chunks would unload within seconds
            int size = GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority(origin.X / size - 1, origin.Z / size - 1, origin.X / size + 1, origin.Z / size + 1, new ChunkLoadOptions
            {
                KeepLoaded = true,
                OnLoaded = () => sapi.Event.RegisterCallback(_ => Run(), 1000)
            });
            return TextCommandResult.Success("Self test started; see [researchtest] lines in the log.");
        }

        void Run()
        {
            Server.Forget(Uid);
            Server.Forget(FarUid);
            Server.Observers.TestObservers.Clear();
            Server.Observers.TestObservers[Uid] = origin;

            Section("content", Content);
            Section("knowledge", Knowledge);
            Section("shapes", Shapes);
            Section("surface", Surface);
            Section("examine", Examine);
            Section("player patches", PlayerPatches);
            Section("heat", Heat);
            Section("alloy", Alloy);
            Section("lab", Lab);
            Section("item text", ItemText);
            Section("pit kiln", PitKiln);
            Section("charcoal", CharcoalStart);
        }

        void Section(string name, Action run)
        {
            try { run(); }
            catch (Exception e) { Check(name + " ran", false, (e.InnerException ?? e).ToString()); }
        }

        void Check(string what, bool ok, object detail = null)
        {
            if (ok) passed++; else failed++;
            sapi.Logger.Notification("[researchtest] {0} {1}{2}", ok ? "PASS" : "FAIL", what, detail == null ? "" : " (" + detail + ")");
        }

        ItemStack Item(string code, int size = 1) => new(sapi.World.GetItem(new AssetLocation(code)) ?? throw new Exception("no item " + code), size);
        Block BlockOf(string code) => sapi.World.GetBlock(new AssetLocation(code)) ?? throw new Exception("no block " + code);

        // ---- Sections ----

        void Content()
        {
            Check("pages and observations loaded", system.Content.Pages.Count >= 7 && system.Content.Observations.Count >= 10, system.Content.Pages.Count + " pages, " + system.Content.Observations.Count + " observations");
            var keys = system.Content.Pages.SelectMany(page => page.Sections.SelectMany(section => new[] { section.Text, section.Hint }).Append(page.Title))
                .Concat(system.Content.Observations.Select(observation => observation.Text))
                .Concat(new[] { "sealed", "leaking", "done" }.Select(stage => "research:log-charcoalpit-" + stage))
                .Concat(new[] { "fired", "exposed", "wentout" }.Select(stage => "research:log-pitkiln-" + stage))
                .Concat(system.Content.Tests.SelectMany(test => new[] { test.PartName, test.RestName }))
                .Concat(LabTexts)
                .Concat(Enum.GetNames<EnumTool>().Select(tool => "research:tool-" + tool.ToLowerInvariant()));
            var missing = keys.Where(key => key != null && !Lang.HasTranslation(key)).ToList();
            Check("every text exists", missing.Count == 0, string.Join(", ", missing));
            var open = system.Content.Pages.Where(page => page.IsUnlocked(new KnowledgeBook())).Select(page => page.Code);
            Check("a new player only knows how to study", string.Join(",", open) == "studying", string.Join(",", open));
            Check("death setting is off by default", sapi.World.Config.GetString("researchDeathLoss", "off") == "off");
        }

        void Knowledge()
        {
            var book = new KnowledgeBook();
            book.Learn(new Fact("item:game:ingot-tin", "heat", null, 100));
            book.Learn(new Fact("item:game:ingot-tin", "heat", null, 200, 300));
            bool ignored = book.Learn(new Fact("item:game:ingot-tin", "heat", null, 150, 350)) == null;
            Fact fact = book.Get("item:game:ingot-tin", "heat");
            Check("ranges only narrow", ignored && fact.Low == 200 && fact.High == 300, fact.Low + " to " + fact.High);

            book.Record(new ExperimentEntry { Process = "x", Outcome = "y", Args = new[] { "1" } });
            var copy = SerializerUtil.Deserialize<KnowledgeBook>(SerializerUtil.Serialize(book));
            Check("a book survives saving", copy.Facts.Count == 1 && copy.Get("item:game:ingot-tin", "heat").High == 300 && copy.Experiments.Count == 1);

            var config = SerializerUtil.Deserialize<ResearchConfig>(SerializerUtil.Serialize(new ResearchConfig { FreeKnapping = false, KnappingHints = HintStrength.Off }));
            Check("switched-off settings reach the client", !config.FreeKnapping && config.KnappingHints == HintStrength.Off && config.ReplaceHandbook);

            var tree = new TreeAttribute();
            tree.SetString("playerUid", Uid);
            tree.SetString("subject", "item:othermod:thing");
            tree.SetString("property", "special");
            tree.SetDouble("low", 5);
            sapi.Event.PushEvent("research:learn", tree);
            // Told once for a new fact, again when it narrows, and not when nothing was learned
            var told = new List<string>();
            EventBusListenerDelegate listener = (string name, ref EnumHandling handling, IAttribute data) =>
            {
                var t = (ITreeAttribute)data;
                told.Add(t.GetString("playerUid") == FarUid ? t.GetString("subject") + "|" + t.GetString("property") + "|" + t.GetBool("isNew") + "|" + t.GetBool("narrowed") : "wrong player");
            };
            sapi.Event.RegisterEventBusListener(listener, 0.5, "research:learned");
            Server.Learn(FarUid, new Fact("test:told", "heat", null, 100));
            Server.Learn(FarUid, new Fact("test:told", "heat", null, 200));
            Server.Learn(FarUid, new Fact("test:told", "heat", null, 150));
            Server.Learn(FarUid, new Fact("test:told", "drops", "a"));
            Server.Learn(FarUid, new Fact("test:told", "drops", "b"));
            sapi.Event.UnregisterEventBusListener(listener);
            Server.Forget(FarUid);
            Check("other mods hear what was learned", string.Join(",", told) == "test:told|heat|True|False,test:told|heat|False|True,test:told|drops|True|False,test:told|drops|False|False", string.Join(",", told));

            Check("other mods can teach through an event", Book.Get("item:othermod:thing", "special")?.Low == 5);

            for (int i = 0; i < 400; i++) Server.Learn(FarUid, new Fact("test:" + i, "handled"));
            int lost = Server.ForgetSome(FarUid, 0.25);
            Check("dying can cost some knowledge", lost is > 50 and < 150 && Server.BookOf(FarUid).Facts.Count == 400 - lost, lost + " of 400");
            Server.ForgetSome(FarUid, 1);
            Check("dying can cost all knowledge", Server.BookOf(FarUid).Facts.Count == 0);

            Server.Save();
            byte[] saved = sapi.WorldManager.SaveGame.GetData("research:" + Uid);
            Check("books are stored in the savegame", saved != null && SerializerUtil.Deserialize<KnowledgeBook>(saved).Knows("item:othermod:thing", "special"));
        }

        static bool[,] FreshStone()
        {
            var voxels = new bool[16, 16];
            for (int x = 3; x <= 12; x++) for (int z = 3; z <= 12; z++) voxels[x, z] = true;
            return voxels;
        }

        void Shapes()
        {
            var shapes = FreeKnapping.ShapesFor(sapi, Item("flint"));
            Check("flint has six shapes", shapes.Count == 6, string.Join(", ", shapes.Select(shape => shape.Key + " " + shape.Count + "/" + shape.PieceCount)));

            foreach (KnapShape goal in shapes)
            {
                // Someone who knows every other shape and chips from the outside in, with the shape in the middle of the stone and turned every way it fits
                int done = 0, tries = 0, strikes = 0;
                foreach (VoxelPattern pattern in goal.Orientations)
                {
                    tries++;
                    var voxels = FreshStone();
                    var keep = pattern.Cells().Select(cell => (cell.x + 8 - pattern.Width / 2, cell.z + 8 - pattern.Depth / 2)).ToHashSet();
                    bool KnowsOthers(string key) => key != goal.Key;
                    string made = null;
                    foreach (var (x, z) in OutsideIn(keep))
                    {
                        if (!voxels[x, z]) continue;
                        strikes++;
                        KnapGrid.Chip(voxels, x, z, shapes);
                        KnapMatch match = KnapGrid.Nearest(voxels, shapes, KnowsOthers);
                        if (match?.Complete(KnowsOthers(match.Shape.Key)) != true) continue;
                        made = match.Shape.Key;
                        break;
                    }
                    if (made == goal.Key) done++;
                }
                Check("can discover " + goal.Key, done == tries, done + " of " + tries + " ways round, about " + strikes / tries + " strikes");
            }

            KnapMatch start = KnapGrid.Nearest(FreshStone(), shapes, _ => false);
            Check("a fresh stone is not a tool yet", start != null && !start.Complete(false), FreeKnapping.DescribeMatch(start, HintStrength.Strong, 0, -1));

            var crumbs = new bool[16, 16];
            crumbs[8, 8] = true;
            Check("a crumb is ruined", KnapGrid.Nearest(crumbs, shapes, _ => false) == null);

            // Two rows too wide on the east side: looking north that is on the right, looking south on the left
            KnapShape hoe = shapes.First(shape => shape.Key == "hoehead");
            var wide = new bool[16, 16];
            for (int x = 6; x <= 9; x++) for (int z = 4; z <= 9; z++) wide[x, z] = true;
            var others = shapes.Where(shape => shape == hoe).ToList();
            KnapMatch wideMatch = KnapGrid.Nearest(wide, others, _ => false);
            string north = FreeKnapping.DescribeMatch(wideMatch, HintStrength.Strong, 0, -1), south = FreeKnapping.DescribeMatch(wideMatch, HintStrength.Strong, 0, 1);
            string right = Lang.Get("research:knap-side-right"), left = Lang.Get("research:knap-side-left");
            Check("hints turn with the player", wideMatch.ExtraX > 0 ? north.Contains(right) && south.Contains(left) : north.Contains(left) && south.Contains(right), north);
        }

        static IEnumerable<(int x, int z)> OutsideIn(HashSet<(int, int)> keep) =>
            from x in Enumerable.Range(3, 10)
            from z in Enumerable.Range(3, 10)
            where !keep.Contains((x, z))
            orderby -Math.Max(Math.Abs(x - 7.5), Math.Abs(z - 7.5))
            select (x, z);

        void Surface()
        {
            BlockPos pos = origin.AddCopy(0, 0, 0);
            sapi.World.BlockAccessor.SetBlock(BlockOf("rock-granite").Id, pos.DownCopy());
            sapi.World.BlockAccessor.SetBlock(BlockOf("knappingsurface").Id, pos);
            var surface = (BlockEntityKnappingSurface)sapi.World.BlockAccessor.GetBlockEntity(pos);
            surface.BaseMaterial = Item("flint");
            Check("an unpicked surface is free to chip", FreeKnapping.IsFree(surface));

            KnapShape axe = FreeKnapping.ShapesFor(sapi, surface.BaseMaterial).First(shape => shape.Key == "axehead");
            var keep = new HashSet<(int, int)>();
            for (int x = 0; x < 16; x++) for (int z = 0; z < 16; z++) if (axe.Recipe.Voxels[x, 0, z]) keep.Add((x, z));

            string made = null;
            EventBusListenerDelegate listener = (string name, ref EnumHandling handling, IAttribute data) => made ??= ((ITreeAttribute)data).GetItemstack("itemstack")?.Collectible.Code.ToString();
            sapi.Event.RegisterEventBusListener(listener, 0.5, "onitemknapped");
            foreach (var (x, z) in OutsideIn(keep))
            {
                if (sapi.World.BlockAccessor.GetBlockEntity(pos) != surface) break;
                FreeKnapping.Strike(surface, null, new Vec3i(x, 0, z));
            }
            sapi.Event.UnregisterEventBusListener(listener);
            bool gone = sapi.World.BlockAccessor.GetBlock(pos).Id == 0;
            Check("chipping in the world makes a tool head", gone && made != null, made);
            Server.Observers.LearnShape(Uid, Item("axehead-flint"));
            Check("the shape is remembered for every stone", Book.Knows(Subjects.KnapShape("axehead"), "known"));
        }

        void Examine()
        {
            Server.Examine(Uid, Item("flint").Collectible);
            Server.Examine(Uid, Item("stone-chalk").Collectible);
            Server.Examine(Uid, Item("firewood").Collectible);
            Server.Examine(Uid, BlockOf("loosestones-granite-free"));
            Check("flint flakes", Book.Knows("item:game:flint", "observed/flakes") && !Book.Knows("item:game:flint", "observed/crumbles"));
            Check("chalk crumbles", Book.Knows("item:game:stone-chalk", "observed/crumbles") && !Book.Knows("item:game:stone-chalk", "observed/flakes"));
            Check("firewood burns and stacks", Book.Knows("item:game:firewood", "observed/burns") && Book.Knows("item:game:firewood", "observed/firewood"));
            Check("loose stones noticed", Book.Knows("block:game:loosestones-granite-free", "observed/loosestones"));
            Check("the stone page opened", system.Content.Pages.First(page => page.Code == "flaking").IsUnlocked(Book));
        }

        /// <summary>Just enough of a player for the vanilla methods below. Built from the game's own class, because part of IPlayer is internal and can't be implemented here.</summary>
        IPlayer PlayerStub(EntityPlayer body)
        {
            Assembly game = sapi.World.GetType().Assembly;
            Type dataType = game.GetType("Vintagestory.Server.ServerWorldPlayerData", true), playerType = game.GetType("Vintagestory.Server.ServerPlayer", true);
            object data = RuntimeHelpers.GetUninitializedObject(dataType), player = RuntimeHelpers.GetUninitializedObject(playerType);
            AccessTools.Field(dataType, "PlayerUID").SetValue(data, Uid);
            AccessTools.Field(dataType, "Entityplayer").SetValue(data, body);
            AccessTools.Field(playerType, "worlddata").SetValue(player, data);
            return (IPlayer)player;
        }

        void PlayerPatches()
        {
            var body = new EntityPlayer { Api = sapi, World = sapi.World };
            body.WatchedAttributes.SetString("playerUID", Uid);
            IPlayer player = PlayerStub(body);

            // A real recipe consumed the way the crafting grid does it
            GridRecipe recipe = sapi.World.GridRecipes.First(r => r.Output.ResolvedItemStack?.Collectible.Code.Path == "knife-generic-flint");
            var grid = Enumerable.Range(0, 9).Select(_ => (ItemSlot)new DummySlot()).ToArray();
            for (int i = 0; i < recipe.ResolvedIngredients.Length; i++)
            {
                CraftingRecipeIngredient ingredient = recipe.ResolvedIngredients[i];
                if (ingredient == null) continue;
                ItemStack stack = ingredient.ResolvedItemStack?.Clone() ?? new ItemStack(sapi.World.Collectibles.First(c => c.Code != null && ingredient.SatisfiesAsIngredient(new ItemStack(c))));
                grid[i / recipe.Width * 3 + i % recipe.Width].Itemstack = stack;
            }
            bool crafted = recipe.ConsumeInput(player, grid, 3);
            Fact made = Book.Facts.Values.FirstOrDefault(fact => fact.Subject == "item:game:knife-generic-flint" && fact.Property.StartsWith("crafted/"));
            Check("crafting is noted with its ingredients", crafted && made != null, made?.Value);
            Check("the handle page has its answer", system.Content.Pages.First(page => page.Code == "hafting").UnlockedSections(Book) == 2);

            var food = new DummySlot(Item("fruit-blueberry"));
            // This body has no hunger or connection, so vanilla's part of the method gives up; the note is made before that
            try { AccessTools.Method(typeof(CollectibleObject), "tryEatStop").Invoke(food.Itemstack.Collectible, new object[] { 1f, food, body }); }
            catch (TargetInvocationException e) when (e.InnerException is NullReferenceException) { }
            Check("eating is noted", Book.Get("item:game:fruit-blueberry", "eaten")?.Value.StartsWith("Fruit/") == true, Book.Get("item:game:fruit-blueberry", "eaten")?.Value);
        }

        BlockEntityFirepit Firepit(int x)
        {
            BlockPos pos = origin.AddCopy(x, 0, 3);
            sapi.World.BlockAccessor.SetBlock(BlockOf("rock-granite").Id, pos.DownCopy());
            sapi.World.BlockAccessor.SetBlock(BlockOf("firepit-extinct").Id, pos);
            return (BlockEntityFirepit)sapi.World.BlockAccessor.GetBlockEntity(pos);
        }

        static string Crucible(IWorldAccessor world) => world.Blocks.First(block => block is BlockSmeltingContainer && block.Code.Path.StartsWith("crucible-")).Code.ToString();

        void Heat()
        {
            BlockEntityFirepit firepit = Firepit(0);
            firepit.igniteWithFuel(Item("charcoal"));
            Check("fuel is noted", Book.Get("item:game:charcoal", "fuel")?.Value == "high/medium", Book.Get("item:game:charcoal", "fuel")?.Value);

            firepit.inputSlot.Itemstack = new ItemStack(BlockOf(Crucible(sapi.World)));
            firepit.otherCookingSlots[0].Itemstack = Item("nugget-nativecopper", 20);
            firepit.InputStackTemp = 930;
            firepit.heatInput(0.01f);
            Fact heat = Book.Get("item:game:nugget-nativecopper", "heat");
            Check("copper unmelted at 930 is a lower bound", heat?.Low == 900 && heat.High == null, heat == null ? null : JournalText(heat));

            firepit.InputStackTemp = 1130;
            firepit.smeltItems();
            heat = Book.Get("item:game:nugget-nativecopper", "heat");
            Check("melting it closes the range around 1084", heat.Low == 900 && heat.High == 1150, JournalText(heat));
            Check("what it melts into is noted", Book.Get("item:game:nugget-nativecopper", "becomes/crucible")?.Value == "item:game:ingot-copper", Book.Get("item:game:nugget-nativecopper", "becomes/crucible")?.Value);

            // The same reading by someone with a sharper eye: twice the precision, half the steps
            var usual = Server.Observers.PrecisionOf;
            Server.Observers.PrecisionOf = _ => 2;
            firepit = Firepit(6);
            firepit.inputSlot.Itemstack = new ItemStack(BlockOf(Crucible(sapi.World)));
            firepit.otherCookingSlots[0].Itemstack = Item("nugget-nativecopper", 20);
            firepit.InputStackTemp = 1080;
            firepit.heatInput(0.01f);
            firepit.InputStackTemp = 1090;
            firepit.smeltItems();
            Server.Observers.PrecisionOf = usual;
            heat = Book.Get("item:game:nugget-nativecopper", "heat");
            Check("precision sharpens heat readings", heat.Low == 1075 && heat.High == 1100, JournalText(heat));
            Check("precision is normal unless something raises it", new EntityStats(new EntityPlayer { World = sapi.World, Api = sapi }).GetBlended(Observers.PrecisionStat) == 1);

            // Too hot, but not finished melting: the note must stay below the real point of 232
            firepit = Firepit(2);
            firepit.inputSlot.Itemstack = new ItemStack(BlockOf(Crucible(sapi.World)));
            firepit.otherCookingSlots[0].Itemstack = Item("ingot-tin");
            firepit.InputStackTemp = 600;
            firepit.heatInput(0.01f);
            heat = Book.Get("item:game:ingot-tin", "heat");
            Check("a reading is never wrong", heat?.Low == 200, heat == null ? null : JournalText(heat));

            Server.Observers.TestObservers[FarUid] = origin.AddCopy(100, 0, 0);
            firepit.InputStackTemp = 600;
            firepit.smeltItems();
            Check("only people nearby learn from a fire", Book.Get("item:game:ingot-tin", "heat").High == 600 && Server.BookOf(FarUid).Facts.Count == 0);
        }

        static string JournalText(Fact heat) => ThingPage.DescribeHeat(heat);

        void Alloy()
        {
            BlockEntityFirepit firepit = Firepit(4);
            firepit.inputSlot.Itemstack = new ItemStack(BlockOf(Crucible(sapi.World)));
            firepit.otherCookingSlots[0].Itemstack = Item("nugget-nativecopper", 18);
            firepit.otherCookingSlots[1].Itemstack = Item("nugget-cassiterite", 2);
            firepit.InputStackTemp = 1100;
            firepit.smeltItems();
            string mix = Book.Get("item:game:ingot-tinbronze", "alloyed")?.Value;
            Check("an alloy's mix is noted", mix == "item:game:ingot-copper=90,item:game:ingot-tin=10", mix);
        }

        static readonly string[] LabTexts = new[]
        {
            "title", "running", "need-fuel", "need-sample", "need-metals", "fire-weak", "notrunning", "heat-cold", "heat-early", "heat-spent", "heat-sharp", "heat-late", "poured", "mark-unpoured", "mark-wrong", "mark-right",
            "strike-0", "strike-1", "strike-2", "strike-3", "bend-0", "bend-1", "bend-2", "bend-3"
        }.Select(key => "research:lab-" + key).Append("research:log-bar").ToArray();

        void Lab()
        {
            Server.Forget(Uid);
            LabTestDef heat = system.Content.HeatTest, mix = system.Content.Tests.Find(test => test.Code == "tinbronze");
            var recipe = sapi.World.GridRecipes.FirstOrDefault(r => r.Output.ResolvedItemStack?.Collectible.Code.ToString() == "research:lab-north");
            Check("the bench has a recipe", recipe != null);

            // Whatever the timing and luck, the range holds the true point; later calls give wider ones; repeating narrows
            var random = new Random(1);
            bool honest = true;
            foreach (double melt in new double[] { 232, 600, 1084, 1200 })
            {
                for (int i = 0; i < 2000; i++)
                {
                    var (l, h) = LabRules.Judge(heat, melt + random.NextDouble() * 400 - 150, melt, 1 + random.Next(3), random.NextDouble());
                    honest &= (l == null || l < melt) && (h == null || h > melt);
                }
            }
            Check("a heat test never gives a wrong range", honest);
            double Average(double late) => Enumerable.Range(0, 500).Average(_ => { var (l, h) = LabRules.Judge(heat, 1084 + late, 1084, 1, random.NextDouble()); return h.Value - l.Value; });
            Check("sloppy timing gives a wide range", Average(5) < 40 && Average(100) > 200, Math.Round(Average(5)) + " and " + Math.Round(Average(100)) + " degrees");

            BlockPos pos = origin.AddCopy(4, 0, 4);
            sapi.World.BlockAccessor.SetBlock(BlockOf("research:lab-north").Id, pos);
            var bench = sapi.World.BlockAccessor.GetBlockEntity(pos) as BlockEntityLab;
            Check("the bench can be placed", bench != null);
            const string copper = "item:game:nugget-nativecopper";
            void Fill(string fuel, string one, string two = null)
            {
                bench.Inventory[0].Itemstack = fuel == null ? null : Item(fuel, 10);
                bench.Inventory[1].Itemstack = one == null ? null : Item(one, 60);
                bench.Inventory[2].Itemstack = two == null ? null : Item(two, 60);
            }

            Fill(null, "nugget-nativecopper");
            string noFuel = bench.StartHeat(Uid).Text;
            Fill("charcoal", "flint");
            Check("no fire without fuel and something that melts", noFuel.EndsWith("need-fuel") && bench.StartHeat(Uid).Text.EndsWith("need-sample") && bench.Inventory[0].StackSize == 10);

            // As a player with a slow, a cheating and a good hand would do it. The clock is moved instead of waiting.
            LabReply Test(double calledAt, double seconds)
            {
                HeatRun run = bench.StartHeat(Uid).Run;
                run.StartedMs -= (long)(seconds * 1000);
                return bench.EndHeat(Uid, calledAt);
            }
            Fill("firewood", "nugget-nativecopper");
            LabReply reply = Test(5000, 60);
            Check("firewood can't melt copper, and that is a finding", reply.Text.EndsWith("heat-spent") && Book.Get(copper, "heat")?.Low == 700 && Book.Get(copper, "heat").High == null, LabRules.Text(reply.Text, reply.Args));
            Fill("charcoal", "nugget-nativecopper");
            Check("a call hotter than the fire can be yet is not believed", Test(1100, 0).Text.EndsWith("heat-early") && Book.Get(copper, "heat").High == null);
            Test(900, 30);
            Check("calling too early still raises the lower end", Book.Get(copper, "heat").Low == 900);
            reply = Test(1180, 30);
            Fact first = Book.Get(copper, "heat").Clone();
            LabReply sharp = null;
            for (int i = 0; i < 6; i++) sharp = Test(1086, 30);
            Fact last = Book.Get(copper, "heat");
            Check("repeating a test narrows it", first.High - first.Low > 50 && last.High - last.Low <= 25 && last.Low < 1084 && last.High > 1084, JournalText(first) + " Then: " + JournalText(last));
            Check("the player is told how it went", reply.Text.EndsWith("heat-late") && sharp.Text.EndsWith("heat-sharp"), LabRules.Text(sharp.Text, sharp.Args));
            Check("tests use up samples and fuel", bench.Inventory[1].StackSize == 60 - 9 && bench.Inventory[0].StackSize == 1, bench.Inventory[1].StackSize + " and " + bench.Inventory[0].StackSize);

            // The bronze puzzle
            AlloyRecipe bronze = LabRules.RecipeOf(sapi, mix);
            var right = LabRules.Shares(bronze, mix);
            Check("the right shares come from the game", right == (8, 12), right.ToString());
            var good = Enumerable.Range(1, mix.MaxShare).Where(s => LabRules.Clues(mix, s, right) == (2, 1)).ToList();
            Check("only the right shares are hard and bend well", good.SequenceEqual(new[] { 8, 9, 10, 11, 12 }), string.Join(",", good));
            bool alone = Enumerable.Range(1, mix.MaxShare).Any(s => LabRules.Clues(mix, s, right).strike == 2 && !good.Contains(s)) && Enumerable.Range(1, mix.MaxShare).Any(s => LabRules.Clues(mix, s, right).bend == 1 && !good.Contains(s));
            Check("neither clue is enough alone", alone);

            Fill("charcoal", "nugget-nativecopper", "nugget-malachite");
            string sameMetal = bench.PourBar(Uid, 10).Text;
            Fill("firewood", "nugget-cassiterite", "nugget-nativecopper");
            Check("a bar needs two metals and enough heat", sameMetal.EndsWith("need-metals") && bench.PourBar(Uid, 10).Text.EndsWith("fire-weak") && bench.Inventory[1].StackSize == 60);
            Fill("charcoal", "nugget-cassiterite", "nugget-nativecopper");
            reply = bench.PourBar(Uid, 25);
            Check("too much tin snaps", reply.Strike == 4 && reply.Bend == 4, LabRules.Text(reply.Text, reply.Args));
            string wrong = bench.MarkAnswer(Uid, 25).Text, guess = bench.MarkAnswer(Uid, 10).Text;
            Check("a wrong or untried answer teaches nothing", wrong.EndsWith("mark-wrong") && guess.EndsWith("mark-unpoured") && !Book.Matches("*|share/*"));
            bench.PourBar(Uid, 10);
            reply = bench.MarkAnswer(Uid, 10);
            Fact tin = Book.Get(mix.Alloy, "share/" + mix.Part);
            Check("the right answer gives the real range", tin?.Low == 8 && tin.High == 12 && Book.Get(mix.Alloy, "share/item:game:ingot-copper")?.Low == 88, LabRules.Text(reply.Text, reply.Args));
            ExperimentEntry note = Book.Experiments.Last();
            Check("bars stay in the notes and cost metal", Book.Experiments.Count == 2 && bench.Inventory[1].StackSize == 58 && bench.Inventory[0].StackSize == 8, LabRules.Text(note.Outcome, note.Args));
            var sent = SerializerUtil.Deserialize<LabReply>(SerializerUtil.Serialize(bench.StartHeat(Uid)));
            Check("a lit fire reaches the player's screen", sent.Run?.MeltsAt > 0 && sent.Run.SoftensAt < sent.Run.MeltsAt);
            Check("calls and shares reach the server", SerializerUtil.Deserialize<double>(SerializerUtil.Serialize(1084.5)) == 1084.5 && SerializerUtil.Deserialize<int>(SerializerUtil.Serialize(12)) == 12);
        }

        void ItemText()
        {
            string Text(string code, KnowledgeBook book)
            {
                var slot = new DummySlot(Item(code));
                var text = new StringBuilder();
                slot.Itemstack.Collectible.GetHeldItemInfo(slot, text, sapi.World, false);
                if (book != null) HeldInfoPatch.HideMeltingPoint(text, sapi.World, slot.Itemstack, book);
                return text.ToString();
            }
            const string copper = "nugget-nativecopper", subject = "item:game:nugget-nativecopper";
            var book = new KnowledgeBook();
            string vanilla = Text(copper, null), unknown = Text(copper, book);
            Check("a melting point is hidden until found out", vanilla.Contains("1084") && !unknown.Contains("1084") && unknown.Contains(Lang.Get("research:held-melts-unknown")), unknown.Trim().Replace("\r", "").Replace("\n", " / "));
            book.Learn(new Fact(subject, "heat", null, 900));
            string above = Text(copper, book);
            book.Learn(new Fact(subject, "heat", null, null, 1100));
            string between = Text(copper, book);
            Check("item text shows what was found out", above.Contains(Lang.Get("research:held-melts-above", 900)) && between.Contains(Lang.Get("research:held-melts-between", 900, 1100)), Lang.Get("research:held-melts-between", 900, 1100));
            Check("the rest of the text stays", unknown.Replace(Lang.Get("research:held-melts-unknown"), Lang.Get("game:smeltpoint-smelt", 1084)) == vanilla);

            // No metal, ore or other smeltable may still give its number away
            var leaks = sapi.World.Items.Where(item => item?.Code != null && item.CombustibleProps is { MeltingPoint: > 0, SmeltingType: EnumSmeltType.Smelt })
                .Where(item => Text(item.Code.ToString(), new KnowledgeBook()).Contains(Lang.Get("game:smeltpoint-smelt", item.CombustibleProps.MeltingPoint))).Select(item => item.Code.Path).ToList();
            int smeltable = sapi.World.Items.Count(item => item?.Code != null && item.CombustibleProps is { MeltingPoint: > 0, SmeltingType: EnumSmeltType.Smelt });
            Check("no smeltable item gives its melting point away", smeltable > 20 && leaks.Count == 0, smeltable + " items" + (leaks.Count > 0 ? ": " + string.Join(", ", leaks.Take(8)) : ""));
            var patched = HarmonyLib.Harmony.GetPatchInfo(AccessTools.Method(typeof(CollectibleObject), nameof(CollectibleObject.GetHeldItemInfo)));
            Check("the item text is watched", patched?.Owners.Contains("research") == true);
            Check("hiding melting points can be switched off", !SerializerUtil.Deserialize<ResearchConfig>(SerializerUtil.Serialize(new ResearchConfig { HideMeltingPoints = false })).HideMeltingPoints && new ResearchConfig().HideMeltingPoints);
        }

        void PitKiln()
        {
            Block raw = sapi.World.Blocks.First(block => block.Code != null && block.Code.Path.StartsWith("bowl-") && block.Code.Path.EndsWith("-raw") && block.CombustibleProps?.SmeltedStack != null);
            for (int i = 0; i < 2; i++)
            {
                bool open = i == 1;
                BlockPos pos = origin.AddCopy(i * 4, 0, -4);
                foreach (BlockFacing face in BlockFacing.HORIZONTALS.Append(BlockFacing.DOWN))
                {
                    if (!open || face != BlockFacing.EAST) sapi.World.BlockAccessor.SetBlock(BlockOf("rock-granite").Id, pos.AddCopy(face));
                }
                sapi.World.BlockAccessor.SetBlock(BlockOf("pitkiln").Id, pos);
                var kiln = (BlockEntityPitKiln)sapi.World.BlockAccessor.GetBlockEntity(pos);
                kiln.Inventory[0].Itemstack = new ItemStack(raw);
                kiln.OnFired();
            }
            Check("a good kiln fires the clay", Book.Knows(Subjects.Of(raw), "becomes/pitkiln") && Book.Knows("process:pitkiln", "fired"), Book.Get(Subjects.Of(raw), "becomes/pitkiln")?.Value);
            Check("a kiln with an open side is a finding too", Book.Knows("process:pitkiln", "exposed"));
        }

        void CharcoalStart()
        {
            BlockEntityCharcoalPit good = Pit(origin.AddCopy(-6, 0, 0), false), leaking = Pit(origin.AddCopy(-6, 0, 6), true);
            // Started by someone who then walks away: they still get to know how it went
            AccessTools.Field(typeof(BlockEntityCharcoalPit), "startedByPlayerUid").SetValue(good, FarUid);
            good.IgniteNow();
            leaking.IgniteNow();
            sapi.World.Calendar.Add(1);
            sapi.Event.RegisterCallback(_ =>
            {
                Check("a covered pile seals", Book.Knows("process:charcoalpit", "sealed"));
                Check("an open pile leaks", Book.Knows("process:charcoalpit", "leaking"));
                sapi.World.Calendar.Add(19);
                sapi.Event.RegisterCallback(_ => Section("charcoal end", CharcoalEnd), 4500);
            }, 7500);
        }

        BlockEntityCharcoalPit Pit(BlockPos pos, bool open)
        {
            IBlockAccessor blocks = sapi.World.BlockAccessor;
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -2; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                        blocks.SetBlock(BlockOf("rock-granite").Id, pos.AddCopy(dx, dy, dz));
            if (open) blocks.SetBlock(0, pos.AddCopy(1, -1, 0));

            BlockPos pile = pos.DownCopy();
            ItemStack wood = Item("firewood", 32);
            blocks.SetBlock(BlockOf("groundstorage").Id, pile);
            var storage = (BlockEntityGroundStorage)blocks.GetBlockEntity(pile);
            storage.ForceStorageProps(wood.Collectible.GetBehavior<CollectibleBehaviorGroundStorable>().StorageProps);
            storage.Inventory[0].Itemstack = wood;

            blocks.SetBlock(BlockOf("charcoalpit").Id, pos);
            return (BlockEntityCharcoalPit)blocks.GetBlockEntity(pos);
        }

        void CharcoalEnd()
        {
            ExperimentEntry last = Book.Experiments.LastOrDefault(entry => entry.Outcome.EndsWith("charcoalpit-done"));
            Check("the finished pit is written down", last != null && last.Args[0] == "32" && int.Parse(last.Args[1]) is >= 4 and <= 8, last == null ? null : Lang.Get(last.Outcome, last.Args));
            Check("whoever lit it learns the result from afar", Server.BookOf(FarUid).Knows("process:charcoalpit", "done") && !Server.BookOf(FarUid).Knows("process:charcoalpit", "leaking"));

            Server.Observers.TestObservers.Clear();
            Server.Forget(Uid);
            Server.Forget(FarUid);
            sapi.Logger.Notification("[researchtest] {0}: {1} passed, {2} failed", failed == 0 ? "ALL PASS" : "FAILED", passed, failed);
        }
    }
}
