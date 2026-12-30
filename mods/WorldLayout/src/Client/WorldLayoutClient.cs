using System;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using WorldLayout.Climate;

namespace WorldLayout.Client
{
    /// <summary>The player's side: the planet's latitude and seasons, and the map to pick a start on.</summary>
    public class WorldLayoutClient : ModSystem
    {
        ICoreClientAPI capi;
        IClientNetworkChannel channel;
        Seasons seasons;
        PlanetMapDialog dialog;
        PlanetPicture waiting;
        long opener;

        // GenMaps (0.1) sets its own latitude when the level is ready; ours has to come after.
        public override double ExecuteOrder() => 0.12;
        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Client;

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;
            seasons = api.ModLoader.GetModSystem<WorldLayoutSystem>().Seasons;
            channel = api.Network.GetChannel(LayoutNetwork.Channel);
            channel.SetMessageHandler<PlanetInfo>(info =>
            {
                seasons.Set(info.Map);
                seasons.TakeLatitude(Mod.Logger);
            });
            channel.SetMessageHandler<PlanetPicture>(OnPicture);
            api.Event.LevelFinalize += () => seasons.TakeLatitude(Mod.Logger);
        }

        /// <summary>On a first join the game asks for a character first; the map waits for its turn.</summary>
        void OnPicture(PlanetPicture picture)
        {
            waiting = picture;
            if (opener == 0) opener = capi.Event.RegisterGameTickListener(TryShow, 500, 1500);
        }

        void TryShow(float dt)
        {
            if (capi.Gui.OpenedGuis.OfType<GuiDialog>().Any(g => g.GetType().Name.Contains("CreateCharacter"))) return;
            capi.Event.UnregisterGameTickListener(opener);
            opener = 0;
            dialog?.TryClose();
            dialog?.Dispose();
            dialog = new PlanetMapDialog(capi, waiting, choice => channel.SendPacket(choice));
            waiting = null;
            dialog.TryOpen();
        }

        public override void Dispose()
        {
            dialog?.Dispose();
            dialog = null;
        }
    }
}
