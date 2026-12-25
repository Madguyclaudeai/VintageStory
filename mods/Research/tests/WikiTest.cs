using System.Text.RegularExpressions;
using System;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Cairo;
using Research;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace ResearchTests
{
    /// <summary>
    /// /wikitest [folder]: builds, lays out and "renders" handbook pages on a server, with everything only a client has replaced by stand-ins.
    /// Item pictures become their names, so that the drawings show what stands where. It can't show how it looks in the game.
    /// </summary>
    public class WikiTestSystem : ModSystem
    {
        ICoreServerAPI sapi;
        ICoreClientAPI capi;
        ItemStack[] allStacks;
        readonly List<(double x, double y, double size, string name)> drawn = new();
        int passed, failed;
        WikiFamilies families;

        static WikiTestSystem()
        {
            try { NativeLibrary.SetDllImportResolver(typeof(Context).Assembly, (name, assembly, path) => name.Contains("cairo") && NativeLibrary.TryLoad("libcairo.so.2", out nint handle) ? handle : IntPtr.Zero); }
            catch (InvalidOperationException) { }
        }

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.ChatCommands.Create("wikitest").RequiresPrivilege(Privilege.controlserver).WithArgs(api.ChatCommands.Parsers.OptionalWord("folder"), api.ChatCommands.Parsers.OptionalWord("only")).HandleWith(args =>
            {
                try { Run(args[0] as string ?? "/tmp", args[1] as string == "window"); }
                catch (Exception e) { Check("ran", false, e.ToString()); }
                api.Logger.Notification("[wikitest] {0}: {1} passed, {2} failed", failed == 0 ? "ALL PASS" : "FAILED", passed, failed);
                return TextCommandResult.Success();
            });
        }

        static bool NoGuides(ref HashSet<string> __result)
        {
            __result = new HashSet<string> { "tutorial" };
            return false;
        }

        static bool NoPicture(ref ImageSurface __result)
        {
            __result = new ImageSurface(Format.Argb32, 16, 16);
            return false;
        }

        static bool KeyName(GlKeys key, ref string __result)
        {
            __result = key.ToString();
            return false;
        }

        void Check(string what, bool ok, object detail = null)
        {
            if (ok) passed++; else failed++;
            sapi.Logger.Notification("[wikitest] {0} {1} ({2})", ok ? "PASS" : "FAIL", what, detail);
        }

        /// <param name="windowOnly">Skips the pages, which take most of the time.</param>
        void Run(string folder, bool windowOnly)
        {
            object render = StandIn.Make(typeof(IRenderAPI), null, new()
            {
                ["get_ScissorStack"] = new Stack<ElementBounds>(), ["get_FrameWidth"] = 1920, ["get_FrameHeight"] = 1080,
                ["RenderItemstackToGui"] = new System.Func<object[], object>(args => { drawn.Add(((double)args[1], (double)args[2], (float)args[4] / 0.58, ((ItemSlot)args[0]).Itemstack.GetName() + ((bool)args[^1] && ((ItemSlot)args[0]).StackSize > 1 ? " x" + ((ItemSlot)args[0]).StackSize : ""))); return null; })
            });
            // The names of keys come from the window library, which a server doesn't have
            new HarmonyLib.Harmony("researchtests").Patch(HarmonyLib.AccessTools.Method(typeof(GlKeyNames), "GetKeyName", new[] { typeof(GlKeys) }), new HarmonyLib.HarmonyMethod(typeof(WikiTestSystem), nameof(KeyName)));
            object player = Player();
            object gui = StandIn.Make(typeof(IGuiAPI), null, new() { ["get_WindowBounds"] = ElementBounds.Fixed(0, 0, 1920, 1080).WithEmptyParent(), ["get_TextTexture"] = new System.Func<object[], object>(_ => new TextTextureUtil(capi)), ["get_Text"] = new TextDrawUtil(), ["get_Icons"] = new System.Func<object[], object>(_ => new IconUtil(capi)),
                ["CreateCompo"] = new System.Func<object[], object>(args =>
                {
                    ((ElementBounds)args[1]).ParentBounds = capi.Gui.WindowBounds;
                    capi.Gui.WindowBounds.CalcWorldBounds();
                    return Activator.CreateInstance(typeof(GuiComposer), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { capi, args[1], args[0] }, null);
                }),
                ["LoadOrUpdateCairoTexture"] = new System.Func<object[], object>(args => { if (picture != null && ((ImageSurface)args[0]).Height > 100) ((ImageSurface)args[0]).WriteToPng(picture); return null; }) });
            var keys = new Vintagestory.API.Datastructures.OrderedDictionary<string, HotKey> { ["jump"] = new HotKey { Code = "jump", Name = "Jump", KeyCombinationType = HotkeyType.MovementControls, CurrentMapping = new KeyCombination { KeyCode = (int)GlKeys.Space } }, ["map"] = new HotKey { Code = "map", Name = "Map", KeyCombinationType = HotkeyType.HelpAndOverlays, CurrentMapping = new KeyCombination { KeyCode = (int)GlKeys.M, Ctrl = true } } };
            capi = (ICoreClientAPI)StandIn.Make(typeof(ICoreClientAPI), sapi, new() { ["get_Input"] = StandIn.Make(typeof(IInputAPI), null, new() { ["get_HotKeys"] = keys }), ["get_World"] = StandIn.Make(typeof(IClientWorldAccessor), sapi.World, new() { ["get_Player"] = player, ["get_Calendar"] = StandIn.Make(typeof(IClientGameCalendar), sapi.World.Calendar) }), ["get_Render"] = render, ["get_Gui"] = gui });

            allStacks = sapi.World.Collectibles.SelectMany(thing => thing.GetHandBookStacks(capi) ?? new()).ToArray();
            // The handbook fills these when it loads
            sapi.ObjectCache["handbookallstacks"] = allStacks;
            sapi.ObjectCache["handbookpierecipes"] = Array.Empty<CookingRecipe>();
            sapi.ObjectCache["handbookmealrecipes"] = sapi.GetCookingRecipes().ToArray();
            sapi.Logger.Notification("[wikitest] {0} things have a page", allStacks.Length);

            Check("the handbook has what the mod hooks into", HarmonyLib.AccessTools.Method(typeof(ModSystemSurvivalHandbook), "onComposePage") != null && HarmonyLib.AccessTools.Field(typeof(ModSystemSurvivalHandbook), "dialog") != null);

            if (windowOnly)
            {
                Families(folder);
                Window(folder);
                return;
            }

            // One page of each kind of thing, and some that matter most
            var pages = allStacks.GroupBy(stack => stack.Class + stack.Collectible.FirstCodePart()).Select(group => group.First()).ToList();
            var clock = Stopwatch.StartNew();
            var problems = new List<string>();
            var tooLong = new List<string>();
            int recipes = 0, slides = 0, notEvery = 0, trouble = 0;
            foreach (ItemStack stack in pages)
            {
                RichTextComponentBase[] before = null;
                try { before = Original(stack); }
                catch (Exception e) { trouble++; if (trouble < 6) sapi.Logger.Notification("[wikitest] the game's own page of {0}: {1}", stack.Collectible.Code, e.ToString().Split('\n').Take(4).Aggregate((a, b) => a + b)); continue; }
                try
                {
                    var after = Wiki.StandStill(capi, before, _ => true);
                    recipes += after.OfType<WikiRecipeTile>().Count();
                    if (after.OfType<WikiRecipeTile>().Count() > 12) tooLong.Add(stack.Collectible.Code + " " + after.OfType<WikiRecipeTile>().Count());
                    slides += after.Count(part => part is SlideshowGridRecipeTextComponent || part is SlideshowItemstackTextComponent show && show.Itemstacks.Length > 1);
                    LayOut(after);
                    drawn.Clear();
                    foreach (var part in after) if (part is WikiTile) part.RenderInteractiveElements(0.1f, 0, 0, 50);
                }
                catch (Exception e) { problems.Add(stack.Collectible.Code + ": " + e.ToString().Split('\n').Take(4).Aggregate((a, b) => a + b)); }
            }
            Check("the game's pages can be made here", trouble < pages.Count / 20, trouble + " of " + pages.Count + " can't");
            Check("every kind of page can be reworked", problems.Count == 0, problems.Count + " problems: " + string.Join(" || ", problems.Take(5)));
            Check("nothing flips through pictures any more", slides == 0, slides + " left, " + recipes + " recipes, " + clock.ElapsedMilliseconds + " ms");
            sapi.Logger.Notification("[wikitest] pages with many recipes: {0}", string.Join(", ", tooLong));

            foreach (string code in new[] { "axe-felling-copper", "axe-flint", "chest-east", "torch-basic-lit-up", "plank-oak", "bucket", "bed-wood-head-north", "ladder-wood-north", "ingot-tinbronze" })
            {
                ItemStack stack = allStacks.FirstOrDefault(one => one.Collectible.Code.Path == code) ?? allStacks.FirstOrDefault(one => one.Collectible.Code.Path.StartsWith(code.Split('-')[0] + "-"));
                if (stack == null) { sapi.Logger.Notification("[wikitest] no {0}", code); continue; }
                Draw(stack, System.IO.Path.Combine(folder, "wiki-" + stack.Collectible.Code.Path + ".png"));
            }
            var axe = Wiki.StandStill(capi, Original(new ItemStack(sapi.World.GetItem(new AssetLocation("axe-flint")))), _ => true).OfType<WikiRecipeTile>().ToList();
            Check("the axe shows both handles in one tile", axe.Count == 1 && axe[0].Recipe.Slots[3].Stacks.Count == 2 && axe[0].Recipe.Result.Stacks.Count == 2, string.Join(", ", axe.Select(tile => string.Join("/", tile.Recipe.Slots[3].Stacks.Select(one => one.GetName())))));
            Families(folder);
            Topics(folder);
            Window(folder);
            sapi.Logger.Notification("[wikitest] stood in for: {0}", string.Join(", ", StandIn.Asked.Take(60)));
        }

        void Families(string folder)
        {
            var topics = new WikiTopics(capi);
            topics.AddPages(new List<GuiHandbookPage>());
            families = new WikiFamilies(capi);
            var pages = allStacks.Select(stack => (GuiHandbookPage)new GuiHandbookItemStackPage(capi, stack)).ToList();
            var usual = pages.Where(page => !page.IsDuplicate).ToList();
            var clock = Stopwatch.StartNew();
            var merged = WikiFamilyPage.Merge(capi, pages, families, topics.HasCreature);
            long time = clock.ElapsedMilliseconds;
            var listed = merged.Where(page => !page.IsDuplicate).ToList();
            familyPages = listed.OfType<WikiFamilyPage>().ToDictionary(page => page.PageCode);
            Check("the lists hold only merged pages", listed.Count == families.All.Count && listed.All(page => page is WikiFamilyPage), usual.Count + " pages became " + listed.Count + " in " + time + " ms");
            sapi.Logger.Notification("[wikitest] by category: {0}", string.Join(", ", families.All.GroupBy(family => family.Category).OrderByDescending(some => some.Count()).Select(some => some.Key + " " + some.Count())));
            File.WriteAllLines(System.IO.Path.Combine(folder, "pages.tsv"), families.All.Select(family => string.Join("\t", family.Category, family.Title, family.Versions.Count, family.Key, string.Join(" / ", family.Versions.Select(stack => stack.GetName()).Distinct().Take(5)))));

            var codes = merged.GroupBy(page => page.PageCode).ToDictionary(page => page.Key, page => page.Count());
            var lost = pages.Where(page => !codes.ContainsKey(page.PageCode)).ToList();
            Check("every version still has its page for links", lost.Count == 0 && usual.All(page => families.Of(page.PageCode) != null || topics.HasCreature(((GuiHandbookItemStackPage)page).Stack)), lost.Count);
            Check("every category has pages", WikiFamilies.Categories.All(category => families.All.Any(family => family.Category == category)));
            Check("every category has a name", HandbookTabsPatch.Tabs(new[] { "stack", "guide" }).All(tab => !tab.Name.StartsWith("handbook-category-") || ((HandbookTab)tab).CategoryCode == "guide"), HandbookTabsPatch.Tabs(new[] { "stack" }).Length + " tabs");

            // As the search box does it
            WikiFamilyPage Find(string search)
            {
                WikiFamilyPage.SearchWords = search.Split(' ');
                return (WikiFamilyPage)listed.OrderByDescending(page => Score(page, @"\b(" + search.Replace(' ', '|') + @")\b")).ThenByDescending(page => Score(page, "(" + search.Replace(' ', '|') + ")")).ThenBy(page => page.GetPageText().Title.Length).First();
            }
            static int Score(GuiHandbookPage page, string words) => System.Text.RegularExpressions.Regex.Matches(page.GetPageText().Title, words, System.Text.RegularExpressions.RegexOptions.IgnoreCase).Count;
            foreach (var (search, title, version) in new[] { ("iron hammer", "Hammer", "Iron hammer"), ("hammer", "Hammer", "Copper hammer"), ("granite cobblestone stairs", "Cobblestone stairs", "Granite cobblestone stairs") })
            {
                WikiFamilyPage found = Find(search);
                Check("searching for " + search, found.Family.Title == title && found.Stack.GetName() == version, found.Family.Title + ", " + found.Stack.GetName());
            }
            WikiFamilyPage.SearchWords = Array.Empty<string>();

            var problems = new List<string>();
            int recipes = 0;
            clock.Restart();
            long slowest = 0;
            string slow = "";
            foreach (WikiFamily family in families.All.Where(family => family.Versions.Count > 1))
            {
                long start = clock.ElapsedMilliseconds;
                ItemStack stack = family.Versions[^1];
                try
                {
                    var parts = Wiki.Improve(capi, new GuiHandbookItemStackPage(capi, stack), Original(stack), new KnowledgeBook(), topics, families, _ => true);
                    recipes += parts.OfType<WikiRecipeTile>().Count();
                    var tables = parts.OfType<WikiVersionsTile>().ToList();
                    if (tables.Count != 1 || tables[0].Framed != 1) problems.Add(family.Title + ": " + tables.Count + " tables, " + tables.FirstOrDefault()?.Framed + " framed");
                    LayOut(parts);
                }
                catch (Exception e) { problems.Add(family.Title + ": " + e.ToString().Split('\n').Take(4).Aggregate((a, b) => a + b)); }
                if (clock.ElapsedMilliseconds - start > slowest) (slowest, slow) = (clock.ElapsedMilliseconds - start, family.Title);
            }
            Check("every merged page has its table with the right version framed", problems.Count == 0, problems.Count + ": " + string.Join(" || ", problems.Take(6)));
            sapi.Logger.Notification("[wikitest] {0} recipes on merged pages, slowest page {1} with {2} ms", recipes, slow, slowest);

            foreach (string code in new[] { "hammer-iron", "axe-felling-copper", "clothes-foot-knee-high-fur-boots", "armor-body-plate-iron", "bread-spelt-perfect", "soil-medium-none", "plankslab-oak-down-free", "redmeat-cooked", "lantern-large-up", "chest-east", "ore-poor-malachite-limestone" })
            {
                ItemStack stack = allStacks.FirstOrDefault(one => one.Collectible.Code.Path == code);
                if (stack == null) { sapi.Logger.Notification("[wikitest] no {0}", code); continue; }
                Picture(Wiki.Improve(capi, new GuiHandbookItemStackPage(capi, stack), Original(stack), new KnowledgeBook(), topics, families, _ => true), System.IO.Path.Combine(folder, "wiki-merged-" + code + ".png"));
            }
        }

        /// <summary>What a page says, for reading through.</summary>
        static string Words(RichTextComponentBase[] parts) => string.Concat(parts.OfType<RichTextComponent>().Select(part => part.DisplayText));

        /// <summary>Opens the game's real handbook window, with the mod's changes, and clicks through it.</summary>
        void Window(string folder)
        {
            var harmony = new HarmonyLib.Harmony("researchtests");
            var listed = families.All.Select(family => (GuiHandbookPage)WikiFamilyPageOf(family)).ToList();
            // The game's guides come from a mod system that only a client has
            harmony.Patch(HarmonyLib.AccessTools.Method(typeof(GuiDialogSurvivalHandbook), "initCustomPages"), new HarmonyLib.HarmonyMethod(typeof(WikiTestSystem), nameof(NoGuides)));
            // A server doesn't have the pictures behind the window either
            foreach (var method in typeof(GuiElement).GetMethods(BindingFlags.Static | BindingFlags.Public).Where(method => method.Name == "getImageSurfaceFromAsset")) harmony.Patch(method, new HarmonyLib.HarmonyMethod(typeof(WikiTestSystem), nameof(NoPicture)));
            var dialog = new GuiDialogSurvivalHandbook(capi, () => listed, (page, composer, bounds, open) => composer.AddRichtext("", CairoFont.WhiteSmallText(), bounds, "richtext"));
            object Get(string field) => HarmonyLib.AccessTools.Field(typeof(GuiDialogHandbook), field).GetValue(dialog);
            Check("the window loads its pages", System.Threading.SpinWait.SpinUntil(() => !(bool)Get("loadingPagesAsync"), 10000));
            void Call(string method, params object[] args) => HarmonyLib.AccessTools.Method(typeof(GuiDialogHandbook), method).Invoke(dialog, args);
            GuiTab[] Tabs() => (GuiTab[])HarmonyLib.AccessTools.Field(typeof(GuiElementVerticalTabs), "tabs").GetValue(((GuiComposer)Get("overviewGui")).GetVerticalTab("verticalTabs"));
            // What is listed has to be what the marked tab stands for
            string Marked() => string.Join("+", Tabs().Where(tab => tab.Active).Select(tab => ((HandbookTab)tab).CategoryCode ?? "everything"));
            string Shown() => string.Join("+", ((IEnumerable<IFlatListItem>)Get("shownHandbookPages")).Select(page => ((GuiHandbookPage)page).CategoryCode).Distinct().OrderBy(code => code));

            float scale = RuntimeEnv.GUIScale;
            var cut = new List<string>();
            foreach (float size in new[] { 1.5f, 1.25f, 0.75f, 1f })
            {
                RuntimeEnv.GUIScale = size;
                Call("initOverviewGui");
                GuiElementVerticalTabs element = ((GuiComposer)Get("overviewGui")).GetVerticalTab("verticalTabs");
                int widest = ((int[])HarmonyLib.AccessTools.Field(typeof(GuiElementVerticalTabs), "tabWidths").GetValue(element)).Max();
                sapi.Logger.Notification("[wikitest] at size {0} the tabs need {1} of {2}", size, widest, element.Bounds.InnerWidth);
                if (widest + 1 > element.Bounds.InnerWidth || element.Bounds.absX + element.Bounds.InnerWidth > element.Bounds.ParentBounds.absX + 2) cut.Add(size + ": " + widest + " in " + element.Bounds.InnerWidth);
                picture = System.IO.Path.Combine(folder, "tabs-" + size + ".png");
                element.ComposeTextElements(null, null);
                picture = null;
            }
            RuntimeEnv.GUIScale = scale;
            Check("the names on the tabs aren't cut off", cut.Count == 0, string.Join(", ", cut));

            GuiTab Tab(string category) => Tabs()[HandbookTabsPatch.IndexOf(Tabs(), category)];
            ((GuiComposer)Get("overviewGui")).GetVerticalTab("verticalTabs").SetValue(HandbookTabsPatch.IndexOf(Tabs(), "wiki-tools"));
            string first = Marked() + " lists " + Shown();
            dialog.selectTab("wiki-tools");
            Call("onLeftClickListElement", 0);
            Call("OnDetailViewTabClicked", 0, Tab("wiki-ground"));
            string second = Marked() + " lists " + Shown();
            dialog.Search("anthracite");
            Check("the marked tab is the one that is listed", first == "wiki-tools lists wiki-tools" && second == "wiki-ground lists wiki-ground" && Marked() == "everything", first + "; " + second + "; after a search " + Marked());
        }

        WikiFamilyPage WikiFamilyPageOf(WikiFamily family) => familyPages[WikiFamilyPage.Prefix + family.Key];
        Dictionary<string, WikiFamilyPage> familyPages;
        /// <summary>Where the next picture that the game makes is saved.</summary>
        string picture;

        void Topics(string folder)
        {
            foreach (string old in Directory.GetFiles(folder, "text-*.txt")) File.Delete(old);
            var topics = new WikiTopics(capi);
            byte[] sent = SerializerUtil.Serialize(new CreaturePacket { Creatures = WikiCreature.Collect(sapi), Places = WikiPlace.Collect(sapi) });
            topics.SetNature(SerializerUtil.Deserialize<CreaturePacket>(sent));
            Check("places are known", topics.Places.GroupBy(place => place.Kind).Count() == 3, string.Join(", ", topics.Places.GroupBy(place => place.Kind).Select(kind => kind.Key + " " + kind.Count())));
            sapi.Logger.Notification("[wikitest] {0} creatures in {1} bytes", topics.Creatures.Count, sent.Length);
            var pages = new List<GuiHandbookPage>();
            topics.AddPages(pages);

            var names = pages.Cast<WikiTopicPage>().Select(page => page.GetPageText().Title).Concat(families.All.Select(family => family.Title)).GroupBy(name => name.ToLowerInvariant()).Where(same => same.Count() > 1).Select(same => same.First() + " " + same.Count()).ToList();
            Check("no two pages go by one name", names.Count == 0, string.Join(", ", names));

            var codes = pages.Select(page => page.PageCode).ToHashSet();
            Check("page codes are unique", codes.Count == pages.Count, pages.Count + " pages, " + topics.Written.Count + " written, " + pages.Count(page => page is WikiCreaturePage) + " of creatures");
            codes.UnionWith(allStacks.Select(stack => Wiki.PageOf(capi, stack)));
            codes.UnionWith(sapi.Assets.GetMany<GuiHandbookTextPage>(sapi.Logger, "config/handbook").Values.Select(page => page.pageCode));

            var dead = new SortedSet<string>();
            var problems = new List<string>();
            foreach (WikiTopicPage page in pages.Cast<WikiTopicPage>())
            {
                try
                {
                    var parts = page.Parts(capi, _ => true);
                    foreach (LinkTextComponent link in parts.OfType<LinkTextComponent>())
                    {
                        string target = link.Href.Replace("handbook://", "").Replace("\\", "");
                        // Links that start a search are the game's own
                        if (!codes.Contains(target) && !target.StartsWith("handbooksearch://")) dead.Add(page.PageCode + " > " + target);
                    }
                    File.WriteAllText(System.IO.Path.Combine(folder, "text-" + page.CategoryCode + "-" + page.PageCode.Replace(':', '-') + ".txt"), Words(parts));
                    Picture(parts, System.IO.Path.Combine(folder, page.PageCode.Replace(':', '-') + ".png"));
                }
                catch (Exception e) { problems.Add(page.PageCode + ": " + e.ToString().Split('\n').Take(4).Aggregate((a, b) => a + b)); }
            }
            Check("every page about how things work can be shown", problems.Count == 0, string.Join(" || ", problems.Take(4)));
            Check("every link on them goes somewhere", dead.Count == 0, dead.Count + ": " + string.Join(", ", dead.Take(40)));

            var things = allStacks.Select(stack => stack.Collectible).Distinct().ToList();
            Check("the first lines of every page are understood", topics.Written.All(topic => !Regex.IsMatch(topic.Text, "^(things|tab):", RegexOptions.Multiline)), "");
            var unused = topics.AllLinked.SelectMany(topic => topic.Things.Where(pattern => !things.Any(thing => WildcardUtil.Match(pattern, thing.Code))).Select(pattern => topic.Code + " " + pattern)).ToList();
            Check("every pattern fits something", unused.Count == 0, string.Join(", ", unused));
            var linked = things.Count(thing => topics.LinksFor(new ItemStack(thing)) != null);
            var most = things.OrderByDescending(thing => topics.LinksFor(new ItemStack(thing))?.Count(c => c == '•') ?? 0).First();
            sapi.Logger.Notification("[wikitest] {0} of {1} things link to a page about how they work; {2} to most: {3}", linked, things.Count, most.Code, topics.LinksFor(new ItemStack(most)));
            var meat = topics.LinkCreatures(Original(allStacks.First(stack => stack.Collectible.Code.Path == "redmeat-raw"))).OfType<LinkTextComponent>().Count(link => link.Href.Contains("creature"));
            Check("meat links to the animals that give and eat it", meat > 10, meat);

            foreach (string code in new[] { "redmeat-raw", "crucible-tan-fired", "quern-granite" })
            {
                ItemStack stack = allStacks.FirstOrDefault(one => one.Collectible.Code.Path == code);
                if (stack == null) { sapi.Logger.Notification("[wikitest] no {0}", code); continue; }
                Picture(Wiki.Improve(capi, new GuiHandbookItemStackPage(capi, stack), Original(stack), new KnowledgeBook(), topics, families, _ => true), System.IO.Path.Combine(folder, "wiki-item-" + code + ".png"));
            }
        }

        /// <summary> Part of the player interface is internal to the game, so an empty one of the game's own stands in. </summary>
        object Player()
        {
            const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var assembly = sapi.World.GetType().Assembly;
            object Empty(string name) => System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(assembly.GetType("Vintagestory.Client.NoObf." + name, true));
            void Set(object on, string field, object value) => on.GetType().GetField(field, any).SetValue(on, value);

            object player = Empty("ClientPlayer"), data = Empty("ClientWorldPlayerData");
            var entity = new EntityPlayer { World = sapi.World, Api = sapi };
            Set(data, "entityplayer", entity);
            Set(data, "PlayerUID", "tester");
            Set(data, "PlayerName", "Tester");
            Set(player, "worlddata", data);
            return player;
        }

        RichTextComponentBase[] Original(ItemStack stack)
        {
            var behavior = new CollectibleBehaviorHandbookTextAndExtraInfo(stack.Collectible);
            behavior.OnLoaded(capi);
            return behavior.GetHandbookInfo(new DummySlot(stack), capi, allStacks, _ => true);
        }

        GuiElementRichtext LayOut(RichTextComponentBase[] parts)
        {
            ElementBounds bounds = ElementBounds.Fixed(0, 0, 500, 10).WithEmptyParent();
            var text = new GuiElementRichtext(capi, parts, bounds);
            text.BeforeCalcBounds();
            bounds.CalcWorldBounds();
            return text;
        }

        void Draw(ItemStack stack, string file)
        {
            Picture(Wiki.StandStill(capi, Original(stack), _ => true), file);
            sapi.Logger.Notification("[wikitest] drew {0}", file);
        }

        void Picture(RichTextComponentBase[] parts, string file)
        {
            GuiElementRichtext text = LayOut(parts);
            int height = Math.Min(6000, (int)text.TotalHeight + 20);
            using var surface = new ImageSurface(Format.Argb32, 540, height);
            using var ctx = new Context(surface);
            ctx.SetSourceRGB(0.25, 0.2, 0.15);
            ctx.Paint();
            text.ComposeFor(text.Bounds, ctx, surface);

            drawn.Clear();
            foreach (var part in parts) part.RenderInteractiveElements(0.1f, 0, 0, 50);
            foreach (var (x, y, size, name) in drawn)
            {
                double s = size * 0.9;
                ctx.SetSourceRGBA(0.45, 0.36, 0.28, 1);
                ctx.Rectangle(x - s / 2, y - s / 2, s, s);
                ctx.Fill();
                CairoFont font = CairoFont.WhiteDetailText().WithFontSize(7);
                font.SetupContext(ctx);
                double line = y - s / 2 + 8;
                foreach (string word in name.Split(' '))
                {
                    ctx.MoveTo(x - s / 2 + 1, line);
                    ctx.ShowText(word.Length > 9 ? word.Substring(0, 9) : word);
                    line += 8;
                    if (line > y + s / 2) break;
                }
            }
            // Links are drawn on top in the game, so they are missing above
            foreach (LinkTextComponent link in parts.OfType<LinkTextComponent>())
            {
                var lines = link.Lines;
                if (lines == null) continue;
                CairoFont font = CairoFont.WhiteSmallText().WithColor(new[] { 0.6, 0.75, 1, 1 });
                font.SetupContext(ctx);
                foreach (TextLine line in lines)
                {
                    ctx.MoveTo(line.Bounds.X, line.Bounds.Y + font.GetFontExtents().Ascent);
                    ctx.ShowText(line.Text);
                }
            }
            surface.WriteToPng(file);
        }
    }
}
