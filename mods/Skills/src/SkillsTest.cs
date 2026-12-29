using System;
using System.Collections;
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

namespace Skills
{
    /// <summary>/skills test: runs from the server console without a player. PASS/FAIL lines are tagged [skillstest] in the server log.</summary>
    public class SkillsTest
    {
        const string Uid = "skills-selftest";
        const int Height = 40;

        readonly ICoreServerAPI sapi;
        readonly SkillsSystem system;
        readonly BlockPos origin;
        int passed, failed;
        EntityPlayer body;
        IPlayer player;

        SkillsServer Server => system.Server;
        SkillsContent Content => system.Content;
        SkillsConfig Config => system.Config;
        SkillBook Book => Server.BookOf(Uid);
        IBlockAccessor Blocks => sapi.World.BlockAccessor;

        public SkillsTest(ICoreServerAPI sapi, SkillsSystem system)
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
            return TextCommandResult.Success("Self test started; see [skillstest] lines in the log.");
        }

        void Run()
        {
            Server.Reset(Uid);
            body = new EntityPlayer { Api = sapi, World = sapi.World, Code = new AssetLocation("game:player") };
            AccessTools.Property(typeof(Entity), nameof(Entity.Properties)).SetValue(body, sapi.World.GetEntityType(body.Code));
            body.WatchedAttributes.SetString("playerUID", Uid);
            body.Pos.SetPos(origin);
            player = PlayerStub();

            Section("content", ContentFiles);
            Section("rules", Rules);
            Section("experience", Experience);
            Section("perks", Perks);
            Section("saving", Saving);
            Section("events", Events);
            Section("class", ClassBonus);
            Section("anvil", Anvil);
            Section("strikes", Strikes);
            Section("clay", Clay);
            Section("crafting", Crafting);
            Section("firepit", Firepit);
            Section("oven", Oven);
            Section("barrel", Barrel);
            Section("pit kiln", PitKiln);
            Section("charcoal", Charcoal);
            Section("crops", Crops);
            Section("berries", Berries);
            Section("tools", Tools);
            Section("mining", Mining);
            Section("animals", Animals);
            Section("exploring", Exploring);

            Server.Reset(Uid);
            sapi.Logger.Notification("[skillstest] {0}: {1} passed, {2} failed", failed == 0 ? "ALL PASS" : "FAILED", passed, failed);
        }

        void Section(string name, Action run)
        {
            try { run(); }
            catch (Exception e) { Check(name + " ran", false, (e.InnerException ?? e).ToString()); }
        }

        void Check(string what, bool ok, object detail = null)
        {
            if (ok) passed++; else failed++;
            sapi.Logger.Notification("[skillstest] {0} {1}{2}", ok ? "PASS" : "FAIL", what, detail == null ? "" : " (" + detail + ")");
        }

        // ---- Helpers ----

        ItemStack Item(string code, int size = 1) => new(sapi.World.GetItem(new AssetLocation(code)) ?? throw new Exception("no item " + code), size);
        Block BlockOf(string code) => sapi.World.GetBlock(new AssetLocation(code)) ?? throw new Exception("no block " + code);
        Block BlockLike(string pattern) => sapi.World.Blocks.FirstOrDefault(block => block.Code != null && WildcardUtil.Match(pattern, block.Code.ToString())) ?? throw new Exception("no block " + pattern);

        T Place<T>(string pattern, BlockPos pos) where T : BlockEntity
        {
            Blocks.SetBlock(BlockLike(pattern).Id, pos);
            return Blocks.GetBlockEntity<T>(pos) ?? throw new Exception("no block entity for " + pattern);
        }

        static void Set(object target, string field, object value) => AccessTools.Field(target.GetType(), field).SetValue(target, value);

        /// <summary>Runs something and returns how much experience it earned in a category.</summary>
        double Earned(string category, Action action)
        {
            double before = Book.XpIn(category);
            action();
            return Math.Round(Book.XpIn(category) - before, 2);
        }

        /// <summary>Gives the test player stats as if perks had set them.</summary>
        void With(string stat, float bonus, Action action)
        {
            body.Stats.Set(stat, SkillsServer.StatCode, bonus);
            try { action(); }
            finally { body.Stats.Remove(stat, SkillsServer.StatCode); }
        }

        /// <summary>Runs something with the test player online, for code that looks players up.</summary>
        void Online(Action action)
        {
            var players = (IDictionary)AccessTools.Field(sapi.World.GetType(), "PlayersByUid").GetValue(sapi.World);
            players[Uid] = player;
            try { action(); }
            finally { players.Remove(Uid); }
        }

        IPlayer PlayerStub()
        {
            Assembly game = sapi.World.GetType().Assembly;
            Type dataType = game.GetType("Vintagestory.Server.ServerWorldPlayerData", true), playerType = game.GetType("Vintagestory.Server.ServerPlayer", true);
            object data = RuntimeHelpers.GetUninitializedObject(dataType), stub = RuntimeHelpers.GetUninitializedObject(playerType);
            Set(data, "PlayerUID", Uid);
            Set(data, "Entityplayer", body);
            Set(data, "GameMode", EnumGameMode.Survival);
            Set(stub, "worlddata", data);

            var inventories = new Vintagestory.API.Datastructures.OrderedDictionary<string, InventoryBase> { ["hotbar-" + Uid] = new InventoryGeneric(12, "hotbar", Uid, sapi) };
            Type managerType = game.GetType("Vintagestory.Server.ServerPlayerInventoryManager", true);
            Set(stub, "inventoryMgr", Activator.CreateInstance(managerType, inventories, stub, sapi.World));
            return (IPlayer)stub;
        }

