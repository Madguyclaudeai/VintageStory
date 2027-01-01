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

namespace TechWeb
{
    /// <summary>/techweb test: checks everything that needs no game window. Places blocks above and below the given spot.</summary>
    public class TechWebTest
    {
        const string Uid = "techweb-test";

        readonly ICoreServerAPI sapi;
        readonly TechWebSystem system;
        int passed, failed;

        readonly BlockPos site;

        /// <param name="site">Where to build the devices.</param>
        public TechWebTest(ICoreServerAPI sapi, TechWebSystem system, BlockPos site)
        {
            this.site = site;
            this.sapi = sapi;
            this.system = system;
        }

        public void Start()
        {
            Run(Content);
            Run(BadContent);
            Run(ProgressFromFacts);
            Run(Journal);
            Run(NothingLocked);
            Run(Bonuses);
            Run(Tools);
            Run(Chronometer);

            int cx = site.X / GlobalConstants.ChunkSize, cz = site.Z / GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority(cx - 1, cz - 1, cx + 1, cz + 1, new ChunkLoadOptions
            {
                KeepLoaded = true,
                OnLoaded = () => Run(() => Devices(site))
            });
        }

        void Run(Action test)
        {
            try { test(); }
            catch (Exception e) { Check(false, test.Method.Name + " threw " + e); }
        }

        void Check(bool ok, string what)
        {
            if (ok) passed++; else failed++;
            sapi.Logger.Notification("[techwebtest] {0} {1}", ok ? "ok  " : "FAIL", what);
        }

        ItemStack Stack(string code) => new(sapi.World.GetItem(new AssetLocation(code)) ?? (CollectibleObject)sapi.World.GetBlock(new AssetLocation(code)) ?? throw new Exception("Nothing called " + code));

        // ---- Content ----

        void Content()
        {
            Check(system.Web.Nodes.Count > 20, system.Web.Nodes.Count + " nodes loaded");
            var warnings = new List<string>();
            _ = new WebContent(WebContent.LoadDefs(sapi), sapi.ModLoader.IsModEnabled, warnings.Add);
            Check(warnings.Count == 0, "no warnings about the web " + string.Join(" ", warnings));

            var codes = sapi.World.Collectibles.Where(thing => thing.Code != null).Select(FactSources.SubjectOf).ToList();
            var problems = new List<string>();
            foreach (NodeDef node in system.Web.Nodes.Values)
            {
                var icon = new AssetLocation(node.Icon ?? "missing");
                if (!codes.Contains("item:" + icon) && !codes.Contains("block:" + icon)) problems.Add(node.Code + " icon " + node.Icon);
                foreach (string pattern in node.Steps.SelectMany(step => step.Any.Concat(step.Fallback)))
                {
                    string subject = pattern.Split('|')[0];
                    if (!subject.StartsWith("item:") && !subject.StartsWith("block:")) continue;
                    if (!codes.Any(code => WildcardUtil.Match(subject, code))) problems.Add(node.Code + " pattern " + pattern);
                }
                foreach (string recipe in node.Recipes.Where(recipe => !codes.Any(code => WildcardUtil.Match("*:" + recipe, code)))) problems.Add(node.Code + " recipe " + recipe);

                var texts = new List<string> { node.Title, node.Text, "techweb:branch-" + node.Branch };
                texts.AddRange(node.Steps.Select(step => step.Text));
                texts.AddRange(node.Stats.Keys.Select(stat => "techweb:stat-" + stat));
                problems.AddRange(texts.Where(key => !Lang.HasTranslation(key, false)).Select(key => node.Code + " text " + key));
            }
            Check(problems.Count == 0, "icons, patterns, recipes and texts all exist " + string.Join("; ", problems));

            foreach (string output in system.Web.Nodes.Values.SelectMany(node => node.Recipes))
            {
                var pattern = output;
                Check(sapi.World.GridRecipes.Any(recipe => recipe.Output.ResolvedItemStack is ItemStack made && WildcardUtil.Match(pattern, made.Collectible.Code.ToString())), "a recipe makes " + output);
            }

            CheckPages(system.Web);
        }

