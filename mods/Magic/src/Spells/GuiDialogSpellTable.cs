using System;
using System.Linq;
using Magic.Items;
using Magic.Ley;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace Magic.Spells
{
    /// <summary>Puts a spell together, shows what it does and costs, and writes it to the focus in hand.</summary>
    public class GuiDialogSpellTable : GuiDialogBlockEntity
    {
        const double Width = 460, Label = 110;

        readonly SpellDesign spell = new SpellDesign();
        string builtFor;
        long listener;

        public GuiDialogSpellTable(BlockPos pos, ICoreClientAPI capi) : base(Lang.Get("magic:block-spelltable"), pos, capi)
        {
            if (IsDuplicate) return;
            Compose();
            // The focus or what the player knows may change while the window is open.
            listener = capi.Event.RegisterGameTickListener(_ => { if (IsOpened() && Signature() != builtFor) Compose(); }, 300);
        }

        ItemStack HeldFocus => capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack is ItemStack s && s.Collectible is ItemFocus ? s : null;

        string Signature() => string.Join(",", SpellKnowledge.Effects(capi.World.Player.Entity)) + "|" + HeldFocus?.Collectible.Code + "|" + string.Join("|", ItemFocus.Spells(HeldFocus).Select(s => s.Name + s.Cost()));

        void Compose()
        {
            builtFor = Signature();
            var known = SpellKnowledge.Effects(capi.World.Player.Entity);
            var bg = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            bg.BothSizing = ElementSizing.FitToChildren;
            var dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
            var font = CairoFont.WhiteSmallText();

            SingleComposer?.Dispose();
            var c = SingleComposer = capi.Gui.CreateCompo("magicspelltable" + BlockEntityPosition, dialog)
                .AddShadedDialogBG(bg)
                .AddDialogTitleBar(DialogTitle, () => TryClose())
                .BeginChildElements(bg);

            if (known.Length == 0)
            {
                c.AddStaticText(Lang.Get("magic:table-learnfirst"), font, ElementBounds.Fixed(0, 30, Width, 90)).EndChildElements().Compose();
                return;
            }

            if (!known.Contains(spell.Effect)) spell.Effect = known[0];
            var forms = Enum.GetValues<SpellForm>().Where(f => SpellKnowledge.KnowsForm(capi.World.Player.Entity, f)).ToArray();
            if (!forms.Contains(spell.Form)) spell.Form = forms[0];

            double y = 30;
            ElementBounds Left() => ElementBounds.Fixed(0, y + 5, Label, 25);
            ElementBounds Right() => ElementBounds.Fixed(Label, y, Width - Label, 28);

            c.AddStaticText(Lang.Get("magic:table-name"), font, Left()).AddTextInput(Right(), text => spell.Name = text, CairoFont.WhiteSmallText(), "name");
            y += 38;
            c.AddStaticText(Lang.Get("magic:table-effect"), font, Left())
                .AddDropDown(known.Select(e => e.ToString()).ToArray(), known.Select(SpellText.Effect).ToArray(), Array.IndexOf(known, spell.Effect), (code, _) => { spell.Effect = int.Parse(code); Refresh(); }, Right(), "effect");
            y += 38;
            c.AddStaticText(Lang.Get("magic:table-form"), font, Left())
                .AddDropDown(forms.Select(f => ((int)f).ToString()).ToArray(), forms.Select(SpellText.Form).ToArray(), Array.IndexOf(forms, spell.Form), (code, _) => { spell.Form = (SpellForm)int.Parse(code); Refresh(); }, Right(), "form");
            y += 38;
            void Slider(string key, Action<int> set)
            {
                c.AddStaticText(Lang.Get("magic:table-" + key), font, Left()).AddSlider(v => { set(v); Refresh(); return true; }, Right(), key);
                y += 38;
            }
            Slider("power", v => spell.Power = v);
            Slider("reach", v => spell.Reach = v);
            Slider("duration", v => spell.Duration = v);

            c.AddDynamicText("", font, ElementBounds.Fixed(0, y + 6, Width, 118), "about");
            y += 130;
            c.AddSmallButton(Lang.Get("magic:table-write"), OnWrite, ElementBounds.Fixed(0, y, 200, 28));
            y += 44;

            var written = ItemFocus.Spells(HeldFocus);
            if (written.Count > 0)
            {
                c.AddDropDown(written.Select((_, i) => i.ToString()).ToArray(), written.Select(s => s.Name).ToArray(), 0, (_, __) => { }, ElementBounds.Fixed(0, y, Width - 130, 28), "written")
                    .AddSmallButton(Lang.Get("magic:table-erase"), OnErase, ElementBounds.Fixed(Width - 120, y, 120, 28));
            }
            c.EndChildElements().Compose();

            c.GetTextInput("name").SetValue(spell.Name);
            c.GetSlider("power").SetValues(spell.Power, 1, SpellDesign.MaxLevel, 1);
            c.GetSlider("reach").SetValues(spell.Reach, 1, SpellDesign.MaxLevel, 1);
            c.GetSlider("duration").SetValues(spell.Duration, 1, SpellDesign.MaxLevel, 1);
            Refresh();
        }

        void Refresh()
        {
            var focus = HeldFocus;
            double cost = spell.Cost(ItemFocus.Attuned(focus));
            string text = SpellText.Explain(spell) + "\n\n" + (focus == null ? Lang.Get("magic:spell-cost", cost) + " " + Lang.Get("magic:spell-nofocus")
                : Lang.Get(cost > ItemFocus.Capacity(focus) ? "magic:table-toobig" : "magic:table-cost", cost, (int)ItemFocus.Capacity(focus)));
            var idle = new[] { (spell.UsesPower, "power"), (spell.UsesReach, "reach"), (spell.UsesDuration, "duration") }.Where(p => !p.Item1).Select(p => Lang.Get("magic:table-" + p.Item2)).ToArray();
            if (idle.Length > 0) text += "\n" + Lang.Get("magic:table-unused", string.Join(", ", idle));
            SingleComposer.GetDynamicText("about")?.SetNewText(text);
        }

        void Send(SpellTablePacket packet) => capi.Network.SendBlockEntityPacket(BlockEntityPosition, BlockEntitySpellTable.WritePacket, SerializerUtil.Serialize(packet));

        bool OnWrite()
        {
            Send(new SpellTablePacket { Design = spell });
            return true;
        }

        bool OnErase()
        {
            if (int.TryParse(SingleComposer.GetDropDown("written")?.SelectedValue, out int index)) Send(new SpellTablePacket { Erase = index });
            return true;
        }

        public override void Dispose()
        {
            base.Dispose();
            if (listener != 0) capi.Event.UnregisterGameTickListener(listener);
            listener = 0;
        }
    }
}