        // ---- Content and rules ----

        void ContentFiles()
        {
            Check("files have no mistakes", Content.Problems.Count == 0, string.Join("; ", Content.Problems));
            Check("skills and perks loaded", Content.Categories.Count >= 10 && Content.Perks.Count >= 30, Content.Categories.Count + " skills, " + Content.Perks.Count + " perks");
            var empty = Content.Categories.Where(category => !Content.PerksOf(category.Code).Any() || !Content.Rules.SelectMany(rules => rules).Any(rule => rule.Category == category.Code)).Select(category => category.Code);
            Check("every skill can be earned and spent", !empty.Any(), string.Join(", ", empty));

            var missing = Content.Categories.Select(category => category.Name).Concat(Content.Perks.Values.SelectMany(perk => new[] { perk.Name, perk.Text })).Where(key => key == null || !Lang.HasTranslation(key)).ToList();
            Check("every text exists", missing.Count == 0, string.Join(", ", missing));
            var unfilled = Content.Perks.Values.Where(perk => SkillsView.Describe(perk).Contains('{') || !Lang.GetUnformatted(perk.Text).Contains("{0}")).Select(perk => perk.Code);
            Check("every perk says what it does", !unfilled.Any(), string.Join(", ", unfilled));

            // A stat that nothing reads would make a perk that does nothing
            var own = typeof(SkillStats).GetFields(BindingFlags.Public | BindingFlags.Static).Where(field => field.IsLiteral).Select(field => (string)field.GetValue(null)).ToList();
            var tools = Enum.GetNames<EnumTool>().Select(tool => tool.ToLowerInvariant()).ToList();
            var vanilla = body.Stats.Select(stat => stat.Key).Append("fallDamageFactor").ToList();
            bool Known(string stat) => vanilla.Contains(stat) || own.Contains(stat) || stat == "researchPrecision"
                || own.Any(prefix => prefix.EndsWith('-') && stat.StartsWith(prefix) && tools.Contains(stat.Substring(prefix.Length)));
            var unknown = Content.Perks.Values.Where(perk => perk.Stats.Keys.Any(stat => !Known(stat))).ToLookup(perk => perk.Domain == "skills", perk => perk.Domain + ":" + perk.Code);
            Check("every perk changes a stat that exists", !unknown[true].Any(), string.Join(", ", unknown[true]));
            // Another mod may read a stat of its own, which can't be checked from here
            if (unknown[false].Any()) sapi.Logger.Notification("[skillstest] note: perks with stats that only their own mod can know: {0}", string.Join(", ", unknown[false]));

            var unknownClasses = Content.Classes.Values.Where(def => sapi.ModLoader.GetModSystem<CharacterSystem>().characterClassesByCode.Count > 0 && !sapi.ModLoader.GetModSystem<CharacterSystem>().characterClassesByCode.ContainsKey(def.Class)).Select(def => def.Class);
            Check("every class exists", !unknownClasses.Any(), string.Join(", ", unknownClasses));
        }

        void Rules()
        {
            var codes = sapi.World.Collectibles.Where(thing => thing.Code != null).Select(thing => thing.Code.ToString())
                .Concat(sapi.World.EntityTypes.Select(type => type.Code.ToString())).Concat(new[] { "density", "node", "land", "pit" }).ToList();
            var unmatched = Content.Rules.SelectMany(rules => rules).SelectMany(rule => rule.Match).Distinct().Where(pattern => !codes.Any(code => WildcardUtil.Match(pattern, code)));
            Check("every rule fits something in the game", !unmatched.Any(), string.Join(", ", unmatched));

            XpRule steel = Content.RulesFor("smith", "game:axehead-steel").Single(), copper = Content.RulesFor("smith", "game:axehead-copper").Single(), plate = Content.RulesFor("smith", "game:metalplate-steel").Single();
            Check("the most specific rule wins", steel.Xp > copper.Xp && plate.Xp < copper.Xp, copper.Xp + ", " + steel.Xp + ", " + plate.Xp);
            Check("placed logs give nothing", !Content.RulesFor("break", "game:log-placed-oak-ud").Any() && Content.RulesFor("break", "game:log-grown-oak-ud").Any());
        }

        // ---- Experience and perks ----

