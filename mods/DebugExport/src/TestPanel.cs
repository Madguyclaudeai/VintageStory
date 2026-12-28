using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;

namespace DebugExport
{
    /// <summary>Saved per player in ModConfig/debugexport-panel.json.</summary>
    public class PanelConfig
    {
        /// <summary>Saved places per world (keyed by the world's save id), absolute coordinates.</summary>
        public Dictionary<string, List<PanelSpot>> Spots = new Dictionary<string, List<PanelSpot>>();

        /// <summary>The Buttons tab. Commands of mods that are not installed just answer "no such command".</summary>
        public List<PanelButton> Buttons = new List<PanelButton>
        {
            new PanelButton("Scar: heart", "/scar tp heart"),
            new PanelButton("Scar: edge", "/scar tp edge"),
            new PanelButton("Scar: near", "/scar near"),
            new PanelButton("Caves near", "/caves near"),
            new PanelButton("Planet tour", "/planet tour"),
            new PanelButton("Valley tour", "/valley tour"),
            new PanelButton("Test river", "/rivertest calm 32 5"),
            new PanelButton("Test rapids", "/rivertest rapids 32 5"),
        };
    }

    public class PanelSpot
    {
        public string Name;
        public double X, Y, Z;
    }

    public class PanelButton
    {
        public string Label;
        public string Command;
        public PanelButton() { }
        public PanelButton(string label, string command) { Label = label; Command = command; }
    }

    /// <summary>Owns the hotkey, the saved settings and the window.</summary>
    public class TestPanelClient
    {
        public const string HotkeyCode = "debugexport-panel";
        public const string ConfigFile = "debugexport-panel.json";

        private readonly ICoreClientAPI capi;
        private TestPanelDialog dialog;
        public PanelConfig Config;

        public TestPanelClient(ICoreClientAPI capi)
        {
            this.capi = capi;
            try { Config = capi.LoadModConfig<PanelConfig>(ConfigFile); } catch { }
            if (Config == null) { Config = new PanelConfig(); Save(); }

            // O is free (see the letter key table in "Bugs and fixes").
            capi.Input.RegisterHotKey(HotkeyCode, "Debug Export: testing panel", GlKeys.O, HotkeyType.GUIOrOtherControls);
            capi.Input.SetHotKeyHandler(HotkeyCode, _ => Toggle());
        }

        public void Save()
        {
            try { capi.StoreModConfig(Config, ConfigFile); } catch (Exception e) { capi.Logger.Warning("Debug Export panel: could not save settings: " + e.Message); }
        }

        private bool Toggle()
        {
            if (dialog == null) dialog = new TestPanelDialog(capi, this);
            if (dialog.IsOpened()) dialog.TryClose();
            else dialog.TryOpen();
            return true;
        }
    }

    /// <summary>
    /// The testing panel. Every button sends an ordinary chat command, so everything it does can also
    /// be typed, scripted through the command inbox, and is checked by the server's privileges.
    /// </summary>
    public class TestPanelDialog : GuiDialog
    {
        private const double Width = 560, TitleBar = 30, TabsHeight = 32, Row = 34, Gap = 8;
        private const int SpotsPerPage = 7, ButtonsPerPage = 15;

        private readonly TestPanelClient owner;
        private int tab;
        private int spotPage, buttonPage;
        private bool confirmClear;

        // Text typed into boxes survives the window being rebuilt.
        private string textX = "", textY = "", textZ = "", textSpot = "", textCommand = "", textLabel = "";

        public override string ToggleKeyCombinationCode => null;

        public TestPanelDialog(ICoreClientAPI capi, TestPanelClient owner) : base(capi)
        {
            this.owner = owner;
        }

        public override void OnGuiOpened()
        {
            confirmClear = false;
            Compose();
            base.OnGuiOpened();
        }

        private string WorldKey => capi.World.SavegameIdentifier ?? "default";

        private List<PanelSpot> Spots
        {
            get
            {
                if (!owner.Config.Spots.TryGetValue(WorldKey, out var list)) owner.Config.Spots[WorldKey] = list = new List<PanelSpot>();
                return list;
            }
        }

