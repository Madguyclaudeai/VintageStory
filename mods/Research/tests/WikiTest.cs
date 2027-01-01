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
    public partial class WikiTestSystem : ModSystem
    {
        ICoreServerAPI sapi;
        ICoreClientAPI capi;
        ItemStack[] allStacks;
        readonly List<(double x, double y, double size, string name, bool grey)> drawn = new();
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
                try { Run(args[0] as string ?? "/tmp", args[1] as string); }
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
            using var ctx = new Context(__result);
            ctx.SetSourceRGB(0.27, 0.21, 0.17);
            ctx.Paint();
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

        /// <param name="only">"window" or "journal" to skip the pages, which take most of the time.</param>
        void Run(string folder, string only)
        {
            static double Number(object value) => Convert.ToDouble(value);
            object Texture(object[] args)
            {
                if (args[0] is not int id) return null;
                if (args[1] is ElementBounds at) screen.Texture(id, at.renderX, at.renderY, at.OuterWidth, at.OuterHeight);
                else screen.Texture(id, Number(args[1]), Number(args[2]), Number(args[3]), Number(args[4]));
                return null;
            }
            object render = StandIn.Make(typeof(IRenderAPI), null, new()
            {
                ["get_ScissorStack"] = new Stack<ElementBounds>(), ["get_FrameWidth"] = new System.Func<object[], object>(_ => screen.Width), ["get_FrameHeight"] = new System.Func<object[], object>(_ => screen.Height),
                ["Render2DTexture"] = new System.Func<object[], object>(Texture), ["Render2DTexturePremultipliedAlpha"] = new System.Func<object[], object>(Texture),
                ["Render2DLoadedTexture"] = new System.Func<object[], object>(args => { var texture = (LoadedTexture)args[0]; screen.Texture(texture.TextureId, Number(args[1]), Number(args[2]), texture.Width, texture.Height); return null; }),
                ["RenderRectangle"] = new System.Func<object[], object>(args => { screen.Frame(Number(args[0]), Number(args[1]), Number(args[3]), Number(args[4]), (int)args[5]); return null; }),
                ["PushScissor"] = new System.Func<object[], object>(args => { screen.PushClip((ElementBounds)args[0]); return null; }), ["PopScissor"] = new System.Func<object[], object>(_ => { screen.PopClip(); return null; }),
                ["RenderItemstackToGui"] = new System.Func<object[], object>(args => { screen.Item((double)args[1], (double)args[2], (float)args[4] / 0.58, ((ItemSlot)args[0]).Itemstack.GetName(), args.OfType<int>().First() == WikiCell.GreyTint); drawn.Add(((double)args[1], (double)args[2], (float)args[4] / 0.58, ((ItemSlot)args[0]).Itemstack.GetName() + ((bool)args[^1] && ((ItemSlot)args[0]).StackSize > 1 ? " x" + ((ItemSlot)args[0]).StackSize : ""), args.OfType<int>().First() == WikiCell.GreyTint)); return null; })
            });
            // The names of keys come from the window library, which a server doesn't have
            new HarmonyLib.Harmony("researchtests").Patch(HarmonyLib.AccessTools.Method(typeof(GlKeyNames), "GetKeyName", new[] { typeof(GlKeys) }), new HarmonyLib.HarmonyMethod(typeof(WikiTestSystem), nameof(KeyName)));
            object player = Player();
            object gui = StandIn.Make(typeof(IGuiAPI), null, new() { ["get_LoadedGuis"] = loadedGuis, ["get_OpenedGuis"] = openedGuis, ["TriggerDialogOpened"] = new System.Func<object[], object>(args => { Opened((GuiDialog)args[0]); return null; }), ["TriggerDialogClosed"] = new System.Func<object[], object>(args => { openedGuis.Remove((GuiDialog)args[0]); return null; }),
                ["get_WindowBounds"] = new System.Func<object[], object>(_ => screenBounds), ["get_TextTexture"] = new System.Func<object[], object>(_ => new TextTextureUtil(capi)), ["get_Text"] = new TextDrawUtil(), ["get_Icons"] = new System.Func<object[], object>(_ => new IconUtil(capi)),
                ["CreateCompo"] = new System.Func<object[], object>(args =>
                {
                    ((ElementBounds)args[1]).ParentBounds = capi.Gui.WindowBounds;
                    capi.Gui.WindowBounds.CalcWorldBounds();
                    return Activator.CreateInstance(typeof(GuiComposer), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new[] { capi, args[1], args[0] }, null);
                }),
                ["LoadOrUpdateCairoTexture"] = new System.Func<object[], object>(args => { if (picture != null && ((ImageSurface)args[0]).Height > 100) ((ImageSurface)args[0]).WriteToPng(picture); if (screen.On) { var into = (LoadedTexture)args[2] ?? new LoadedTexture(capi); into.TextureId = screen.Keep((ImageSurface)args[0]); into.Width = ((ImageSurface)args[0]).Width; into.Height = ((ImageSurface)args[0]).Height; args[2] = into; } return null; }),
                ["LoadCairoTexture"] = new System.Func<object[], object>(args => screen.Keep((ImageSurface)args[0])) });
            var keys = new Vintagestory.API.Datastructures.OrderedDictionary<string, HotKey> { ["jump"] = new HotKey { Code = "jump", Name = "Jump", KeyCombinationType = HotkeyType.MovementControls, CurrentMapping = new KeyCombination { KeyCode = (int)GlKeys.Space } }, ["map"] = new HotKey { Code = "map", Name = "Map", KeyCombinationType = HotkeyType.HelpAndOverlays, CurrentMapping = new KeyCombination { KeyCode = (int)GlKeys.M, Ctrl = true } } };
            capi = (ICoreClientAPI)StandIn.Make(typeof(ICoreClientAPI), sapi, new() { ["get_Logger"] = sapi.Logger, ["get_Input"] = StandIn.Make(typeof(IInputAPI), null, new() { ["get_HotKeys"] = keys, ["RegisterHotKey"] = new System.Func<object[], object>(args => { keys[(string)args[0]] = new HotKey { Code = (string)args[0], Name = (string)args[1], CurrentMapping = new KeyCombination { KeyCode = (int)(GlKeys)args[2] } }; return null; }), ["SetHotKeyHandler"] = new System.Func<object[], object>(args => { if (keys.TryGetValue((string)args[0], out HotKey set)) set.Handler = (ActionConsumable<KeyCombination>)args[1]; return null; }) }), ["get_World"] = StandIn.Make(typeof(IClientWorldAccessor), sapi.World, new() { ["get_Player"] = player, ["get_Calendar"] = StandIn.Make(typeof(IClientGameCalendar), sapi.World.Calendar) }), ["get_Settings"] = StandIn.Make(typeof(ISettings), null, new() { ["get_Bool"] = switches }), ["get_Render"] = render, ["get_Gui"] = gui });

            HarmonyLib.AccessTools.Field(typeof(WorldMapManager), "capi").SetValue(sapi.ModLoader.GetModSystem<WorldMapManager>(), capi);

            // A server doesn't have the pictures behind the window
            var harmony = new HarmonyLib.Harmony("researchtests");
            foreach (var method in typeof(GuiElement).GetMethods(BindingFlags.Static | BindingFlags.Public).Where(method => method.Name == "getImageSurfaceFromAsset")) harmony.Patch(method, new HarmonyLib.HarmonyMethod(typeof(WikiTestSystem), nameof(NoPicture)));
            WikiIncluded.Apply(sapi);
            allStacks = sapi.World.Collectibles.SelectMany(thing => thing.GetHandBookStacks(capi) ?? new()).ToArray();
            // The handbook fills these when it loads
            RuntimeEnv.DPIHScale = 1; // set from the screen, which a server has none of
            sapi.ObjectCache["handbookallstacks"] = allStacks;
            sapi.ObjectCache["handbookallcookingcontainers"] = allStacks.Where(stack => stack.ItemAttributes?.KeyExists("cookingContainerSlots") == true).ToArray();
            sapi.ObjectCache["handbookallfuels"] = allStacks.Where(stack => stack.Collectible.GetCombustibleProperties(sapi.World, stack, null) is { } props && (props.BurnDuration > 0 || props.BurnTemperature > 0)).ToArray();
            sapi.ObjectCache["handbookallmolds"] = allStacks.Where(stack => stack.Collectible is BlockToolMold or BlockIngotMold).ToArray();
            sapi.ObjectCache["handbookallanvils"] = allStacks.Where(stack => stack.Collectible is BlockAnvil).ToArray();
            sapi.ObjectCache["handbookpierecipes"] = Array.Empty<CookingRecipe>();
            sapi.ObjectCache["handbookmealrecipes"] = sapi.GetCookingRecipes().ToArray();
            sapi.Logger.Notification("[wikitest] {0} things have a page", allStacks.Length);

            Check("the handbook has what the mod hooks into", HarmonyLib.AccessTools.Method(typeof(ModSystemSurvivalHandbook), "onComposePage") != null && HarmonyLib.AccessTools.Field(typeof(ModSystemSurvivalHandbook), "dialog") != null);

            if (only != null)
            {
                Families(folder);
                if (only == "window") Window(folder);
                Journal(folder);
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

            foreach (string code in new[] { "axe-felling-copper", "axe-flint", "chest-east", "torch-basic-lit-up", "plank-oak", "woodbucket", "bed-wood-head-north", "ladder-wood-north", "ingot-tinbronze" })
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
            Journal(folder);
            sapi.Logger.Notification("[wikitest] stood in for: {0}", string.Join(", ", StandIn.Asked.Take(60)));
        }

        void Families(string folder)
        {
            var topics = new WikiTopics(capi);
            topics.AddPages(new List<IFlatListItem>());
            families = new WikiFamilies(capi);
            topics.Families = families;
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

            // How well the sorting would do without any list of codes, as with other people's mods
            var guesses = families.All.Where(family => family.Versions[0].Collectible.Code.Domain == "game").Select(family => (Family: family, Guess: families.SortingOf(family).Guess)).ToList();
            static string TabOf(string category) => WikiFamilies.GroupOf(WikiFamilies.CategoryPrefix + category);
            int right = guesses.Count(one => TabOf(one.Guess) == TabOf(one.Family.Category));
            File.WriteAllLines(System.IO.Path.Combine(folder, "guesses.tsv"), families.All.Select(family => { var thing = family.Versions[0]; return string.Join("\t", family.Title, family.Category, families.SortingOf(family).Guess, thing.Collectible.Code, string.Join(",", (thing.Collectible.CreativeInventoryTabs ?? Array.Empty<string>()).Concat((thing.Collectible.CreativeInventoryStacks ?? Array.Empty<CreativeTabAndStackList>()).SelectMany(list => list.Tabs)).Distinct()), thing.Block?.BlockMaterial, thing.Collectible.GetType().Name); }));
            Check("things that no list names mostly end up on the right tab", right > guesses.Count * 0.7, right + " of " + guesses.Count);

            var tagged = new ItemStack(sapi.World.GetBlock(new AssetLocation("rock-granite")));
            var before = tagged.Collectible.Tags;
            string With(string tag) { tagged.Collectible.Tags = sapi.CollectibleTagRegistry.CreateTagSet(tag); return families.CategoryOf(tagged); }
            string[] sorts = { families.CategoryOf(tagged), With("wiki-food"), With("wiki-drink"), With("wiki-flora"), With("wiki-geology"), With("weapon"), With("wiki-gear"), With("wiki-construction"), With("wiki-materials"), With("wiki-engineering"), With("wiki-processing") };
            tagged.Collectible.Tags = before;
            Check("a tag says where a thing belongs, before anything else", string.Join(" ", sorts) == "ground ingredients drink plants ground ground tools building materials building materials", string.Join(" ", sorts));

            // What shows how that went. Only for testing, so the rest of these tests see it as testers do
            var config = ResearchSystem.Of(capi).Config;
            bool Shows(string setting) { config.ShowSorting = setting; return Words(Wiki.Improve(capi, new GuiHandbookItemStackPage(capi, new ItemStack(sapi.World.GetBlock(new AssetLocation("rock-granite")))), Array.Empty<RichTextComponentBase>(), new KnowledgeBook(), topics, families, _ => true)).Contains(Lang.Get("research:part-sorting")); }
            string shows = string.Join(" ", new[] { config.ShowSorting, "off", null, "on" }.Select(Shows));
            bool tool = sapi.ModLoader.IsModEnabled("debugexport");
            Check("normal players don't see how things were sorted, testers do", shows == tool + " False " + tool + " True", shows + ", with the developer tool: " + tool);
            string How(string code) { var sorting = families.SortingOf(Page(code)); return sorting.By + " " + sorting.Category + " " + string.Join("/", sorting.Answers.Select(answer => answer.Category ?? "-")); }
            string[] ways = { How("soil-medium-none"), How("rock-granite"), How("log-placed-oak-ud") };
            Check("every way of sorting says where it would put a thing", string.Join("; ", ways) == "List ground -/ground/-/-/plants/ground; List ground -/ground/-/-/ground/-; List plants -/plants/-/-/plants/-", string.Join("; ", ways));
            string table = System.IO.Path.Combine(folder, "sorting.csv");
            int rows = WikiSorting.Write(table, families);
            Check("the table of how all was sorted has every page", rows == families.All.Count && File.ReadAllLines(table).Length == rows + 1 && families.All.All(family => families.SortingOf(family).Category == family.Category), rows);

            // Food has what goes into a meal, what is ready to eat, and drinks
            string Where(string path) => families.Of(sapi.World.GetItem(new AssetLocation(path)))?.Category ?? "nowhere";
            string[] foods = { "flour-spelt", "redmeat-raw", "salt", "honeyportion", "bread-spelt-perfect", "juiceportion-apple", "milkportion", "waterportion", "dye-blue", "vegetable-carrot", "grain-spelt", "fruit-cherry", "seeds-carrot", "flaxfibers", "vegetable-cookedcattailroot" };
            string larder = string.Join(" ", foods.Select(Where));
            var pot = new GuiHandbookMealRecipePage(capi, sapi.GetCookingRecipes().First(recipe => recipe.CooksInto == null));
            Check("food is in its own category, by ingredients, meals and drink", larder == "ingredients ingredients ingredients ingredients meals drink drink liquids liquids ingredients ingredients ingredients farming farming meals" && pot.CategoryCode == "wiki-meals", larder + " " + pot.CategoryCode);

            // What the world has is kept apart from what players make
            var known = new KnownRecipes(capi, families);
            var apart = families.All.ToLookup(family => WikiFamilies.IsCrafted(family.Category));
            string Half(string title) => families.All.Find(family => family.Title == title) is not WikiFamily one ? "no page" : WikiFamilies.IsCrafted(one.Category) ? "made" : "found";
            string mixed = string.Join(", ", new[] { "Logs", "Leaves", "Stick", "Rock", "Flint", "Raw hide", "Eggs", "Resin" }.Where(title => Half(title) != "found").Concat(new[] { "Hammer", "Firestarter", "Trough", "Leather", "Firewood", "Chest", "Quern", "Thatch", "Skep" }.Where(title => Half(title) != "made")));
            sapi.Logger.Notification("[wikitest] hides: {0}", string.Join("; ", families.All.Where(family => family.Title.Contains("hide", StringComparison.OrdinalIgnoreCase)).Select(family => family.Title + " " + family.Category + " " + family.Versions.Count)));
            Check("blocks are listed apart from what is crafted", mixed.Length == 0 && apart[false].Count() > 100 && apart[true].Count() > 100, "wrong: " + mixed + "; " + apart[false].Count() + " found, " + apart[true].Count() + " made");
            sapi.Logger.Notification("[wikitest] found, though there is a recipe: {0}", string.Join(", ", apart[false].Where(family => family.Versions.Any(stack => known.AllWaysTo(stack).Any())).Select(family => family.Title)));
            var codes = merged.GroupBy(page => page.PageCode).ToDictionary(page => page.Key, page => page.Count());
            var lost = pages.Where(page => !codes.ContainsKey(page.PageCode)).ToList();
            Check("every version still has its page for links", lost.Count == 0 && usual.All(page => families.Of(page.PageCode) != null || topics.HasCreature(((GuiHandbookItemStackPage)page).Stack)), lost.Count);
            Check("every category has pages", WikiFamilies.Categories.All(category => families.All.Any(family => family.Category == category)));
            var allTabs = WikiFamilies.Groups.SelectMany(group => HandbookTabs.Tabs(new[] { "stack", "guide" }, group.Categories[0])).ToList();
            Check("every tab has a name, and only the open group shows what is inside", allTabs.All(tab => ((HandbookTab)tab).CategoryCode == "elsewhere" || !tab.Name.Contains("category-") && !tab.Name.Contains("group-")) && WikiFamilies.Groups.All(group => HandbookTabs.Tabs(new[] { "stack" }, group.Categories[^1]).Length is >= 10 and <= 15) && allTabs.Count > 0 && HandbookTabWidthPatch.WidthFor(allTabs.ToArray()) <= 210 && allTabs.All(tab => tab.Name == tab.Name.Trim()), HandbookTabWidthPatch.WidthFor(allTabs.ToArray()) + " wide: " + string.Join("; ", allTabs.Select(tab => tab.Name.Trim()).Distinct()));

            // What the game's handbook leaves out, though players meet it
            WikiFamily Page(string code) => families.Of(sapi.World.GetBlock(new AssetLocation(code)));
            string[] met = { "forestfloor-3", "sandwavy-granite", "loosegears-2", "attachingplant-moss", "mosslayertinted-patchy", "crystallayer-amethyst-normal", "scribbles-black-1-4-1", "wallscribbles-maze", "symbols-geometry-1-3-1", "overlay-grime-dirtlight-top", "supportrope-one-old", "supportchain-two", "caveart-charcoal-1-2-1", "crop-pumpkin-4", "supportbeam-tarnishedmetal-2x2-iron" };
            var pageless = met.Where(code => Page(code) is not WikiFamily page || !listed.OfType<WikiFamilyPage>().Any(one => one.Family == page && WikiFamilies.IsIn(one, WikiFamilies.AllBlocks))).ToList();
            Check("blocks that the handbook leaves out are in all blocks", pageless.Count == 0 && Page("crop-pumpkin-4") == Page("pumpkin-fruit-4") && Page("overlay-grime-dirtlight-top") != Page("overlay-leather-stitch1-normal"), string.Join(", ", pageless) + " missing; " + string.Join(", ", met.Select(code => Page(code)?.Title + " (" + Page(code)?.Category + ")").Distinct()));

            // What is a part of something is told there
            string Listed(string category) => string.Join(", ", listed.Where(page => page.CategoryCode == "wiki-" + category).Cast<WikiFamilyPage>().Select(page => page.Family.Title));
            sapi.Logger.Notification("[wikitest] listed plants: {0}; crops: {1}; animals: {2}", Listed("plants"), Listed("farming"), Listed("animals"));
            Check("the plant is listed under Flora, and what it gives to eat under Food", new[] { "Carrot,", "Cherry", "Spelt grain", "Blueberry,", "Olives", "Cattail root" }.All((Listed("ingredients") + ",").Contains) && Listed("farming").Contains("Bell pepper seeds") && !Listed("farming").Contains("Spelt grain") && families.Wholes.PartsOf(families.All.Find(family => family.Title == "Carrots (crop)")).Any(part => part.Title == "Carrot"), Listed("ingredients"));
            Check("parts of trees, crops and animals aren't listed by themselves", new[] { "Leaves", "Logs", "Stick", "Carrot,", "Carrot seeds", "Bones", "Raw hide", "Feather" }.All(part => !(Listed("plants") + "," + Listed("farming") + "," + Listed("animals") + ",").Contains(part)) && Listed("farming").Contains("Carrots (crop)") && families.Wholes.PartsOf("wiki-trees").Count >= 8 && families.Wholes.PartsOf(families.All.Find(family => family.Title == "Flax (crop)")).Count == 3, string.Join(", ", families.Wholes.PartsOf("wiki-trees").Select(part => part.Title)));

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

            // The same metals in the same order on every page of tools
            var orders = new List<string>();
            var wrong = new List<string>();
            foreach (WikiFamily family in families.All.Where(family => family.Versions[0].Collectible.Tool != null && family.Versions.Count > 2))
            {
                var tiers = family.Versions.Select(stack => stack.Collectible.ToolTier).ToList();
                if (!tiers.SequenceEqual(tiers.OrderBy(tier => tier))) wrong.Add(family.Title + " tiers");
                var bronzes = WikiStats.Compare(capi, family.Versions).Rows.SelectMany(row => row.Versions).Where(stack => stack.Collectible.ToolTier < 5).Select(stack => stack.Collectible.Variant["metal"] ?? stack.Collectible.Variant["material"]).Where(metal => metal is "copper" or "bismuthbronze" or "tinbronze" or "blackbronze" or "iron" or "meteoriciron" or "steel").Distinct().ToList();
                if (!bronzes.SequenceEqual(new[] { "copper", "bismuthbronze", "tinbronze", "blackbronze", "iron", "meteoriciron", "steel" }.Where(bronzes.Contains))) wrong.Add(family.Title + " " + string.Join(", ", bronzes));
                orders.Add(family.Title + ": " + string.Join(", ", WikiStats.Compare(capi, family.Versions).Rows.SelectMany(row => row.Versions).Select(stack => stack.GetName()).Distinct()));
            }
            Check("versions of tools go by tier, and by one order of metals", wrong.Count == 0 && orders.Count > 5, string.Join(" / ", wrong) + " -- " + string.Join(" / ", orders));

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

            foreach (string code in new[] { "forestfloor-7", "caveart-charcoal-1-1-1", "pumpkin-fruit-4", "loosegears-1", "attachingplant-moss", "crystallayer-amethyst-normal", "hammer-iron", "axe-felling-copper", "clothes-foot-knee-high-fur-boots", "armor-body-plate-iron", "bread-spelt-perfect", "soil-medium-none", "plankslab-oak-down-free", "redmeat-cooked", "lantern-large-up", "chest-east", "ore-poor-malachite-limestone" })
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
            var dialog = new WikiHandbook(capi, _ => listed.ToList<IFlatListItem>(), (page, composer, bounds, open) => composer.AddRichtext("", CairoFont.WhiteSmallText(), bounds, "richtext"));
            object Get(string field) => HarmonyLib.AccessTools.Field(typeof(WikiHandbook), field).GetValue(dialog);
            Check("the window loads its pages", System.Threading.SpinWait.SpinUntil(() => !(bool)Get("loadingPagesAsync"), 10000));
            void Call(string method, params object[] args) => HarmonyLib.AccessTools.Method(typeof(WikiHandbook), method).Invoke(dialog, args);
            GuiTab[] Tabs() => (GuiTab[])HarmonyLib.AccessTools.Field(typeof(GuiElementVerticalTabs), "tabs").GetValue(((GuiComposer)Get("overviewGui")).GetVerticalTab("verticalTabs"));
            // What is listed has to be what the marked tab stands for
            string Marked() => string.Join("+", Tabs().Where(tab => tab.Active).Select(tab => ((HandbookTab)tab).CategoryCode ?? "everything"));
            string Shown() => string.Join("+", ((IEnumerable<IFlatListItem>)Get("shownHandbookListItems")).Select(page => ((GuiHandbookPage)page).CategoryCode).Distinct().OrderBy(code => code));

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
            // Also with a half and a group of it open
            foreach (var (_, categories) in WikiFamilies.Groups)
            {
                dialog.SelectTab(categories[^1]);
                GuiElementVerticalTabs element = ((GuiComposer)Get("overviewGui")).GetVerticalTab("verticalTabs");
                double needed = Tabs().Max(tab => CairoFont.WhiteDetailText().WithFontSize(17).GetTextExtents(tab.Name).XAdvance);
                int wide = ((int[])HarmonyLib.AccessTools.Field(typeof(GuiElementVerticalTabs), "tabWidths").GetValue(element)).Max();
                if (needed + 3 > wide || wide + 1 > element.Bounds.InnerWidth) cut.Add(categories[^1] + ": " + needed + " in " + wide + " of " + element.Bounds.InnerWidth);
            }
            Check("the names on the tabs aren't cut off", cut.Count == 0, string.Join(", ", cut));

            void Click(string category) => ((GuiComposer)Get(((Stack<BrowseHistoryElement>)Get("browseHistory")).Peek().Page != null ? "detailViewGui" : "overviewGui")).GetVerticalTab("verticalTabs").SetValue(HandbookTabs.IndexOf(HandbookTabs.Tabs(Array.Empty<string>(), category), category));
            string State() => Marked() + " lists " + Shown();
            // Bookmarks, with a client that has nothing else
            var marker = (ResearchClient)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ResearchClient));
            var marks = new Bookmarks(new KnowledgeBook().ToFunc(), families, null);
            HarmonyLib.AccessTools.Field(typeof(ResearchClient), "bookmarks").SetValue(marker, marks);
            var clientField = HarmonyLib.AccessTools.Field(typeof(ResearchSystem), "<Client>k__BackingField");
            object clientBefore = clientField.GetValue(ResearchSystem.Of(sapi));
            clientField.SetValue(ResearchSystem.Of(sapi), marker);
            string Pages() => string.Join("+", ((IEnumerable<IFlatListItem>)Get("shownHandbookListItems")).Select(page => ((GuiHandbookPage)page).PageCode));
            dialog.SelectTab("wiki-tools");
            int plain = Tabs().Length;
            foreach (int index in new[] { 3, 200 }) marks.Toggle(listed[index]);
            dialog.SelectTab(Bookmarks.Category);
            string marked = Marked() + " lists " + Pages();
            foreach (int index in new[] { 3, 200 }) marks.Toggle(listed[index]);
            Call("initOverviewGui");
            Call("FilterItems");
            string unmarked = Marked();
            clientField.SetValue(ResearchSystem.Of(sapi), clientBefore);
            Check("the full wiki lists bookmarks too", marked.StartsWith(Bookmarks.Category + " lists ") && marked.Contains(listed[3].PageCode) && marked.Contains(listed[200].PageCode) && marked.Count(letter => letter == '+') == 1 && unmarked == "guide" && !marks.Any, marked + "; without any: " + unmarked);
            dialog.SelectTab("guide");
            dialog.SelectTab("wiki-tools");
            string first = State();
            dialog.SelectTab("wiki-metal");
            Click("wiki-liquids");
            string inside = State();
            Call("onLeftClickListElement", Get("shownHandbookListItems"), 0);
            // The heading of another group opens it at the first thing inside
            ((GuiComposer)Get("detailViewGui")).GetVerticalTab("verticalTabs").SetValue(Array.FindIndex(Tabs(), tab => tab.Name == Lang.Get("research:group-flora")));
            string opened = string.Join("/", Tabs().Select(tab => tab.Name.Trim()));
            Check("the broad categories are there, and a click on one opens it and closes the other", opened.Contains("Flora/") && opened.Contains("Fauna/Geology/Food/Gear/Building and machines/Materials/") && opened.EndsWith("All blocks") && opened.Contains("Trees and plants") && !opened.Contains("Metals"), opened);
            dialog.SelectTab(WikiFamilies.AllBlocks);
            var blocks = ((IEnumerable<IFlatListItem>)Get("shownHandbookListItems")).Cast<WikiFamilyPage>().ToList();
            Check("all blocks are in one list, and nothing else is", Marked() == WikiFamilies.AllBlocks && blocks.Count == families.All.Count(family => family.Versions[0].Block != null) && blocks.All(page => page.Stack.Block != null) && blocks.Any(page => page.Family.Title == "Logs") && blocks.Any(page => page.Family.Title == "Quern"), blocks.Count + " blocks, marked " + Marked());
            dialog.SelectTab("wiki-farming");
            string second = State();
            Call("FilterItemsBySearchText", "hammer");
            string search = State();
            Call("FilterItemsBySearchText", "");
            string back = State();
            // .NET compiles busy methods a second time, which must not bring the game's own list back
            for (int round = 0; round < 8; round++)
            {
                for (int i = 0; i < 20; i++) dialog.FilterItems();
                System.Threading.Thread.Sleep(150);
            }
            Call("FilterItemsBySearchText", "hammer");
            string busy = State();
            Call("FilterItemsBySearchText", "");
            Check("the list stays ours after much use", busy == search && State() == second, busy + "; " + State());
            bool Generic(MethodBase method) => method.DeclaringType?.IsGenericType == true;
            Check("no change is made to a generic class, where it would be lost", !HarmonyLib.Harmony.GetAllPatchedMethods().Any(Generic), string.Join(", ", HarmonyLib.Harmony.GetAllPatchedMethods().Where(Generic).Select(method => method.DeclaringType + "." + method.Name)));
            Check("the marked tab is the one that is listed, also inside a group", first == "wiki-tools lists wiki-tools" && inside == "wiki-liquids lists wiki-liquids" && second == "wiki-farming lists wiki-farming" && back == second, string.Join("; ", first, inside, second, back));
            Check("a search goes through everything, with no tab marked", search.StartsWith(" lists ") && search.Contains("wiki-tools") && search.Contains("wiki-m"), search);
            dialog.Search("hammer");
            Check("a link to a search does the same", Marked() == "" && Shown().Contains("wiki-tools"), State());

            screen.On = true;
            foreach (var (group, categories) in WikiFamilies.Groups)
            {
                string code = categories.First(one => one.StartsWith("wiki-") || group is "guides" or "blocks");
                dialog.SelectTab(code);
                screen.Paint(System.IO.Path.Combine(folder, "tabs-of-" + group + ".png"), () => ((GuiComposer)Get("overviewGui")).Render(0.1f));
            }
            screen.On = false;
        }

        /// <summary>What a player sees who has held some things: tools, uses, recipes, and the journal window itself.</summary>
        void Journal(string folder)
        {
            ItemStack Thing(string code) => new((CollectibleObject)sapi.World.GetItem(new AssetLocation(code)) ?? sapi.World.GetBlock(new AssetLocation(code)) ?? throw new Exception("no " + code));
            string Rate(string code) => string.Join(", ", ToolRatings.For(capi, Thing(code).Block).Select(rating => rating.Name + " " + rating.Fit + (rating.Loses == null ? "" : " without " + rating.Loses) + (rating.Example == null ? "" : " (" + rating.Example.GetName() + ")")));
            foreach (string code in new[] { "soil-medium-normal", "rock-basalt", "log-placed-oak-ud", "tallgrass-tall-free", "tallplant-coopersreed-land-normal-free", "leaves-placed-oak", "sand-basalt", "ore-poor-hematite-limestone", "ore-lignite-claystone", "flower-catmint-free", "chest-east", "planks-oak-ud", "claybricks-fire" })
            {
                try { sapi.Logger.Notification("[wikitest] tools for {0}: {1}", code, Rate(code)); } catch (Exception e) { sapi.Logger.Notification("[wikitest] tools for {0}: {1}", code, e.Message); }
            }
            ToolFit? Fit(string code, EnumTool? tool) => ToolRatings.For(capi, Thing(code).Block).Find(rating => rating.Tool == tool)?.Fit;
            Check("soil wants a shovel, and other tools work", Fit("soil-medium-normal", EnumTool.Shovel) == ToolFit.Right && Fit("soil-medium-normal", EnumTool.Hoe) == ToolFit.Works && Fit("soil-medium-normal", null) == ToolFit.Works && Fit("soil-medium-normal", EnumTool.Axe) == null);
            Check("rock takes a pickaxe, and nothing else", Fit("rock-basalt", EnumTool.Pickaxe) == ToolFit.Right && ToolRatings.For(capi, Thing("rock-basalt").Block).All(rating => rating.Fit != ToolFit.Useless && rating.Tool is EnumTool.Pickaxe or EnumTool.Hammer or EnumTool.Wrench) && Fit("rock-basalt", null) == null);
            Check("every tool that is made for it is told, not only the usual ones", Fit("tallgrass-tall-free", EnumTool.Scythe) == ToolFit.Right && Fit("leaves-placed-oak", EnumTool.Shears) == ToolFit.Right && Fit("log-placed-oak-ud", EnumTool.Saw) == ToolFit.Works && Fit("soil-medium-normal", EnumTool.Hoe) != null && Fit("crop-carrot-7", EnumTool.Scythe) == ToolFit.Right);
            Check("grass wants a knife", Fit("tallgrass-tall-free", EnumTool.Knife) == ToolFit.Right && Fit("tallgrass-tall-free", EnumTool.Axe) == null && Fit("tallgrass-tall-free", null) == ToolFit.Works);

            string Gives(string code) => Collecting.For(capi, Thing(code)) is { } got ? got.Whole + ": " + got.Words + " | " + string.Join(" | ", got.Yields.Select(one => one.Words)) : "nothing to say";
            foreach (string code in new[] { "fruitingbush-wild-cranberry-free", "soil-medium-normal", "rock-basalt", "tallgrass-tall-free", "tallfern", "tallplant-coopersreed-land-normal-free", "log-placed-oak-ud", "loosestones-basalt-free", "flower-catmint-free", "mushroom-fieldmushroom-normal", "chest-east", "glass-plain", "clutter", "lootvessel-seed", "crop-carrot-7", "ore-lignite-claystone", "skep-reed-populated-east", "leaves-placed-oak", "water-still-7" })
            {
                try { sapi.Logger.Notification("[wikitest] collecting {0}: {1}", code, Gives(code)); } catch (Exception e) { sapi.Logger.Notification("[wikitest] collecting {0}: {1}", code, e.Message); }
            }
            string bush = Gives("fruitingbush-wild-cranberry-free");
            Check("breaking a berry bush isn't collecting it", bush.StartsWith("Useless") && bush.Contains("ripe") && bush.Contains("cutting") && Collecting.For(capi, Thing("fruitingbush-wild-cranberry-free")).Yields.Count == 2 && !bush.Contains("debris"), bush);
            Check("soil comes along, rock breaks to pieces, a fern needs a knife", Gives("soil-medium-normal").StartsWith("Right") && Gives("rock-basalt").StartsWith("Works") && Gives("tallfern").StartsWith("Works"));
            Collecting flax = Collecting.For(capi, Thing("crop-flax-6")), cassava = Collecting.For(capi, Thing("crop-cassava-3"));
            string Stages(Collecting crop) => string.Join(" / ", crop.Stages.Select(stage => stage.First + "-" + stage.Last + ": " + string.Join(", ", stage.Yields.Select(one => one.Words))));
            Check("a crop tells when it is ripe, and what it gives then or before", !flax.IsRipe && flax.Stages.Count == 2 && flax.Stages[0].First == 9 && flax.Stages[0].Yields.Count == 3 && flax.Stages[1].Yields.Count == 1 && cassava.Stages.Count == 3 && Collecting.For(capi, Thing("crop-flax-9")).IsRipe, Stages(flax) + " -- " + Stages(cassava));
            List<string> failed = new(), failedKinds = new();
            var counts = new Dictionary<string, int>();
            foreach (Block one in sapi.World.Blocks.Where(one => one?.Code != null && one.CreativeInventoryTabs?.Length > 0))
            {
                try { if (Collecting.For(capi, new ItemStack(one)) is { } got) { string words = got.Words ?? "no word"; counts[words] = counts.GetValueOrDefault(words) + 1; if (got.Whole == ToolFit.Useless) failedKinds.Add(one.FirstCodePart()); } } catch (Exception e) { failed.Add(one.Code.Path + " " + e.GetType().Name); }
            }
            sapi.Logger.Notification("[wikitest] collecting, all blocks: {0}", string.Join(" / ", counts.Select(pair => pair.Value + " " + pair.Key)));
            sapi.Logger.Notification("[wikitest] can't be collected: {0}", string.Join(", ", failedKinds.Distinct()));
            Check("every block says what it gives", failed.Count == 0, failed.Count + ": " + string.Join(", ", failed.Take(12)));

            var clock = Stopwatch.StartNew();
            var recipes = new KnownRecipes(capi, families);
            int ways = recipes.WayCount;
            long collected = clock.ElapsedMilliseconds;
            string Known() => string.Join(", ", recipes.Known().Values.Select(one => one.Family.Title).OrderBy(title => title));
            recipes.Hold(Thing("drygrass").Collectible, 1);
            bool early = Known().Contains("Firestarter");
            clock.Restart();
            recipes.Hold(Thing("stick").Collectible, 2);
            string now = Known();
            Check("grass and sticks teach the firestarter", !early && now.Contains("Firestarter") && recipes.Known().Values.First(one => one.Family.Title == "Firestarter").Day == 2, now + "; " + ways + " recipes sorted in " + collected + " ms, one thing takes " + clock.ElapsedMilliseconds + " ms");
            foreach (string code in new[] { "cattailtops", "flint", "stick", "knife-generic-flint", "clay-blue", "firewood", "log-placed-oak-ud", "plank-oak", "rope", "ingot-copper", "resin", "fat-raw", "hide-raw-small", "stone-basalt", "nugget-nativecopper", "drygrass", "feather", "honeycomb", "flaxfibers", "soil-medium-normal", "charcoal" })
            {
                try { sapi.Logger.Notification("[wikitest] {0}: {1} Notes: {2}", code, Wiki.MainUses(Thing(code), recipes), string.Join(" ", ResearchSystem.Of(sapi).Content.Observations.Where(one => one.Fits(Thing(code).Collectible)).Select(one => Lang.Get(one.Text)))); } catch (Exception e) { sapi.Logger.Notification("[wikitest] {0}: {1}", code, e.Message); }
            }
            sapi.Logger.Notification("[wikitest] noted as fuel: {0}", string.Join(", ", allStacks.Where(stack => ResearchSystem.Of(sapi).Content.Observations.Find(one => one.Code == "burns").Fits(stack.Collectible)).Select(stack => families.Of(stack)?.Title).Distinct()));

            var topics = new WikiTopics(capi);
            topics.Families = families;
            var topicPages = new List<IFlatListItem>();
            topics.AddPages(topicPages);
            var wikiPages = topicPages.Cast<GuiHandbookPage>().ToList();
            topics.SetNature(new CreaturePacket { Creatures = WikiCreature.Collect(sapi), Places = WikiPlace.Collect(sapi) });
            RichTextComponentBase[] Page(string code) { ItemStack stack = Thing(code); return Wiki.Improve(capi, new GuiHandbookItemStackPage(capi, stack), Original(stack), new KnowledgeBook(), topics, families, _ => true, recipes); }
            foreach (string code in new[] { "fruitingbush-wild-cranberry-free", "leaves-placed-oak", "tallplant-coopersreed-land-normal-free", "loosestones-basalt-free", "drygrass", "stick", "flint", "firestarter", "cattailtops", "planks-oak-ud", "log-placed-oak-ud", "bread-spelt-perfect", "soil-medium-normal", "rock-basalt", "hammer-copper", "ore-poor-hematite-limestone", "ingot-copper", "tallgrass-tall-free" }) Picture(Page(code), System.IO.Path.Combine(folder, "page-" + code + ".png"));
            string held = Words(Page("stick")), unheld = Words(Page("firestarter")), created = Lang.Get("Created by"), used = Lang.Get("Ingredient for");
            Check("a page leads with what to do with a thing you have held", held.IndexOf(used) > 0 && (held.IndexOf(created) < 0 || held.IndexOf(used) < held.IndexOf(created)), held.Length);
            string[] parts = new[] { "part-block", "part-craft", "part-kindsmore" }.Select(part => Lang.Get("research:" + part) + "\n").ToArray();
            string whole = Words(Page("log-placed-oak-ud"));
            var at = parts.Select(part => whole.IndexOf(part)).Concat(new[] { whole.IndexOf(Lang.Get("Drops when broken")), whole.IndexOf(used) }).ToList();
            Check("a page keeps the block apart from crafting", at.All(place => place >= 0) && at[0] < at[3] && at[3] < at[1] && at[1] < at[4] && at[4] < at[2], string.Join(", ", at));
            Check("a page leads with how to get a thing you have never held", unheld.IndexOf(created) > 0 && unheld.IndexOf(created) < 400 && unheld.Contains(Lang.Get("research:wiki-unheld")) && Words(Page("pickaxe-copper")).Contains(Lang.Get("research:wiki-unheld-get")), unheld.Substring(0, Math.Min(300, unheld.Length)).Replace("\n", " | "));

            // The journal window, with a client that has just what the pages look at
            var client = (ResearchClient)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ResearchClient));
            void Give(string property, object value) => HarmonyLib.AccessTools.Field(typeof(ResearchClient), "<" + property + ">k__BackingField").SetValue(client, value);
            var book = new KnowledgeBook { LastLooked = 1 };
            foreach (var (code, day) in new[] { ("drygrass", 1d), ("flint", 1), ("stick", 2) })
            {
                string subject = Subjects.Of(Thing(code));
                book.Learn(new Fact(subject, "handled") { Day = day });
                recipes.Hold(Thing(code).Collectible, day);
            }
            book.Learn(new Fact("item:game:stick", "observed/stick", "research:obs-stick") { Day = 2 });
            Give("Families", families); Give("Topics", topics); Give("Recipes", recipes); Give("Book", book); Give("WikiPages", wikiPages);
            HarmonyLib.AccessTools.Field(typeof(ResearchClient), "capi").SetValue(client, capi);
            HarmonyLib.AccessTools.Field(typeof(ResearchClient), "modTabs").SetValue(client, new List<ModTab>());
            ResearchSystem system = ResearchSystem.Of(sapi);
            HarmonyLib.AccessTools.Field(typeof(ResearchSystem), "<Client>k__BackingField").SetValue(system, client);
            HarmonyLib.AccessTools.Field(typeof(ResearchClient), "system").SetValue(client, system);
            // As it will be once the full wiki isn't part of the journal
            system.Config.HandbookInJournal = false;
            try
            {
                var looked = new List<string>();
                var journal = new JournalDialog(capi, system.Content, () => book) { Looked = (page, all) => { looked.Add(all ? "all" : page ?? "journal"); book.Look(new LookedPacket { Day = book.NewestDay, Page = page, All = all }); } };
                HarmonyLib.AccessTools.Field(typeof(ResearchClient), "journal").SetValue(client, journal);
                object Get(string field) => HarmonyLib.AccessTools.Field(typeof(JournalDialog), field).GetValue(journal);
                List<GuiHandbookPage> List(string category) { return ((List<IFlatListItem>)Get("allHandbookListItems")).Cast<GuiHandbookPage>().Where(page => !page.IsDuplicate && (category == JournalDialog.ThingCategory ? page is ThingPage { WasFound: true } : category == JournalDialog.MakeCategory ? page is ThingPage { CanMake: true, WasFound: false } : page.CategoryCode == category)).ToList(); }
                var things = List(JournalDialog.ThingCategory).Cast<ThingPage>().ToList();
                var make = List(JournalDialog.MakeCategory).Cast<ThingPage>().ToList();
                Check("the journal puts new things on top and marks them", things.Count == 3 && things[0].Title == "Stick" && things[0].IsNew && !things[1].IsNew && !things[2].IsNew, string.Join(", ", things.Select(page => page.Title + (page.IsNew ? " NEW" : ""))));
                Check("the journal lists what can be made", make.Any(page => page.Title == "Firestarter" && page.IsNew), string.Join(", ", make.Select(page => page.Title + (page.IsNew ? " NEW" : ""))));
                // On a server, things don't have the part that writes their page
                CollectibleObject starter = Thing("firestarter").Collectible;
                var writer = new CollectibleBehaviorHandbookTextAndExtraInfo(starter);
                writer.OnLoaded(capi);
                starter.CollectibleBehaviors = starter.CollectibleBehaviors.Append(writer).ToArray();
                bool opened = journal.OpenDetailPageFor(make.First(page => page.Title == "Firestarter").PageCode);
                var shown = ((GuiComposer)Get("detailViewGui")).GetRichtext("richtext").Components;
                Check("a journal page is the whole page, with the recipe", opened && shown.OfType<WikiRecipeTile>().Any(), shown.OfType<WikiRecipeTile>().Count() + " recipes");
                // Pages grow with what the player has held
                RichTextComponentBase[] Own(CollectibleObject thing)
                {
                    var page = new ThingPage(capi, new ItemStack(thing), book.About(new ItemStack(thing)), book);
                    var parts = (RichTextComponentBase[])HarmonyLib.AccessTools.Method(typeof(ThingPage), "GetPageText", new[] { typeof(ICoreClientAPI), typeof(ItemStack[]), typeof(ActionConsumable<string>) }).Invoke(page, new object[] { capi, null, (ActionConsumable<string>)(_ => true) });
                    return page.IsWhole ? parts : null;
                }
                string Slots(IEnumerable<RichTextComponentBase> parts) => string.Join(" + ", parts.OfType<WikiRecipeTile>().Select(tile => string.Join(", ", tile.Recipe.Slots.Where(slot => slot != null).SelectMany(slot => slot.Stacks).Select(one => one.Collectible.Code.Path).Distinct())));
                recipes.Hold(Thing("cattailtops").Collectible, 3);
                Makeable crude = recipes.Known().Values.FirstOrDefault(one => one.Family.Title.Contains("hield"));
                string withReeds = crude == null ? "no shield" : Slots(Own(crude.Example.Collectible));
                if (crude != null) Picture(Own(crude.Example.Collectible), System.IO.Path.Combine(folder, "own-shield-1.png"));
                recipes.Hold(Thing("papyrustops").Collectible, 4);
                string withBoth = crude == null ? "" : Slots(Own(crude.Example.Collectible));
                if (crude != null) Picture(Own(crude.Example.Collectible), System.IO.Path.Combine(folder, "own-shield-2.png"));
                Check("a recipe in the journal only shows what has been held, and grows", withReeds.Contains("cattail") && !withReeds.Contains("papyrus") && !withReeds.Contains("bamboo") && withBoth.Contains("papyrus") && withBoth.Contains("cattail"), withReeds + "; then " + withBoth);
                recipes.Hold(Thing("clay-blue").Collectible, 4);
                recipes.Hold(Thing("flint").Collectible, 4);
                recipes.Hold(Thing("knife-generic-chert").Collectible, 4);
                foreach (string code in new[] { "stick", "firestarter", "axehead-flint", "fruitingbush-wild-cranberry-free", "soil-medium-normal", "flint", "bowl-blue-raw", "clutter", "tallgrass-tall-free", "leaves-placed-oak", "log-placed-oak-ud", "rock-basalt", "crop-carrot-7", "crop-flax-6", "crop-flax-9", "crop-cassava-3", "loosestones-basalt-free", "flower-catmint-free", "sand-basalt", "tallfern", "planks-oak-ud", "tallplant-coopersreed-land-normal-free" }) try { Picture(Own(Thing(code).Collectible), System.IO.Path.Combine(folder, "own-" + code + ".png")); } catch (Exception e) { sapi.Logger.Notification("[wikitest] own page of {0}: {1}", code, e.Message); }
                Check("a known recipe that isn't for the grid is told too", Own(Thing("axehead-flint").Collectible).OfType<RichTextComponent>().Any(part => part.DisplayText.Contains("Knapping")));
                // Tools never held are grey, and their page tells how to get one
                WikiToolsTile RockTools() => Own(Thing("rock-basalt").Collectible).OfType<WikiToolsTile>().Single();
                List<WikiCell> CellsOf(WikiTile tile) => (List<WikiCell>)HarmonyLib.AccessTools.Field(typeof(WikiTile), "Cells").GetValue(tile);
                WikiCell pick = CellsOf(RockTools()).First(cell => cell.Stack.Collectible.Tool == EnumTool.Pickaxe);
                bool wasGrey = pick.Grey;
                bool listed = journal.HasPage(JournalNews.PageOf(pick.Stack.Collectible));
                bool visits = journal.Visit(pick.Stack) && journal.OpenDetailPageFor(JournalNews.PageOf(pick.Stack.Collectible));
                Check("a tool never held is grey, and has a page to look it up that isn't listed", wasGrey && !listed && visits && !List(JournalDialog.ThingCategory).Any(page => page.PageCode == JournalNews.PageOf(pick.Stack.Collectible)));
                var guide = new HowToGet(capi, recipes, families, topics.Creatures);
                string Ways(string code) => string.Join(" | ", guide.Of(Thing(code)).Select(way => way.Words + " " + string.Join(", ", way.From.Select(one => one.GetName() + (recipes.HasHeld(one) ? "" : " (grey)")))));
                foreach (string code in new[] { "pickaxe-copper", "pickaxehead-copper", "ingot-copper", "ingot-tinbronze", "flint", "scythe-copper", "saw-copper", "sawblade-copper", "shears-copper", "axe-felling-iron", "fruit-cranberry", "flour-spelt", "toolmold-blue-fired-pickaxe", "gear-temporal", "axe-chert", "hide-raw-small" })
                {
                    try { sapi.Logger.Notification("[wikitest] how to get {0}: {1}", code, Ways(code)); Picture(Own(Thing(code).Collectible), System.IO.Path.Combine(folder, "own-get-" + code + ".png")); } catch (Exception e) { sapi.Logger.Notification("[wikitest] how to get {0}: {1}", code, e.Message); }
                }
                Check("a pickaxe never held tells how to get it, down to the ore", Ways("pickaxe-copper").Contains("(grey)") && Ways("pickaxehead-copper").Contains("mold") && Ways("ingot-copper").Contains("crucible"));
                var broken = new List<string>();
                var kinds = sapi.World.Blocks.Where(block => block?.Code != null && block.Id != 0).GroupBy(block => block.FirstCodePart()).Select(kind => kind.First()).Cast<CollectibleObject>().Concat(sapi.World.Items.Where(item => item?.Code != null).GroupBy(item => item.FirstCodePart()).Select(kind => kind.First())).ToList();
                foreach (CollectibleObject kind in kinds) try { if (Own(kind) == null) broken.Add(kind.Code.Path); } catch (Exception e) { if (kind is not BlockMeal) broken.Add(kind.Code.Path + " " + e); }
                Check("whatever a player looks at gets a page", broken.Count == 0, broken.Count + " of " + kinds.Count + ": " + string.Join(", ", broken.Take(15)));

                Unify(folder, client, topics, wikiPages, Thing);
                JournalWindow(folder, system, families, recipes, topics, client, Thing);
                Craft(folder, families, client, Thing);

                // Opening one new page leaves the marks of the others
                string Marked(string category) => string.Join(", ", (category == null ? ((List<IFlatListItem>)Get("allHandbookListItems")).Cast<GuiHandbookPage>().Where(page => !page.IsDuplicate) : List(category)).Where(page => ((INewPage)page).IsNew).Select(page => page.PageCode));
                journal.MarkOutdated();
                journal.Refresh();
                string makeNew = Marked(JournalDialog.MakeCategory), thingsNew = Marked(JournalDialog.ThingCategory);
                Check("opening a new page takes the mark off that page alone", looked.Count > 0 && looked.All(code => code.Contains("firestarter")) && makeNew.Length > 0 && !makeNew.Contains("firestarter") && thingsNew.Contains("stick"), makeNew.Split(", ").Length + " of " + make.Count + " recipes and " + thingsNew + " are still new; told of " + string.Join(", ", looked));
                journal.MarkOutdated();
                journal.Refresh();
                Check("the marks are the same after the journal is made anew", Marked(JournalDialog.MakeCategory) == makeNew && Marked(JournalDialog.ThingCategory) == thingsNew);
                string Tabs() => string.Join(" / ", ((GuiTab[])Get("tabs")).Select(tab => tab.Name));
                string tabsBefore = Tabs();
                journal.ReadAll();
                Check("everything can be marked as read at once", Marked(null).Length == 0 && tabsBefore.Contains("What's new (") && !Tabs().Contains('(') && !Tabs().Contains("What's new"), tabsBefore + " then " + Tabs());
                book.Learn(new Fact("item:game:feather", "handled") { Day = 5 });
                journal.MarkOutdated();
                journal.Refresh();
                Check("what comes later is new again", Marked(JournalDialog.ThingCategory) == "item-feather", Marked(null));
                foreach (var page in List(JournalDialog.GuideCategory)) sapi.Logger.Notification("[wikitest] journal page {0}: {1}", page.PageCode, string.Join(", ", System.Text.RegularExpressions.Regex.Matches(page.GetPageText().Text, "handbook://[^\"]+").Select(match => match.Value)));
            }
            finally { HarmonyLib.AccessTools.Field(typeof(ResearchSystem), "<Client>k__BackingField").SetValue(system, null); system.Config.HandbookInJournal = true; }
