using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HarmonyLib;
using Research;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace ResearchTests
{
    /// <summary>"Craft now" and the bookmarks.</summary>
    public partial class WikiTestSystem
    {
        void Craft(string folder, WikiFamilies families, ResearchClient client, System.Func<string, ItemStack> thing)
        {
            ItemStack Some(string code, int count = 1) { ItemStack stack = thing(code); stack.StackSize = count; return stack; }
            KnownRecipes Recipes(params string[] held)
            {
                var known = new KnownRecipes(capi, families);
                foreach (string code in held) known.Hold(thing(code).Collectible, 1);
                return known;
            }
            CraftNow With(KnownRecipes known, params ItemStack[] carried) { var craft = new CraftNow(capi, known, families); craft.Update(carried); return craft; }
            string Told(CraftNow craft, CraftOption option) => option == null ? "not listed" : option.Title + " [" + option.Output.Collectible.Code.Path + "] " + option.Times + "x, " + craft.Describe(option) + ", " + CraftNow.PlaceOf(option);
            CraftOption Find(List<CraftOption> list, string code) => list.Find(option => option.Output.Collectible.Code.Path.StartsWith(code) || option.Family?.Versions.Any(one => one.Collectible.Code.Path.StartsWith(code)) == true);
            string All(CraftNow craft) => "ready: " + string.Join("; ", craft.Ready.Select(option => Told(craft, option))) + " / almost: " + string.Join("; ", craft.Almost.Select(option => Told(craft, option)));

            var none = Recipes();
            var craft = With(none, Some("drygrass", 3), Some("stick", 5));
            CraftOption starter = Find(craft.Ready, "firestarter");
            Check("carried things make a firestarter, as often as they last", starter?.Times is > 0 && craft.Almost.All(option => option.Times == 0), All(craft));
            KnownWay way = starter?.Way;
            int least = way?.Parts.Min(part => (part.Ingredient.SatisfiesAsIngredient(Some("stick", 64)) ? 5 : 3) / part.Amount) ?? -1;
            Check("the count is what the scarcest ingredient allows", starter?.Times == least, least);
            craft = With(none, Some("stick", 1));
            Check("what takes something never held isn't listed, nor what one stick is only a bit of", craft.Almost.Count == 0 && craft.Ready.All(option => option.Way.Parts.All(part => part.Ingredient.SatisfiesAsIngredient(Some("stick", 64)))), All(craft));

            var known = Recipes("drygrass", "stick", "flint", "knifeblade-flint", "knife-generic-flint", "axehead-flint", "axe-flint", "log-placed-oak-ud", "firewood", "clay-blue", "hammer-copper", "ingot-copper", "rope", "cattailtops");
            craft = With(known, Some("drygrass", 1));
            starter = Find(craft.Almost, "firestarter");
            Check("once discovered, it is listed with what is missing", starter != null && craft.Describe(starter).Contains("Stick"), Told(craft, starter));
            craft = With(known, Some("knifeblade-flint", 2), Some("stick", 1));
            CraftOption knife = Find(craft.Ready, "knife-generic-flint");
            Check("one stick makes one knife", knife?.Times == 1, Told(craft, knife));
            craft = With(known, Some("log-placed-oak-ud", 8));
            CraftOption firewood = Find(craft.Almost, "firewood");
            Check("a missing tool is named", firewood is { Missing.Used: false } && craft.Describe(firewood).Contains("xe"), Told(craft, firewood));
            ItemStack worn = Some("axe-flint");
            craft = With(known, Some("log-placed-oak-ud", 8), worn);
            int fresh = Find(craft.Ready, "firewood")?.Times ?? 0;
            worn.Attributes.SetInt("durability", 1);
            craft = With(known, Some("log-placed-oak-ud", 8), worn);
            firewood = Find(craft.Ready, "firewood");
            int cost = firewood?.Way.Parts.First(part => !part.Used).Ingredient.ConsumeProperties.DurabilityCost ?? 0;
            Check("a tool is good for as many as it lasts", fresh == 8 && (cost <= 0 || firewood.Times < 8), fresh + ", worn " + firewood?.Times + ", costs " + cost);

            craft = With(known, Some("flint", 3));
            CraftOption blade = Find(craft.Ready, "knifeblade-flint");
            Check("flint can be knapped", blade?.Way.Kind == "knapping" && blade.Times == 3, Told(craft, blade));
            craft = With(known, Some("clay-blue", 1));
            CraftOption bowl = Find(craft.Almost, "bowl-blue-raw") ?? Find(craft.Ready, "bowl-blue-raw");
            var many = With(known, Some("clay-blue", 64));
            CraftOption crock = Find(many.Ready, "crock-blue-raw") ?? Find(many.Ready, "crock-");
            Check("clay counts by how much a shape takes", crock != null && crock.Way.Kind == "clayforming" && crock.Way.Parts[0].Amount > 1 && crock.Times == 64 / crock.Way.Parts[0].Amount, Told(many, crock) + ", takes " + crock?.Way.Parts[0].Amount + "; " + Told(craft, bowl) + ", takes " + bowl?.Way.Parts[0].Amount);

            var smith = Recipes("hammer-copper", "ingot-copper", "anvil-singlehorn-copper");
            craft = With(smith, Some("ingot-copper", 4));
            CraftOption head = craft.Almost.Find(option => option.Way.Kind == "smithing");
            var struck = With(smith, Some("ingot-copper", 4), Some("hammer-copper"));
            CraftOption forged = Find(struck.Ready, "pickaxehead-copper") ?? struck.Ready.Find(option => option.Way.Kind == "smithing");
            Check("the anvil needs a hammer in the bags, but isn't carried itself", head != null && craft.Describe(head).Contains("ammer") && forged is { Times: > 0 } && !Find(craft.Ready, "pickaxehead-copper").HasValue(), Told(craft, head) + "; " + Told(struck, forged) + ", takes " + forged?.Way.Parts[0].Amount);

            // Liquids: from a bucket into a barrel, and in the grid
            BarrelRecipe leather = capi.GetBarrelRecipes().FirstOrDefault(recipe => recipe.Enabled && recipe.Ingredients.Length == 2 && recipe.Ingredients.Any(one => BlockLiquidContainerBase.GetContainableProps(one.ResolvedItemStack) != null) && recipe.Ingredients.Any(one => one.ResolvedItemStack != null && BlockLiquidContainerBase.GetContainableProps(one.ResolvedItemStack) == null));
            if (leather != null)
            {
                CraftingRecipeIngredient liquid = leather.Ingredients.First(one => BlockLiquidContainerBase.GetContainableProps(one.ResolvedItemStack) != null), solid = leather.Ingredients.First(one => one != liquid);
                ItemStack bucket = Some("woodbucket"), put = liquid.ResolvedItemStack.Clone(), other = solid.ResolvedItemStack.Clone();
                put.StackSize = leather.Ingredients.Max(one => one.Quantity) * 4 + 400;
                other.StackSize = Math.Max(1, solid.Quantity) * 2;
                ((BlockLiquidContainerBase)bucket.Collectible).SetContent(bucket, put);
                var barrel = new KnownRecipes(capi, families);
                foreach (ItemStack stack in new[] { put, other, Some("barrel") }) barrel.Hold(stack.Collectible, 1);
                craft = With(barrel, bucket, other);
                CraftOption made = craft.Ready.Find(option => option.Way.Kind == "barrel");
                var dry = With(barrel, other);
                CraftOption thirsty = dry.Almost.Find(option => option.Way.Kind == "barrel");
                Check("a barrel recipe counts the liquid in a bucket", made != null && thirsty != null, Told(craft, made) + "; without: " + Told(dry, thirsty));
            }
            else Check("there is a barrel recipe to test", false);

            var poured = none.All.Where(one => one.Liquid != null).ToList();
            Check("recipes that take a liquid are known by it", poured.Count > 3, poured.Count + ": " + string.Join(", ", poured.Select(one => one.Output.Collectible.Code.Path + " with " + one.Liquid.Code.Path).Distinct().Take(8)));

            // Only the own class can make some things
            var closed = new CraftNow(capi, known, families, recipe => false);
            closed.Update(new[] { Some("drygrass", 3), Some("stick", 5) });
            Check("what the player's class can't make isn't listed", closed.Ready.Count == 0 && closed.Almost.Count == 0);

            // Full bags, everything discovered
            var everything = new KnownRecipes(capi, families);
            foreach (CollectibleObject one in sapi.World.Items.Cast<CollectibleObject>().Concat(sapi.World.Blocks)) if (one?.Code != null && one.Id != 0) everything.Hold(one, 1);
            var random = new Random(7);
            var useful = new[] { "stick", "drygrass", "flint", "firewood", "log-placed-oak-ud", "plank-oak", "rope", "ingot-copper", "resin", "fat-raw", "hide-raw-small", "stone-basalt", "nugget-nativecopper", "feather", "honeycomb", "flaxfibers", "soil-medium-normal", "charcoal", "clay-blue", "clay-fire", "cattailtops", "axe-flint", "knife-generic-flint", "hammer-copper", "saw-copper", "chisel-copper", "linen-normal-down", "metalnailsandstrips-copper", "metalplate-copper", "ingot-iron", "leather-normal-plain", "powder-ash", "lime", "bone", "candle", "glass-plain" };
            var bags = new List<ItemStack>();
            foreach (string code in useful) try { bags.Add(Some(code, 32)); } catch (Exception) { sapi.Logger.Notification("[wikitest] the full bags have no {0}", code); }
            foreach (Block block in sapi.World.Blocks.Where(block => block?.Code != null && block.Id != 0).OrderBy(_ => random.Next()).Take(30)) bags.Add(new ItemStack(block, 8));
            var full = new CraftNow(capi, everything, families);
            var clock = Stopwatch.StartNew();
            full.Update(bags);
            long first = clock.ElapsedMilliseconds;
            clock.Restart();
            for (int i = 0; i < 5; i++) full.Update(bags);
            double each = clock.Elapsed.TotalMilliseconds / 5;
            sapi.Logger.Notification("[wikitest] full bags, {0}", All(full).Substring(0, Math.Min(6000, All(full).Length)));
            Check("full bags are looked through in no time", each < 60, everything.WayCount + " recipes: first " + first + " ms, then " + each.ToString("0.0") + " ms; " + full.Ready.Count + " ready, " + full.Almost.Count + " almost");
            Check("nothing is listed twice", full.Ready.Concat(full.Almost).GroupBy(option => (object)option.Family ?? option.Output.Collectible).All(same => same.Count() == 1));

            Marks(folder, families, client, thing, known, bags, everything);
        }

        /// <summary>Bookmarks in the journal and in Craft now, and the window itself.</summary>
        void Marks(string folder, WikiFamilies families, ResearchClient client, System.Func<string, ItemStack> thing, KnownRecipes known, List<ItemStack> bags, KnownRecipes everything)
        {
            var book = new KnowledgeBook { LastLooked = 9, LastVisit = 9 };
            foreach (string code in new[] { "stick", "drygrass", "flint", "feather", "log-placed-oak-ud" }) book.Learn(new Fact(Subjects.Of(thing(code)), "handled") { Day = 1 });
            var bookField = AccessTools.Field(typeof(ResearchClient), "<Book>k__BackingField");
            KnowledgeBook before = client.Book;
            bookField.SetValue(client, book);
            var sent = new List<BookmarkPacket>();
            var marks = new Bookmarks(() => client.Book, families, sent.Add);
            AccessTools.Field(typeof(ResearchClient), "bookmarks").SetValue(client, marks);
            bool on = screen.On;
            screen.On = true;
            try
            {
                var journal = new JournalDialog(capi, ResearchSystem.Of(sapi).Content, () => book) { Looked = (page, all) => { } };
                GuiComposer Gui() => (GuiComposer)AccessTools.Field(typeof(GuiDialogHandbook), "overviewGui").GetValue(journal);
                string Tabs() => string.Join(" / ", ((GuiTab[])AccessTools.Field(typeof(GuiDialogHandbook), "tabs").GetValue(journal)).Select(tab => tab.Name));
                List<GuiHandbookPage> List() => ((IEnumerable<IFlatListItem>)AccessTools.Field(typeof(GuiDialogHandbook), "shownHandbookListItems").GetValue(journal)).Cast<GuiHandbookPage>().ToList();
                List<GuiHandbookPage> All() => ((List<IFlatListItem>)AccessTools.Field(typeof(GuiDialogHandbook), "allHandbookListItems").GetValue(journal)).Cast<GuiHandbookPage>().ToList();
                BookmarkMark Mark() => Gui().GetRichtext("richtext").Components.OfType<BookmarkMark>().SingleOrDefault();
                void Set(GuiHandbookPage page) { bool now = marks.Toggle(page); AccessTools.Method(typeof(JournalDialog), "MarkSet").Invoke(journal, new object[] { page, now }); AccessTools.Method(typeof(JournalDialog), "Compose").Invoke(journal, null); }
                journal.ShowTab(null);
                string without = Tabs();
                bool opened = journal.OpenDetailPageFor(JournalNews.PageOf(thing("log-placed-oak-ud").Collectible));
                bool off = Mark() is { On: false };
                screen.Paint(System.IO.Path.Combine(folder, "window-bookmark-off.png"), () => Gui().Render(0.1f));
                GuiHandbookPage logs = All().First(page => page is ThingPage one && one.Family == families.Of(thing("log-placed-oak-ud")));
                Set(logs);
                screen.Paint(System.IO.Path.Combine(folder, "window-bookmark-on.png"), () => Gui().Render(0.1f));
                Check("a page's ribbon sets a bookmark, which gets a tab", opened && off && Mark() is { On: true } && !without.Contains("Bookmarks") && Tabs().Contains("Bookmarks") && sent.Count == 1, without + " then " + Tabs());
                Check("any kind of the thing has the bookmark", marks.Has(thing("log-placed-birch-ud")) && !marks.Has(thing("stick")));

                // Something never found, only looked up
                ItemStack pick = thing("pickaxe-copper");
                journal.Visit(pick);
                journal.OpenDetailPageFor(JournalNews.PageOf(pick.Collectible));
                Set(All().Last());
                GuiHandbookPage guide = All().First(page => page is GuidePage);
                Set(guide);
                journal.ShowTab(Bookmarks.Category);
                string listed = string.Join(", ", List().Select(page => page.PageCode));
                journal.MarkOutdated();
                journal.Refresh();
                journal.ShowTab(Bookmarks.Category);
                string again = string.Join(", ", List().Select(page => page.PageCode));
                screen.Paint(System.IO.Path.Combine(folder, "window-bookmarks.png"), () => Gui().Render(0.1f));
                journal.ShowTab("wiki-tools");
                bool elsewhere = List().Any(page => page is ThingPage { Unfound: true });
                Check("bookmarks list things found, things only looked up, and guides", List().Count >= 0 && listed.Split(", ").Length == 3 && again.Split(", ").Length == 3 && !elsewhere && Tabs().Contains("Bookmarks"), listed + " then " + again);

                // In the window beside the inventory
                string opens = null;
                var craft = new CraftNow(capi, known, families);
                var bagSlots = new DummyInventory(capi, 40);
                for (int i = 4; i < 40; i++) bagSlots[i].Itemstack = i - 4 < bags.Count ? bags[i - 4] : null;
                var gridSlots = new DummyInventory(capi, 10);
                gridSlots[0].Itemstack = thing("drygrass");
                gridSlots[3].Itemstack = gridSlots[4].Itemstack = thing("stick");
                gridSlots[9].Itemstack = thing("firestarter");
                GuiTab[] SideTabs() => new[] { InventoryPage.Category, JournalDialog.NewCategory, Bookmarks.Category }.Select((code, i) => (GuiTab)new HandbookTab { CategoryCode = code, Name = Lang.Get("research:tab-" + new[] { "inventory", "new", "bookmarks" }[i]), PaddingTop = i == 1 ? 18 : i * 3, DataInt = i }).Concat(HandbookTabsPatch.Tabs(Array.Empty<string>(), null)).ToArray();
                string left = null;
                InventoryPage Page(KnownRecipes with, Action<ItemStack> open) => new(capi, new CraftNow(capi, with, families), marks, open) { Tabs = SideTabs, TabClicked = code => left = code };
                var window = Page(known, stack => opens = stack.Collectible.Code.Path);
                GuiComposer windowGui = window.Compose(bagSlots, gridSlots, _ => { }, () => { });
                marks.Toggle(new GuiHandbookItemStackPage(capi, thing("firestarter")));
                var few = new List<ItemStack> { new(thing("stick").Collectible, 5), new(thing("drygrass").Collectible, 12), new(thing("flint").Collectible, 4), new(thing("log-placed-oak-ud").Collectible, 6), new(thing("cattailtops").Collectible, 9) };
                bool made = window.Refresh(few), idle = window.Refresh(few);
                few[0].StackSize = 4;
                bool changed = window.Refresh(few);
                CraftRow top = window.List.Rows.First(row => row.Option != null);
                Check("the window follows what is carried, with bookmarks on top", made && !idle && changed && top.Option.Output.Collectible.Code.Path == "firestarter", string.Join(" | ", window.List.Rows.Select(row => row.Option == null ? "== " + row.Heading : row.Title + ": " + row.Note + ", " + row.Place)));
                screen.Paint(System.IO.Path.Combine(folder, "craft-few.png"), () => windowGui.Render(0.1f));
                var at = new MouseEvent((int)(window.List.Bounds.absX + 50), (int)(window.List.Bounds.absY + RowTop(window.List, top) + 10));
                window.List.OnMouseDownOnElement(capi, at);
                Check("a click on a line opens its page", at.Handled, opens);

                windowGui.GetVerticalTab("verticalTabs").SetValue(2, true);
                Check("the other tabs lead back to the journal", left == Bookmarks.Category, left);
                Check("the page has the game's slots under the game's names", windowGui.GetSlotGridExcl("slotgrid") != null && windowGui.GetSlotGrid("craftinggrid") != null && windowGui.GetSlotGrid("outputslot") != null);
                bool same = Math.Abs(windowGui.Bounds.OuterWidth - Gui().Bounds.OuterWidth) < 8 && Math.Abs(windowGui.Bounds.OuterHeight - Gui().Bounds.OuterHeight) < 12 && Math.Abs(windowGui.Bounds.absX - Gui().Bounds.absX) < 6 && Math.Abs(windowGui.Bounds.absY - Gui().Bounds.absY) < 2;
                Check("it is as large as the journal and in the same place", same, (int)windowGui.Bounds.OuterWidth + "x" + (int)windowGui.Bounds.OuterHeight + " at " + (int)windowGui.Bounds.absX + ", " + (int)windowGui.Bounds.absY + "; journal " + (int)Gui().Bounds.OuterWidth + "x" + (int)Gui().Bounds.OuterHeight + " at " + (int)Gui().Bounds.absX + ", " + (int)Gui().Bounds.absY);
                var layout = AccessTools.Method(AccessTools.TypeByName("Vintagestory.Client.NoObf.GuiDialogInventory"), "ComposeSurvivalInvDialog");
                Check("the game's inventory window is laid out by us", layout != null && HarmonyLib.Harmony.GetPatchInfo(layout)?.Prefixes.Any(patch => patch.owner.Contains("research")) == true);

                var fullCraft = Page(everything, _ => { });
                var clock = Stopwatch.StartNew();
                GuiComposer fullGui = fullCraft.Compose(bagSlots, gridSlots, _ => { }, () => { });
                long laid = clock.ElapsedMilliseconds;
                fullCraft.Refresh(bags);
                long took = clock.ElapsedMilliseconds - laid;
                clock.Restart();
                bags[0].StackSize--;
                fullCraft.Refresh(bags);
                long again2 = clock.ElapsedMilliseconds;
                screen.Paint(System.IO.Path.Combine(folder, "craft-full.png"), () => fullGui.Render(0.1f));
                fullGui.GetScrollbar(InventoryPage.CraftBarKey).CurrentYPosition = 1e9f;
                AccessTools.Method(typeof(InventoryPage), "Fit").Invoke(fullCraft, null);
                screen.Paint(System.IO.Path.Combine(folder, "craft-full-end.png"), () => fullGui.Render(0.1f));
                sapi.Logger.Notification("[wikitest] laying out the inventory took {2} ms, filling the list with {0} rows {1} ms, after one change {3} ms", fullCraft.List.Rows.Count, took, laid, again2);

                (int, int) size = (screen.Width, screen.Height);
                float scale = RuntimeEnv.GUIScale;
                foreach (var (name, width, height, at2, chest) in new[] { ("chest", 1920, 1080, 1f, true), ("chest-1366", 1366, 768, 1f, true), ("1280", 1280, 720, 1f, false), ("1366", 1366, 768, 1f, false), ("large", 1920, 1080, 1.5f, false), ("large-chest", 1920, 1080, 1.5f, true) })
                {
                    (screen.Width, screen.Height, RuntimeEnv.GUIScale) = (width, height, at2);
                    screenBounds = new WindowArea(width, height);
                    var resized = Page(everything, _ => { });
                    AccessTools.Field(typeof(InventoryPage), "Next").SetValue(resized, (System.Func<bool>)(() => chest));
                    GuiComposer gui = resized.Compose(bagSlots, gridSlots, _ => { }, () => { });
                    resized.Refresh(bags);
                    screen.Paint(System.IO.Path.Combine(folder, "book-" + name + ".png"), () => gui.Render(0.1f));
                    double end = gui.Bounds.absX + gui.Bounds.OuterWidth, low = gui.Bounds.absY + gui.Bounds.OuterHeight, start = gui.Bounds.absX - 200 * at2;
                    Check("the inventory fits the screen: " + name, start >= 0 && low <= height && end <= width - (chest ? 500 * at2 : 0) && gui.GetSlotGridExcl("slotgrid") != null, (int)start + " to " + (int)end + ", down to " + (int)low);
                    if (chest) continue;
                    AccessTools.Method(typeof(JournalDialog), "Compose").Invoke(journal, null);
                    screen.Paint(System.IO.Path.Combine(folder, "book-read-" + name + ".png"), () => Gui().Render(0.1f));
                    Check("and so does the journal: " + name, Gui().Bounds.absX - 200 * at2 >= 0 && Gui().Bounds.absY + Gui().Bounds.OuterHeight <= height && Gui().Bounds.absX + Gui().Bounds.OuterWidth <= width);
                }
                (screen.Width, screen.Height) = size;
                screenBounds = new WindowArea(screen.Width, screen.Height);
                RuntimeEnv.GUIScale = scale;
                AccessTools.Method(typeof(JournalDialog), "Compose").Invoke(journal, null);

                CharacterWindow(folder, client, journal, bagSlots, gridSlots);

                int count = sent.Count;
                Set(All().First(page => marks.CodeOf(page) == marks.CodeOf(logs)));
                Check("a second click takes the bookmark off", !marks.Has(logs) && sent.Count == count + 1 && !sent[^1].On && book.Bookmarks.Count == 3, string.Join(", ", book.Bookmarks));
            }
            finally
            {
                screen.On = on;
                bookField.SetValue(client, before);
                AccessTools.Field(typeof(ResearchClient), "bookmarks").SetValue(client, null);
            }
        }

        static double RowTop(CraftList list, CraftRow row) => (double)AccessTools.Field(typeof(CraftRow), "Top").GetValue(row);
    }

    static class CraftTestHelp
    {
        public static System.Func<KnowledgeBook> ToFunc(this KnowledgeBook book) => () => book;
        public static bool HasValue(this CraftOption option) => option != null;
    }
}
