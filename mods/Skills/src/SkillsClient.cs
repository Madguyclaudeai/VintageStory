using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.API.Util;

namespace Skills
{
    /// <summary>The local player's copy of their skills, the key for the window and the messages about experience.</summary>
    public class SkillsClient
    {
        const string HotkeyCode = "skillsdialog";

        readonly ICoreClientAPI capi;
        readonly SkillsSystem system;
        readonly IClientNetworkChannel channel;
        readonly SkillsClientConfig clientConfig;
        readonly SkillsView view;
        readonly JournalTab tab;
        SkillsDialog dialog;
        XpHud hud;
        /// <summary>Skills in which the player could already learn something, so that it is only announced once.</summary>
        HashSet<string> ready = new();

        public SkillBook Book { get; private set; } = new();
        public SkillsContent Content => system.Content;
        public SkillsConfig Config => system.Config;

        public SkillsClient(ICoreClientAPI capi, SkillsSystem system, IClientNetworkChannel channel, SkillsClientConfig clientConfig)
        {
            this.capi = capi;
            this.system = system;
            this.channel = channel;
            this.clientConfig = clientConfig;
            channel.SetMessageHandler<SkillsPacket>(OnSkills);

            // Not K: the game's introduction tip takes that key for itself while it is on screen
            capi.Input.RegisterHotKey(HotkeyCode, Lang.Get("skills:hotkey"), GlKeys.L, HotkeyType.GUIOrOtherControls);
            capi.Input.SetHotKeyHandler(HotkeyCode, _ => Toggle());
            view = new SkillsView(capi, this, Refresh);
            tab = new JournalTab(capi, this, view, HotkeyCode, () => dialog);
            capi.Event.LevelFinalize += () =>
            {
                dialog = new SkillsDialog(capi, this, view);
                hud = new XpHud(capi);
            };
        }

        bool Toggle()
        {
            if (dialog == null) return false;
            if (dialog.IsOpened()) dialog.TryClose();
            else dialog.TryOpen();
            return true;
        }

        void OnSkills(SkillsPacket packet)
        {
            bool joining = packet.Config != null;
            if (joining) system.Config = packet.Config;
            Book = new SkillBook
            {
                Xp = packet.Xp ?? new(),
                General = packet.General,
                Perks = (packet.Ranks ?? new()).ToDictionary(rank => rank.Key, rank => new LearnedPerk { Rank = rank.Value, Category = Content.Perks.Get(rank.Key)?.Category })
            };

            if (clientConfig.ShowXpGains && packet.Gained?.Count > 0) hud?.Show(packet.Gained.Select(gain => (CategoryName(gain.Key), gain.Value)));
            AnnounceReady(joining);
            Refresh();
        }

        /// <summary>Only the one that is open is laid out anew.</summary>
        void Refresh()
        {
            dialog?.Refresh();
            tab.Refresh();
        }

        /// <summary>Tells the player when a skill's own experience becomes enough for a next perk.</summary>
        void AnnounceReady(bool quietly)
        {
            var now = Content.Categories.Select(category => category.Code).Where(category => Content.PerksOf(category).Any(perk =>
                Book.CanLearn(Content, perk.Code, out _, out double fromGeneral) == LearnResult.Learned && fromGeneral == 0)).ToHashSet();
            var fresh = now.Where(category => !ready.Contains(category)).ToList();
            ready = now;
            if (quietly || !clientConfig.ShowPerkReady || fresh.Count == 0 || dialog?.IsOpened() == true || tab.IsOpen) return;
            string key = capi.Input.GetHotKeyByCode(HotkeyCode)?.CurrentMapping?.ToString() ?? "L";
            capi.TriggerIngameDiscovery(this, "skills-ready", Lang.Get("skills:perk-ready", CategoryName(fresh[0]), key));
        }

        public string CategoryName(string code)
        {
            CategoryDef category = Content.Category(code);
            return category == null ? code : Lang.Get(category.Name);
        }

        public void Learn(PerkDef perk) => channel.SendPacket(new LearnPacket { Perk = perk.Code, Rank = Book.RankOf(perk.Code) });
        public void Unlearn(string category) => channel.SendPacket(new UnlearnPacket { Category = category });

        public void Dispose()
        {
            dialog?.Dispose();
            hud?.Dispose();
        }
    }

    /// <summary>A line above the hotbar that shows experience as it is earned, and adds up what comes in quick succession.</summary>
    public class XpHud : HudElement
    {
        const long VisibleMs = 3000;

        readonly Dictionary<string, double> shown = new();
        long lastGain;

        public override bool Focusable => false;
        public override string ToggleKeyCombinationCode => null;
        public override bool ShouldReceiveKeyboardEvents() => false;
        public override bool ShouldReceiveMouseEvents() => false;

        public XpHud(ICoreClientAPI capi) : base(capi)
        {
            capi.Event.RegisterGameTickListener(_ => HideWhenOld(), 250);
        }

        public void Show(IEnumerable<(string category, double xp)> gains)
        {
            foreach (var (category, xp) in gains) shown[category] = shown.Get(category) + xp;
            lastGain = capi.ElapsedMilliseconds;
            Compose();
            GetText().SetNewText(string.Join("   ", shown.Select(gain => Lang.Get("skills:xp-gain", SkillsView.Number(gain.Value), gain.Key))));
            TryOpen();
        }

        GuiElementDynamicText GetText() => SingleComposer.GetDynamicText("xp");

        void Compose()
        {
            if (SingleComposer != null) return;
            ElementBounds text = ElementBounds.Fixed(0, 0, 600, 25);
            ElementBounds dialog = ElementBounds.Fixed(EnumDialogArea.CenterBottom, 0, -130, 600, 25);
            CairoFont font = CairoFont.WhiteSmallText().WithStroke(GuiStyle.DialogBorderColor, 2).WithOrientation(EnumTextOrientation.Center);
            SingleComposer = capi.Gui.CreateCompo("skills-xp", dialog).AddDynamicText("", font, text, "xp").Compose();
        }

        void HideWhenOld()
        {
            if (!IsOpened() || capi.ElapsedMilliseconds - lastGain < VisibleMs) return;
            shown.Clear();
            TryClose();
        }
    }
}