        /// <summary>Measured on the lines as they are drawn, not on how they were laid out.</summary>
        void CheckPages(WebContent web)
        {
            var pages = Topics.All.Select(topic => new TopicPage(web, topic)).ToList();
            Check(pages.SelectMany(page => page.Places.Keys).OrderBy(code => code).SequenceEqual(web.Nodes.Keys.OrderBy(code => code)), "every node is on one page " + string.Join(", ", pages.Select(page => page.Topic + " " + page.Nodes.Count + " in " + page.Columns + "x" + page.Rows)));
            Check(web.Nodes.Values.All(node => node.Branch != Branches.Mundane || Topics.All.Contains(node.Topic)), "every mundane node names its topic");
            var wrong = new List<string>();
            foreach (TopicPage page in pages)
            {
                var view = new PageView(page, 780, 560);
                if (page.Places.Values.Distinct().Count() != page.Places.Count) wrong.Add(page.Topic + " has two nodes in one place");
                var parts = new List<(string From, string To, double X1, double Y1, double X2, double Y2)>();
                foreach (var (to, from) in page.LineFrom)
                {
                    var line = view.LineTo(to);
                    if (line.ToX <= line.TurnX || line.ToY < line.FromY) wrong.Add(from + " to " + to + " runs backwards");
                    parts.Add((from, to, line.FromX, line.FromY, line.TurnX, line.FromY));
                    parts.Add((from, to, line.TurnX, line.FromY, line.TurnX, line.ToY));
                    parts.Add((from, to, line.TurnX, line.ToY, line.ToX, line.ToY));
                }
                foreach (var part in parts)
                {
                    wrong.AddRange(parts.Where(other => other.From != part.From && other.X1 <= part.X2 && other.X2 >= part.X1 && other.Y1 <= part.Y2 && other.Y2 >= part.Y1).Select(other => part.To + " touches " + other.To));
                    wrong.AddRange(page.Places.Keys.Where(node => node != part.From && node != part.To && view.PlaceOf(node) is var at && part.X1 < at.X + PageView.NodeSize / 2 && part.X2 > at.X - PageView.NodeSize / 2 && part.Y1 < at.Y + PageView.NodeSize / 2 && part.Y2 > at.Y - PageView.NodeSize / 2).Select(node => part.To + " runs through " + node));
                }
                wrong.AddRange(page.Nodes.Where(node => page.Ages.Count > 0 && page.Ages[^1] is var last && !page.Ages.Any(age => age.Code == WebContent.Ages[web.AgeOf(node)] && page.Places[node.Code].Column >= age.From && page.Places[node.Code].Column < age.From + age.Width)).Select(node => node.Code + " is in the wrong age"));
            }
            Check(wrong.Count == 0, "no lines cross or run through a node " + string.Join("; ", wrong.Take(8)));
        }

        void BadContent()
        {
            var warnings = new List<string>();
            var web = new WebContent(new[]
            {
                new NodeDef { Code = "a", Branch = "mundane" },
                new NodeDef { Code = "a", Branch = "mundane" },
                new NodeDef { Code = "orphan", Branch = "mundane", Parents = new[] { "not-there" } },
                new NodeDef { Code = "greedy", Branch = "clockwork", Needs = new() { ["mundane"] = 99 } },
                new NodeDef { Code = "nomagic", Branch = "artifice", Needs = new() { ["magic"] = 1 } },
                new NodeDef { Code = "loop1", Branch = "mundane", Parents = new[] { "loop2" } },
                new NodeDef { Code = "loop2", Branch = "mundane", Parents = new[] { "loop1" } },
                new NodeDef { Code = "othermod", Branch = "mundane", Mods = new[] { "notinstalled" } },
                new NodeDef { Code = "typo", Branch = "mundain" }
            }, mod => mod != "notinstalled", warnings.Add);
            Check(string.Join(",", web.Nodes.Keys.OrderBy(code => code)) == "a,greedy,orphan", "nodes that could never open are left out: " + string.Join(",", web.Nodes.Keys));
            Check(web.Nodes["greedy"].Needs["mundane"] == 2, "a need nobody could meet is lowered to what exists");
        }