        void Experience()
        {
            var book = new SkillBook();
            var config = new SkillsConfig();
            double first = book.Practise(config, "a", "t", 1, 5, 0);
            var worths = Enumerable.Range(0, 30).Select(_ => book.Practise(config, "a", "t", 1, 5, 0)).ToList();
            Check("the first time is worth more", first == 3, first);
            Check("repeating is worth less and less, down to the floor", worths[3] == 1 && worths[5] < 1 && worths[8] < worths[5] && worths[29] == config.RepeatFloor, string.Join(" ", worths.Take(12).Select(worth => worth.ToString("0.##"))));
            Check("another task is not affected", book.Practise(config, "a", "u", 1, 5, 0) == 3);
            Check("a rest brings it back", book.Practise(config, "a", "t", 1, 5, 10) == 1);
            double many = book.Practise(config, "a", "bulk", 8, 100, 0);
            Check("a first batch gets the bonus once", many == 1.25, many);

            Server.Did(Uid, "smith", "game:axehead-iron");
            double xp = Book.XpIn("smithing");
            Check("general experience comes on top", xp == 45 && Math.Abs(Book.General - xp * Config.GeneralShare) < 0.001, xp + " and " + Book.General);
        }

        void Perks()
        {
            var book = new SkillBook();
            PerkDef perk = Content.Perks["axespeed"], later = Content.Perks["charcoalburner"];
            Check("nothing is free", book.Learn(Content, "axespeed") == LearnResult.NeedsXp);
            book.Earn("smithing", 1000, 0);
            Check("a skill's experience can't be spent elsewhere", book.Learn(Content, "axespeed") == LearnResult.NeedsXp);
            Check("a perk can need another", book.Learn(Content, later.Code) == LearnResult.NeedsPerk);
            book.Earn("woodworking", 30, 25);
            bool bought = book.Learn(Content, "axespeed") == LearnResult.Learned;
            Check("general experience fills in the rest", bought && book.XpIn("woodworking") == 0 && Math.Abs(book.General - (25 - (perk.Cost[0] - 30))) < 0.001, book.General);
            book.Earn("woodworking", 5000, 0);
            while (book.Learn(Content, "axespeed") == LearnResult.Learned) { }
            Check("ranks end", book.RankOf("axespeed") == perk.Ranks && book.Learn(Content, "axespeed") == LearnResult.MaxRank);
            Check("ranks add up", Math.Abs(book.StatBonuses(Content)["toolSpeed-axe"] - perk.Ranks * perk.Stats["toolSpeed-axe"]) < 0.0001);
            book.Unlearn("woodworking", 1);
            Check("unlearning gives everything back", Math.Abs(book.XpIn("woodworking") - 5030) < 0.001 && Math.Abs(book.General - 25) < 0.001 && book.RankOf("axespeed") == 0, book.XpIn("woodworking") + " and " + book.General);

            Server.Give(Uid, "woodworking", 50);
            Server.Learn(Uid, "axespeed");
            Server.ApplyStats(Uid, body);
            float learned = body.Stats.GetBlended("toolSpeed-axe");
            Server.Unlearn(Uid, "woodworking");
            Server.ApplyStats(Uid, body);
            Check("perks change the player's stats, and unlearning changes them back", Math.Abs(learned - 1.06f) < 0.0001 && body.Stats.GetBlended("toolSpeed-axe") == 1, learned);
        }

        void Saving()
        {
            Server.Give(Uid, "smithing", 200);
            Server.Learn(Uid, "hammerrhythm");
            Server.Save();
            byte[] saved = sapi.WorldManager.SaveGame.GetData("skills:" + Uid);
            var copy = saved == null ? null : SerializerUtil.Deserialize<SkillBook>(saved);
            Check("skills are stored in the savegame", copy?.RankOf("hammerrhythm") == 1 && copy.XpIn("smithing") == Book.XpIn("smithing") && copy.General == Book.General && copy.Tasks.Count == Book.Tasks.Count);

            SkillsPacket sent = SerializerUtil.Deserialize<SkillsPacket>(SerializerUtil.Serialize(Server.PacketFor(Uid)));
            Check("the client gets the same", sent.Ranks["hammerrhythm"] == 1 && sent.Xp["smithing"] == Book.XpIn("smithing"));
            var config = SerializerUtil.Deserialize<SkillsConfig>(SerializerUtil.Serialize(new SkillsConfig { GeneralShare = 0 }));
            Check("settings of zero reach the client", config.GeneralShare == 0 && config.XpRate == 1);
        }

        void Events()
        {
            double Push(string name, string category, params (string key, object value)[] values)
            {
                var tree = new TreeAttribute();
                tree.SetString("playerUid", Uid);
                foreach (var (key, value) in values)
                {
                    if (value is string text) tree.SetString(key, text);
                    else if (value is bool flag) tree.SetBool(key, flag);
                    else tree.SetFloat(key, (float)value);
                }
                return Earned(category, () => sapi.Event.PushEvent(name, tree));
            }

            double given = Push("skills:xp", "cooking", ("category", "cooking"), ("amount", 7f), ("source", "test"));
            Check("other mods can give experience", given == 21, given);
            Check("an unknown skill is ignored", Push("skills:xp", "nonsense", ("category", "nonsense"), ("amount", 7f)) == 0);

            if (Content.Category("research") == null) return;
            if (Content.Rules.Contains("research:learned"))
            {
                double idle = Push("research:learned", "research", ("subject", "a"), ("property", "b"), ("isNew", false), ("narrowed", false));
                double found = Push("research:learned", "research", ("subject", "a"), ("property", "b"), ("isNew", true));
                Check("only new findings give Research experience", idle == 0 && found > 0, idle + " and " + found);
            }
            if (Content.Rules.Contains("techweb:unlocked")) Check("the tech web gives Research experience", Push("techweb:unlocked", "research", ("node", "a"), ("branch", "b")) > 0);
        }

