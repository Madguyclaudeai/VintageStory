using System;
using Magic.Creatures;
using Magic.Ley;
using Magic.Worldgen;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace Magic.Items
{
    /// <summary>
    /// A ley shard on a string. Held still for a moment it leans toward the nearest leyline; on a line it shows what flows there
    /// and which way it grows stronger, which leads to a nexus.
    /// </summary>
    public class ItemPendulum : Item
    {
        const float HoldSeconds = 1.2f;
        /// <summary>How far away it feels a line, in blocks. The player stat "magicReach" multiplies it.</summary>
        internal const double BaseRange = 400;
        const double OnLine = 12;

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
            if (handling == EnumHandHandling.NotHandled) handling = EnumHandHandling.PreventDefault;
        }

        public override bool OnHeldInteractStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel) => secondsUsed < HoldSeconds;

        public override void OnHeldInteractStop(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            if (secondsUsed < HoldSeconds - 0.1f || !((byEntity as EntityPlayer)?.Player is IServerPlayer player)) return;
            player.SendMessage(GlobalConstants.InfoLogChatGroup, Read(api, player, player.LanguageCode, byEntity.Pos.X, byEntity.Pos.Z), EnumChatType.Notification);
        }

        /// <summary>Blocks at which somebody feels a line.</summary>
        public static double Reach(Entity holder) => BaseRange * (holder?.Stats.GetBlended("magicReach") ?? 1);

        /// <summary>What a pendulum shows at a place, and to whom (null when nobody learns from it).</summary>
        public static string Read(ICoreAPI api, IPlayer player, string lang, double x, double z)
        {
            var magic = api.ModLoader.GetModSystem<MagicModSystem>();
            var planner = magic.Leylines;
            if (planner == null) return Lang.GetL(lang, "magic:read-nothing");

            var here = planner.Read(x, z);
            if (here.Nexus != null && Math.Sqrt((here.Nexus.X - x) * (here.Nexus.X - x) + (here.Nexus.Z - z) * (here.Nexus.Z - z)) < here.Nexus.Radius)
            {
                magic.Learn(player, "nexus:" + here.Nexus.TierCode, "sensed", 10 + 5 * (int)here.Nexus.Tier);
                string text = LeyText.Describe(lang, here.Nexus, api.ModLoader.GetModSystem<MagicWorldgen>().Themes.For(here.Nexus), planner, api.ModLoader.GetModSystem<GuardianKeeper>().IsRestored(here.Nexus));
                return magic.Config.Guardians && GuardianKeeper.HasGuardian(here.Nexus) ? text + " " + api.ModLoader.GetModSystem<GuardianKeeper>().Describe(lang, here.Nexus) : text;
            }

            double range = Reach(player?.Entity);
            LeyLine line = null;
            double distance = range, at = 0;
            foreach (var l in planner.LinesTouching(x - range, z - range, x + range, z + range))
                if (l.Closest(x, z, range, out double d, out double a) && d < distance && l.Strength(a) > 0.06) { line = l; distance = d; at = a; }
            if (line == null) return Lang.GetL(lang, "magic:read-nothing");

            line.PointAt(at, out double lx, out double lz);
            if (distance > OnLine)
                return Lang.GetL(lang, distance < 100 ? "magic:read-near" : distance < 220 ? "magic:read-far" : "magic:read-faint", LeyText.Direction(lang, lx - x, lz - z));

            magic.Learn(player, "leyline:" + Aspects.Codes[line.Aspect], "sensed", 3);
            // Along the line toward its nexus: the way it runs, not the straight line there.
            line.PointAt(at < line.Anchor ? Math.Min(line.Anchor, at + 4) : Math.Max(line.Anchor, at - 4), out double nx, out double nz);
            double depth = line.Depth(at);
            return Lang.GetL(lang, "magic:read-line", LeyText.Aspect(lang, line.Aspect), LeyText.Round(here.PowerPerHour),
                Lang.GetL(lang, depth < 4 ? "magic:depth-surface" : depth < 20 ? "magic:depth-shallow" : "magic:depth-deep"), LeyText.Direction(lang, nx - lx, nz - lz));
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
            => new[] { new WorldInteraction { ActionLangCode = "magic:heldhelp-pendulum", MouseButton = EnumMouseButton.Right } }.Append(base.GetHeldInteractionHelp(inSlot));
    }
}