        // ---- Progress ----

        void Fact(string subject, string property)
        {
            var fact = new TreeAttribute();
            fact.SetString("playerUid", Uid);
            fact.SetString("subject", subject);
            fact.SetString("property", property);
            sapi.Event.PushEvent(WebServer.LearnEvent, fact);
        }

        void ProgressFromFacts()
        {
            WebServer server = system.Server;
            bool hadResearch = server.HasResearch;
            var announced = new List<string>();
            EventBusListenerDelegate listener = (string name, ref EnumHandling handling, IAttribute data) => announced.Add(((ITreeAttribute)data).GetString("node"));
            sapi.Event.RegisterEventBusListener(listener, 0.5, WebServer.OpenedEvent);

            server.Reset(Uid);
            server.HasResearch = true;
            Fact("item:game:charcoal", "handled");
            Fact("process:charcoalpit", "leaking");
            Check(server.Of(Uid).Steps.Count == 0, "with Research, holding charcoal is not knowing how to make it");

            server.Reset(Uid);
            server.HasResearch = false;
            Fact("item:game:charcoal", "handled");
            Check(server.Of(Uid).Steps.Contains("mundane-charcoal#0") && !server.Of(Uid).Open.Contains("mundane-charcoal"), "a step counts early, but the node waits for its parent");
            Fact("block:game:firepit-construct1", "placed");
            Check(server.Of(Uid).Open.IsSupersetOf(new[] { "mundane-fire", "mundane-charcoal" }), "opening the parent opens the waiting child");
            Check(announced.Contains("mundane-charcoal"), "other mods are told");

            foreach (string item in new[] { "item:game:axehead-flint", "block:game:crock-red-fired", "item:game:ingot-copper", "block:game:anvil-singlehorn-copper", "item:game:plank-oak", "block:game:woodenaxle-ud", "block:game:windmillrotor-wood-north" }) Fact(item, "handled");
            Check(server.Of(Uid).Open.Contains("mundane-mechanics"), "mechanics opens after both of its steps");
            Check(!server.Of(Uid).Open.Contains("clockwork-regulation"), "Clockwork stays closed without temporal understanding");
            Fact("item:game:grain-spelt", "handled");
            Fact("block:game:linen-normal-down", "handled");
            Fact("item:game:gear-rusty", "handled");
            Fact("item:game:gear-temporal", "handled");
            Check(server.Of(Uid).Open.Contains("clockwork-regulation"), "Clockwork opens where both branches meet");

            server.Save();
            server.Unload(Uid);
            Check(server.Of(Uid).Open.Contains("clockwork-regulation"), "progress survives saving");

            foreach (NodeDef node in system.Web.Nodes.Values)
            {
                foreach (StepDef step in node.Steps) server.Learn(Uid, step.Any[0].Replace("*", "x"));
            }
            Check(server.Of(Uid).Open.Count == system.Web.Nodes.Count, "the whole web can be opened by playing: " + string.Join(",", system.Web.Nodes.Keys.Except(server.Of(Uid).Open)));

            sapi.Event.UnregisterEventBusListener(listener);
            server.HasResearch = hadResearch;
        }

        void Journal()
        {
            if (!sapi.ModLoader.IsModEnabled("research")) return;
            // Research writes the event down as well; afterwards the web starts over and has only the journal to go by
            Fact("process:pitkiln", "fired");
            Fact("item:game:firewood", "fuel");
            system.Server.Reset(Uid);
            system.Server.Sources.ReadJournal(Uid);
            Check(system.Server.Of(Uid).Open.Contains("mundane-pottery"), "what the Research journal knows opens nodes");
        }