        void ClassBonus()
        {
            Online(() =>
            {
                Set(player.WorldData, "connected", false);
                double away = Earned("combat", () => Server.Did(Uid, "kill", "game:selftest"));
                Set(player.WorldData, "connected", true);
                Set(player.WorldData, "GameMode", EnumGameMode.Creative);
                double creative = Earned("combat", () => Server.Did(Uid, "kill", "game:selftest"));
                Set(player.WorldData, "GameMode", EnumGameMode.Survival);
                Check("players who are away still earn, creative players don't", away > 0 && creative == 0, away + " and " + creative);
                double plain = Earned("combat", () => Server.Did(Uid, "kill", "game:selftest"));
                body.WatchedAttributes.SetString("characterClass", "hunter");
                double hunter = Earned("combat", () => Server.Did(Uid, "kill", "game:selftest"));
                body.WatchedAttributes.RemoveAttribute("characterClass");
                Check("a class earns more in its own skills", plain > 0 && Math.Abs(hunter - plain * (1 + Config.ClassBonus)) < 0.02, plain + " and " + hunter);

                double studied = 0;
                With(SkillStats.XpGain, 0.5f, () => studied = Earned("combat", () => Server.Did(Uid, "kill", "game:selftest")));
                Check("a stat can raise all experience", Math.Abs(studied - plain * 1.5) < 0.02, studied);
            });
        }

        // ---- Forming ----

        BlockEntityAnvil AnvilWith(string output, BlockPos pos, bool finished)
        {
            var anvil = Place<BlockEntityAnvil>("game:anvil-copper", pos);
            SmithingRecipe recipe = sapi.GetSmithingRecipes().First(r => r.Output.ResolvedItemstack?.Collectible.Code.Path == output);
            ItemStack work = Item("workitem-copper");
            work.Collectible.SetTemperature(sapi.World, work, 900);
            Set(anvil, "workItemStack", work);
            anvil.SelectedRecipeId = recipe.RecipeId;
            for (int x = 0; x < 16; x++)
                for (int y = 0; y < Math.Min(6, recipe.QuantityLayers); y++)
                    for (int z = 0; z < 16; z++)
                        anvil.Voxels[x, y, z] = (byte)(recipe.Voxels[x, y, z] || !finished ? 1 : 0);
            return anvil;
        }

        int Count(string path)
        {
            int inHotbar = player.InventoryManager.Inventories.Values.SelectMany(inventory => inventory).Where(slot => slot.Itemstack?.Collectible.Code.Path == path).Sum(slot => slot.StackSize);
            int onGround = sapi.World.GetEntitiesAround(origin.ToVec3d(), 60, 60, entity => entity is EntityItem).Cast<EntityItem>().Where(entity => entity.Itemstack?.Collectible.Code.Path == path).Sum(entity => entity.Itemstack.StackSize);
            return inHotbar + onGround;
        }

        void Anvil()
        {
            double xp = Earned("smithing", () => AnvilWith("axehead-copper", origin, true).CheckIfFinished(player));
            Check("a finished piece gives Smithing experience", xp > 0, xp);
            double unfinished = Earned("smithing", () => AnvilWith("axehead-copper", origin, false).CheckIfFinished(player));
            double machine = Earned("smithing", () => AnvilWith("axehead-copper", origin, true).CheckIfFinished(null));
            Check("unfinished and machine work give none", unfinished == 0 && machine == 0);

            int before = Count("metalbit-copper");
            Online(() => With(SkillStats.MetalRecovery, 1, () => AnvilWith("axehead-copper", origin, true).CheckIfFinished(player)));
            Check("Scrap Saver returns a metal bit", Count("metalbit-copper") == before + 1, Count("metalbit-copper") - before);
        }

        void Strikes()
        {
            ItemSlot hand = player.InventoryManager.ActiveHotbarSlot;
            hand.Itemstack = Item("hammer-copper");
            MethodInfo strike = AccessTools.Method(typeof(BlockEntityAnvil), "OnUseOver", new[] { typeof(IPlayer), typeof(Vec3i), typeof(BlockSelection) });
            void Strike(BlockEntityAnvil anvil) => strike.Invoke(anvil, new object[] { player, new Vec3i(8, 0, 8), new BlockSelection { Position = anvil.Pos } });
            float Temperature(BlockEntityAnvil anvil) => anvil.WorkItemStack.Collectible.GetTemperature(sapi.World, anvil.WorkItemStack);

            BlockEntityAnvil plain = AnvilWith("axehead-copper", origin, false);
            Strike(plain);
            float without = Temperature(plain), with = 0;
            int counted = plain.WorkItemStack.Attributes.GetInt("smithingstrikes");
            BlockEntityAnvil warm = AnvilWith("axehead-copper", origin, false);
            With(SkillStats.ForgeHeat, 3, () => { Strike(warm); with = Temperature(warm); });
            Check("Hammer Rhythm gives heat back", Math.Abs(with - without - 3) < 0.6, without + " and " + with);

            if (sapi.ModLoader.IsModEnabled("smithingexpansion"))
            {
                BlockEntityAnvil sure = AnvilWith("axehead-copper", origin, false);
                With(SkillStats.SureStrikes, 1, () => Strike(sure));
                Check("Sure Strikes keeps strikes from counting", counted == 1 && sure.WorkItemStack.Attributes.GetInt("smithingstrikes") == 0, counted + " and " + sure.WorkItemStack.Attributes.GetInt("smithingstrikes"));
            }
            hand.Itemstack = null;
            Blocks.SetBlock(0, origin);
        }

