using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using Research;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace ResearchTests
{
    /// <summary>The game's own world map in the book, and tabs of other mods.</summary>
    public partial class WikiTestSystem
    {
        /// <summary>The player's settings, which a server doesn't have.</summary>
        class Switches : ISettingsClass<bool>
        {
            readonly Dictionary<string, bool> values = new();
            public bool this[string key] { get => values.GetValueOrDefault(key); set => values[key] = value; }
            public bool Get(string key, bool otherwise = false) => values.GetValueOrDefault(key, otherwise);
            public void Set(string key, bool value, bool tell) => values[key] = value;
            public bool Exists(string key) => values.ContainsKey(key);
            public void AddWatcher(string key, OnSettingsChanged<bool> changed) { }
            public bool RemoveWatcher(string key, OnSettingsChanged<bool> changed) => true;
        }
        readonly Switches switches = new();

        /// <summary>A layer as other mods make them. It draws a mark at a place in the world, and puts a window beside the map as the game does for ores.</summary>
        class MarkLayer : MapLayer
        {
            readonly Screen screen;
            readonly string group;
            public Vec3d At;
            public Vec2f Seen = new();
            public int Clicks;
            public MarkLayer(ICoreAPI api, IWorldMapManager sink, Screen screen, string group, Vec3d at) : base(api, sink) => (this.screen, this.group, At) = (screen, group, at);
            public override string Title => group;
            public override string LayerGroupCode => group;
            public override EnumMapAppSide DataSide => EnumMapAppSide.Client;
            public override void Render(GuiElementMap map, float dt)
            {
                if (!Active) return;
                map.TranslateWorldPosToViewPos(At, ref Seen);
                screen.Item(map.Bounds.renderX + Seen.X, map.Bounds.renderY + Seen.Y, 40, group, false);
            }
            public override void OnMouseMoveClient(MouseEvent args, GuiElementMap map, StringBuilder text) { if (Active) text.AppendLine("over " + group); }
            public override void OnMouseUpClient(MouseEvent args, GuiElementMap map) => Clicks++;
            public override void ComposeDialogExtras(GuiDialogWorldMap dialog, GuiComposer gui)
            {
                if (group != "prospecting") return;
                string key = "worldmap-layer-" + group;
                ElementBounds window = ElementStdBounds.AutosizedMainDialog.WithFixedPosition((gui.Bounds.renderX + gui.Bounds.OuterWidth) / RuntimeEnv.GUIScale + 10, gui.Bounds.renderY / RuntimeEnv.GUIScale).WithAlignment(EnumDialogArea.None);
                ElementBounds back = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
                back.BothSizing = ElementSizing.FitToChildren;
                dialog.Composers[key] = api is ICoreClientAPI capi ? capi.Gui.CreateCompo(key, window).AddShadedDialogBG(back, false).AddDialogTitleBar("Ores", () => { }).BeginChildElements(back).AddStaticText("everything", CairoFont.WhiteSmallText(), ElementBounds.Fixed(0, 30, 160, 35)).EndChildElements().Compose() : null;
                dialog.Composers[key].Enabled = false;
            }
        }

        void MapWindow(string folder, ResearchClient client, JournalDialog journal, GuiDialog bags, GuiDialog character, Action render)
        {
            var maps = capi.ModLoader.GetModSystem<WorldMapManager>();
            var fields = new[] { "capi", "clientChannel", "worldMapDlg", "MapLayers" }.Select(name => AccessTools.Field(typeof(WorldMapManager), name)).ToList();
            var before = fields.Select(field => field.GetValue(maps)).ToList();
            EntityPos here = capi.World.Player.Entity.Pos;
            var layers = new[] { "terrain", "players", "waypoints", "prospecting", "routes of a mod" }.Select((name, i) => (MapLayer)new MarkLayer(capi, maps, screen, name, new Vec3d(here.X - 200 + 90 * i, 100, here.Z + 60 - 40 * i))).ToList();
            var modDialog = new ModTabDialog(capi);
            var modField = AccessTools.Field(typeof(ResearchClient), "modDialog");
            object modBefore = modField.GetValue(client);
            bool minimap = capi.Settings.Bool["showMinimapHud"];
            string cache = "journaltabs";
            GuiDialogWorldMap map = null;
            try
            {
                fields[0].SetValue(maps, capi);
                fields[1].SetValue(maps, StandIn.Make(typeof(IClientNetworkChannel), null, new()));
                fields[2].SetValue(maps, null);
                fields[3].SetValue(maps, layers);
                capi.Settings.Bool["showMinimapHud"] = true;
                modField.SetValue(client, modDialog);
                modDialog.Tabs = (System.Func<GuiTab[]>)AccessTools.Method(typeof(ResearchClient), "InventoryTabs").CreateDelegate(typeof(System.Func<GuiTab[]>), client);
                modDialog.OnOpened += () => AccessTools.Method(typeof(ResearchClient), "CoverCharacter").Invoke(client, null);
                modDialog.OnClosed += () => AccessTools.Method(typeof(ResearchClient), "UncoverCharacter").Invoke(client, null);
                loadedGuis.Add(modDialog);
                bool Covered() => !bags.Composers["maininventory"].Enabled;

                // As when the world was joined with the small map on
                maps.ToggleMap(EnumDialogType.HUD);
                map = maps.worldMapDlg;
                loadedGuis.Add(map);
                screen.Paint(System.IO.Path.Combine(folder, "book-map-corner.png"), render);
                Check("the small map stays in the corner", map.IsOpened() && map.DialogType == EnumDialogType.HUD && map.SingleComposer.Bounds.OuterWidth < 300 && client.MapInJournal, map.SingleComposer.Bounds.OuterWidth);

                maps.ToggleMap(EnumDialogType.Dialog);
                var shown = map.SingleComposer.GetElement("mapElem") as GuiElementMap;
                screen.Paint(System.IO.Path.Combine(folder, "book-map.png"), render);
                Check("the map is in the book, as large as in the game", map.SingleComposer.DialogName == "research-mappage" && Math.Abs(shown.Bounds.InnerWidth - 1200) < 2 && Math.Abs(shown.Bounds.InnerHeight - 800) < 2, map.SingleComposer.DialogName + ", " + shown.Bounds.InnerWidth + " by " + shown.Bounds.InnerHeight);
                GuiComposer ores = map.Composers["worldmap-layer-prospecting"];
                Check("what a layer adds is beside it, on the screen", ores.Enabled && ores.Bounds.absX > map.SingleComposer.Bounds.absX + map.SingleComposer.Bounds.OuterWidth && ores.Bounds.absX + ores.Bounds.OuterWidth <= screen.Width, ores.Bounds.absX + ", " + ores.Bounds.OuterWidth);

                // The place under the mouse is the place that the layers draw there
                var mark = (MarkLayer)layers[2];
                int x = (int)(shown.Bounds.absX + mark.Seen.X), y = (int)(shown.Bounds.absY + mark.Seen.Y);
                var place = new object[] { (double)x, (double)y, new Vec3d() };
                AccessTools.Method(typeof(GuiDialogWorldMap), "loadWorldPos").Invoke(map, place);
                Check("the mouse is where the map says", ((Vec3d)place[2]).HorizontalSquareDistanceTo(mark.At) < 4, place[2] + " for " + mark.At);
                map.OnMouseMove(new MouseEvent(x, y));
                Check("layers tell what is under the mouse", map.SingleComposer.GetHoverText("hoverText") != null);

                float zoom = shown.ZoomLevel;
                shown.ZoomAdd(0.5f, 0.5f, 0.5f);
                double from = shown.CurrentBlockViewBounds.X1;
                shown.OnMouseDownOnElement(capi, new MouseEvent(x, y, EnumMouseButton.Left, 0));
                shown.OnMouseMove(capi, new MouseEvent(x + 60, y));
                shown.OnMouseUp(capi, new MouseEvent(x + 60, y, EnumMouseButton.Left, 0));
                Check("it zooms and moves", shown.ZoomLevel > zoom && Math.Abs(from - 60 / shown.ZoomLevel - shown.CurrentBlockViewBounds.X1) < 0.1, shown.ZoomLevel);

                int clicks = mark.Clicks;
                map.OnMouseUp(new MouseEvent((int)(map.SingleComposer.Bounds.absX + 10), y, EnumMouseButton.Right, 0));
                Check("a right click on the cover adds nothing", mark.Clicks == clicks && AccessTools.Field(typeof(GuiDialogWorldMap), "addWpDlg").GetValue(map) == null);

                var button = map.SingleComposer.GetToggleButton("maplayer-prospecting");
                button.OnMouseDownOnElement(capi, new MouseEvent((int)button.Bounds.absX + 3, (int)button.Bounds.absY + 3, EnumMouseButton.Left, 0));
                Check("a switch turns its layer off, and what belongs to it", !layers[3].Active && !ores.Enabled && layers[2].Active);
                screen.Paint(System.IO.Path.Combine(folder, "book-map-off.png"), render);

                maps.ToggleMap(EnumDialogType.Dialog);
                Check("the key closes it, and the small map is back", map.IsOpened() && map.DialogType == EnumDialogType.HUD && map.SingleComposer.Bounds.OuterWidth < 300);
                maps.ToggleMap(EnumDialogType.Dialog);
                Check("a layer that was off stays off", !map.SingleComposer.GetToggleButton("maplayer-prospecting").On && map.SingleComposer.GetToggleButton("maplayer-waypoints").On);
                layers[3].Active = true;

                // With the other tabs
                client.TurnTo(InventoryPage.Category);
                Check("from the map to the bags", bags.IsOpened() && !Covered() && map.DialogType == EnumDialogType.HUD);
                maps.ToggleMap(EnumDialogType.Dialog);
                bool under = bags.IsOpened() && Covered();
                maps.ToggleMap(EnumDialogType.Dialog);
                Check("the map's key covers the bags, and they are there again afterwards", under && bags.IsOpened() && !Covered());
                character.TryOpen();
                maps.ToggleMap(EnumDialogType.Dialog);
                under = !character.IsOpened() && Covered();
                maps.ToggleMap(EnumDialogType.Dialog);
                Check("the same with the character", under && character.IsOpened() && bags.IsOpened() && !Covered());
                client.TurnTo(MapPage.Category);
                Check("a click on the tab turns the page", !character.IsOpened() && !bags.IsOpened() && map.DialogType == EnumDialogType.Dialog);
                character.TryOpen();
                Check("the character's key turns to the character", character.IsOpened() && bags.IsOpened() && !Covered() && map.DialogType == EnumDialogType.HUD);
                character.TryClose();
                client.TurnTo(MapPage.Category);
                journal.TryOpen();
                Check("the journal takes its place", journal.IsOpened() && map.DialogType == EnumDialogType.HUD);
                client.TurnTo(MapPage.Category);
                Check("and the other way around", !journal.IsOpened() && map.DialogType == EnumDialogType.Dialog);
                capi.Settings.Bool["showMinimapHud"] = false;
                maps.ToggleMap(EnumDialogType.Dialog);
                Check("without the small map it is just closed", !map.IsOpened());
                client.TurnTo(MapPage.Category);
                Check("and opens again", map.IsOpened() && map.SingleComposer.DialogName == "research-mappage");
                map.TryClose();

                foreach (var (name, width, height, scale) in new[] { ("1280", 1280, 720, 1f), ("large", 1920, 1080, 1.5f), ("huge", 1920, 1080, 2f) })
                {
                    (screen.Width, screen.Height, RuntimeEnv.GUIScale) = (width, height, scale);
                    screenBounds = new WindowArea(width, height);
                    client.TurnTo(MapPage.Category);
                    screen.Paint(System.IO.Path.Combine(folder, "book-map-" + name + ".png"), render);
                    ElementBounds at = map.SingleComposer.Bounds;
                    Check("the map fits the screen: " + name, at.absX - 200 * scale >= 0 && at.absX + at.OuterWidth <= width && at.absY + at.OuterHeight <= height, at.absX + " to " + (at.absX + at.OuterWidth) + ", down to " + (at.absY + at.OuterHeight));
                    GuiComposer extra = map.Composers["worldmap-layer-prospecting"];
                    var click = new MouseEvent((int)extra.Bounds.absX + 20, (int)extra.Bounds.absY + 60, EnumMouseButton.Left, 0);
                    map.OnMouseDown(click);
                    Check("what a layer adds lies on top of it: " + name, map.Composers.Last().Value == extra && extra.Bounds.absX + extra.Bounds.OuterWidth <= width && click.Handled && !((GuiElementMap)map.SingleComposer.GetElement("mapElem")).IsDragingMap, extra.Bounds.absX + ", " + extra.Bounds.absY);
                    map.TryClose();
                }
                (screen.Width, screen.Height, RuntimeEnv.GUIScale) = (1920, 1080, 1);
                screenBounds = new WindowArea(1920, 1080);

                // The game's journal of tales
                var tales = capi.Assets.GetMany<JournalAsset>(sapi.Logger, "config/lore/").Values.Where(tale => tale.Title != null && tale.Pieces != null).Take(25).Select((tale, i) => new JournalEntry { EntryId = i, LoreCode = tale.Code, Title = tale.Title, Chapters = tale.Pieces.Select(piece => new JournalChapter { Text = piece }).ToList() }).ToList();
                AccessTools.Field(typeof(ModJournal), "ownJournal").SetValue(capi.ModLoader.GetModSystem<ModJournal>(), new Journal());
                var lore = new LoreTab(capi);
                AccessTools.Method(typeof(ResearchClient), "ReadModTabs").Invoke(client, null);
                client.TurnTo("side-lore");
                Check("without tales the lore says so", modDialog.IsOpened() && modDialog.SingleComposer.GetRichtext("lorenone") != null);
                AccessTools.Field(typeof(ModJournal), "ownJournal").SetValue(capi.ModLoader.GetModSystem<ModJournal>(), new Journal { Entries = tales });
                lore.Pick(tales[2]);
                ((Action)((Dictionary<string, Dictionary<string, object>>)capi.ObjectCache[cache])["lore"]["redraw"])();
                screen.Paint(System.IO.Path.Combine(folder, "book-lore.png"), render);
                Check("the lore has its tales and the one that was picked", modDialog.SingleComposer.GetContainer("lorelist").Elements.Count == tales.Count && modDialog.SingleComposer.GetRichtext("loretext").Bounds.fixedHeight > 100, tales.Count);
                modDialog.TryClose();

                // Out of the book and back
                void PopOut(string category) => AccessTools.Method(typeof(ResearchClient), "PopOut").Invoke(client, new object[] { category });
                void PutBack(string category) => AccessTools.Method(typeof(ResearchClient), "PutBack").Invoke(client, new object[] { category });
                (bool Out, Action Click)? Button(GuiComposer gui) => ((bool, Action)?)AccessTools.Method(typeof(ResearchClient), "WindowAction").Invoke(client, new object[] { gui });
                string sides = string.Join(",", client.Sides.Select(side => side.Code));
                bags.TryOpen();
                Check("a page in the book can be taken out", Button(bags.Composers["maininventory"])?.Out == true);
                PopOut(InventoryPage.Category);
                Check("the inventory pops out", bags.IsOpened() && bags.Composers["maininventory"].DialogName == "inventory-backpack" && Button(bags.Composers["maininventory"])?.Out == false && !client.InventoryInJournal);
                maps.ToggleMap(EnumDialogType.Dialog);
                Check("the map in the book leaves it alone", bags.IsOpened() && map.SingleComposer.DialogName == "research-mappage" && bags.Composers["maininventory"].Enabled);
                PopOut(MapPage.Category);
                Check("the map pops out next to it", bags.IsOpened() && map.IsOpened() && map.DialogType == EnumDialogType.Dialog && map.SingleComposer.DialogName == "worldmapDialog" && map.DrawOrder == 0.2 && Button(map.SingleComposer)?.Out == false, map.SingleComposer.DialogName);
                character.TryOpen();
                journal.TryOpen();
                openedGuis.Remove(journal);
                openedGuis.Add(journal);
                screen.Paint(System.IO.Path.Combine(folder, "book-popped.png"), render);
                Check("several windows are open at once, with the book", bags.IsOpened() && map.DialogType == EnumDialogType.Dialog && character.IsOpened() && journal.IsOpened() && Button(character.Composers["playercharacter"])?.Out == false);
                Check("what was taken out keeps its tab", string.Join(",", client.Sides.Select(side => side.Code)) == sides, string.Join(",", client.Sides.Select(side => side.Code)));
                map.TryClose();
                client.TurnTo(MapPage.Category);
                Check("the tab opens its own window, and the book stays as it is", map.IsOpened() && map.SingleComposer.DialogName == "worldmapDialog" && journal.IsOpened());
                map.TryClose();
                maps.ToggleMap(EnumDialogType.Dialog);
                Check("the key remembers it", map.SingleComposer.DialogName == "worldmapDialog");
                PutBack(MapPage.Category);
                Check("the map goes back into the book", map.IsOpened() && map.SingleComposer.DialogName == "research-mappage" && client.MapInJournal && !journal.IsOpened() && bags.IsOpened());
                PutBack(CharacterPage.Category);
                Check("the character goes back, and the bags with it", client.InventoryInJournal && client.CharacterInJournal && character.IsOpened() && client.CharacterInBook != null && bags.Composers["maininventory"].DialogName == InventoryPage.Name && !map.IsOpened());
                PopOut(CharacterPage.Category);
                Check("the character alone pops out, and the bags stay in the book", character.IsOpened() && client.CharacterInBook == null && bags.IsOpened() && bags.Composers["maininventory"].GetElement(InventoryPage.ListKey) != null);
                screen.Paint(System.IO.Path.Combine(folder, "book-popped-character.png"), render);
                PutBack(CharacterPage.Category);
                character.TryClose();
                bags.TryClose();
                client.TurnTo("side-lore");
                Check("a tab without another window can't pop out", Button(modDialog.SingleComposer) == null);
                modDialog.TryClose();

                // A mod's window with a key: the key goes to the book, to the window once that was popped out, and back again
                var own = new Bags(capi, OwnBags, "amodkey");
                loadedGuis.Add(own);
                var hotkey = new HotKey { Code = "amodkey", Name = "A mod", CurrentMapping = new KeyCombination { KeyCode = (int)GlKeys.L }, Handler = _ => own.IsOpened() ? own.TryClose() : own.TryOpen() };
                capi.Input.HotKeys["amodkey"] = hotkey;
                ((Dictionary<string, Dictionary<string, object>>)capi.ObjectCache[cache])["keyed"] = new() { ["name"] = "Keyed", ["hotkey"] = "amodkey", ["compose"] = (Action<GuiComposer, ElementBounds, ElementBounds>)((gui, left, _) => gui.AddStaticText("Words", CairoFont.WhiteSmallText(), left)) };
                AccessTools.Method(typeof(ResearchClient), "ReadModTabs").Invoke(client, null);
                AccessTools.Method(typeof(ResearchClient), "ReadModTabs").Invoke(client, null);
                hotkey.Handler(null);
                bool first = modDialog.IsOpened() && modDialog.Tab.Code == "keyed" && !own.IsOpened() && Button(modDialog.SingleComposer)?.Out == true;
                PopOut("side-keyed");
                bool second = !modDialog.IsOpened() && own.IsOpened() && Button(own.Composers["maininventory"])?.Out == false;
                hotkey.Handler(null);
                hotkey.Handler(null);
                Check("a mod's key opens the book, then its own window", first && second && own.IsOpened() && !modDialog.IsOpened(), first + ", " + second);
                PutBack("side-keyed");
                bool back = modDialog.IsOpened() && !own.IsOpened();
                hotkey.Handler(null);
                Check("and the book again after it was put back", back && !modDialog.IsOpened() && !own.IsOpened());
                capi.Input.HotKeys.Remove("amodkey");
                TabsOfOurMods(folder, client, modDialog, bags, render, PopOut, PutBack, Button);
                capi.ObjectCache.Remove(cache);

                // A tab of another mod, which only uses what the game has
                int composed = 0, closed = 0;
                bool visible = true;
                var tab = new Dictionary<string, object>
                {
                    ["name"] = "Skills of a mod",
                    ["compose"] = (Action<GuiComposer, ElementBounds, ElementBounds>)((gui, left, right) => gui
                        .AddStaticText("Mining", CairoFont.WhiteMediumText(), left.FlatCopy().WithFixedHeight(40))
                        .AddRichtext("Level 4. <strong>Next:</strong> dig 40 more blocks of stone.", CairoFont.WhiteSmallText(), left.FlatCopy().WithFixedOffset(0, 45), "words")
                        .AddDynamicText("12 of 40", CairoFont.WhiteSmallText(), right.FlatCopy(), "count")
                        .AddSmallButton("Learn", () => true, ElementBounds.Fixed((int)right.fixedX, (int)right.fixedY + 40).WithFixedPadding(10, 3))),
                    ["composed"] = (Action<GuiComposer>)(gui => { composed++; gui.GetDynamicText("count").SetNewText("13 of 40"); }),
                    ["closed"] = (Action)(() => closed++),
                    ["visible"] = (System.Func<bool>)(() => visible)
                };
                ObjectCacheUtil.GetOrCreate(capi, cache, () => new Dictionary<string, Dictionary<string, object>>())["amod"] = tab;
                ObjectCacheUtil.GetOrCreate(capi, cache, () => new Dictionary<string, Dictionary<string, object>>())["broken"] = new() { ["name"] = "Broken", ["compose"] = (Action<GuiComposer, ElementBounds, ElementBounds>)((_, _, _) => throw new InvalidOperationException("on purpose")) };
                AccessTools.Method(typeof(ResearchClient), "ReadModTabs").Invoke(client, null);
                Check("tabs of mods come after the game's", string.Join(",", client.Sides.Select(side => side.Code)) == "research-inventory,research-character,research-map,side-amod,side-broken", string.Join(",", client.Sides.Select(side => side.Code)));
                bags.TryOpen();
                client.TurnTo("side-amod");
                screen.Paint(System.IO.Path.Combine(folder, "book-modtab.png"), render);
                Check("the tab of a mod opens", modDialog.IsOpened() && !bags.IsOpened() && composed == 1 && modDialog.SingleComposer.GetDynamicText("count").GetText() == "13 of 40");
                ((Action)tab["redraw"])();
                Check("a mod can lay it out anew", composed == 2 && modDialog.IsOpened());
                maps.ToggleMap(EnumDialogType.Dialog);
                Check("the map takes its place", !modDialog.IsOpened() && closed == 1 && map.DialogType == EnumDialogType.Dialog);
                ((Action)tab["open"])();
                Check("a mod can open its tab", modDialog.IsOpened() && !map.IsOpened());
                ((Action)tab["close"])();
                Check("and close it", !modDialog.IsOpened() && closed == 2);
                visible = false;
                client.TurnTo("side-broken");
                Check("a tab can be hidden, and one that fails goes away", !modDialog.IsOpened() && client.Sides.Count == 3, string.Join(",", client.Sides.Select(side => side.Code)));
            }
            finally
            {
                (screen.Width, screen.Height, RuntimeEnv.GUIScale) = (1920, 1080, 1);
                screenBounds = new WindowArea(1920, 1080);
                if (map?.IsOpened() == true) map.TryClose();
                map?.Dispose();
                capi.Settings.Bool["showMinimapHud"] = minimap;
                capi.ObjectCache.Remove(cache);
                AccessTools.Method(typeof(ResearchClient), "ReadModTabs").Invoke(client, null);
                modField.SetValue(client, modBefore);
                for (int i = 0; i < fields.Count; i++) fields[i].SetValue(maps, before[i]);
            }
        }

        /// <summary>The real tabs of Skills, Tech Web and Food and Cooking, if those mods are there, made the way each of them does it on a client.</summary>
        void TabsOfOurMods(string folder, ResearchClient client, ModTabDialog book, GuiDialog bags, Action render, Action<string> popOut, Action<string> putBack, System.Func<GuiComposer, (bool Out, Action Click)?> button)
        {
            object Mod(string type) => AccessTools.TypeByName(type) is Type kind ? sapi.ModLoader.Systems.FirstOrDefault(kind.IsInstanceOfType) : null;
            object Make(string type, params object[] given) => Activator.CreateInstance(AccessTools.TypeByName(type), given);
            var codes = new List<string>();
            if (Mod("TechWeb.TechWebSystem") is object web)
            {
                Make("TechWeb.WebClient", capi, web);
                codes.Add("techweb");
            }
            if (Mod("Skills.SkillsSystem") is object skills)
            {
                object mine = Make("Skills.SkillsClient", capi, skills, StandIn.Make(typeof(IClientNetworkChannel), null, new()), Make("Skills.SkillsClientConfig"));
                AccessTools.Field(mine.GetType(), "dialog").SetValue(mine, Make("Skills.SkillsDialog", capi, mine, AccessTools.Field(mine.GetType(), "view").GetValue(mine)));
                codes.Add("skills");
            }
            if (Mod("FoodAndCooking.FoodSystem") is object food)
            {
                var window = (GuiDialog)Make("FoodAndCooking.GuiDialogFood", capi, food);
                loadedGuis.Add(window);
                capi.Input.RegisterHotKey("foodandcooking-perks", "Food", GlKeys.P);
                capi.Input.SetHotKeyHandler("foodandcooking-perks", _ => window.IsOpened() ? window.TryClose() : window.TryOpen());
                AccessTools.Method(AccessTools.TypeByName("FoodAndCooking.FoodJournalTab"), "Offer").Invoke(Make("FoodAndCooking.FoodJournalTab", capi, food), new object[] { "foodandcooking-perks" });
                codes.Add("foodandcooking");
            }
            sapi.Logger.Notification("[wikitest] tabs of our mods: {0}", string.Join(", ", codes));
            if (codes.Count == 0) return;
            AccessTools.Method(typeof(ResearchClient), "ReadModTabs").Invoke(client, null);
            Check("our mods have their tabs", codes.All(code => client.Sides.Any(side => side.Code == "side-" + code)), string.Join(", ", client.Sides.Select(side => side.Name)));
            var tabs = (List<ModTab>)AccessTools.Field(typeof(ResearchClient), "modTabs").GetValue(client);
            foreach (string code in codes)
            {
                ModTab tab = tabs.Find(one => one.Code == code);
                foreach (var (width, height, scale) in new[] { (1920, 1080, 1f), (1280, 720, 1f), (1024, 768, 1f) })
                {
                    (screen.Width, screen.Height, RuntimeEnv.GUIScale) = (width, height, scale);
                    screenBounds = new WindowArea(width, height);
                    capi.Input.HotKeys[tab.Hotkey].Handler(null);
                    ElementBounds at = book.SingleComposer.Bounds;
                    Check("its key opens the tab " + code + " at " + width, book.IsOpened() && book.Tab == tab && at.absX > 0 && at.absX + at.OuterWidth <= width, (int)at.absX + " to " + (int)(at.absX + at.OuterWidth));
                    screen.Paint(PathOf(folder, "book-tab-" + code + "-" + width + ".png"), render);
                    capi.Input.HotKeys[tab.Hotkey].Handler(null);
                    Check("and closes it", !book.IsOpened());
                }
                (screen.Width, screen.Height, RuntimeEnv.GUIScale) = (1920, 1080, 1);
                screenBounds = new WindowArea(1920, 1080);
            }
            // All of them out of the book, at once
            foreach (string code in codes)
            {
                client.TurnTo("side-" + code);
                bool can = button(book.SingleComposer)?.Out == true;
                popOut("side-" + code);
                GuiDialog window = tabs.Find(one => one.Code == code).WindowIn(capi);
                Check("it pops out: " + code, can && !book.IsOpened() && window?.IsOpened() == true && button(window.Composers.Values.First())?.Out == false);
            }
            bags.TryOpen();
            screen.Paint(PathOf(folder, "book-tabs-popped.png"), render);
            Check("they are open at the same time, next to the book", codes.All(code => tabs.Find(one => one.Code == code).WindowIn(capi).IsOpened()) && bags.IsOpened());
            foreach (string code in codes)
            {
                putBack("side-" + code);
                Check("and goes back: " + code, book.IsOpened() && book.Tab.Code == code && !tabs.Find(one => one.Code == code).WindowIn(capi).IsOpened());
            }
            client.TurnTo("side-lore");
            Check("from one of them to another", book.IsOpened() && book.Tab.Code == "lore");
            book.TryClose();
        }

        static string PathOf(string folder, string file) => System.IO.Path.Combine(folder, file);
    }
}