        // ---- A stand-in player ----

        EntityPlayer body;

        /// <summary>Built from the game's own classes, because part of IPlayer is internal and can't be implemented here.</summary>
        IPlayer PlayerStub()
        {
            body = new EntityPlayer { Api = sapi, World = sapi.World };
            body.WatchedAttributes.SetString("playerUID", Uid);
            body.Stats.Initialize(sapi);
            Assembly game = sapi.World.GetType().Assembly;
            Type dataType = game.GetType("Vintagestory.Server.ServerWorldPlayerData", true), playerType = game.GetType("Vintagestory.Server.ServerPlayer", true);
            object data = RuntimeHelpers.GetUninitializedObject(dataType), player = RuntimeHelpers.GetUninitializedObject(playerType);
            AccessTools.Field(dataType, "PlayerUID").SetValue(data, Uid);
            AccessTools.Field(dataType, "Entityplayer").SetValue(data, body);
            AccessTools.Field(playerType, "worlddata").SetValue(player, data);
            return (IPlayer)player;
        }

        void NothingLocked()
        {
            IPlayer player = PlayerStub();
            body.WatchedAttributes.SetString("characterClass", "commoner");
            bool Allowed(GridRecipe recipe) => sapi.Event.TriggerMatchesRecipe(player, recipe, Array.Empty<ItemSlot>());

            new Progress().WriteTo(body);
            string[] related = system.Web.Nodes.Values.SelectMany(node => node.Recipes).ToArray();
            var devices = sapi.World.GridRecipes.Where(recipe => recipe.RequiresTrait == null && recipe.Output.ResolvedItemStack is ItemStack made
                && related.Any(pattern => WildcardUtil.Match(pattern, made.Collectible.Code.ToString()))).ToList();
            var refused = devices.Where(recipe => !Allowed(recipe)).Select(recipe => recipe.Output.ResolvedItemStack.Collectible.Code.ToString()).Distinct().ToList();
            Check(devices.Count > 0 && refused.Count == 0, $"all {devices.Count} recipes named by a node can be made with an empty web {string.Join(" ", refused)}");

            new Progress { Open = { "clockwork-regulation" } }.WriteTo(body);
            Check(Progress.ReadFrom(body).Open.SetEquals(new[] { "clockwork-regulation" }), "the client's copy reads back the same");
        }

        void Bonuses()
        {
            PlayerStub();
            float before = body.Stats.GetBlended("miningSpeedMul");
            Check(!system.GivesStats || system.Config.NodeStats, "bonuses are off unless the config turns them on");
            system.GivesStats = false;
            system.Server.Apply(body, new Progress { Open = { "mundane-copper" } });
            Check(Math.Abs(body.Stats.GetBlended("miningSpeedMul") - before) < 0.0001f, "no bonus while they are off");
            system.GivesStats = true;
            system.Server.Apply(body, new Progress { Open = { "mundane-copper", "mundane-bronze" } });
            Check(Math.Abs(body.Stats.GetBlended("miningSpeedMul") - before - 0.04f) < 0.0001f, "bonuses of open nodes add up");
            system.Server.Apply(body, new Progress());
            Check(Math.Abs(body.Stats.GetBlended("miningSpeedMul") - before) < 0.0001f, "and go away with them");
            system.GivesStats = system.Config.NodeStats;
        }

        // ---- Items ----