        void Clay()
        {
            ClayFormingRecipe recipe = sapi.GetClayformingRecipes().First(r => r.Output.ResolvedItemstack?.Collectible.Code.Path.StartsWith("bowl-") == true);
            var form = Place<BlockEntityClayForm>("game:clayform", origin);
            Set(form, "selectedRecipe", recipe);
            Array.Copy(recipe.Voxels, form.Voxels, recipe.Voxels.Length);
            double xp = Earned("pottery", () => form.CheckIfFinished(player, 0));
            Check("forming clay gives Pottery experience", xp > 0, recipe.Output.ResolvedItemstack.Collectible.Code + " " + xp);

            var inventory = new HeldInventory(Uid, sapi);
            int Voxels()
            {
                Blocks.SetBlock(0, origin);
                var clay = Place<BlockEntityClayForm>("game:clayform", origin);
                inventory[0].Itemstack = Item("clay-blue", 4);
                clay.PutClay(inventory[0]);
                return clay.AvailableVoxels;
            }
            int plain = Voxels(), thrifty = 0;
            Online(() => With(SkillStats.ClayVoxels, 0.36f, () => thrifty = Voxels()));
            Check("Thrifty Hands makes clay go further", plain == 25 && thrifty == 34, plain + " and " + thrifty);
            Blocks.SetBlock(0, origin);
        }

        class HeldInventory : InventoryBasePlayer
        {
            readonly ItemSlot slot;
            public HeldInventory(string uid, ICoreAPI api) : base("skillstest", uid, api) => slot = new ItemSlot(this);
            public override int Count => 1;
            public override ItemSlot this[int slotId] { get => slot; set { } }
            public override void FromTreeAttributes(ITreeAttribute tree) { }
            public override void ToTreeAttributes(ITreeAttribute tree) { }
        }

        void Crafting()
        {
            GridRecipe recipe = sapi.World.GridRecipes.First(r => WildcardUtil.Match("game:plank-*", r.Output.ResolvedItemStack?.Collectible.Code.ToString() ?? ""));
            var grid = Enumerable.Range(0, 9).Select(_ => (ItemSlot)new DummySlot()).ToArray();
            for (int i = 0; i < recipe.ResolvedIngredients.Length; i++)
            {
                CraftingRecipeIngredient ingredient = recipe.ResolvedIngredients[i];
                if (ingredient == null) continue;
                grid[i / recipe.Width * 3 + i % recipe.Width].Itemstack = ingredient.ResolvedItemStack?.Clone() ?? new ItemStack(sapi.World.Collectibles.First(c => c.Code != null && ingredient.SatisfiesAsIngredient(new ItemStack(c))));
            }
            bool crafted = false;
            double xp = Earned("woodworking", () => crafted = recipe.ConsumeInput(player, grid, 3));
            Check("sawing planks gives Woodworking experience", crafted && xp > 0, xp);
        }

        // ---- Fire ----

        BlockEntityFirepit FirepitUsed(int offset)
        {
            var firepit = Place<BlockEntityFirepit>("game:firepit-lit", origin.AddCopy(offset, 0, 0));
            Server.Activities.Used(firepit, player);
            return firepit;
        }

