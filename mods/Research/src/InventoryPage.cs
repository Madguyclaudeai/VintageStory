using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cairo;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>
    /// The inventory as a tab of the journal. It is still the game's own inventory window with the game's own slots, only laid out as a page of the journal,
    /// so that everything done with items works as ever, also for mods that change that window. Beside the slots is what can be made with what is carried.
    /// </summary>
    public class InventoryPage
    {
        public const string Category = "research-inventory", Name = "research-inventorypage", ListKey = "craftlist", CraftBarKey = "craftscroll";
        /// <summary>The class name of what is stored in a Crafting Bench. It is among the open inventories while the player is at the bench.</summary>
        const string BenchClass = "craftingbench";
        /// <summary>The slot that shows what the crafting grid gives. Its class is in a part of the game that mods don't build on.</summary>
        const string CraftedSlot = "ItemSlotCraftingOutput";
        const double Bar = 20;
        const int MostColumns = 9;
        /// <summary>What a chest or a Crafting Bench takes at the right side of the screen.</summary>
        const double Beside = 530;
        const float Interval = 0.25f;
        static readonly HashSet<string> Own = new() { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName, GlobalConstants.craftingInvClassName, GlobalConstants.creativeInvClassName, GlobalConstants.mousecursorInvClassName, GlobalConstants.characterInvClassName, GlobalConstants.groundInvClassName };

        readonly ICoreClientAPI capi;
        readonly CraftNow craft;
        readonly Bookmarks bookmarks;
        readonly Action<ItemStack> open;
        GuiComposer gui;
        CraftList list;
        double listHeight;
        float waited;
        long seen;
        bool outdated = true, beside;
        IInventory bags;
        int bagSlots;
        /// <summary>Whether a chest or anything else with slots is open as well.</summary>
        internal System.Func<bool> Next;

        string Active => Facing ? CharacterPage.Category : Category;

        /// <summary>The journal's tabs, with this one first.</summary>
        public System.Func<GuiTab[]> Tabs;
        /// <summary>A click on another tab.</summary>
        public Action<string> TabClicked;
        /// <summary>The character is on the right page, in place of the list.</summary>
        public bool Facing;
        /// <summary>In each frame that the page is shown.</summary>
        public Action Shown;
        /// <summary>The key that opens the inventory was pressed while the character is there. Returns whether that was all it should do.</summary>
        public System.Func<KeyEvent, bool> Pressed;
        double rightX;

        /// <summary>Where the right page begins, without the scale of the interface.</summary>
        public (double X, double Y) RightPage => (gui.Bounds.absX / RuntimeEnv.GUIScale + rightX, gui.Bounds.absY / RuntimeEnv.GUIScale + JournalFrame.Top);

        /// <summary>To be laid out anew, such as when a chest was opened next to it.</summary>
        public Action Relayout;

        public CraftNow Craft => craft;
        public CraftList List => list;

        public InventoryPage(ICoreClientAPI capi, CraftNow craft, Bookmarks bookmarks, Action<ItemStack> open)
        {
            this.capi = capi;
            this.craft = craft;
            this.bookmarks = bookmarks;
            this.open = open;
            Next = () => IsBeside;
        }

        /// <summary>To be read again, such as after the player discovered something or set a bookmark.</summary>
        public void Outdate()
        {
            outdated = true;
            craft.Forget();
        }

        // ---- What is carried ----

        /// <summary>Hotbar, bags, what lies in the crafting grid or hangs on the mouse, and the storage of a Crafting Bench that is open. Not the bags themselves, nor what the player wears.</summary>
        public static IEnumerable<ItemStack> CarriedBy(IPlayer player)
        {
            IPlayerInventoryManager manager = player?.InventoryManager;
            if (manager == null) return Array.Empty<ItemStack>();
            var inventories = new[] { GlobalConstants.hotBarInvClassName, GlobalConstants.backpackInvClassName, GlobalConstants.craftingInvClassName }.Select(manager.GetOwnInventory)
                .Concat(manager.OpenedInventories.Where(inventory => inventory.ClassName == BenchClass || (inventory as InventoryBase)?.InventoryID?.StartsWith(BenchClass) == true)).Where(inventory => inventory != null).Distinct();
            return inventories.SelectMany(inventory => inventory).Append(manager.MouseItemSlot).Where(slot => slot?.Itemstack?.Collectible?.Code != null && slot is not ItemSlotBackpack && slot.GetType().Name != CraftedSlot).Select(slot => slot.Itemstack).ToList();
        }

        /// <summary>Whether a chest or anything else with slots is open as well.</summary>
        bool IsBeside => capi.World.Player?.InventoryManager?.OpenedInventories?.Any(inventory => inventory != null && !Own.Contains(inventory.ClassName)) == true;

        /// <summary>Changes with every change of what is carried that matters here.</summary>
        static long SignatureOf(IEnumerable<ItemStack> stacks)
        {
            long signature = 17;
            foreach (ItemStack stack in stacks) signature = signature * 31 + HashCode.Combine(stack.Class, stack.Id, stack.StackSize, (stack.Attributes as TreeAttribute)?.GetHashCode(GlobalConstants.IgnoredStackAttributes) ?? 0);
            return signature;
        }

        /// <summary>Looks at what the player has. Returns whether the list was made anew.</summary>
        public bool Refresh(IEnumerable<ItemStack> carried)
        {
            if (list == null) return false;
            var stacks = carried.ToList();
            long now = SignatureOf(stacks);
            if (!outdated && now == seen) return false;
            outdated = false;
            seen = now;
            craft.Update(stacks);
            list.Show(Rows());
            Fit();
            return true;
        }

        List<CraftRow> Rows()
        {
            var rows = new List<CraftRow>();
            void Section(string title, string none, List<CraftOption> options)
            {
                rows.Add(new CraftRow { Heading = Lang.Get(title, options.Count), Main = true });
                if (options.Count == 0) rows.Add(new CraftRow { Heading = Lang.Get(none) });
                var order = WikiFamilies.Groups.Select(group => group.Code).ToList();
                var sorted = options.Select(option => (option, group: bookmarks?.Has(option.Output) == true ? "" : WikiFamilies.GroupOf(WikiFamilies.CategoryPrefix + option.Family?.Category)))
                    .GroupBy(entry => entry.group).OrderBy(group => group.Key.Length == 0 ? -1 : order.IndexOf(group.Key));
                foreach (var group in sorted)
                {
                    rows.Add(new CraftRow { Heading = Lang.Get(group.Key.Length == 0 ? "research:craft-bookmarked" : group.Key == "guides" ? "research:group-other" : "research:group-" + group.Key), Bookmarked = group.Key.Length == 0, Small = true });
                    rows.AddRange(group.Select(entry => entry.option).OrderBy(option => option.Title, StringComparer.CurrentCulture)
                        .Select(option => new CraftRow { Option = option, Title = option.Title + (option.Kinds > 1 ? " " + Lang.Get("research:craft-kinds", option.Kinds) : ""), Note = craft.Describe(option), Place = CraftNow.PlaceOf(option) }));
                }
            }
            Section("research:craft-ready", "research:craft-ready-none", craft.Ready);
            Section("research:craft-almost", "research:craft-almost-none", craft.Almost);
            return rows;
        }

        // ---- The page ----

        /// <summary>Lays out the window. The names of the slot grids are those of the game, which looks them up when the window closes.</summary>
        public GuiComposer Compose(IInventory bags, IInventory crafting, Action<object> send, Action close)
        {
            float scrolled = gui?.GetScrollbar(CraftBarKey)?.CurrentYPosition ?? 0;
            (beside, this.bags, bagSlots) = (Next(), bags, bags.Count);
            JournalFrame frame = JournalFrame.For(capi);
            double pad = GuiElementItemSlotGridBase.unscaledSlotPadding, slot = GuiElementPassiveItemSlot.unscaledSlotSize + pad, top = JournalFrame.Top;

            // Next to a chest it moves over to the left. Where the screen has no room for both, the right page makes way.
            double screen = capi.Render.FrameWidth / RuntimeEnv.GUIScale, taken = JournalFrame.TabsWidth + 10 + Beside;
            bool single = !Facing && beside && screen - taken < frame.Width, hasList = !single && !Facing;
            rightX = frame.RightX;
            if (single) frame = frame with { Left = GameMath.Clamp(screen - taken - (frame.SingleWidth - frame.Left), 6 * slot + Bar + 12, frame.Left) };
            int columns = GameMath.Clamp((int)((frame.Left - Bar - 10 - pad) / slot), 3, MostColumns);
            double craftTop = top + frame.Height - 3 * slot, bagsRoom = craftTop - 16 - top;
            int rows = (int)Math.Ceiling(bags.Count / (double)columns), shown = Math.Max(1, (int)((bagsRoom - pad) / slot));
            double bagsWidth = columns * slot + pad, bagsHeight = shown * slot + pad;
            // In the middle of the page
            double left = JournalFrame.LeftX + Math.Max(0, (int)((frame.Left - bagsWidth - (rows > shown ? 6 + Bar : 0)) / 2)), craftLeft = left + Math.Max(0, (int)((bagsWidth - 3 * slot - 34 - slot) / 2));

            ElementBounds bagsClip = ElementBounds.Fixed(left, top, bagsWidth, bagsHeight), bagsGrid = ElementStdBounds.SlotGrid(EnumDialogArea.None, pad, pad, columns, rows), bagsBar = ElementBounds.Fixed(left + bagsWidth + 6, top, Bar, bagsHeight);
            double arrow = craftLeft + 3 * slot + 8;
            ElementBounds craftGrid = ElementStdBounds.SlotGrid(EnumDialogArea.None, craftLeft, craftTop, 3, 3), craftArrow = ElementBounds.Fixed(arrow, craftTop + 1.5 * slot - 11, 20, 20), craftOutput = ElementStdBounds.SlotGrid(EnumDialogArea.None, arrow + 34, craftTop + slot, 1, 1);

            const double HelpHeight = 40;
            double listTop = top + HelpHeight;
            listHeight = frame.Height - HelpHeight;
            ElementBounds listClip = ElementBounds.Fixed(frame.RightX, listTop, JournalFrame.PageWidth, listHeight), listBar = ElementBounds.Fixed(frame.End - Bar, listTop, Bar, listHeight);
            ElementBounds window = beside
                ? ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.LeftFixed).WithFixedPosition(JournalFrame.TabsWidth + 10, JournalFrame.WindowTop)
                : ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterFixed).WithFixedPosition(JournalFrame.TabsWidth / 2, JournalFrame.WindowTop);

            var tabs = Tabs?.Invoke() ?? Array.Empty<GuiTab>();
            list = hasList ? new CraftList(capi, ElementBounds.Fixed(0, 0, JournalFrame.PageWidth, listHeight), option => capi.Event.EnqueueMainThreadTask(() => open(option.Output), "opencraftpage")) : null;
            gui = capi.Gui.CreateCompo(Name, window)
                .AddBook(frame, single)
                .AddDialogTitleBar(Lang.Get("research:journal-title"), close)
                .AddIf(tabs.Length > 0)
                    .AddVerticalTabs(tabs, ElementBounds.Fixed(-JournalFrame.TabsWidth, JournalFrame.PagesTop, JournalFrame.TabsWidth, frame.Height), (_, tab) => { if (((HandbookTab)tab).CategoryCode != Active) TabClicked?.Invoke(((HandbookTab)tab).CategoryCode); }, "verticalTabs")
                .EndIf()
                .BeginChildElements(ElementBounds.Fixed(0, 0, single ? frame.SingleWidth : frame.Width, frame.Total))
                    .BeginClip(bagsClip)
                        .AddItemSlotGridExcl(bags, send, columns, new[] { 0, 1, 2, 3 }, bagsGrid, "slotgrid")
                    .EndClip()
                    .AddIf(rows > shown)
                        .AddVerticalScrollbar(to => ScrollBags(to), bagsBar, "scrollbar")
                    .EndIf()
                    .AddItemSlotGrid(crafting, send, 3, Enumerable.Range(0, 9).ToArray(), craftGrid, "craftinggrid")
                    .AddStaticCustomDraw(craftArrow, DrawArrow)
                    .AddItemSlotGrid(crafting, send, 1, new[] { 9 }, craftOutput, "outputslot")
                    .AddInteractiveElement(new Pulse(capi, Tick, args => Pressed?.Invoke(args) == true), "pulse");
            if (hasList)
            {
                gui.AddStaticText(Lang.Get("research:craft-help"), CairoFont.WhiteDetailText().WithColor(Ink.Of(new[] { 0.72, 0.72, 0.72, 1 })), ElementBounds.Fixed(frame.RightX, top, JournalFrame.PageWidth, HelpHeight - 4))
                    .BeginClip(listClip)
                        .AddInteractiveElement(list, ListKey)
                    .EndClip()
                    .AddVerticalScrollbar(ScrollList, listBar, CraftBarKey);
            }
            gui.EndChildElements().Compose();
            gui.GetScrollbar("scrollbar")?.SetHeights((float)bagsHeight, (float)(rows * slot + 2 * pad));
            if (tabs.Length > 0) gui.GetVerticalTab("verticalTabs").SetValue(Math.Max(0, Array.FindIndex(tabs, tab => ((HandbookTab)tab).CategoryCode == Active)), false);
            outdated = true;
            if (hasList && scrolled > 0)
            {
                Refresh(CarriedBy(capi.World.Player));
                gui.GetScrollbar(CraftBarKey).CurrentYPosition = scrolled;
                ScrollList(gui.GetScrollbar(CraftBarKey).CurrentYPosition);
            }
            return gui;
        }

        static void DrawArrow(Context ctx, ImageSurface surface, ElementBounds bounds)
        {
            double x = bounds.drawX, y = bounds.drawY, size = bounds.InnerWidth;
            ctx.SetSourceRGBA(0.35, 0.22, 0.1, 0.75);
            ctx.MoveTo(x, y + size * 0.35);
            ctx.LineTo(x + size * 0.5, y + size * 0.35);
            ctx.LineTo(x + size * 0.5, y + size * 0.1);
            ctx.LineTo(x + size, y + size * 0.5);
            ctx.LineTo(x + size * 0.5, y + size * 0.9);
            ctx.LineTo(x + size * 0.5, y + size * 0.65);
            ctx.LineTo(x, y + size * 0.65);
            ctx.ClosePath();
            ctx.Fill();
        }

        /// <summary>Four times a second while the window is shown.</summary>
        void Tick(float dt)
        {
            Shown?.Invoke();
            if ((waited += dt) < Interval && !outdated) return;
            waited = 0;
            if (Next() != beside || bags.Count != bagSlots) Relayout?.Invoke();
            else Refresh(CarriedBy(capi.World.Player));
        }

        void Fit()
        {
            if (gui?.GetScrollbar(CraftBarKey) is not GuiElementScrollbar bar) return;
            float at = bar.CurrentYPosition;
            bar.SetHeights((float)listHeight, (float)Math.Max(listHeight, list.Bounds.fixedHeight));
            bar.CurrentYPosition = at;
            ScrollList(bar.CurrentYPosition);
        }

        void ScrollList(float to)
        {
            list.Bounds.fixedY = -to;
            list.Bounds.CalcWorldBounds();
        }

        void ScrollBags(float to)
        {
            ElementBounds grid = gui.GetSlotGridExcl("slotgrid").Bounds;
            grid.fixedY = GuiElementItemSlotGridBase.unscaledSlotPadding - to;
            grid.CalcWorldBounds();
        }

        /// <summary>Nothing to see. Tells of each frame that the window is drawn.</summary>
        class Pulse : GuiElement
        {
            readonly Action<float> tick;
            readonly System.Func<KeyEvent, bool> pressed;
            public Pulse(ICoreClientAPI capi, Action<float> tick, System.Func<KeyEvent, bool> pressed) : base(capi, ElementBounds.Fixed(0, 0, 1, 1)) => (this.tick, this.pressed) = (tick, pressed);
            public override void OnKeyDown(ICoreClientAPI api, KeyEvent args) => args.Handled |= pressed(args);
            public override void ComposeElements(Context ctxStatic, ImageSurface surface) => Bounds.CalcWorldBounds();
            public override void RenderInteractiveElements(float deltaTime) => tick(deltaTime);
        }
    }

    /// <summary>The game lays out its inventory window here, for survival. Everything else about the window stays the game's.</summary>
    [HarmonyPatch]
    static class InventoryLayoutPatch
    {
        const string Dialog = "Vintagestory.Client.NoObf.GuiDialogInventory";
        static bool Prepare() => TargetMethod() != null;
        static MethodBase TargetMethod() => AccessTools.TypeByName(Dialog) is Type type ? AccessTools.Method(type, "ComposeSurvivalInvDialog") : null;

        static bool Prefix(GuiDialog __instance, ICoreClientAPI ___capi, IInventory ___backpackInv, IInventory ___craftingInv, ref GuiComposer ___survivalInvDialog, ref int ___prevRows)
        {
            ResearchClient client = ResearchSystem.Of(___capi)?.Client;
            if (client?.InventoryInJournal != true || ___backpackInv == null || ___craftingInv == null) return true;
            try
            {
                ___survivalInvDialog = client.ComposeInventory(__instance, ___backpackInv, ___craftingInv);
                // The game lays it out again when this changes, such as with another bag
                ___prevRows = (int)Math.Ceiling(___backpackInv.Count / 6f);
                return false;
            }
            catch (Exception e)
            {
                // Without an inventory there is no playing, so the game's own takes over
                ___capi.Logger.Error("[research] Could not lay out the inventory page: {0}", e);
                client.InventoryFailed = true;
                return true;
            }
        }
    }
}