        void Tools()
        {
            var pick = new DummySlot(Stack("game:pickaxe-copper"));
            int max = pick.Itemstack.Collectible.GetMaxDurability(pick.Itemstack);
            pick.Itemstack.Collectible.SetDurability(pick.Itemstack, 10);
            var key = new DummySlot(Stack("techweb:windingkey"));
            var keyItem = (ItemWindingKey)key.Itemstack.Collectible;
            keyItem.Wind(key, pick);
            Check(pick.Itemstack.Collectible.GetRemainingDurability(pick.Itemstack) == 10 + (max + 1) / 2, "the key winds back half the durability");
            for (int i = 0; i < 3; i++) keyItem.Wind(key, pick);
            Check(pick.Itemstack.Collectible.GetRemainingDurability(pick.Itemstack) == max, "never beyond the full durability");
            Check(keyItem.IsRunDown(key.Itemstack) && !key.Empty, "after four uses the key is run down but not lost");

            float damage = pick.Itemstack.Collectible.GetAttackPower(pick.Itemstack);
            Set("fire", pick);
            Check(Math.Abs(pick.Itemstack.Collectible.GetAttackPower(pick.Itemstack) - damage * ToolSetting.FireDamage) < 0.001f, "a fire shard adds damage");
            Set("light", pick);
            Check(pick.Itemstack.Collectible.GetLightHsv(sapi.World.BlockAccessor, null, pick.Itemstack)[2] > 0 && Stack("game:pickaxe-copper").Collectible.GetLightHsv(sapi.World.BlockAccessor, null, Stack("game:pickaxe-copper"))[2] == 0, "a light shard glows, other tools don't");

            int plain = Wear(null), earth = Wear("earth"), life = Wear("life");
            Check(plain == 400 && earth is > 250 and < 350, $"an earth shard spares about a quarter of the wear ({earth} instead of {plain})");
            Check(life is > 210 and < 330, $"a life shard mends now and then ({life} instead of {plain})");

            IPlayer player = PlayerStub();
            Block rock = sapi.World.GetBlock(new AssetLocation("game:rock-granite"));
            var selection = new BlockSelection { Position = sapi.World.DefaultSpawnPosition.AsBlockPos };
            ItemStack fast = Stack("game:pickaxe-copper");
            float speed = fast.Collectible.GetMiningSpeed(fast, selection, rock, player);
            fast.Attributes.SetString(ToolSetting.Attribute, "air");
            Check(Math.Abs(fast.Collectible.GetMiningSpeed(fast, selection, rock, player) / speed - ToolSetting.AirSpeed) < 0.001f, "an air shard speeds up mining");
        }

        void Set(string aspect, ItemSlot tool)
        {
            var setting = new DummySlot(Stack("techweb:setting-" + aspect));
            ((ItemSetting)setting.Itemstack.Collectible).SetInto(setting, tool);
            if (!setting.Empty) Check(false, "the setting is used up");
        }

        int Wear(string setting)
        {
            // Steel lasts longer than the test
            var tool = new DummySlot(Stack("game:pickaxe-steel"));
            if (setting != null) tool.Itemstack.Attributes.SetString(ToolSetting.Attribute, setting);
            int before = tool.Itemstack.Collectible.GetRemainingDurability(tool.Itemstack);
            for (int i = 0; i < 400; i++) tool.Itemstack.Collectible.DamageItem(sapi.World, null, tool);
            return before - tool.Itemstack.Collectible.GetRemainingDurability(tool.Itemstack);
        }

        void Chronometer()
        {
            var lines = ((ItemChronometer)Stack("techweb:chronometer").Collectible).Read(sapi.World.DefaultSpawnPosition.XYZ, "en").ToList();
            Check(lines.Count >= 2 && !lines.Any(line => line.Contains("techweb:") || line.Contains('{')), "the chronometer reads: " + string.Join(" / ", lines));
            Check(ItemChronometer.Direction(0, -5) == "n" && ItemChronometer.Direction(5, 0) == "e" && ItemChronometer.Direction(-5, 5) == "sw", "and knows its directions");
        }

        // ---- Devices in the world ----