        void Firepit()
        {
            BlockEntityFirepit firepit = FirepitUsed(2);
            firepit.inputSlot.Itemstack = new ItemStack(sapi.World.Blocks.First(block => block is BlockSmeltingContainer));
            firepit.otherCookingSlots[0].Itemstack = Item("nugget-nativecopper", 20);
            firepit.InputStackTemp = 1130;
            double smelted = Earned("smithing", firepit.smeltItems);
            Check("melting metal gives Smithing experience", smelted > 0, smelted);

            double servings = 0, xp = 0;
            void Cook()
            {
                BlockEntityFirepit stove = FirepitUsed(4);
                stove.inputSlot.Itemstack = new ItemStack(sapi.World.Blocks.First(block => block is BlockCookingContainer && block.Code.Path.StartsWith("claypot-")));
                for (int i = 0; i < 2; i++) stove.otherCookingSlots[i].Itemstack = Item("grain-spelt", 4);
                xp = Earned("cooking", stove.smeltItems);
                servings = stove.outputStack?.Attributes.GetDecimal("quantityServings") ?? 0;
            }
            Cook();
            Check("cooking a meal gives Cooking experience", xp > 0 && servings == 4, servings + " servings, " + xp);
            Online(() => With(SkillStats.MealServings, 0.5f, Cook));
            Check("Feeds One More adds servings", servings == 6, servings);

            firepit = FirepitUsed(2);
            firepit.outputSlot.Itemstack = null;
            firepit.inputSlot.Itemstack = Item("redmeat-raw");
            double roasted = Earned("cooking", firepit.smeltItems);
            Check("roasting gives Cooking experience", roasted > 0, firepit.outputStack?.Collectible.Code + " " + roasted);

            if (!sapi.ModLoader.IsModEnabled("foodandcooking")) return;
            BlockEntityFirepit WithTool(string tool)
            {
                Server.Reset(Uid);
                BlockEntityFirepit fire = FirepitUsed(2);
                fire.outputSlot.Itemstack = null;
                fire.inputSlot.Itemstack = new ItemStack(BlockLike(tool));
                foreach (ItemSlot slot in fire.otherCookingSlots) slot.Itemstack = null;
                return fire;
            }
            foreach (string tool in new[] { "foodandcooking:spit", "foodandcooking:fryingpan-*" })
            {
                firepit = WithTool(tool);
                firepit.otherCookingSlots[0].Itemstack = Item("redmeat-raw", 2);
                firepit.otherCookingSlots[1].Itemstack = Item("fish-raw");
                double plain = Earned("cooking", firepit.smeltItems);
                string cooked = string.Join(", ", firepit.otherCookingSlots.Where(slot => !slot.Empty).Select(slot => slot.Itemstack.StackSize + " " + slot.Itemstack.Collectible.Code));
                Check("plain food on " + tool + " gives Cooking experience", plain > 0, cooked + ": " + plain);
                Check("nothing left to cook gives none", Earned("cooking", firepit.smeltItems) == 0);
            }
            firepit = WithTool("foodandcooking:spit");
            firepit.otherCookingSlots[0].Itemstack = Item("redmeat-raw", 2);
            firepit.otherCookingSlots[1].Itemstack = Item("vegetable-carrot", 2);
            double dish = Earned("cooking", firepit.smeltItems);
            Check("a dish on the spit gives Cooking experience", dish > 0 && firepit.outputStack != null, firepit.outputStack?.StackSize + " " + firepit.outputStack?.Collectible.Code + ": " + dish);
        }

        void Oven()
        {
            var oven = Place<BlockEntityOven>("game:clayoven-*", origin.AddCopy(6, 0, 0));
            Server.Activities.Used(oven, player);
            MethodInfo bake = AccessTools.Method(typeof(BlockEntityOven), "IncrementallyBake");
            oven.Inventory[0].Itemstack = Item("bread-spelt-partbaked");
            var items = (OvenItemData[])AccessTools.Field(typeof(BlockEntityOven), "bakingData").GetValue(oven);
            items[0] = new OvenItemData(oven.Inventory[0].Itemstack) { temp = 220 };
            double xp = Earned("cooking", () =>
            {
                for (int i = 0; i < 4000 && oven.Inventory[0].Itemstack.Collectible.Code.Path == "bread-spelt-partbaked"; i++) bake.Invoke(oven, new object[] { 1f, 0 });
            });
            Check("baking bread gives Cooking experience", xp > 0, oven.Inventory[0].Itemstack.Collectible.Code + " " + xp);
        }

        void Barrel()
        {
            BlockPos pos = origin.AddCopy(8, 0, 0);
            var barrel = Place<BlockEntityBarrel>("game:barrel", pos);
            barrel.CurrentRecipe = sapi.GetBarrelRecipes().First(recipe => recipe.SealHours > 0 && recipe.Output.ResolvedItemstack?.Collectible.Code.Path.StartsWith("leather-") == true);
            // What the game does once it has checked that the player may use the barrel
            var patch = typeof(BarrelPatch);
            double xp = Earned("husbandry", () =>
            {
                object[] before = { barrel, false };
                AccessTools.Method(patch, "Prefix").Invoke(null, before);
                barrel.SealBarrel();
                AccessTools.Method(patch, "Postfix").Invoke(null, new[] { barrel, player, before[1] });
            });
            bool patched = Harmony.GetPatchInfo(AccessTools.Method(typeof(BlockEntityBarrel), nameof(BlockEntityBarrel.OnReceivedClientPacket)))?.Owners.Contains("skills") == true;
            Check("sealing a tanning barrel gives Husbandry experience", patched && xp > 0, xp);
        }

        void PitKiln()
        {
            Block raw = sapi.World.Blocks.First(block => block.Code != null && block.Code.Path.StartsWith("bowl-") && block.Code.Path.EndsWith("-raw") && block.CombustibleProps?.SmeltedStack != null);
            double Fire(bool open)
            {
                BlockPos pos = origin.AddCopy(open ? 4 : 0, 0, -4);
                foreach (BlockFacing face in BlockFacing.HORIZONTALS.Append(BlockFacing.DOWN))
                {
                    if (!open || face != BlockFacing.EAST) Blocks.SetBlock(BlockOf("rock-granite").Id, pos.AddCopy(face));
                }
                var kiln = Place<BlockEntityPitKiln>("game:pitkiln", pos);
                Set(kiln.GetBehavior<BEBehaviorBurning>(), "startedByPlayerUid", Uid);
                kiln.Inventory[0].Itemstack = new ItemStack(raw);
                return Earned("pottery", kiln.OnFired);
            }
            double good = Fire(false), bad = Fire(true);
            Check("a pit kiln gives Pottery experience, a failed one doesn't", good > 0 && bad == 0, good + " and " + bad);
        }

