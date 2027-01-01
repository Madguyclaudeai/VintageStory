using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Util;

namespace TechWeb
{
    /// <summary>The key, the window and the message when a node opens.</summary>
    public class WebClient
    {
        const string HotKey = "techweb";

        readonly ICoreClientAPI capi;
        readonly TechWebSystem system;
        WebPage page;
        WebDialog dialog;

        WebPage Page => page ??= new WebPage(capi, system.Web, () => Progress);
        WebDialog Window => dialog ??= new WebDialog(capi, Page);

        public Progress Progress { get; private set; } = new();

        public WebClient(ICoreClientAPI capi, TechWebSystem system)
        {
            this.capi = capi;
            this.system = system;
            capi.Input.RegisterHotKey(HotKey, Lang.Get("techweb:hotkey"), GlKeys.U, HotkeyType.CharacterControls);
            capi.Input.SetHotKeyHandler(HotKey, _ => Toggle());
            capi.Event.PlayerEntitySpawn += OnSpawn;
            OfferTab();
        }

        /// <summary>A tab in the journal of the Research mod, which looks for it in the game's cache. Without that mod nobody does, and the key opens the window.</summary>
        void OfferTab()
        {
            var tabs = ObjectCacheUtil.GetOrCreate(capi, "journaltabs", () => new Dictionary<string, Dictionary<string, object>>());
            tabs["techweb"] = new()
            {
                ["name"] = Lang.Get("techweb:tab"),
                ["hotkey"] = HotKey,
                ["compose"] = (Action<GuiComposer, ElementBounds, ElementBounds>)((gui, left, right) =>
                {
                    Page.Closed(true);
                    Page.AddToBook(gui, left, right);
                }),
                ["composed"] = (Action<GuiComposer>)(gui => Page.Composed(gui)),
                ["closed"] = (Action)(() => Page.Closed(true)),
                ["window"] = (System.Func<GuiDialog>)(() => Window)
            };
        }

        void OnSpawn(IClientPlayer player)
        {
            if (player.PlayerUID != capi.World.Player?.PlayerUID) return;
            Entity entity = player.Entity;
            Progress = Progress.ReadFrom(entity);
            entity.WatchedAttributes.RegisterModifiedListener(Progress.Attribute, () => OnChanged(entity));
        }

        void OnChanged(Entity entity)
        {
            Progress before = Progress;
            Progress = Progress.ReadFrom(entity);
            page?.Refresh();

            var opened = Progress.Open.Except(before.Open).Where(system.Web.Nodes.ContainsKey).Select(code => Lang.Get(system.Web.Nodes[code].Title)).ToList();
            if (opened.Count == 0) return;
            capi.TriggerIngameDiscovery(this, "techweb-opened", Lang.Get("techweb:opened", string.Join(", ", opened)));
            capi.ShowChatMessage(Lang.Get("techweb:opened-chat", string.Join(", ", opened)));
        }

        bool Toggle()
        {
            if (Window.IsOpened()) Window.TryClose();
            else Window.TryOpen();
            return true;
        }

        public void Dispose()
        {
            dialog?.Dispose();
            dialog = null;
        }
    }
}