        void Devices(BlockPos site)
        {
            IBlockAccessor blocks = sapi.World.BlockAccessor;
            var time = sapi.ModLoader.GetModSystem<SystemTemporalStability>();
            BlockPos engine = site.Copy();
            // Deep down, where time is unsteady enough for a bonus to show
            engine.Y = 20;
            BlockPos lamp = site.Copy();
            lamp.Y = Math.Min(sapi.WorldManager.MapSizeY - 20, blocks.GetRainMapHeightAt(site) + 60);

            float Stability(int dx) => time.GetTemporalStability(engine.X + dx + 0.5, engine.Y + 0.5, engine.Z + 0.5);
            for (int dx = -2; dx <= 2; dx++) blocks.SetBlock(0, engine.AddCopy(dx, 0, 0));
            float near = Stability(10), far = Stability(30);

            void Place(string code, BlockPos pos) => blocks.SetBlock(sapi.World.GetBlock(new AssetLocation(code)).Id, pos);
            Place("techweb:stabilityengine-north", engine);
            Place("game:woodenaxle-we", engine.AddCopy(BlockFacing.EAST));

            Place("game:chest-south", lamp);
            Place("game:chest-south", lamp.AddCopy(12, 0, 0));
            var chest = blocks.GetBlockEntity<BlockEntityContainer>(lamp).Inventory;
            var farChest = blocks.GetBlockEntity<BlockEntityContainer>(lamp.AddCopy(12, 0, 0)).Inventory;
            ItemStack food = Stack("game:redmeat-raw");
            float rate = chest.GetTransitionSpeedMul(EnumTransitionType.Perish, food), farRate = farChest.GetTransitionSpeedMul(EnumTransitionType.Perish, food);
            float cure = chest.GetTransitionSpeedMul(EnumTransitionType.Cure, food);
            Place("techweb:stillnesslamp", lamp.UpCopy(2));
            Check(Math.Abs(chest.GetTransitionSpeedMul(EnumTransitionType.Perish, food) - rate * 0.5f) < 0.001f, "food near a stillness lamp spoils half as fast");
            Check(farChest.GetTransitionSpeedMul(EnumTransitionType.Perish, food) == farRate, "food out of its reach is not changed");
            Check(chest.GetTransitionSpeedMul(EnumTransitionType.Cure, food) == cure, "curing is not slowed");

            Place("techweb:worldheart", lamp.UpCopy(3));
            Check(Math.Abs(chest.GetTransitionSpeedMul(EnumTransitionType.Perish, food) - rate * 0.25f) < 0.001f, "a worldheart beats the lamp, they don't add up");
            blocks.SetBlock(0, lamp.UpCopy(3));
            blocks.SetBlock(0, lamp.UpCopy(2));
            Check(chest.GetTransitionSpeedMul(EnumTransitionType.Perish, food) == rate, "all back to normal without them");

            sapi.Event.RegisterCallback(_ => Run(() =>
            {
                Check(Stability(10) <= near + 0.001f, "an engine without power does nothing");
                // The creative rotor's power comes out opposite its side, and it finds the network when it is placed
                Place("game:creativerotor-east", engine.AddCopy(BlockFacing.EAST, 2));
                sapi.Event.RegisterCallback(_ => Run(() =>
                {
                    float bonus = Stability(10) - near;
                    float strength = blocks.GetBlockEntity<BlockEntityStabilityEngine>(engine).Strength;
                    Check(strength > 0.1f && Math.Abs(bonus - 0.6f * strength) < 0.02f || near + bonus >= 1.499f, $"a running engine steadies time (strength {strength:0.00}, stability {near:0.00} to {near + bonus:0.00})");
                    Check(Math.Abs(Stability(30) - far) < 0.001f, "but not beyond its reach");
                    blocks.SetBlock(0, engine);
                    Check(Math.Abs(Stability(10) - near) < 0.001f, "and stops when it is taken away");
                    sapi.Logger.Notification("[techwebtest] done: {0} passed, {1} failed", passed, failed);
                }), 20000);
            }), 3000);
        }
    }
}