        void Charcoal()
        {
            int made = 0;
            double Burn()
            {
                BlockPos pos = origin.AddCopy(-6, 0, 0), pile = pos.DownCopy();
                ItemStack wood = Item("firewood", 32);
                var storage = Place<BlockEntityGroundStorage>("game:groundstorage", pile);
                storage.ForceStorageProps(wood.Collectible.GetBehavior<CollectibleBehaviorGroundStorable>().StorageProps);
                storage.Inventory[0].Itemstack = wood;
                var pit = Place<BlockEntityCharcoalPit>("game:charcoalpit", pos);
                Set(pit, "startedByPlayerUid", Uid);
                double xp = Earned("woodworking", () => AccessTools.Method(typeof(BlockEntityCharcoalPit), "ConvertPit").Invoke(pit, null));
                Block block = Blocks.GetBlock(pile);
                made += block.Code.Path.StartsWith("charcoalpile-") ? block.LastCodePart().ToInt() : 0;
                Blocks.SetBlock(0, pos);
                Blocks.SetBlock(0, pile);
                return xp;
            }
            double first = Burn();
            Check("a charcoal pit gives Woodworking experience", first > 0, made + " layers, " + first);
            made = 0;
            for (int i = 0; i < 60; i++) Burn();
            int plain = made;
            made = 0;
            Online(() => With(SkillStats.CharcoalYield, 0.24f, () => { for (int i = 0; i < 60; i++) Burn(); }));
            Check("Charcoal Burner raises the yield", made > plain, plain + " and " + made + " in 60 pits");
        }

        // ---- Land and animals ----

        void Crops()
        {
            BlockPos soil = origin.AddCopy(0, 0, 6), pos = soil.UpCopy();
            Block ripe = BlockOf("crop-spelt-9"), young = BlockOf("crop-spelt-3");
            Place<BlockEntityFarmland>("game:farmland-dry-medium", soil);
            Blocks.SetBlock(ripe.Id, pos);
            double grain(int times) => Enumerable.Range(0, times).Sum(_ => ripe.GetDrops(sapi.World, pos, player).Where(stack => stack.Collectible.Code.Path.StartsWith("grain-")).Sum(stack => stack.StackSize));
            double plain = grain(400), better = 0;
            With(SkillStats.CropYield, 0.5f, () => better = grain(400));
            Check("Good Harvest raises the yield", better / plain is > 1.35 and < 1.65, plain + " and " + better);

            double ripeXp = Earned("farming", () => Server.Activities.Broke(Uid, ripe, pos)), youngXp = Earned("farming", () => Server.Activities.Broke(Uid, young, pos));
            Check("only a ripe crop gives Farming experience", ripeXp > 0 && youngXp == 0, ripeXp + " and " + youngXp);
        }

        void Berries()
        {
            BlockPos pos = origin.AddCopy(3, 1, 6);
            Blocks.SetBlock(BlockOf("soil-medium-none").Id, pos.DownCopy());
            var bushes = sapi.World.Blocks.Where(block => block.Code != null && block.EntityClass != null && block.Code.Path.StartsWith("fruitingbush"));
            foreach (Block block in bushes)
            {
                Blocks.SetBlock(block.Id, pos);
                BEBehaviorFruitingBush bush = Blocks.GetBlockEntity(pos)?.GetBehavior<BEBehaviorFruitingBush>();
                if (bush == null) continue;
                bush.BState.Growthstate = EnumFruitingBushGrowthState.Ripe;
                EnumHandling handling = EnumHandling.PassThrough;
                double xp = Earned("farming", () => bush.OnBlockInteractStop(60, sapi.World, player, new BlockSelection { Position = pos }, ref handling));
                Check("picking berries gives Farming experience", xp > 0, block.Code + " " + xp);
                return;
            }
            Check("picking berries gives Farming experience", false, "no bush found");
        }

        void Tools()
        {
            var slot = new DummySlot(Item("pickaxe-copper"));
            int Worn(int uses)
            {
                slot.Itemstack = Item("pickaxe-copper");
                slot.Itemstack.Collectible.SetDurability(slot.Itemstack, 100000);
                for (int i = 0; i < uses; i++) slot.Itemstack.Collectible.DamageItem(sapi.World, body, slot);
                return 100000 - slot.Itemstack.Collectible.GetRemainingDurability(slot.Itemstack);
            }
            int plain = Worn(1000), careful = 0;
            With("toolCare-pickaxe", 0.3f, () => careful = Worn(1000));
            Check("Easy on the Pick saves wear", plain == 1000 && careful is > 620 and < 780, plain + " and " + careful);

            float Speed(string tool, string block)
            {
                BlockPos pos = origin.AddCopy(0, 0, 9);
                Blocks.SetBlock(BlockOf(block).Id, pos);
                ItemStack stack = Item(tool);
                return stack.Collectible.GetMiningSpeed(stack, new BlockSelection { Position = pos }, BlockOf(block), player);
            }
            float axe = Speed("axe-felling-copper", "log-grown-oak-ud"), faster = 0, wrong = Speed("axe-felling-copper", "rock-granite"), wrongAfter = 0;
            With("toolSpeed-axe", 0.3f, () => { faster = Speed("axe-felling-copper", "log-grown-oak-ud"); wrongAfter = Speed("axe-felling-copper", "rock-granite"); });
            Check("Clean Cuts makes axes faster on wood only", Math.Abs(faster / axe - 1.3f) < 0.01 && wrong == wrongAfter, axe + " and " + faster);
        }