        // ---- building the window ----

        private void Compose()
        {
            double height = 545;
            ElementBounds background = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            background.BothSizing = ElementSizing.FitToChildren;
            ElementBounds content = ElementBounds.Fixed(0, TitleBar, Width, height);
            background.WithChildren(content);
            ElementBounds dialogBounds = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.RightMiddle).WithFixedAlignmentOffset(-GuiStyle.DialogToScreenPadding, 0);

            SingleComposer?.Dispose();
            GuiComposer c = capi.Gui.CreateCompo("debugexport-panel", dialogBounds)
                .AddShadedDialogBG(background)
                .AddDialogTitleBar("Testing panel", () => TryClose())
                .BeginChildElements(background);

            var tabs = new[]
            {
                new GuiTab { Name = "Travel", DataInt = 0 },
                new GuiTab { Name = "Player and world", DataInt = 1 },
                new GuiTab { Name = "Debug", DataInt = 2 },
                new GuiTab { Name = "Buttons", DataInt = 3 },
            };
            c.AddHorizontalTabs(tabs, ElementBounds.Fixed(0, TitleBar, Width, TabsHeight), OnTab, CairoFont.WhiteSmallText(), CairoFont.WhiteSmallText().WithColor(GuiStyle.ActiveButtonTextColor), "tabs");

            double y = TitleBar + TabsHeight + 12;
            switch (tab)
            {
                case 0: ComposeTravel(c, y); break;
                case 1: ComposePlayer(c, y); break;
                case 2: ComposeDebug(c, y); break;
                default: ComposeButtons(c, y); break;
            }

            SingleComposer = c.EndChildElements().Compose();
            SingleComposer.GetHorizontalTabs("tabs").SetValue(tab, false);
            SetText("x", textX); SetText("y", textY); SetText("z", textZ);
            SetText("spotname", textSpot); SetText("command", textCommand); SetText("label", textLabel);
        }

        private void SetText(string key, string value)
        {
            var input = SingleComposer.GetTextInput(key);
            if (input != null) input.SetValue(value ?? "", true);
        }

        private static ElementBounds At(double x, double y, double w, double h = 26) => ElementBounds.Fixed(x, y, w, h);

        private void Heading(GuiComposer c, string text, double y) =>
            c.AddStaticText(text, CairoFont.WhiteSmallishText(), At(0, y, Width, 24));

        private void Note(GuiComposer c, string text, double y, double h = 20) =>
            c.AddStaticText(text, CairoFont.WhiteDetailText(), At(0, y, Width, h));

        /// <summary>A row of equal buttons, each sending a command.</summary>
        private void ButtonRow(GuiComposer c, double y, params (string label, Action action)[] buttons)
        {
            double w = (Width - Gap * (buttons.Length - 1)) / buttons.Length;
            for (int i = 0; i < buttons.Length; i++)
            {
                var action = buttons[i].action;
                c.AddSmallButton(buttons[i].label, () => { action(); return true; }, At(i * (w + Gap), y, w), EnumButtonStyle.Small, "row" + y + "-" + i);
            }
        }

