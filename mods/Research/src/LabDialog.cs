using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace Research
{
    /// <summary>The test bench's window: a heat test and a mixing test over the same slots.</summary>
    public class LabDialog : GuiDialogBlockEntity
    {
        const double Width = 460, PictureTop = 146, PictureHeight = 150;
        const int MaxNotes = 9;

        /// <summary>Kept while the game runs, so the bench reopens on the test last used.</summary>
        static bool mixing;
        static int share = 20;

        readonly ResearchSystem system;
        LabTestDef HeatTest => system.Content.HeatTest;
        BlockEntityLab Bench => capi.World.BlockAccessor.GetBlockEntity(BlockEntityPosition) as BlockEntityLab;

        HeatRun run;
        double temperature = HeatRun.RoomTemperature, burning, clock, sinceDrawn;
        int fire = 2, strike, bend;
        string message = Lang.Get("research:lab-ready"), shownNotes;

        public LabDialog(string title, InventoryBase inventory, BlockPos pos, ICoreClientAPI capi) : base(title, inventory, pos, capi)
        {
            system = ResearchSystem.Of(capi);
        }

        public override void OnGuiOpened()
        {
            base.OnGuiOpened();
            Inventory.SlotModified += OnSlotModified;
            Compose();
        }

        public override void OnGuiClosed()
        {
            Inventory.SlotModified -= OnSlotModified;
            SingleComposer.GetSlotGrid("fuel")?.OnGuiClosed(capi);
            SingleComposer.GetSlotGrid("materials")?.OnGuiClosed(capi);
            base.OnGuiClosed();
        }

        void OnSlotModified(int slot) => capi.Event.EnqueueMainThreadTask(Refresh, "researchlab");

        void Compose()
        {
            ElementBounds background = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            background.BothSizing = ElementSizing.FitToChildren;
            ElementBounds picture = ElementBounds.Fixed(0, PictureTop, Width, PictureHeight);
            CairoFont small = CairoFont.WhiteDetailText();

            SingleComposer?.Dispose();
            GuiComposer composer = capi.Gui.CreateCompo("researchlab" + BlockEntityPosition, ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(background)
                .AddDialogTitleBar(DialogTitle, () => TryClose())
                .BeginChildElements(background)
                .AddSmallButton(Lang.Get("research:lab-tab-heat"), () => Show(false), ElementBounds.Fixed(0, 30, 130, 24), EnumButtonStyle.Small, "tab-heat")
                .AddSmallButton(Lang.Get("research:lab-tab-mix"), () => Show(true), ElementBounds.Fixed(140, 30, 130, 24), EnumButtonStyle.Small, "tab-mix")
                .AddStaticText(Lang.Get("research:lab-fuel"), small, ElementBounds.Fixed(0, 66, 60, 20))
                .AddStaticText(Lang.Get("research:lab-materials"), small, ElementBounds.Fixed(66, 66, 110, 20))
                .AddItemSlotGrid(Inventory, DoSendPacket, 1, new[] { BlockEntityLab.FuelSlot }, ElementStdBounds.SlotGrid(EnumDialogArea.None, 0, 86, 1, 1), "fuel")
                .AddItemSlotGrid(Inventory, DoSendPacket, 2, BlockEntityLab.MaterialSlots, ElementStdBounds.SlotGrid(EnumDialogArea.None, 66, 86, 2, 1), "materials")
                .AddStaticText(Lang.Get(mixing ? "research:lab-mix-help" : "research:lab-heat-help"), small, ElementBounds.Fixed(186, 64, Width - 186, 76))
                .AddInset(picture.ForkBoundingParent(2, 2, 2, 2), 2)
                .AddDynamicCustomDraw(picture, Draw, "picture")
                .AddDynamicText(message, CairoFont.WhiteSmallText(), ElementBounds.Fixed(0, 306, Width, 42), "message");

            if (mixing)
            {
                composer
                    .AddDynamicText("", small, ElementBounds.Fixed(0, 350, 250, 20), "share")
                    .AddSlider(OnShare, ElementBounds.Fixed(0, 370, 250, 20), "slider")
                    .AddSmallButton(Lang.Get("research:lab-pour"), OnPour, ElementBounds.Fixed(262, 366, 94, 26), EnumButtonStyle.Normal, "pour")
                    .AddSmallButton(Lang.Get("research:lab-mark"), OnMark, ElementBounds.Fixed(366, 366, 94, 26), EnumButtonStyle.Normal, "mark")
                    .AddDynamicText("", small, ElementBounds.Fixed(0, 404, Width, 196), "notes");
            }
            else
            {
                composer
                    .AddSmallButton(Lang.Get("research:lab-light"), OnLight, ElementBounds.Fixed(0, 356, 116, 26), EnumButtonStyle.Normal, "light")
                    .AddSmallButton(Lang.Get("research:lab-low"), () => SetFire(1), ElementBounds.Fixed(128, 356, 66, 26), EnumButtonStyle.Small, "fire1")
                    .AddSmallButton(Lang.Get("research:lab-steady"), () => SetFire(2), ElementBounds.Fixed(200, 356, 66, 26), EnumButtonStyle.Small, "fire2")
                    .AddSmallButton(Lang.Get("research:lab-fierce"), () => SetFire(3), ElementBounds.Fixed(272, 356, 66, 26), EnumButtonStyle.Small, "fire3")
                    .AddSmallButton(Lang.Get("research:lab-call"), OnCall, ElementBounds.Fixed(350, 356, 110, 26), EnumButtonStyle.Normal, "call")
                    .AddDynamicText("", small, ElementBounds.Fixed(0, 394, Width, 38), "known");
            }

            SingleComposer = composer.EndChildElements().Compose();
            if (mixing) SingleComposer.GetSlider("slider").SetValues(share, 1, Bench?.MixTest?.MaxShare ?? 40, 1, "%");
            shownNotes = null;
            Refresh();
        }

        bool Show(bool mix)
        {
            if (mixing == mix || run != null) return true;
            mixing = mix;
            message = Lang.Get("research:lab-ready");
            Compose();
            return true;
        }

        /// <summary>Brings buttons and texts in line with the slots, the test and the player's notes.</summary>
        void Refresh()
        {
            if (!IsOpened() || Bench is not BlockEntityLab bench) return;
            SingleComposer.GetButton("tab-heat").Enabled = mixing && run == null;
            SingleComposer.GetButton("tab-mix").Enabled = !mixing && run == null;

            if (mixing)
            {
                LabTestDef test = bench.MixTest;
                SingleComposer.GetButton("pour").Enabled = test != null;
                SingleComposer.GetButton("mark").Enabled = test != null;
                SingleComposer.GetDynamicText("share").SetNewText(test == null ? Lang.Get("research:lab-share-none") : Lang.Get("research:lab-share", share, Lang.Get(test.PartName), Lang.Get(test.RestName)));
                RefreshNotes(test);
                return;
            }

            SingleComposer.GetButton("light").Enabled = run == null;
            SingleComposer.GetButton("call").Enabled = run != null;
            for (int i = 1; i <= 3; i++) SingleComposer.GetButton("fire" + i).Enabled = i != fire;
            string sample = run?.Sample ?? (bench.SampleSlot is ItemSlot slot ? Subjects.Of(slot.Itemstack) : null);
            Fact heat = sample == null ? null : system.Client.Book.Get(sample, "heat");
            SingleComposer.GetDynamicText("known").SetNewText(sample == null ? "" : heat == null ? Lang.Get("research:lab-known-none") : Lang.Get("research:lab-known", ThingPage.DescribeHeat(heat)));
        }

        void RefreshNotes(LabTestDef test)
        {
            string notes = "";
            if (test != null)
            {
                KnowledgeBook book = system.Client.Book;
                // The latest bars, one line for each share, in order
                var bars = book.Experiments.Where(entry => entry.Process == test.Process).Reverse().DistinctBy(entry => entry.Args[0]).Take(MaxNotes)
                    .OrderBy(entry => int.Parse(entry.Args[0], CultureInfo.InvariantCulture)).ToList();
                var lines = new List<string>();
                if (book.Get(test.Alloy, "share/" + test.Part) is Fact solved) lines.Add(Lang.Get("research:lab-notes-solved", solved.Low, solved.High, Lang.Get(test.PartName)));
                lines.Add(Lang.Get(bars.Count == 0 ? "research:lab-notes-none" : "research:lab-notes"));
                lines.AddRange(bars.Select(entry => LabRules.Text("research:lab-note", new[] { entry.Args[0], entry.Args[2], entry.Args[3] })));
                notes = string.Join("\n", lines);
            }
            if (notes == shownNotes) return;
            shownNotes = notes;
            SingleComposer.GetDynamicText("notes").SetNewText(notes);
        }

        void Say(string text)
        {
            message = text;
            SingleComposer.GetDynamicText("message").SetNewText(text);
        }

        void Send<T>(int packet, T value) => capi.Network.SendBlockEntityPacket(BlockEntityPosition, packet, SerializerUtil.Serialize(value));
        void Play(string sound, float volume = 0.8f) => capi.World.PlaySoundAt(new AssetLocation("game:sounds/" + sound), BlockEntityPosition.X + 0.5, BlockEntityPosition.Y + 1, BlockEntityPosition.Z + 0.5, null, true, 16, volume);

        // ---- Heat ----

        bool OnLight()
        {
            if (run == null) capi.Network.SendBlockEntityPacket(BlockEntityPosition, BlockEntityLab.LightFire);
            return true;
        }

        bool SetFire(int level)
        {
            fire = level;
            Refresh();
            return true;
        }

        bool OnCall()
        {
            if (run == null) return true;
            Send(BlockEntityLab.CallMelted, temperature);
            run = null;
            Refresh();
            return true;
        }

        // ---- Mixing ----

        bool OnShare(int value)
        {
            share = value;
            Refresh();
            return true;
        }

        bool OnPour()
        {
            Send(BlockEntityLab.Pour, share);
            return true;
        }

        bool OnMark()
        {
            Send(BlockEntityLab.Mark, share);
            return true;
        }

        // ---- Results ----

        public void OnReply(LabReply reply)
        {
            if (!IsOpened()) return;
            Say(LabRules.Text(reply.Text, reply.Args));
            if (reply.Run != null)
            {
                run = reply.Run;
                temperature = HeatRun.RoomTemperature;
                burning = 0;
                Say(Lang.Get("research:lab-running", Lang.Get("research:glow-none")));
                Play("effect/embers");
            }
            if (reply.Strike > 0)
            {
                strike = reply.Strike;
                bend = reply.Bend;
                Play("pourmetal", 0.5f);
                Play("effect/anvilhit");
            }
            SingleComposer.GetCustomDraw("picture").Redraw();
            Refresh();
        }

        public override void OnRenderGUI(float deltaTime)
        {
            clock += deltaTime;
            sinceDrawn += deltaTime;
            if (run != null) Burn(deltaTime);
            base.OnRenderGUI(deltaTime);
        }

        void Burn(double seconds)
        {
            burning += seconds;
            double before = temperature;
            temperature = Math.Min(run.MaxTemperature, temperature + HeatTest.HeatSpeeds[fire - 1] * seconds);
            string glow = ThingPage.GlowAt(temperature);
            if (glow != ThingPage.GlowAt(before)) Say(Lang.Get("research:lab-running", Lang.Get("research:glow-" + glow)));
            if (before < run.MeltsAt && temperature >= run.MeltsAt) Play("sizzle", 0.4f);

            bool spent = burning >= HeatTest.FuelSeconds || (temperature >= run.MaxTemperature && run.MeltsAt > run.MaxTemperature);
            if (sinceDrawn > 0.05)
            {
                sinceDrawn = 0;
                SingleComposer.GetCustomDraw("picture").Redraw();
            }
            if (spent) OnCall();
        }

        /// <summary>New knowledge arrives a moment after the bench's answer.</summary>
        public override void OnFinalizeFrame(float dt)
        {
            base.OnFinalizeFrame(dt);
            if (IsOpened() && knownFacts != system.Client.Version)
            {
                knownFacts = system.Client.Version;
                Refresh();
            }
        }

        int knownFacts;

        void Draw(Context ctx, ImageSurface surface, ElementBounds bounds)
        {
            if (mixing) LabPainter.DrawBars(ctx, bounds.InnerWidth, bounds.InnerHeight, strike, bend, share);
            else
            {
                bool sample = run != null || Bench?.SampleSlot != null;
                LabPainter.DrawHeat(ctx, bounds.InnerWidth, bounds.InnerHeight, sample, run == null ? HeatRun.RoomTemperature : temperature, run?.Slump(temperature) ?? 0, run == null ? 0 : fire, clock);
            }
        }
    }
}