Check("the symbol keeps to its corner", JournalSymbol.PlaceFor("bottomright", 1920, 1080, 1) is (1862, 1022) && JournalSymbol.PlaceFor("topleft", 1920, 1080, 2) is (28, 28) && JournalSymbol.PlaceFor("off", 1920, 1080, 1) == null);
            using var surface = new ImageSurface(Format.Argb32, 420, 220);
            using var ctx = new Context(surface);
            ctx.SetSourceRGB(0.35, 0.45, 0.3);
            ctx.Paint();
            foreach (var (x, y, scale, letter, mark) in new[] { (10d, 20d, 1d, "H", false), (70, 20, 1, "H", true), (140, 30, 4, "H", true), (10, 90, 1.5, "Ctrl+H", true) })
            {
                ctx.Save();
                ctx.Translate(x, y);
                ctx.Scale(scale, scale);
                JournalSymbol.DrawBook(ctx, letter);
                ctx.Translate(30, -8);
                if (mark) JournalSymbol.DrawMark(ctx);
                ctx.Restore();
            }
            surface.WriteToPng(System.IO.Path.Combine(folder, "symbol.png"));
        }

        /// <summary>The journal is the wiki with only what the player has uncovered: a new one shows little, and says how to go on. A full one shows everything.</summary>
        void Unify(string folder, ResearchClient client, WikiTopics topics, List<GuiHandbookPage> wikiPages, System.Func<string, ItemStack> thing)
        {
            var system = ResearchSystem.Of(sapi);
            var (bookBefore, recipesBefore) = (client.Book, client.Recipes);
            void Give(string property, object value) => HarmonyLib.AccessTools.Field(typeof(ResearchClient), "<" + property + ">k__BackingField").SetValue(client, value);
            void Learn(string code, string property, string value = null) => client.Book.Learn(new Fact(Subjects.Of(thing(code)), property, value) { Day = client.Book.NewestDay + 0.01 });
            void Hold(string code) { Learn(code, "handled"); client.Recipes.Hold(thing(code).Collectible, 1); }
            void Fresh() { Give("Book", new KnowledgeBook { LastLooked = -1 }); Give("Recipes", new KnownRecipes(capi, families)); }
            (List<GuiHandbookPage> Pages, JournalDialog Journal) Make()
            {
                var journal = new JournalDialog(capi, system.Content, () => client.Book);
                HarmonyLib.AccessTools.Field(typeof(ResearchClient), "journal").SetValue(client, journal);
                return (((List<IFlatListItem>)HarmonyLib.AccessTools.Field(typeof(JournalDialog), "allHandbookListItems").GetValue(journal)).Cast<GuiHandbookPage>().Where(page => !page.IsDuplicate).ToList(), journal);
            }
            RichTextComponentBase[] Text(GuiHandbookPage page) => (RichTextComponentBase[])HarmonyLib.AccessTools.Method(typeof(ThingPage), "GetPageText", new[] { typeof(ICoreClientAPI), typeof(ItemStack[]), typeof(ActionConsumable<string>) }).Invoke(page, new object[] { capi, null, (ActionConsumable<string>)(_ => true) });
            // On a server, things don't have the part that writes their page
            RichTextComponentBase[] Read(ThingPage page)
            {
                CollectibleObject about = page.Stack.Collectible;
                CollectibleBehavior[] own = about.CollectibleBehaviors;
                var writer = new CollectibleBehaviorHandbookTextAndExtraInfo(about);
                writer.OnLoaded(capi);
                about.CollectibleBehaviors = own.Append(writer).ToArray();
                try { return Text(page); } finally { about.CollectibleBehaviors = own; }
            }
            HashSet<string> Headings(IEnumerable<RichTextComponentBase> parts) => parts.OfType<RichTextComponent>().Where(part => part.GetType() == typeof(RichTextComponent) && part.Font?.FontWeight == FontWeight.Bold && part.DisplayText.EndsWith('\n')).Select(part => part.DisplayText.Trim()).ToHashSet();
            var before = HarmonyLib.AccessTools.Field(typeof(ResearchClient), "journal").GetValue(client);
            try
            {
                Fresh();
                Learn("log-grown-walnut-ud", "examined");
                var (pages, journal) = Make();
                var logs = pages.OfType<ThingPage>().ToList();
                // The part for testing names codes on purpose
                string[] split = Words(Read(logs[0])).Split(Lang.Get("research:part-sorting"));
                string first = split[0];
                Check("a journal page tells how it was sorted, without naming what wasn't found", split.Length == 2 && split[1].Contains("game:log") && !split[1].Contains("Oak") && !split[1].Contains("Redwood"), split.Length);
                Picture(Read(logs[0]), System.IO.Path.Combine(folder, "logs-1.png"));
                Check("a walnut trunk opens the page of logs, with its name", logs.Count == 1 && logs[0].Title == "Logs" && first.Contains("Walnut log") && !first.Contains("game:") && !first.Contains("Oak"), first.Replace("\n", " | "));
                Check("it says how to go on", first.Contains("Break one") && first.Contains("How it burns") && !first.Contains("Burn temperature"));
                Check("the pages of the wiki that need nothing are there from the start", pages.OfType<SharedPage>().Count() is > 8 and < 60, string.Join(", ", pages.OfType<SharedPage>().Select(page => page.Title)));

                foreach (string code in new[] { "log-placed-walnut-ud", "log-placed-oak-ud", "leaves-placed-oak", "leavesbranchy-placed-birch", "stick", "drygrass", "flint", "rock-granite", "rock-basalt" }) Hold(code);
                Learn("log-grown-walnut-ud", "drops", "block:game:log-placed-walnut-ud");
                (pages, journal) = Make();
                var things = pages.OfType<ThingPage>().Where(page => page.WasFound).ToList();
                Check("logs of all trees are one entry, and so are leaves", things.Count(page => page.Title == "Logs") == 1 && things.Count(page => page.Title == "Leaves") == 1 && things.Count == 6, string.Join(", ", things.Select(page => page.Title)));
                ThingPage log = things.First(page => page.Title == "Logs");
                string second = Words(Read(log));
                WikiVersionsTile table = Read(log).OfType<WikiVersionsTile>().FirstOrDefault();
                Check("its page has the kinds that were found, and no more", table?.Pictures == 2 && table.Framed == 1 && table.Columns.Count == 0 && second.Contains("2 of "), table?.Pictures + ", " + table?.Framed + ": " + second.Replace("\n", " | "));
                Check("a click on the other wood turns the page to it", log.Show(JournalNews.PageOf(thing("log-placed-walnut-ud").Collectible)) != log.Show(JournalNews.PageOf(thing("log-placed-oak-ud").Collectible)) || log.Stack.Collectible.Code.Path.Contains("oak"));
                Picture(Read(log), System.IO.Path.Combine(folder, "logs-2.png"));
                Picture(Read(things.First(page => page.Title == "Leaves")), System.IO.Path.Combine(folder, "leaves-2.png"));
                Learn("log-placed-oak-ud", "fuel", "medium/long");
                (pages, journal) = Make();
                log = pages.OfType<ThingPage>().First(page => page.Title == "Logs");
                log.Show(JournalNews.PageOf(thing("log-placed-walnut-ud").Collectible));
                table = Read(log).OfType<WikiVersionsTile>().First();
                Check("burning one kind tells about all kinds", table.Columns.Contains("burntime") && !Words(Read(log)).Contains("How it burns"), string.Join(", ", table.Columns));
                Picture(Read(log), System.IO.Path.Combine(folder, "logs-3.png"));
                SharedPage fuels = pages.OfType<SharedPage>().FirstOrDefault(page => page.PageCode == "wiki-table-fuels");
                string fuel = fuels == null ? "no table" : Words(((WikiTopicPage)fuels.Page).Parts(capi, _ => true, new Uncovered(capi, client.Book, client.Recipes, families)));
                Check("a table has the lines that were uncovered", fuel.Contains("more lines") && fuel.Contains("log") && !fuel.Contains("oke"), fuel.Replace("\n", " | "));

                // Creatures
                string wolf = sapi.World.EntityTypes.First(type => type.Code.Path.StartsWith("wolf") && topics.PageOfCreature(type.Code.ToString()) != null).Code.ToString();
                bool none = !pages.OfType<SharedPage>().Any(page => page.Page is WikiCreaturePage);
                client.Book.Learn(new Fact(Subjects.Creature(wolf), Subjects.Met) { Day = 5 });
                (pages, journal) = Make();
                var met = pages.OfType<SharedPage>().Where(page => page.Page is WikiCreaturePage).ToList();
                string Creature() => Words(((WikiCreaturePage)met[0].Page).Parts(capi, _ => true, new Uncovered(capi, client.Book, client.Recipes, families)));
                string looked = Creature();
                client.Book.Learn(new Fact(Subjects.Creature(wolf), Subjects.Hunted) { Day = 5 });
                Check("a creature has a page once it was met, and tells what it leaves once it was hunted", none && met.Count == 1 && met[0].IsNew && looked.Contains("Hunt one") && !Creature().Contains("Hunt one"), looked.Replace("\n", " | "));

                // Parts of a tree or an animal are on its page once there is one
                string Tab(string category) => string.Join(", ", pages.Where(page => WikiFamilies.IsIn(page, category)).Select(page => page is ThingPage part ? part.Title : ((SharedPage)page).Title));
                Hold("feather");
                Hold("seeds-carrot");
                (pages, journal) = Make();
                bool alone = Tab("wiki-animals").Contains("Feather") && Tab("wiki-farming").Contains("Carrot seeds");
                WikiCreature owner = topics.Creatures.First(creature => topics.PageOfCreature(creature.Code) is WikiCreaturePage && creature.DropsOf(capi).Any(stack => stack.Collectible.Code.Path == "feather"));
                foreach (string property in new[] { Subjects.Met, Subjects.Hunted }) client.Book.Learn(new Fact(Subjects.Creature(owner.Code), property) { Day = 5 });
                Hold("crop-carrot-7");
                (pages, journal) = Make();
                Check("feathers and seeds are listed until the animal or plant they are from has a page", alone && !Tab("wiki-animals").Contains("Feather") && !Tab("wiki-farming").Contains("seeds") && Tab("wiki-farming").Contains("Carrots") && Tab("wiki-plants").Contains("Trees") && !Tab("wiki-plants").Contains("Logs") && Tab(WikiFamilies.AllBlocks).Contains("Logs") && pages.OfType<ThingPage>().Any(page => page.Title == "Feather"), Tab("wiki-animals") + " / " + Tab("wiki-farming") + " / " + Tab("wiki-plants") + " / all blocks: " + Tab(WikiFamilies.AllBlocks));
                var whole = new Uncovered(capi, client.Book, client.Recipes, families);
                var animal = topics.PageOfCreature(owner.Code).Parts(capi, _ => true, whole);
                var trees = wikiPages.OfType<WikiTopicPage>().First(page => page.PageCode == "wiki-trees").Parts(capi, _ => true, whole);
                Check("their pages have what comes from them", Words(animal).Contains(Lang.Get("research:part-animal")) && Words(animal).Contains("Feather") && Words(trees).Contains("Leaves") && Words(trees).Contains("more to find"), Words(animal).Replace("\n", " | "));
                Picture(animal, System.IO.Path.Combine(folder, "whole-animal.png"));
                Picture(trees, System.IO.Path.Combine(folder, "whole-trees.png"));
                Picture(Read(pages.OfType<ThingPage>().First(page => page.Title.StartsWith("Carrots"))), System.IO.Path.Combine(folder, "whole-carrot.png"));

                // Everything found and done: the journal is the wiki
                var clock = Stopwatch.StartNew();
                Fresh();
                foreach (CollectibleObject one in allStacks.Select(stack => stack.Collectible).Distinct())
                {
                    foreach (string property in new[] { "handled", "drops", "fuel", "alloyed" }) client.Book.Facts[Fact.KeyOf(Subjects.Of(one), property)] = new Fact(Subjects.Of(one), property, property == "fuel" ? "low/short" : "") { Day = 1 };
                    client.Recipes.Hold(one, 1);
                }
                foreach (var type in sapi.World.EntityTypes) foreach (string property in new[] { Subjects.Met, Subjects.Hunted }) client.Book.Learn(new Fact(Subjects.Creature(type.Code.ToString()), property) { Day = 1 });
                long filled = clock.ElapsedMilliseconds;
                clock.Restart();
                (pages, journal) = Make();
                long made = clock.ElapsedMilliseconds;
                var have = pages.OfType<ThingPage>().Select(page => page.Title).ToHashSet();
                var lacking = families.All.Where(family => !have.Contains(family.Title)).Select(family => family.Title).Concat(wikiPages.Where(page => !page.PageCode.StartsWith("wiki-lore-") && !pages.Any(one => one.PageCode == page.PageCode)).Select(page => page.PageCode)).ToList();
                var extra = pages.OfType<ThingPage>().Count() - families.All.Count;
                Check("a full journal has every page of the wiki", lacking.Count == 0 && extra == 0, pages.Count + " pages, " + extra + " too many (" + string.Join(", ", pages.OfType<ThingPage>().Where(page => page.Family == null).Select(page => page.Stack.Collectible.Code + " " + page.Title)) + "), lacks " + string.Join(", ", lacking.Take(20)) + "; filled in " + filled + " ms, made in " + made + " ms");
                var odd = new List<string>();
                foreach (string code in new[] { "log-placed-oak-ud", "leaves-placed-oak", "stick", "flint", "firestarter", "hammer-copper", "ingot-tinbronze", "ore-poor-hematite-limestone", "rock-granite", "drygrass", "planks-oak-ud" })
                {
                    ItemStack stack = thing(code);
                    var page = pages.OfType<ThingPage>().First(one => one.Codes.Contains(JournalNews.PageOf(stack.Collectible)));
                    page.Show(JournalNews.PageOf(stack.Collectible));
                    var mine = Read(page);
                    var wiki = Wiki.Improve(capi, new GuiHandbookItemStackPage(capi, stack), Original(stack), client.Book, topics, families, _ => true, client.Recipes);
                    var (own, all) = (Headings(mine), Headings(wiki));
                    // What can be made at once is only pictured once
                    if (Words(mine).Contains(Lang.Get("research:wiki-now"))) all.Remove(Lang.Get("Ingredient for"));
                    // What the letters stand for, which depends on the recipes shown
                    all.ExceptWith(new[] { Lang.Get("research:wiki-fits"), Lang.Get("research:wiki-versions") });
                    if (!own.IsSupersetOf(all)) odd.Add(code + ": lacks " + string.Join("/", all.Except(own)) + ", has " + string.Join("/", own.Except(all)));
                    if (Words(mine).Contains("Not known yet") || Words(mine).Contains("Still to find")) odd.Add(code + " still has gaps: " + string.Join(" / ", Words(mine).Split('\n').Where(line => line.Contains("Not known yet") || line.Contains("Still to find"))));
                    if (code == "log-placed-oak-ud") { Picture(mine, System.IO.Path.Combine(folder, "logs-full.png")); Picture(wiki, System.IO.Path.Combine(folder, "logs-wiki.png")); }
                }
                Check("a full page has the sections of the wiki's", odd.Count == 0, string.Join("; ", odd));

                // Names
                var raw = sapi.World.Collectibles.Where(one => one?.Code != null && one.Id != 0 && one is not BlockMeal && !Subjects.HasName(Subjects.Named(one)) && families.Of(one) == null).GroupBy(one => one.ItemClass + one.FirstCodePart()).Select(kind => kind.First().Code.Path + " (" + kind.Count() + ")").ToList();
                sapi.Logger.Notification("[wikitest] without a name or a page: {0}", string.Join(", ", raw));
            }
            finally
            {
                Give("Book", bookBefore);
                Give("Recipes", recipesBefore);
                HarmonyLib.AccessTools.Field(typeof(ResearchClient), "journal").SetValue(client, before);
            }
        }

        /// <summary>The list and the page side by side: clicks, arrow keys, Back, and pictures of it.</summary>
        void JournalWindow(string folder, ResearchSystem system, WikiFamilies families, KnownRecipes recipes, WikiTopics topics, ResearchClient client, System.Func<string, ItemStack> thing)
        {
            var book = new KnowledgeBook { LastLooked = 1 };
            foreach (var (code, day) in new[] { ("drygrass", 1d), ("feather", 0.5), ("resin", 0.5), ("honeycomb", 0.5), ("charcoal", 0.5), ("clay-blue", 0.5), ("fat-raw", 0.5), ("crop-flax-3", 1.5), ("crop-flax-6", 2), ("leaves-grown-birch", 2.1), ("leaves-placed-birch", 2.2), ("flint", 2.3), ("stick", 2.4), ("rock-basalt", 2.5), ("sand-basalt", 2.6), ("flower-catmint-free", 2.7), ("fruitingbush-wild-cranberry-free", 2.8), ("tallplant-coopersreed-land-normal-free", 2.9), ("cattailtops", 3), ("knife-generic-flint", 3.1), ("knifeblade-flint", 3.2), ("firestarter", 3.3), ("firewood", 3.4), ("soil-medium-normal", 3.5), ("log-placed-oak-ud", 3.6) })
            {
                ItemStack stack;
                try { stack = thing(code); } catch (Exception) { stack = null; }
                if (stack == null) { sapi.Logger.Notification("[wikitest] the window test found no {0}", code); continue; }
                book.Learn(new Fact(Subjects.Of(stack), stack.Class == EnumItemClass.Item ? "handled" : "examined") { Day = day });
            }
            KnowledgeBook before = client.Book;
            var bookField = HarmonyLib.AccessTools.Field(typeof(ResearchClient), "<Book>k__BackingField");
            bookField.SetValue(client, book);
            var looked = new List<string>();
            var journal = new JournalDialog(capi, system.Content, () => book) { Looked = (page, all) => { looked.Add(page); book.Look(new LookedPacket { Day = book.NewestDay, Page = page, All = all }); } };
            object Get(string field) => HarmonyLib.AccessTools.Field(typeof(JournalDialog), field).GetValue(journal);
            GuiComposer Gui() => (GuiComposer)Get("overviewGui");
            List<GuiHandbookPage> List() => ((IEnumerable<IFlatListItem>)Get("shownHandbookListItems")).Cast<GuiHandbookPage>().ToList();
            string Open() => string.Join("+", List().Where(page => ((INewPage)page).IsOpen).Select(page => page.PageCode));
            void Paint(string name) => screen.Paint(System.IO.Path.Combine(folder, name + ".png"), () => Gui().Render(0.1f));
            void Click(int index) => HarmonyLib.AccessTools.Method(typeof(JournalDialog), "Pick").Invoke(journal, new object[] { Get("shownHandbookListItems"), index });
            void Key(GlKeys key) => journal.OnKeyDown(new KeyEvent { KeyCode = (int)key });
            bool on = screen.On;
            screen.On = true;
            try
            {
                journal.ShowTab(null);
                string Tabs() => string.Join(" / ", ((GuiTab[])Get("tabs")).Select(tab => (tab.Active ? "*" : "") + tab.Name.TrimStart('•', '|', ' ')));
                Check("the journal opens on what is new, split up by kind", Tabs().StartsWith("Inventory / Map / What's new (") && Tabs().Contains("*Things /") && ((GuiTab[])Get("tabs")).Length <= 14, Tabs());
                HarmonyLib.AccessTools.Method(typeof(JournalDialog), "Compose").Invoke(journal, null);
                var list = List();
                string names = string.Join(", ", list.Select(page => page is ThingPage one ? one.Title : page.PageCode));
                Check("each thing is listed once", list.Count > 10 && list.GroupBy(page => ((ThingPage)page).Title).All(same => same.Count() == 1) && journal.HasPage("block-leaves-grown-birch") == journal.HasPage("block-leaves-placed-birch"), names);
                Check("list and page are one window", Get("overviewGui") == Get("detailViewGui") && Gui().GetNestedList("stacklist") != null && Gui().GetRichtext("richtext") != null && Open().Length == 0);
                Paint("window-start");

                Click(2);
                string first = Open();
                int news = List().Count(page => ((INewPage)page).IsNew);
                Key(GlKeys.Down);
                string second = Open();
                int left = List().Count(page => ((INewPage)page).IsNew);
                Paint("window-second");
                Check("the open one has a frame in the list", screen.Frames.Count(frame => frame.H < 60 && frame.W > 150) >= 1, string.Join(", ", screen.Frames));
                Key(GlKeys.Down); Key(GlKeys.Up); Key(GlKeys.Up);
                Check("a click and the arrow keys go through the list, one mark at a time", first == list[2].PageCode && second == list[3].PageCode && Open() == first && left == news - 1 && looked.Count > 1, first + " then " + second + ", " + news + " then " + left + " new");
                for (int i = 0; i < 40; i++) Key(GlKeys.Down);
                GuiElementScrollbar bar = Gui().GetScrollbar("scrollbar");
                GuiElementNestedList rows = Gui().GetNestedList("stacklist");
                double lastRow = rows.insideBounds.absY + (list.Count - 1) * GuiElement.scaled(rows.unscaledCellHeight + rows.unscaledCellSpacing);
                Check("the list follows to its end", Open() == list[^1].PageCode && lastRow < rows.Bounds.absY + rows.Bounds.InnerHeight, bar.CurrentYPosition);
                Paint("window-last");

                HarmonyLib.AccessTools.Method(typeof(JournalDialog), "Back").Invoke(journal, null);
                while (((System.Collections.ICollection)Get("browseHistory")).Count > 0) HarmonyLib.AccessTools.Method(typeof(JournalDialog), "Back").Invoke(journal, null);
                journal.ShowTab("wiki-plants");
                string thingTabs = Tabs();
                int part = List().Count;
                Paint("window-things");
                journal.ShowTab(JournalDialog.NewCategory + "/" + JournalDialog.MakeCategory);
                string makeTabs = Tabs();
                journal.OpenDetailPageFor("item-knife-generic-flint");
                string jumped = Tabs();
                Check("a long list is split up by kind, and every entry is in one of them", part < list.Count && thingTabs.Contains("Flora") && makeTabs != thingTabs, thingTabs + "; " + makeTabs);
                Check("a page opened from the world shows where it stands", jumped.Contains("*Tools /") && Open() == "item-knife-generic-flint", jumped);
                journal.ShowTab(JournalDialog.NewCategory);

                int flax = List().FindIndex(page => page.PageCode.Contains("flax"));
                string stage = "";
                foreach (string code in new[] { "block-crop-flax-3", "block-crop-flax-6" }) if (journal.OpenDetailPageFor(code)) stage += ((ThingPage)List()[flax]).Stack.Collectible.Code.Path + " ";
                Check("a look at another stage of a crop opens the same entry at that stage", stage == "crop-flax-3 crop-flax-6 " && Open() == List()[flax].PageCode, stage);
                Paint("window-flax");

                Gui().GetTextInput("searchField").SetValue("flint");
                HarmonyLib.AccessTools.Method(typeof(JournalDialog), "Find").Invoke(journal, new object[] { "flint" });
                int found = List().Count;
                Click(0);
                Check("no tab is marked during a search", !Tabs().Contains('*'), Tabs());
                Check("a search stays while reading what it found", found is > 0 and < 20 && List().Count == found && Gui().GetTextInput("searchField").GetText() == "flint", found);
                for (int i = 0; i < 80; i++) HarmonyLib.AccessTools.Method(typeof(JournalDialog), "Back").Invoke(journal, null);
                Check("Back goes to the start and stops there", Open().Length == 0);
                journal.ShowTab(JournalDialog.NewCategory);

                var over = new List<string>();
                foreach (var (width, height, scale) in new[] { (1280, 720, 1f), (1920, 1080, 1.25f), (1366, 768, 1f), (2560, 1440, 1.5f) })
                {
                    (screen.Width, screen.Height, RuntimeEnv.GUIScale) = (width, height, scale);
                    screenBounds = new WindowArea(width, height);
                    HarmonyLib.AccessTools.Method(typeof(JournalDialog), "Compose").Invoke(journal, null);
                    Paint("window-" + width + "-" + scale);
                    ElementBounds all = Gui().Bounds;
                    if (all.absX - GuiElement.scaled(Math.Max(200, HandbookTabWidthPatch.WidthFor((GuiTab[])Get("tabs")))) < -1 || all.absX + all.OuterWidth > width || all.absY + all.OuterHeight > height) over.Add(width + "x" + height + " at " + scale + ": " + (int)(all.absX - GuiElement.scaled(Math.Max(200, HandbookTabWidthPatch.WidthFor((GuiTab[])Get("tabs"))))) + " to " + (int)(all.absX + all.OuterWidth) + ", down to " + (int)(all.absY + all.OuterHeight));
                }
                Check("the window fits on small and large screens", over.Count == 0, string.Join("; ", over));

                (screen.Width, screen.Height, RuntimeEnv.GUIScale) = (1920, 1080, 1);
                screenBounds = new WindowArea(1920, 1080);
                journal.ShowTab(JournalDialog.GuideCategory);
                foreach (JournalPageDef def in system.Content.Pages)
                {
                    // As far along as the first step
                    string pattern = def.Sections[0].When.FirstOrDefault();
                    if (pattern != null) { string[] key = pattern.Replace("*", "test").Split('|'); book.Learn(new Fact(key[0], key[1]) { Day = 4 }); }
                }
                journal.MarkOutdated();
                journal.Refresh();
                journal.ShowTab(JournalDialog.GuideCategory);
                foreach (GuiHandbookPage page in List()) { journal.OpenDetailPageFor(page.PageCode); Paint("guide-" + page.PageCode); }
                foreach (string code in new[] { "wiki-plants", "wiki-farming", "wikicreature", "wiki-tools", "wikitopic-materials", "wiki-ingredients", "wiki-machines", WikiFamilies.AllBlocks }) { journal.ShowTab(code); Click(0); Paint("window-" + code); }

                var library = new LibraryDialog(capi, system.Content, _ => { });
                HarmonyLib.AccessTools.Method(typeof(JournalDialog), "Compose").Invoke(library, null);
                Check("the library has the same window", ((GuiComposer)HarmonyLib.AccessTools.Field(typeof(JournalDialog), "overviewGui").GetValue(library)).GetNestedList("stacklist") != null);
                library.Dispose();
                journal.Dispose();
            }
            catch (Exception e) { Check("the journal window works", false, e.ToString()); }
            finally
            {
                screen.On = on;
                (screen.Width, screen.Height, RuntimeEnv.GUIScale) = (1920, 1080, 1);
                screenBounds = new WindowArea(1920, 1080);
                bookField.SetValue(client, before);
            }
        }

        WikiFamilyPage WikiFamilyPageOf(WikiFamily family) => familyPages[WikiFamilyPage.Prefix + family.Key];
        Dictionary<string, WikiFamilyPage> familyPages;
        readonly Screen screen = new();
        ElementBounds screenBounds = new WindowArea(1920, 1080);
        /// <summary>Where the next picture that the game makes is saved.</summary>
        string picture;

        void Topics(string folder)
        {
            foreach (string old in Directory.GetFiles(folder, "text-*.txt")) File.Delete(old);
            var topics = new WikiTopics(capi);
            topics.Families = families;
            byte[] sent = SerializerUtil.Serialize(new CreaturePacket { Creatures = WikiCreature.Collect(sapi), Places = WikiPlace.Collect(sapi) });
            topics.SetNature(SerializerUtil.Deserialize<CreaturePacket>(sent));
            Check("places are known", topics.Places.GroupBy(place => place.Kind).Count() == 3, string.Join(", ", topics.Places.GroupBy(place => place.Kind).Select(kind => kind.Key + " " + kind.Count())));
            sapi.Logger.Notification("[wikitest] {0} creatures in {1} bytes", topics.Creatures.Count, sent.Length);
            var listed = new List<IFlatListItem>();
            topics.AddPages(listed);
            var pages = listed.Cast<GuiHandbookPage>().ToList();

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
            var texts = topics.Written.Concat(topics.Inside).ToList();
            var missing = new List<string>();
            foreach (WikiTopic topic in texts.Where(topic => topic.Mod != "research")) WikiNumbers.Fill(capi, topic.Text, missing);
            Check("every number in the pages of other mods comes from the game", missing.Count == 0, texts.Count(topic => topic.Mod != "research") + " pages, missing: " + string.Join(", ", missing));
            foreach (WikiTopic topic in topics.Inside)
            {
                var about = allStacks.First(stack => topic.IsAbout(stack.Collectible));
                var parts = Wiki.Improve(capi, new GuiHandbookItemStackPage(capi, about), Original(about), new KnowledgeBook(), topics, families, _ => true);
                string words = Words(parts), first = Regex.Replace(WikiNumbers.Fill(capi, topic.Text).Split('\n')[0], @"\[([^\]]+)\]\([^)]+\)", "$1").Replace("**", "");
                var lost = parts.OfType<LinkTextComponent>().Select(link => link.Href.Replace("handbook://", "").Replace("\\", "")).Where(target => target.StartsWith("wiki-") && !codes.Contains(target)).ToList();
                Check("the page of " + topic.Title + " has its text", words.Replace(" ", "").Contains(first.Replace(" ", "")) && !words.Contains('{') && lost.Count == 0 && !topics.Written.Contains(topic), first + " " + string.Join(", ", lost));
                File.WriteAllText(System.IO.Path.Combine(folder, "text-inside-" + topic.Code + ".txt"), words);
                Picture(parts, System.IO.Path.Combine(folder, "inside-" + topic.Code + ".png"));
            }
            Check("the first lines of every page are understood", texts.All(topic => !Regex.IsMatch(topic.Text, "^(things|tab|opens|inside):", RegexOptions.Multiline)), "");
            var unused = topics.AllLinked.Concat(topics.Inside).SelectMany(topic => topic.Things.Concat(topic.Opens ?? Array.Empty<AssetLocation>()).Where(pattern => !things.Any(thing => WildcardUtil.Match(pattern, thing.Code))).Select(pattern => topic.Code + " " + pattern)).ToList();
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
            foreach (var (x, y, size, name, grey) in drawn)
            {
                // Small ones may stand on a colour, which has to stay in sight
                double s = size * (size < 45 ? 0.7 : 0.9);
                if (grey) ctx.SetSourceRGBA(0.45, 0.45, 0.45, 1); else ctx.SetSourceRGBA(0.45, 0.36, 0.28, 1);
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