        private void ComposeTravel(GuiComposer c, double y)
        {
            Note(c, "You are at " + Shown(capi.World.Player.Entity.Pos.X, capi.World.Player.Entity.Pos.Y, capi.World.Player.Entity.Pos.Z) + " (as the game shows coordinates)", y);
            y += 26;

            c.AddStaticText("X", CairoFont.WhiteSmallText(), At(0, y + 4, 16));
            c.AddTextInput(At(18, y, 90), t => textX = t, CairoFont.TextInput(), "x");
            c.AddStaticText("Z", CairoFont.WhiteSmallText(), At(118, y + 4, 16));
            c.AddTextInput(At(136, y, 90), t => textZ = t, CairoFont.TextInput(), "z");
            c.AddSmallButton("Go to the ground", OnGoGround, At(236, y, 150), EnumButtonStyle.Small, "goground");
            c.AddStaticText("Y", CairoFont.WhiteSmallText(), At(396, y + 4, 16));
            c.AddTextInput(At(414, y, 60), t => textY = t, CairoFont.TextInput(), "y");
            c.AddSmallButton("Exact", OnGoExact, At(482, y, Width - 482), EnumButtonStyle.Small, "goexact");
            y += Row;
            Note(c, "Type X and Z as the game shows them. Start a number with = for absolute (export) coordinates.", y);
            y += 26;

            ButtonRow(c, y, ("Back", () => Send("/dbx back")), ("Up to the surface", () => Send("/dbx up")), ("World spawn", () => Send("/dbx go 0 0")));
            y += Row;
            c.AddStaticText("Ahead:", CairoFont.WhiteSmallText(), At(0, y + 4, 60));
            int[] steps = { 100, 500, 1000, 5000, 20000 };
            double sw = (Width - 64 - Gap * (steps.Length - 1)) / steps.Length;
            for (int i = 0; i < steps.Length; i++)
            {
                int blocks = steps[i];
                c.AddSmallButton(blocks >= 1000 ? blocks / 1000 + "k" : blocks.ToString(), () => { Send("/dbx forward " + blocks); return true; }, At(64 + i * (sw + Gap), y, sw), EnumButtonStyle.Small, "ahead" + i);
            }
            y += Row + 6;

            Heading(c, "Saved places in this world", y);
            y += 28;
            c.AddTextInput(At(0, y, 300), t => textSpot = t, CairoFont.TextInput(), "spotname");
            c.AddSmallButton("Save where I stand", OnSaveSpot, At(308, y, Width - 308), EnumButtonStyle.Small, "savespot");
            y += Row;

            var spots = Spots;
            int pages = Math.Max(1, (spots.Count + SpotsPerPage - 1) / SpotsPerPage);
            spotPage = Math.Clamp(spotPage, 0, pages - 1);
            if (spots.Count == 0) Note(c, "None yet. Type a name and save where you stand.", y + 4);
            for (int i = 0; i < SpotsPerPage; i++)
            {
                int index = spotPage * SpotsPerPage + i;
                if (index >= spots.Count) break;
                PanelSpot spot = spots[index];
                c.AddStaticText(spot.Name, CairoFont.WhiteSmallText(), At(0, y + 4, 200));
                c.AddStaticText(Shown(spot.X, spot.Y, spot.Z), CairoFont.WhiteDetailText(), At(206, y + 5, 200));
                c.AddSmallButton("Go", () => { Send(string.Format(CultureInfo.InvariantCulture, "/dbx goto ={0:0.##} {1:0.##} ={2:0.##}", spot.X, spot.Y, spot.Z)); return true; }, At(410, y, 80), EnumButtonStyle.Small, "spotgo" + i);
                c.AddSmallButton("Delete", () => Later(() => { Spots.Remove(spot); owner.Save(); }), At(496, y, Width - 496), EnumButtonStyle.Small, "spotdel" + i);
                y += 30;
            }
            if (pages > 1) Pager(c, ref spotPage, pages, TitleBar + 545 - 28);
        }

        private void ComposePlayer(GuiComposer c, double y)
        {
            Heading(c, "Game mode", y); y += 28;
            ButtonRow(c, y, ("Creative", () => Send("/gamemode creative")), ("Survival", () => Send("/gamemode survival")), ("Spectator", () => Send("/gamemode spectator")));
            y += Row + 6;

            Heading(c, "Player", y); y += 28;
            ButtonRow(c, y, ("Heal and feed", () => Send("/dbx heal")), (confirmClear ? "Really empty it?" : "Empty inventory", () =>
            {
                if (confirmClear) { Send("/clearinv"); Later(() => confirmClear = false); }
                else Later(() => confirmClear = true);
            }));
            y += Row + 6;

            Heading(c, "Time", y); y += 28;
            ButtonRow(c, y, ("Sunrise", () => Send("/time set sunrise")), ("Day", () => Send("/time set day")), ("Sunset", () => Send("/time set sunset")), ("Night", () => Send("/time set night")));
            y += Row;
            ButtonRow(c, y, ("Stop time", () => Send("/time stop")), ("Resume time", () => Send("/time resume")), ("+1 month", () => Send("/time add 1 month")), ("+6 months", () => Send("/time add 6 months")));
            y += Row + 6;

            Heading(c, "Weather", y); y += 28;
            ButtonRow(c, y, ("Clear sky", () => Send("/weather setprecip -1")), ("Heavy rain", () => Send("/weather setprecip 1")), ("Back to normal", () => Send("/weather setprecipa")));
        }