        void Mining()
        {
            BlockPos pos = origin.AddCopy(0, 0, 9);
            double tree = Earned("woodworking", () => Server.Activities.Broke(Uid, BlockOf("log-grown-oak-ud"), pos));
            double ore = Earned("mining", () => Server.Activities.Broke(Uid, BlockLike("game:ore-medium-nativecopper-*"), pos));
            Check("felling and mining give experience", tree > 0 && ore > 0, tree + " and " + ore);

            Blocks.SetBlock(BlockOf("rock-granite").Id, pos);
            var pick = (ItemProspectingPick)sapi.World.Items.First(item => item is ItemProspectingPick);
            var probe = AccessTools.Method(typeof(ItemProspectingPick), "ProbeBlockNodeMode");
            double prospected = Earned("mining", () => probe.Invoke(pick, new object[] { sapi.World, body, new DummySlot(new ItemStack(pick)), new BlockSelection { Position = pos }, 2 }));
            Check("prospecting gives Mining experience", prospected > 0, prospected);

            var pan = (BlockPan)sapi.World.Blocks.First(block => block is BlockPan);
            double panned = Earned("mining", () => AccessTools.Method(typeof(BlockPan), "CreateDrop").Invoke(pan, new object[] { body, "gravel-granite" }));
            Check("panning gives Mining experience", panned > 0, panned);
        }

        Entity Spawn(EntityProperties type)
        {
            Entity entity = sapi.World.ClassRegistry.CreateEntity(type);
            entity.Pos.SetPos(origin.AddCopy(0, 3, 0));
            sapi.World.SpawnEntity(entity);
            return entity;
        }

        void Animals()
        {
            EntityProperties wolf = sapi.World.EntityTypes.First(type => type.Code.Path.StartsWith("wolf-") && type.Code.Path.Contains("adult"));
            var kill = new DamageSource { Source = EnumDamageSource.Player, SourceEntity = body };
            Entity wild = Spawn(wolf), raised = Spawn(wolf);
            raised.WatchedAttributes.SetInt("generation", 3);
            double wildXp = Earned("combat", () => wild.Die(EnumDespawnReason.Death, kill)), raisedXp = Earned("combat", () => raised.Die(EnumDespawnReason.Death, kill));
            Check("a wild kill gives Combat experience, slaughter doesn't", wildXp > 0 && raisedXp == 0, wolf.Code + " " + wildXp + " and " + raisedXp);

            double skinned = Earned("husbandry", () => wild.GetBehavior<EntityBehaviorHarvestable>().SetHarvested(player));
            double again = Earned("husbandry", () => wild.GetBehavior<EntityBehaviorHarvestable>().SetHarvested(player));
            double butchered = Earned("husbandry", () => raised.GetBehavior<EntityBehaviorHarvestable>().SetHarvested(player));
            Check("skinning and butchering give Husbandry experience once", skinned > 0 && again == 0 && butchered > skinned, skinned + " and " + butchered);

            EntityProperties dairy = sapi.World.EntityTypes.First(type => type.Server.BehaviorsAsJsonObj.Any(behavior => behavior["code"].AsString() == "milkable"));
            Entity animal = Spawn(dairy);
            double litres = 0, milkXp = 0;
            void Milk()
            {
                var bucket = new DummySlot(new ItemStack(sapi.World.Blocks.First(block => block is BlockBucket && block.Code.Path.Contains("bucket"))));
                milkXp = Earned("husbandry", () => animal.GetBehavior<EntityBehaviorMilkable>().MilkingComplete(bucket, body));
                litres = ((BlockLiquidContainerBase)bucket.Itemstack.Collectible).GetCurrentLitres(bucket.Itemstack);
            }
            var yield = AccessTools.Field(typeof(EntityBehaviorMilkable), "yieldLitres");
            yield.SetValue(animal.GetBehavior<EntityBehaviorMilkable>(), 4f);
            Online(Milk);
            double plain = litres;
            Online(() => With(SkillStats.MilkYield, 0.5f, Milk));
            Check("milking gives experience, and Gentle Milker more milk", milkXp > 0 && plain == 4 && litres == 6 && (float)yield.GetValue(animal.GetBehavior<EntityBehaviorMilkable>()) == 4, plain + " and " + litres + " litres");
            animal.Die(EnumDespawnReason.Removed);
        }

        void Exploring()
        {
            double home = Earned("exploration", () => Server.Activities.Arrive(Uid, origin)), same = Earned("exploration", () => Server.Activities.Arrive(Uid, origin.AddCopy(1, 0, 0)));
            double away = Earned("exploration", () => Server.Activities.Arrive(Uid, origin.AddCopy(1000, 0, 0))), back = Earned("exploration", () => Server.Activities.Arrive(Uid, origin));
            Check("new land gives Exploration experience once", home == 0 && same == 0 && away > 0 && back == 0, away);
        }
    }
}
