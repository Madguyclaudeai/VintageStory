using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;

namespace TechWeb
{
    /// <summary>The key, the window and the message when a node opens.</summary>
    public class WebClient
    {
        const string HotKey = "techweb";

        readonly ICoreClientAPI capi;
        readonly TechWebSystem system;
        WebDialog dialog;

        public Progress Progress { get; private set; } = new();

        public WebClient(ICoreClientAPI capi, TechWebSystem system)
        {
            this.capi = capi;
            this.system = system;
            capi.Input.RegisterHotKey(HotKey, Lang.Get("techweb:hotkey"), GlKeys.U, HotkeyType.CharacterControls);
            capi.Input.SetHotKeyHandler(HotKey, _ => Toggle());
            capi.Event.PlayerEntitySpawn += OnSpawn;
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
            dialog?.Refresh();

            var opened = Progress.Open.Except(before.Open).Where(system.Web.Nodes.ContainsKey).Select(code => Lang.Get(system.Web.Nodes[code].Title)).ToList();
            if (opened.Count == 0) return;
            capi.TriggerIngameDiscovery(this, "techweb-opened", Lang.Get("techweb:opened", string.Join(", ", opened)));
            capi.ShowChatMessage(Lang.Get("techweb:opened-chat", string.Join(", ", opened)));
        }

        bool Toggle()
        {
            dialog ??= new WebDialog(capi, system.Web, () => Progress);
            if (dialog.IsOpened()) dialog.TryClose();
            else dialog.TryOpen();
            return true;
        }

        public void Dispose()
        {
            dialog?.Dispose();
            dialog = null;
        }
    }
}