        private void ComposeDebug(GuiComposer c, double y)
        {
            Heading(c, "What you look at", y); y += 28;
            ButtonRow(c, y, ("Export it", () => Send("/dbx look")), ("Record 30 s", () => Send("/dbx record look 30")), ("Stop recordings", () => Send("/dbx record stop all")));
            y += Row + 6;

            Heading(c, "Performance", y); y += 28;
            ButtonRow(c, y, ("Monitor 60 s", () => Send("/dbx perf start 60")), ("Monitor 5 min", () => Send("/dbx perf start 300")), ("Stop", () => Send("/dbx perf stop")), ("What's loaded", () => Send("/dbx perf snapshot")));
            y += Row + 6;

            Heading(c, "World here", y); y += 28;
            ButtonRow(c, y, ("Climate", () => Send("/dbx climate")), ("This chunk", () => Send("/dbx chunks")), ("Map region", () => Send("/dbx region")), ("Creatures near", () => Send("/dbx entities")));
            y += Row + 6;

            Heading(c, "Game data", y); y += 28;
            ButtonRow(c, y, ("Logs and mods", () => Send("/dbx logs")), ("All registries", () => Send("/dbx registries")), ("Everything", () => Send("/dbx all")));
            y += Row + 6;
            Note(c, "Files go to the Debug exports folder. /dbx in chat shows where it is.", y);
        }

        private void ComposeButtons(GuiComposer c, double y)
        {
            c.AddTextInput(At(0, y, 360), t => textCommand = t, CairoFont.TextInput(), "command");
            c.AddSmallButton("Run", OnRunTyped, At(368, y, Width - 368), EnumButtonStyle.Small, "run");
            y += Row;
            c.AddStaticText("Label", CairoFont.WhiteSmallText(), At(0, y + 4, 50));
            c.AddTextInput(At(54, y, 306), t => textLabel = t, CairoFont.TextInput(), "label");
            c.AddSmallButton("Save as a button", OnSaveButton, At(368, y, Width - 368), EnumButtonStyle.Small, "savebutton");
            y += Row;
            Note(c, "Click a button to run it, or Edit to load it above. Buttons are kept for every world.", y);
            y += 28;

            var buttons = owner.Config.Buttons;
            int pages = Math.Max(1, (buttons.Count + ButtonsPerPage - 1) / ButtonsPerPage);
            buttonPage = Math.Clamp(buttonPage, 0, pages - 1);
            const int cols = 3;
            double cw = (Width - Gap * (cols - 1)) / cols;
            for (int i = 0; i < ButtonsPerPage; i++)
            {
                int index = buttonPage * ButtonsPerPage + i;
                if (index >= buttons.Count) break;
                PanelButton b = buttons[index];
                double x = i % cols * (cw + Gap), by = y + i / cols * Row;
                c.AddSmallButton(b.Label, () => { Send(b.Command); return true; }, At(x, by, cw - 56), EnumButtonStyle.Small, "btn" + i);
                c.AddSmallButton("Edit", () => Later(() =>
                {
                    textCommand = b.Command;
                    textLabel = b.Label;
                    owner.Config.Buttons.Remove(b);
                    owner.Save();
                }), At(x + cw - 52, by, 52), EnumButtonStyle.Small, "btnedit" + i);
            }
            if (pages > 1) Pager(c, ref buttonPage, pages, TitleBar + 545 - 28);
        }

