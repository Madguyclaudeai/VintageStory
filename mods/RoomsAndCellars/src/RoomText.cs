using System;
using System.Text;
using HarmonyLib;
using OverhaulCore.Rooms;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace RoomsAndCellars
{
    /// <summary>
    /// Everything the mod says about rooms. Players see all of it unless a mod sets <see cref="MayShow"/>,
    /// which is the one place Research needs to hook into.
    /// </summary>
    public class RoomText : ModSystem
    {
        /// <summary>Topics: "container", "door", "wall".</summary>
        public static System.Func<IPlayer, string, bool> MayShow = (_, _) => true;

        public override bool ShouldLoad(EnumAppSide side) => true;

        public override void StartServerSide(ICoreServerAPI api)
        {
            api.ChatCommands.Create("room")
                .WithDescription("What kind of place you are standing in, and how well it would keep food")
                .RequiresPrivilege(Privilege.chat)
                .RequiresPlayer()
                .HandleWith(args =>
                {
                    BlockPos pos = args.Caller.Entity.Pos.AsBlockPos;
                    return TextCommandResult.Success(Describe(api, pos, args.LanguageCode));
                });
        }

        /// <summary>One line on how a spot keeps food, with the main thing holding it back.</summary>
        public static string Describe(ICoreAPI api, BlockPos pos, string language)
        {
            string Text(string key, params object[] args) => Lang.GetL(language, "roomsandcellars:" + key, args);

            RoomsSystem rooms = RoomsSystem.Of(api);
            if (rooms.Finder.Look(pos) is not { } place) return Text("place-unknown");
            if (place.Unsure) return Text("place-unknown");
            if (place.Kind == PlaceKind.Outdoors) return Text("place-outdoors");
            if (place.Kind == PlaceKind.Sheltered) return Text("place-sheltered");

            Cellar cellar = rooms.CellarOf(place.Space);
            var line = new StringBuilder(Text("place-room", place.Space.Volume, (int)Math.Round(cellar.Cooling * 100)));
            if (cellar.WorstLoss != CellarLoss.None) line.Append(' ').Append(Text("loss-" + cellar.WorstLoss.ToString().ToLowerInvariant()));

            RoomUpgrades upgrades = rooms.UpgradesOf(place.Space);
            if (upgrades.Vented) line.Append(' ').Append(Text("has-vents"));
            if (upgrades.Iced) line.Append(' ').Append(Text("has-ice"));
            if (upgrades.StrawCeiling) line.Append(' ').Append(Text("has-straw"));
            if (upgrades.WaterJars) line.Append(' ').Append(Text("has-jars"));
            return line.ToString();
        }

        internal static bool HoldsLitTorch(IPlayer player)
        {
            return IsLitTorch(player?.Entity?.RightHandItemSlot?.Itemstack) || IsLitTorch(player?.Entity?.LeftHandItemSlot?.Itemstack);
        }

        private static bool IsLitTorch(ItemStack stack) => stack?.Block is BlockTorch && stack.Block.Variant["state"] == "lit";
    }

    [HarmonyPatch(typeof(BlockEntityContainer), nameof(BlockEntityContainer.GetBlockInfo))]
    public static class ContainerTextPatch
    {
        public static void Postfix(BlockEntityContainer __instance, IPlayer forPlayer, StringBuilder dsc)
        {
            if (__instance.Api is ICoreClientAPI && RoomText.MayShow(forPlayer, "container"))
            {
                dsc.AppendLine(RoomText.Describe(__instance.Api, __instance.Pos, Lang.CurrentLocale));
            }
        }
    }

    /// <summary>Doors always say whether they seal. Walls only do while you hold up a lit torch, to keep the text short.</summary>
    [HarmonyPatch(typeof(Block), nameof(Block.GetPlacedBlockInfo))]
    public static class WallTextPatch
    {
        public static void Postfix(Block __instance, IWorldAccessor world, BlockPos pos, IPlayer forPlayer, ref string __result)
        {
            if (world.Side != EnumAppSide.Client) return;
            string key = DoorText(world.Api, pos, forPlayer) ?? WallText(__instance, world.Api, pos, forPlayer);
            if (key == null) return;
            __result = (string.IsNullOrEmpty(__result) ? "" : __result.TrimEnd() + "\n") + Lang.Get("roomsandcellars:" + key);
        }

        private static string DoorText(ICoreAPI api, BlockPos pos, IPlayer player)
        {
            if (RoomsSystem.Of(api).Finder.Door(pos) is not { } door || !RoomText.MayShow(player, "door")) return null;
            return !door.Seals ? "door-open" : door.Drafty ? "door-drafty" : "door-seals";
        }

        private static string WallText(Block block, ICoreAPI api, BlockPos pos, IPlayer player)
        {
            if (!RoomText.HoldsLitTorch(player) || !RoomText.MayShow(player, "wall")) return null;
            BlockFacing face = player.CurrentBlockSelection?.Face;
            if (face == null) return null;

            int own = block.GetRetention(pos, face, EnumRetentionType.Heat);
            if (own == 0) return RoomsSystem.Of(api).Finder.SealsAt(pos, face) switch { true => "wall-seals", false => "wall-open", null => null };
            return own < 0 ? "wall-cools" : "wall-seals";
        }
    }
}
