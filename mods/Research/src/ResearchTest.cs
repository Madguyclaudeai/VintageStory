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
            Section("world list", WorldList);
            Section("knowledge", Knowledge);
            Section("examine", Examine);
            Section("knapping", Knapping);
            Section("player patches", PlayerPatches);
            Section("heat", Heat);
            Section("spit", Spit);
            Section("alloy", Alloy);
            Section("lab", Lab);
            Section("ideas", Ideas);
            Section("library", LibraryRoom);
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
            var keys = system.Content.Pages.SelectMany(page => page.Sections.SelectMany(section => new[] { section.Text, section.Hint }.Concat(section.Swaps.SelectMany(swap => swap.Links.Values.Append(swap.Text)))).Append(page.Title))
                .Concat(system.Content.Observations.Select(observation => observation.Text))
                .Concat(new[] { "sealed", "leaking", "done" }.Select(stage => "research:log-charcoalpit-" + stage))
                .Concat(new[] { "fired", "exposed", "wentout" }.Select(stage => "research:log-pitkiln-" + stage))
                .Concat(system.Content.Tests.SelectMany(test => new[] { test.PartName, test.RestName }))
                .Concat(LabTexts)
                .Concat(system.Content.Pages.SelectMany(page => page.Links.Values))
                .Concat(new[] { "tab-new", "tab-news", "tab-read", "new-guides", "new-things", "new-make", "group-other", "tab-guides", "tab-bookmarks", "bookmark-add", "bookmark-remove", "craft-help", "tab-inventory", "cmd-journaltab", "tab-character", "charactertab-needs", "tab-map", "tab-lore", "window-out", "window-back", "sidetab-on", "sidetab-off", "sidetab-failed", "journaltab-unknown", "craft-ready", "craft-ready-none", "craft-almost", "craft-almost-none", "craft-bookmarked", "craft-kinds", "craft-count", "craft-litres", "craft-missing", "craft-missing-more", "craft-missing-litres", "craft-at-grid", "craft-at-bench", "craft-at-knapping", "craft-at-clayforming", "craft-at-smithing", "craft-at-barrel", "tab-all", "tab-handbook", "journal-get", "journal-pick", "page-log", "page-logquad", "page-debarkedlog", "page-leaves", "list-placed", "list-growing", "make-grid", "get-cast", "get-heated", "get-spit", "get-melted", "get-alloyed", "get-ground", "get-crushed", "get-aged", "get-blocks", "get-creatures", "get-nowhere", "get-grey", "tools-grey", "journal-kinds", "journal-kinds-all", "part-kinds", "part-rows", "part-more", "part-recipe", "part-drops", "part-sources", "part-uses", "part-burning", "part-block", "part-whole", "part-animal", "part-sorting", "sorting-place", "sorting-tab", "sorting-written", "creature-remains", "part-of", "part-parts", "page-mushroom", "page-flower", "page-fruittree", "page-remains", "part-item", "part-craft", "part-kindsmore", "part-readmore", "group-flora", "group-fauna", "group-geology", "group-food", "group-gear", "group-construction", "group-materials", "group-blocks", "part-burning-how", "part-hunt", "part-creatures", "journal-wiki", "make-knapping", "make-clayforming", "make-smithing", "make-barrel", "make-barrel-sealed", "page-unknown", "list-new", "tab-news", "tab-read", "page-links", "wiki-held", "wiki-unheld", "wiki-unheld-get", "wiki-unheld-break", "wiki-canmake", "wiki-mainuse", "wiki-mainuse-more", "wiki-mainuse-fire", "wiki-now", "wiki-now-1", "fit-hand", "tools-collect", "whole-bush", "get-plain", "get-about", "get-chance", "get-rare", "purpose-crop", "purpose-pick", "purpose-dig", "purpose-mine", "purpose-chop", "purpose-cut", "purpose-take", "crop-ripe", "crop-wait", "crop-break", "crop-gives-ripe", "crop-gives-stage", "crop-gives-early", "crop-gives-nothing", "crop-wild", "crop-grows", "nutrient-n", "nutrient-p", "nutrient-k", "whole-yes", "whole-some", "whole-loose", "whole-repaired", "whole-shatters", "whole-reeds", "whole-no", "whole-nothing", "get-line", "get-more", "get-break", "get-break-with", "get-pickup", "get-harvest", "get-harvest-with", "get-ripe", "get-cutting", "get-root", "fit-right", "fit-right-tier", "fit-works", "fit-loses", "fit-faster", "fit-several", "tool-hand" }.Select(key => "research:" + key))
                .Concat(system.Content.Categories.Select(category => category.Title)).Concat(system.Content.Questions.Select(question => question.Text))
                .Concat(new[] { "title", "tab-topics", "no-room", "no-shelves", "packed", "added", "about-title", "about-1", "about-count", "about-authors", "about-author", "questions-title", "questions-1", "questions-none", "things", "layout", "alloys", "bars", "open", "topics", "siblings", "written" }.Select(key => "research:library-" + key))
                .Concat(Enum.GetNames<EnumTool>().Select(tool => "research:tool-" + tool.ToLowerInvariant()));
            var missing = keys.Where(key => key != null && !Lang.HasTranslation(key)).ToList();
            Check("every text exists", missing.Count == 0, string.Join(", ", missing));
            var open = system.Content.Pages.Where(page => page.IsUnlocked(new KnowledgeBook())).Select(page => page.Code);
            Check("a new player only knows how to study", string.Join(",", open) == "studying", string.Join(",", open));
            Check("death setting is off by default", sapi.World.Config.GetString("researchDeathLoss", "off") == "off");
        }

        /// <summary>The main menu's list of worlds reads every mod's world settings, and the game crashes there if something is missing.</summary>
        void WorldList()
        {
            Type screenType = AccessTools.TypeByName("Vintagestory.Client.GuiScreenSingleplayer"), managerType = AccessTools.TypeByName("Vintagestory.Client.ScreenManager"), saveType = AccessTools.TypeByName("SaveGame");
            object screen = RuntimeHelpers.GetUninitializedObject(screenType), manager = RuntimeHelpers.GetUninitializedObject(managerType), save = RuntimeHelpers.GetUninitializedObject(saveType);

            FieldInfo mods = AccessTools.Field(managerType, "verifiedMods");
            var loaded = (System.Collections.IList)Activator.CreateInstance(mods.FieldType);
            foreach (Mod mod in sapi.ModLoader.Mods) loaded.Add(mod);
            mods.SetValue(manager, loaded);
            AccessTools.Field(screenType, "ScreenManager").SetValue(screen, manager);

            var settings = (TreeAttribute)sapi.World.Config.Clone();
            settings.SetString("researchDeathLoss", "some");
            AccessTools.Field(saveType, "WorldConfiguration").SetValue(save, settings);
            string text = (string)AccessTools.Method(screenType, "getHoverText").Invoke(screen, new[] { save });
            Check("the main menu can list worlds", text.Contains("Forget some of it"), text.Replace("\n", " | ").Replace("\r", ""));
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
            book.Mark(new BookmarkPacket { Page = "item-stick", On = true });
            book.Mark(new BookmarkPacket { Page = "item-stick", On = true });
            book.Mark(new BookmarkPacket { Page = "item-flint", On = true });
            book.Mark(new BookmarkPacket { Page = "item-flint", On = false });
            var copy = SerializerUtil.Deserialize<KnowledgeBook>(SerializerUtil.Serialize(book));
            Check("bookmarks are saved with the book", string.Join(",", copy.Bookmarks) == "item-stick", string.Join(",", copy.Bookmarks));
            Check("a book from before there was a mark for new things has none", copy.LastLooked == copy.NewestDay && !copy.IsNew(0));
            var fresh = new KnowledgeBook { LastLooked = -1 };
            fresh.Learn(new Fact("a", "handled") { Day = 3 });
            var freshCopy = SerializerUtil.Deserialize<KnowledgeBook>(SerializerUtil.Serialize(fresh));
            Check("what nobody has looked at stays new", freshCopy.IsNew(3) && freshCopy.AsOf(2).Facts.Count == 0, freshCopy.LastLooked);
            fresh.Look(new LookedPacket { Day = 3, Page = "item-a" });
            var openedCopy = SerializerUtil.Deserialize<KnowledgeBook>(SerializerUtil.Serialize(fresh));
            bool one = openedCopy.Opened.ContainsKey("item-a") && openedCopy.IsNew(3);
            openedCopy.Look(new LookedPacket { Day = 3, All = true });
            Check("opening a page marks only that page as read", one && !openedCopy.IsNew(3) && openedCopy.Opened.Count == 0);
            Check("a book survives saving", copy.Facts.Count == 1 && copy.Get("item:game:ingot-tin", "heat").High == 300 && copy.Experiments.Count == 1);

            var config = SerializerUtil.Deserialize<ResearchConfig>(SerializerUtil.Serialize(new ResearchConfig { LibraryNeedsRoom = false, LibraryShelves = 3 }));
            Check("switched-off settings reach the client", !config.LibraryNeedsRoom && config.LibraryShelves == 3 && config.ReplaceHandbook);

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

        void Knapping()
        {
            var text = new StringBuilder();
            Item("ingot-copper").Collectible.GetHeldItemInfo(new DummySlot(Item("ingot-copper")), text, sapi.World, false);
            Check("item text gives the melting point", text.ToString().Contains("1084"), text.ToString().Replace("\n", " | "));

            var changed = Harmony.GetAllPatchedMethods().Where(method => method.DeclaringType == typeof(BlockEntityKnappingSurface) || method.DeclaringType == typeof(BlockKnappingSurface)).Select(method => method.Name).ToList();
            Check("knapping is the game's own", changed.Count == 0, string.Join(", ", changed));
            Server.Observers.LearnShape(Uid, Item("axehead-flint"));
            Check("a finished shape is noted", Book.Knows(Subjects.KnapShape("axehead"), "known") && Book.Knows("item:game:axehead-flint", "knapped"));
            Check("the page on breaking stone tells how", system.Content.Pages.First(page => page.Code == "flaking").UnlockedSections(Book) == 3);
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

        /// <summary>Food on the spit of Food and Cooking, if it is there: slot by slot, and as a dish.</summary>
        void Spit()
        {
            JournalSection use = system.Content.Pages.Find(page => page.Code == "fire").Sections[1];
            if (sapi.World.GetBlock(new AssetLocation("foodandcooking:spit")) is not Block spit)
            {
                Check("without a spit, food cooks on the fire", use.TextIn(sapi.World) == use.Text && !SpitCooking.NeededFor(sapi.World, Item("redmeat-raw")));
                return;
            }
            Check("the journal tells about the spit", use.TextIn(sapi.World) == "research:page-fire-2-spit" && SpitCooking.NeededFor(sapi.World, Item("redmeat-raw")) && !SpitCooking.NeededFor(sapi.World, Item("dough-spelt")));
            bool before = sapi.World.Config.GetAsBool("openFireCooking");
            sapi.World.Config.SetBool("openFireCooking", true);
            Check("not when the open fire is allowed", use.TextIn(sapi.World) == use.Text && !SpitCooking.NeededFor(sapi.World, Item("redmeat-raw")));
            sapi.World.Config.SetBool("openFireCooking", before);

            ItemStack meat = Item("redmeat-raw", 2);
            float cooksAt = meat.Collectible.CombustibleProps.MeltingPoint;
            string cooked = Subjects.Of(meat.Collectible.CombustibleProps.SmeltedStack.ResolvedItemstack);
            BlockEntityFirepit firepit = Firepit(1);
            firepit.inputSlot.Itemstack = new ItemStack(spit);
            firepit.otherCookingSlots[0].Itemstack = meat;
            firepit.otherCookingSlots[1].Itemstack = Item("cattailroot");
            firepit.InputStackTemp = cooksAt - 10;
            firepit.heatInput(0.01f);
            Fact heat = Book.Get("item:game:redmeat-raw", "heat");
            Check("raw on the spit is a lower bound", heat?.Low < cooksAt && heat.High == null, heat == null ? null : JournalText(heat));
            firepit.InputStackTemp = cooksAt + 30;
            firepit.smeltItems();
            heat = Book.Get("item:game:redmeat-raw", "heat");
            Check("cooking it closes the range", heat?.High > cooksAt && heat.Low < cooksAt, heat == null ? null : JournalText(heat));
            Check("what each slot becomes is noted", Book.Get("item:game:redmeat-raw", "becomes/fire")?.Value == cooked && Book.Get("item:game:cattailroot", "becomes/fire") != null, Book.Get("item:game:cattailroot", "becomes/fire")?.Value);
            Check("the spit itself becomes nothing", !Book.Facts.Values.Any(fact => fact.Subject == Subjects.Of(new ItemStack(spit)) && fact.Property.StartsWith("becomes")));

            firepit = Firepit(3);
            firepit.inputSlot.Itemstack = new ItemStack(spit);
            firepit.otherCookingSlots[0].Itemstack = Item("redmeat-raw");
            firepit.otherCookingSlots[1].Itemstack = Item("vegetable-carrot");
            firepit.InputStackTemp = 200;
            firepit.smeltItems();
            string dish = firepit.outputStack == null ? null : Subjects.Of(firepit.outputStack);
            Fact made = Book.Facts.Values.FirstOrDefault(fact => fact.Subject == dish && fact.Property.StartsWith("crafted/"));
            Check("a dish notes what went into it", made?.Value == "item:game:redmeat-raw,item:game:vegetable-carrot", dish + ": " + made?.Value);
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

        void Ideas()
        {
            Server.Forget(Uid);
            Observers watch = Server.Observers;
            watch.Handle(Uid, BlockOf("log-placed-oak-ud"));
            Check("picking something up gives ideas about it", Book.Knows("block:game:log-placed-oak-ud", "handled") && Book.Knows("block:game:log-placed-oak-ud", "observed/log"), string.Join(", ", Book.Facts.Values.Select(fact => fact.Property)));
            var reeds = Item("cattailtops").Collectible;
            watch.Handle(Uid, reeds);
            Check("reeds aren't noted for burning", Book.Knows(Subjects.Of(reeds), "handled") && !Book.Knows(Subjects.Of(reeds), "observed/burns"));
            var tools = new[] { EnumBlockMaterial.Stone, EnumBlockMaterial.Soil, EnumBlockMaterial.Wood, EnumBlockMaterial.Plant, EnumBlockMaterial.Leaves, EnumBlockMaterial.Ore, EnumBlockMaterial.Sand }.ToDictionary(material => material, watch.ToolsFor);
            Check("breaking something hints at the tool for it", tools[EnumBlockMaterial.Stone] == "pickaxe" && tools[EnumBlockMaterial.Soil] == "shovel" && tools[EnumBlockMaterial.Wood]?.Contains("axe") == true, string.Join("; ", tools.Select(entry => entry.Key + ": " + entry.Value)));
            watch.NoticeTool(Uid, BlockOf("rock-granite"));
            Check("the hint reads well", Book.Get("block:game:rock-granite", "suits") is Fact suits && ThingPage.DescribeTools(suits) == "Works best with: pickaxe.");
            Block grass = sapi.World.Blocks.First(block => block.Code?.Path.StartsWith("tallgrass-") == true && block.Drops?.Any(drop => drop.Tool != null) == true);
            watch.NoticeTool(Uid, grass);
            watch.NoticeTool(Uid, sapi.World.Blocks.First(block => block.Code?.Path.StartsWith("flower-") == true && block.BlockMaterial == EnumBlockMaterial.Plant));
            Check("plants only hint at a tool that matters", Book.Get(Subjects.Of(grass), "suits")?.Value == "knife" && !Book.Matches("block:game:flower-*|suits"), Book.Get(Subjects.Of(grass), "suits")?.Value);
            Server.Forget(Uid);
            watch.Handle(Uid, BlockOf("log-placed-oak-ud"));
            Check("after forgetting, things strike you anew", Book.Knows("block:game:log-placed-oak-ud", "observed/log"));
        }

        /// <summary>A closed stone room, 5 wide and 3 high inside, with a desk in the middle.</summary>
        BlockEntityLibraryDesk DeskRoom(BlockPos corner, bool roof, bool shelf, ItemStack desk = null)
        {
            IBlockAccessor blocks = sapi.World.BlockAccessor;
            for (int x = 0; x <= 6; x++)
                for (int y = 0; y <= 4; y++)
                    for (int z = 0; z <= 6; z++)
                    {
                        bool wall = x is 0 or 6 || z is 0 or 6 || y == 0 || (y == 4 && roof);
                        blocks.SetBlock(wall ? BlockOf("rock-granite").Id : 0, corner.AddCopy(x, y, z));
                    }
            if (shelf) blocks.SetBlock(BlockOf("bookshelf").Id, corner.AddCopy(1, 1, 3));
            BlockPos at = corner.AddCopy(3, 1, 3);
            blocks.SetBlock(BlockOf("research:librarydesk-north").Id, at, desk ?? new ItemStack(BlockOf("research:librarydesk-north")));
            return (BlockEntityLibraryDesk)blocks.GetBlockEntity(at);
        }

        void LibraryRoom()
        {
            Libraries libraries = Server.Libraries;
            ResearchContent content = system.Content;
            const string nugget = "item:game:nugget-nativecopper", copper = "item:game:ingot-copper", tin = "item:game:ingot-tin", bronze = "item:game:ingot-tinbronze", other = "item:game:nugget-malachite";
            const string Friend = "research-selftest-friend";
            Server.Forget(Uid); Server.Forget(FarUid); Server.Forget(Friend);
            Check("the desk has a recipe", sapi.World.GridRecipes.Any(r => r.Output.ResolvedItemStack?.Collectible.Code.ToString() == "research:librarydesk-north"));

            BlockEntityLibraryDesk open = DeskRoom(origin.AddCopy(-20, 12, -8), false, true), bare = DeskRoom(origin.AddCopy(-10, 12, -8), true, false), desk = DeskRoom(origin.AddCopy(0, 12, -8), true, true);
            string noRoof = open.Problem(out _), noShelf = bare.Problem(out _), none = desk.Problem(out int shelves);
            Check("a library is an enclosed room with a bookshelf", noRoof == "research:library-no-room" && noShelf == "research:library-no-shelves" && none == null && shelves == 1, noRoof + ", " + noShelf + ", " + (none ?? "fine") + ", " + shelves + " shelves");
            Check("elsewhere the desk opens nothing", libraries.Open(open, Uid, "Ada") is { Library: null, Problem: not null });

            // What Ada found out on her own
            Server.Learn(Uid, new Fact(nugget, "observed/metallic", "research:obs-metallic"));
            Server.Learn(Uid, new Fact(nugget, "heat", null, 900));
            Server.Learn(Uid, new Fact(nugget, "examined"));
            Server.Learn(Uid, new Fact(nugget, "becomes/crucible", copper));
            Server.Learn(Uid, new Fact(copper, "madefrom/crucible", nugget));
            Server.Learn(Uid, new Fact("item:game:knife-generic-flint", "crafted/x", "item:game:knifeblade-flint,item:game:stick"));
            Server.Learn(Uid, new Fact(Subjects.KnapShape("knifeblade"), "known", "item:game:knifeblade-flint"));
            LibraryPacket packet = libraries.Open(desk, Uid, "Ada");
            Library library = packet.Library;
            Check("sitting down writes down what you know", packet.Added == 6 && library.Book.Facts.Count == 6 && !library.Book.Knows(nugget, "examined"), packet.Added + " findings");
            Check("only findings, and nothing twice", libraries.Open(desk, Uid, "Ada").Added == 0);

            // Ben knows something else, and something sharper
            Server.Learn(FarUid, new Fact(nugget, "heat", null, 1050, 1100));
            Server.Learn(FarUid, new Fact(other, "observed/metallic", "research:obs-metallic"));
            Server.Learn(FarUid, new Fact(tin, "madefrom/crucible", "item:game:nugget-cassiterite"));
            int added = libraries.Open(desk, FarUid, "Ben").Added;
            Fact heat = library.Book.Get(nugget, "heat");
            Check("several people make it better", added == 3 && heat.Low == 1050 && heat.High == 1100 && library.Credits[heat.Key].Author == "Ben" && library.Credits[Fact.KeyOf(nugget, "becomes/crucible")].Author == "Ada", JournalText(heat));
            Check("opening it doesn't hand out answers unread", !Server.BookOf(FarUid).Knows(nugget, "becomes/crucible"));

            // A stranger reads one page, then a topic
            libraries.Study(desk, Friend, nugget, null);
            KnowledgeBook reader = Server.BookOf(Friend);
            Check("reading a page teaches what is on it", reader.Get(nugget, "heat")?.High == 1100 && reader.Knows(nugget, "becomes/crucible") && !reader.Knows(other, "observed/metallic"));
            libraries.Study(desk, Friend, "item:game:knifeblade-flint", null);
            Check("reading about a tool head teaches its shape", reader.Knows(Subjects.KnapShape("knifeblade"), "known"));
            JournalPageDef hafting = content.Pages.Find(page => page.Code == "hafting");
            int before = hafting.UnlockedSections(reader);
            libraries.Study(desk, Friend, null, "hafting");
            Check("reading a topic teaches the topic", before < hafting.UnlockedSections(library.Book) && hafting.UnlockedSections(reader) == hafting.UnlockedSections(library.Book), before + " then " + hafting.UnlockedSections(reader) + " parts");
            Server.Learn(Friend, new Fact("test:x", "drops", "mine"));
            Server.Learn(Friend, new Fact("test:x", "drops", "read"), true);
            Check("reading never overwrites your own finding", reader.Get("test:x", "drops").Value == "mine");

            // Groups
            Server.Forget(Friend);
            desk.OwnerUid = Uid;
            libraries.GroupsOverride = uid => uid == Uid || uid == Friend ? new[] { 7 } : new[] { 8 };
            Server.ForgetSome(FarUid, 1);
            libraries.Share(desk, new[] { Friend, FarUid });
            libraries.GroupsOverride = null;
            Check("group members learn by being there, others don't", Server.BookOf(Friend).Facts.Count == library.Book.Facts.Count && Server.BookOf(FarUid).Facts.Count == 0);
            Server.ForgetSome(Uid, 1);
            libraries.Share(desk, new[] { Uid });
            Check("a library brings back what dying cost", Book.Get(nugget, "heat")?.High == 1100 && Book.Facts.Count == library.Book.Facts.Count);

            // The wiki itself
            string Kinds(params string[] subjects) => string.Join(", ", subjects.Select(subject => subject.Split(':')[2] + " in " + LibraryPages.CategoryOf(content, Subjects.Resolve(sapi.World, subject)).Substring(LibraryPages.CategoryPrefix.Length)));
            string kinds = Kinds(nugget, "item:game:knife-generic-flint", "item:game:fruit-blueberry", "block:game:log-placed-oak-ud", "item:game:stone-granite", "block:game:rock-granite", "item:game:feather");
            Check("things are sorted by kind", kinds == "nugget-nativecopper in metal, knife-generic-flint in tools, fruit-blueberry in food, log-placed-oak-ud in plants, stone-granite in earth, rock-granite in earth, feather in other", kinds);
            Check("pages link to others of their kind", LibraryPages.Siblings(sapi.World, library.Book, Subjects.Resolve(sapi.World, nugget)).SequenceEqual(new[] { other }));
            Check("pages link to their topics and back", LibraryPages.TopicsAbout(content, library.Book, nugget).Any(page => page.Code == "metals") && LibraryPages.ThingsIn(content.Pages.Find(page => page.Code == "metals"), library.Book).Contains(nugget));
            var layouts = LibraryPages.LayoutsFor(sapi.World, "item:game:knife-generic-flint", library.Book.Get("item:game:knife-generic-flint", "crafted/x")).ToList();
            Check("what was crafted shows how it is laid out", layouts.Count >= 1 && layouts[0].used.Length == 2, layouts.Count + " layout");
            string questions = LibraryPages.OpenQuestions(content, library.Book, library.Book.Facts.Values.Select(fact => Subjects.Resolve(sapi.World, fact.Subject)).Where(thing => thing != null).Distinct());
            Check("the library knows what it doesn't know", questions.Contains("nugget-malachite") && !questions.Contains("nugget-nativecopper") && questions.Contains(Lang.Get("research:question-mix")), questions.Replace("\n", " / "));

            // A lab result, on the right pages
            Server.Record(Uid, new ExperimentEntry { Process = "lab-tinbronze", Outcome = "research:log-bar", Args = new[] { "10", "game:material-tin", "research:lab-strike-2", "research:lab-bend-1" } });
            foreach (var (metal, low, high) in new[] { (tin, 8.0, 12.0), (copper, 88.0, 92.0) }) Server.Learn(Uid, new Fact(bronze, "share/" + metal, null, low, high));
            libraries.Open(desk, Uid, "Ada");
            libraries.Open(desk, Uid, "Ada");
            Check("lab results land on their pages", new[] { bronze, tin, copper }.All(subject => LibraryPages.TestBars(content, library.Book, subject).Count == 1) && LibraryPages.AlloysWith(library.Book, tin).SequenceEqual(new[] { bronze }), LibraryPages.TestBars(content, library.Book, tin).FirstOrDefault());
            Check("an answered question goes away", !LibraryPages.QuestionsAbout(content, library.Book, tin).Contains(Lang.Get("research:question-mix")));
            Check("it says who wrote it", LibraryPages.CreditLine(library, library.Book.Facts.Values.Where(fact => fact.Subject == nugget))?.Contains("Ada") == true && LibraryPages.About(packet, 5).Contains("Ben"), LibraryPages.CreditLine(library, library.Book.Facts.Values.Where(fact => fact.Subject == nugget)));

            // Moving house, and saving
            BlockPos at = desk.Pos.Copy();
            ItemStack[] drops = sapi.World.BlockAccessor.GetBlock(at).GetDrops(sapi.World, at, null);
            BlockEntityLibraryDesk moved = DeskRoom(origin.AddCopy(10, 12, -8), true, true, drops[0]);
            Check("a broken desk keeps its library", drops.Length == 1 && moved.LibraryId == desk.LibraryId && libraries.Open(moved, Uid, "Ada").Library == library && open.LibraryId != desk.LibraryId, drops[0].Attributes.GetInt("libraryFindings") + " findings carried");
            libraries.Save();
            var saved = SerializerUtil.Deserialize<Library>(sapi.WorldManager.SaveGame.GetData("research-library:" + desk.LibraryId));
            var sent = SerializerUtil.Deserialize<LibraryPacket>(SerializerUtil.Serialize(libraries.Open(desk, Uid, "Ada")));
            Check("libraries are saved and reach the reader's screen", saved.Book.Facts.Count == library.Book.Facts.Count && saved.Credits.Count == library.Credits.Count && saved.Book.Experiments.Count == 1 && sent.Library.Book.Get(nugget, "heat").Low == 1050 && sent.Desk.Equals(at));
            Server.Forget(Friend);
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
