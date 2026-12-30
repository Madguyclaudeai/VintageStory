using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Research;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace ResearchTests
{
    /// <summary>The character across from the bags, with the game's own character window.</summary>
    public partial class WikiTestSystem
    {
        /// <summary>Stands in for the game's inventory window, which can't be made without a game.</summary>
        class Bags : GuiDialog
        {
            readonly System.Func<GuiDialog, GuiComposer> compose;
            public Bags(ICoreClientAPI capi, System.Func<GuiDialog, GuiComposer> compose, string key = "inventorydialog") : base(capi) => (this.compose, this.key) = (compose, key);
            readonly string key;
            public override string ToggleKeyCombinationCode => key;
            public override double DrawOrder => 0.2;
            public void ComposeGui(bool first) => Composers["maininventory"] = compose(this);
            public override void OnGuiOpened() => ComposeGui(false);
        }

        /// <summary>As large as the game's own one, with its title.</summary>
        GuiComposer OwnBags(GuiDialog dialog) => capi.Gui.CreateCompo("inventory-backpack", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.RightBottom).WithFixedAlignmentOffset(-10, -10))
            .AddShadedDialogBG(ElementBounds.Fixed(0, 0, 340, 420)).AddDialogTitleBar("Inventory and Crafting", () => dialog.TryClose()).Compose();

        readonly List<GuiDialog> loadedGuis = new(), openedGuis = new();

        /// <summary>As the game's window manager does it.</summary>
        void Opened(GuiDialog dialog)
        {
            openedGuis.Remove(dialog);
            int at = openedGuis.FindIndex(one => dialog.DrawOrder >= one.DrawOrder);
            openedGuis.Insert(at < 0 ? openedGuis.Count : at, dialog);
        }

        void CharacterWindow(string folder, ResearchClient client, JournalDialog journal, IInventory bags, IInventory crafting)
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            Assembly lib = sapi.World.GetType().Assembly;
            Type Kind(string name) => AccessTools.GetTypesFromAssembly(lib).First(type => type.Name == name);
            IPlayer player = capi.World.Player;
            object manager = RuntimeHelpers.GetUninitializedObject(Kind("ClientPlayerInventoryManager"));
            AccessTools.Field(manager.GetType(), "player").SetValue(manager, player);
            var worn = (InventoryBase)Activator.CreateInstance(Kind("InventoryCharacter"), "character", player.PlayerUID, capi);
            var inventories = new Vintagestory.API.Datastructures.OrderedDictionary<string, InventoryBase> { ["character-" + player.PlayerUID] = worn, ["mouse-" + player.PlayerUID] = new DummyInventory(capi, 1) };
            AccessTools.Field(manager.GetType(), "Inventories").SetValue(manager, inventories);
            AccessTools.Field(player.GetType(), "inventoryMgr").SetValue(player, manager);
            EntityPlayer entity = player.Entity;
            AccessTools.Property(typeof(Vintagestory.API.Common.Entities.Entity), "Properties").SetValue(entity, sapi.World.GetEntityType(new AssetLocation("player")).Clone());
            entity.Code = new AssetLocation("player");
            entity.WatchedAttributes.SetString("characterClass", "hunter");
            var hunger = new TreeAttribute();
            foreach (string food in new[] { "fruitLevel", "vegetableLevel", "grainLevel", "proteinLevel", "dairyLevel" }) hunger.SetFloat(food, 900);
            hunger.SetFloat("currentsaturation", 1100);
            hunger.SetFloat("maxsaturation", 1500);
            entity.WatchedAttributes["hunger"] = hunger;
            var health = new TreeAttribute();
            health.SetFloat("currenthealth", 13.5f);
            health.SetFloat("maxhealth", 15);
            entity.WatchedAttributes["health"] = health;
            var warmth = new TreeAttribute();
            warmth.SetFloat("bodytemp", 36.6f);
            entity.WatchedAttributes["bodyTemp"] = warmth;
            entity.WatchedAttributes.SetFloat("wetness", 0.8f);
            foreach (string stat in new[] { "walkspeed", "healingeffectivness", "hungerrate", "rangedWeaponsAcc", "rangedWeaponsSpeed" }) entity.Stats.Register(stat);

            var before = AccessTools.Field(typeof(ResearchClient), "journal").GetValue(client);
            AccessTools.Field(typeof(ResearchClient), "journal").SetValue(client, journal);
            AccessTools.Property(typeof(ResearchClient), "Current").SetValue(null, client);
            try
            {
                var character = (GuiDialogCharacterBase)Activator.CreateInstance(Kind("GuiDialogCharacter"), capi);
                var window = new Bags(capi, dialog => !client.InventoryInJournal ? OwnBags(dialog) : (GuiComposer)AccessTools.Method(typeof(ResearchClient), "ComposeInventory").Invoke(client, new object[] { dialog, bags, crafting }));
                loadedGuis.Clear();
                openedGuis.Clear();
                loadedGuis.AddRange(new GuiDialog[] { window, character, journal });
                journal.OnOpened += () => { AccessTools.Method(typeof(ResearchClient), "CloseOthers").Invoke(client, new object[] { journal }); AccessTools.Method(typeof(ResearchClient), "CoverCharacter").Invoke(client, null); };
                journal.OnClosed += () => AccessTools.Method(typeof(ResearchClient), "UncoverCharacter").Invoke(client, null);

                var extra = new CharacterExtraDialogs();
                AccessTools.Field(typeof(CharacterExtraDialogs), "capi").SetValue(extra, capi);
                AccessTools.Field(typeof(CharacterExtraDialogs), "dlg").SetValue(extra, character);
                extra.OnEnvText += text => text.Append("\nA line of another mod");
                character.ComposeExtraGuis += () => { extra.ComposeEnvGui(); extra.ComposeStatsGui(); };
                character.Tabs.Add(new GuiTab { Name = "Traits", DataInt = 1 });
                character.RenderTabHandlers.Add(gui => gui.AddRichtext("A tab of another mod, with <strong>words</strong> of its own", CairoFont.WhiteDetailText(), ElementBounds.Fixed(0, 25, 385, 200)));
                void Render() { foreach (GuiDialog dialog in Enumerable.Reverse(openedGuis).ToList()) foreach (GuiComposer gui in dialog.Composers.Values.ToList()) gui.Render(0.1f); }
                string State() => "bags " + (window.IsOpened() ? "open" : "closed") + ", character " + (character.IsOpened() ? "open" : "closed") + ", journal " + (journal.IsOpened() ? "open" : "closed") + ", in the book: " + client.CharacterInJournal;

                character.TryOpen();
                client.OrderForTest();
                screen.Paint(System.IO.Path.Combine(folder, "book-character.png"), Render);
                Check("the character opens the bags along with it", character.IsOpened() && window.IsOpened() && character.Composers["playercharacter"].Bounds.absX > window.Composers["maininventory"].Bounds.absX + 500, State());
                Check("it lies on top of the bags", openedGuis.IndexOf(character) < openedGuis.IndexOf(window) && loadedGuis.IndexOf(character) < loadedGuis.IndexOf(window));
                ElementBounds book = window.Composers["maininventory"].Bounds;
                var outside = character.Composers.Where(entry => entry.Value.Bounds.absX < book.absX || entry.Value.Bounds.absX + entry.Value.Bounds.OuterWidth > book.absX + book.OuterWidth + 1 || entry.Value.Bounds.absY + entry.Value.Bounds.OuterHeight > book.absY + book.OuterHeight).Select(entry => entry.Key).ToList();
                Check("slots, numbers and surroundings are on the page", character.Composers.Count() == 3 && outside.Count == 0 && character.Composers["playercharacter"].GetSlotGrid("leftSlots") != null, string.Join(", ", outside));
                entity.Stats.Set("walkspeed", "test", 0.5f);
                AccessTools.Method(typeof(CharacterExtraDialogs), "UpdateStats").Invoke(extra, null);
                Check("the numbers go on changing", character.Composers["playerstats"].GetDynamicText("walkspeed").GetText() == "150%", character.Composers["playerstats"].GetDynamicText("walkspeed").GetText());
                character.Composers["playercharacter"].GetHorizontalTabs("tabs").SetValue(1);
                screen.Paint(System.IO.Path.Combine(folder, "book-character-tab.png"), Render);
                Check("tabs of other mods work", character.IsOpened() && character.Composers["playercharacter"].GetSlotGrid("leftSlots") == null);

                // Away and back
                journal.TryOpen();
                string under = State();
                journal.TryClose();
                Check("a page that is looked up covers it, and it is there again afterwards", under.StartsWith("bags open, character closed, journal open") && State().StartsWith("bags open, character open, journal closed"), under + "; then " + State());
                character.TryClose();
                Check("closing it closes the bags that came with it", !window.IsOpened() && !character.IsOpened(), State());
                window.TryOpen();
                character.TryOpen();
                character.TryClose();
                Check("bags that were open stay", window.IsOpened() && window.Composers["maininventory"].GetElement(InventoryPage.ListKey) != null, State());
                character.TryOpen();
                window.TryClose();
                Check("closing the bags closes both", !window.IsOpened() && !character.IsOpened(), State());
                character.TryOpen();
                AccessTools.Method(typeof(ResearchClient), "TurnTo").Invoke(client, new object[] { InventoryPage.Category });
                Check("the tab for the inventory turns the page", window.IsOpened() && !character.IsOpened() && window.Composers["maininventory"].GetElement(InventoryPage.ListKey) != null, State());
                window.TryClose();

                MapWindow(folder, client, journal, window, character, Render);

                foreach (var (name, width, height, scale, fits) in new[] { ("1280", 1280, 720, 1f, true), ("large", 1920, 1080, 1.5f, true), ("huge", 1920, 1080, 2f, false) })
                {
                    (screen.Width, screen.Height, RuntimeEnv.GUIScale) = (width, height, scale);
                    screenBounds = new WindowArea(width, height);
                    character.TryOpen();
                    client.OrderForTest();
                    screen.Paint(System.IO.Path.Combine(folder, "book-character-" + name + ".png"), Render);
                    Check(fits ? "the character fits the screen: " + name : "without room for it the game's own window opens: " + name, character.IsOpened() && window.IsOpened() == fits && client.CharacterInJournal == fits, State());
                    character.TryClose();
                }
            }
            finally
            {
                (screen.Width, screen.Height, RuntimeEnv.GUIScale) = (1920, 1080, 1);
                screenBounds = new WindowArea(1920, 1080);
                loadedGuis.Clear();
                openedGuis.Clear();
                AccessTools.Field(typeof(ResearchClient), "journal").SetValue(client, before);
                AccessTools.Property(typeof(ResearchClient), "Current").SetValue(null, null);
                AccessTools.Field(typeof(ResearchClient), "inventoryPage").SetValue(client, null);
                AccessTools.Field(player.GetType(), "inventoryMgr").SetValue(player, null);
            }
        }
    }

    static class CharacterTestHelp
    {
        public static void OrderForTest(this ResearchClient client) => AccessTools.Method(typeof(ResearchClient), "OrderCharacter").Invoke(client, null);
    }
}