        private void Pager(GuiComposer c, ref int page, int pages, double y)
        {
            bool spotsTab = tab == 0;
            c.AddSmallButton("<", () => Later(() => { if (spotsTab) spotPage--; else buttonPage--; }), At(Width - 150, y, 40), EnumButtonStyle.Small, "prev");
            c.AddStaticText(page + 1 + " / " + pages, CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Center), At(Width - 105, y + 4, 60, 20));
            c.AddSmallButton(">", () => Later(() => { if (spotsTab) spotPage++; else buttonPage++; }), At(Width - 40, y, 40), EnumButtonStyle.Small, "next");
        }

        // ---- actions ----

        /// <summary>Rebuild after a change; the window can't be rebuilt while one of its buttons handles a click.</summary>
        private bool Later(Action change)
        {
            change();
            capi.Event.EnqueueMainThreadTask(() => { if (IsOpened()) Compose(); }, "debugexport-panel");
            return true;
        }

        private void OnTab(int index) => Later(() => { tab = index; confirmClear = false; });

        private void Send(string command)
        {
            if (string.IsNullOrWhiteSpace(command)) return;
            command = command.Trim();
            if (!command.StartsWith("/") && !command.StartsWith(".")) command = "/" + command;
            if (command.StartsWith(".")) capi.TriggerChatMessage(command);
            else capi.SendChatMessage(command);
        }

        private bool OnGoGround()
        {
            if (!Coord(textX, out _) || !Coord(textZ, out _)) { capi.ShowChatMessage("Type X and Z first (numbers, = in front for absolute)"); return true; }
            Send("/dbx go " + textX.Trim() + " " + textZ.Trim());
            return true;
        }

        private bool OnGoExact()
        {
            if (!Coord(textX, out _) || !Coord(textZ, out _) || !Coord(textY, out _)) { capi.ShowChatMessage("Type X, Y and Z first"); return true; }
            Send("/dbx goto " + textX.Trim() + " " + textY.Trim() + " " + textZ.Trim());
            return true;
        }

        private static bool Coord(string text, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim();
            if (t.StartsWith("=") || t.StartsWith("~")) t = t.Substring(1);
            if (t.Length == 0) return text.Trim() == "~";
            return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        private bool OnSaveSpot()
        {
            string name = string.IsNullOrWhiteSpace(textSpot) ? "Place " + (Spots.Count + 1) : textSpot.Trim();
            EntityPos pos = capi.World.Player.Entity.Pos;
            return Later(() =>
            {
                Spots.RemoveAll(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                Spots.Add(new PanelSpot { Name = name, X = Math.Round(pos.X, 2), Y = Math.Round(pos.Y, 2), Z = Math.Round(pos.Z, 2) });
                owner.Save();
                textSpot = "";
                spotPage = (Spots.Count - 1) / SpotsPerPage;
            });
        }

        private bool OnRunTyped()
        {
            Send(textCommand);
            return true;
        }

        private bool OnSaveButton()
        {
            if (string.IsNullOrWhiteSpace(textCommand)) { capi.ShowChatMessage("Type a command first"); return true; }
            string command = textCommand.Trim();
            string label = string.IsNullOrWhiteSpace(textLabel) ? command.TrimStart('/') : textLabel.Trim();
            if (label.Length > 22) label = label.Substring(0, 21) + "...";
            return Later(() =>
            {
                owner.Config.Buttons.Add(new PanelButton(label, command));
                owner.Save();
                textCommand = "";
                textLabel = "";
                buttonPage = (owner.Config.Buttons.Count - 1) / ButtonsPerPage;
            });
        }

        /// <summary>X and Z relative to the world spawn, as the game shows them.</summary>
        private string Shown(double x, double y, double z)
        {
            EntityPos spawn = capi.World.DefaultSpawnPosition;
            double sx = spawn?.X ?? 0, sz = spawn?.Z ?? 0;
            return $"{(int)Math.Floor(x - sx)}, {(int)Math.Floor(y)}, {(int)Math.Floor(z - sz)}";
        }
    }
}
