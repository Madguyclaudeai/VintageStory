using System;
using System.Text;
using Magic.Ley;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace Magic.Shaping
{
    /// <summary>The tool to work on leylines with: bends them, makes them stronger, and cuts overgrown crystal. F picks which.</summary>
    public class ItemLeyShaper : Item
    {
        public enum Mode { Bend, Strengthen, Cut }

        const float HoldSeconds = 0.8f;
        /// <summary>Blocks from a line at which it can be taken hold of.</summary>
        const double Grasp = 8;
        const string ModeKey = "mode", LineKey = "line", XKey = "lineX", ZKey = "lineZ";

        SkillItem[] modes;

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            if (!(api is ICoreClientAPI capi)) return;
            modes = Array.ConvertAll(Enum.GetValues<Mode>(), m =>
            {
                string name = Lang.Get("magic:shaper-" + m.ToString().ToLowerInvariant());
                return new SkillItem { Code = new AssetLocation("magic:" + m.ToString().ToLowerInvariant()), Name = name }.WithLetterIcon(capi, name.Substring(0, 1));
            });
        }

        public override void OnUnloaded(ICoreAPI api)
        {
            base.OnUnloaded(api);
            if (modes != null) foreach (var mode in modes) mode.Dispose();
            modes = null;
        }

        static Mode ModeOf(ItemStack stack) => (Mode)GameMath.Clamp(stack.Attributes.GetInt(ModeKey), 0, 2);

        public override SkillItem[] GetToolModes(ItemSlot slot, IClientPlayer forPlayer, BlockSelection blockSel) => modes;
        public override int GetToolMode(ItemSlot slot, IPlayer byPlayer, BlockSelection blockSelection) => (int)ModeOf(slot.Itemstack);

        public override void SetToolMode(ItemSlot slot, IPlayer byPlayer, BlockSelection blockSelection, int toolMode)
        {
            slot.Itemstack.Attributes.SetInt(ModeKey, toolMode);
            slot.MarkDirty();
        }

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
            if (handling == EnumHandHandling.NotHandled) handling = EnumHandHandling.PreventDefault;
        }

        public override bool OnHeldInteractStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel) => secondsUsed < HoldSeconds;

        public override void OnHeldInteractStop(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            if (secondsUsed < HoldSeconds - 0.1f || !((byEntity as EntityPlayer)?.Player is IServerPlayer player)) return;
            string news = Work(api, player, slot, byEntity.Pos.X, byEntity.Pos.Z, blockSel?.Position, byEntity.Controls.Sneak);
            if (news != null) player.SendMessage(GlobalConstants.InfoLogChatGroup, news, EnumChatType.Notification);
        }

        /// <summary>Uses the shaper at a place. Returns what the player gets to read, or null.</summary>
        public static string Work(ICoreAPI api, IServerPlayer player, ItemSlot slot, double x, double z, BlockPos aim, bool sneaking)
        {
            var shaping = api.ModLoader.GetModSystem<LeyShaping>();
            var magic = api.ModLoader.GetModSystem<MagicModSystem>();
            var attr = slot.Itemstack.Attributes;
            string lang = player.LanguageCode;
            string Say(string code, params object[] args) => Lang.GetL(lang, code, args);

            var mode = ModeOf(slot.Itemstack);
            if (mode == Mode.Cut)
            {
                if (aim == null) return Say("magic:shape-aim");
                return shaping.Cut(player, aim) > 0 ? null : Say("magic:shape-uncuttable");
            }

            if (mode == Mode.Bend && attr.HasAttribute(LineKey))
            {
                long id = attr.GetLong(LineKey);
                double hx = attr.GetDouble(XKey), hz = attr.GetDouble(ZKey);
                void LetGo() { attr.RemoveAttribute(LineKey); slot.MarkDirty(); }
                if (sneaking) { LetGo(); return Say("magic:shape-letgo"); }
                var held = magic.Leylines.Find(id, hx, hz);
                if (held == null || !held.Closest(hx, hz, 24, out _, out double place)) { LetGo(); return Say("magic:shape-lost"); }
                held.PointAt(place, out double px, out double pz);
                int cost = LeyShaping.BendCost(Math.Sqrt((x - px) * (x - px) + (z - pz) * (z - pz)));
                string problem = shaping.Bend(player, held, place, x, z, out var made, out bool crowded);
                if (problem != null) return Say(problem, cost, LeyText.Aspect(lang, held.Aspect), magic.Config.BendReach);
                LetGo();
                magic.Learn(player, "leyline:" + Aspects.Codes[held.Aspect], "bent", 15);
                if (made == null) return Say("magic:shape-bent", LeyText.Aspect(lang, held.Aspect)) + (crowded ? " " + Say("magic:shape-crowded") : "");
                magic.Learn(player, "nexus:minor", "made", 40);
                return Say("magic:shape-made", string.Join(", ", Array.ConvertAll(made.Aspects, a => LeyText.Aspect(lang, a))), LeyText.Direction(lang, made.X - x, made.Z - z), (int)Math.Sqrt((made.X - x) * (made.X - x) + (made.Z - z) * (made.Z - z)));
            }

            var line = shaping.LineAt(x, z, Grasp, out double at);
            if (line == null) return Say("magic:shape-noline");
            if (mode == Mode.Strengthen)
            {
                string problem = shaping.Strengthen(player, line, at);
                if (problem != null) return Say(problem, 4, LeyText.Aspect(lang, line.Aspect), magic.Config.BendReach);
                magic.Learn(player, "leyline:" + Aspects.Codes[line.Aspect], "strengthened", 10);
                return Say("magic:shape-stronger", LeyText.Aspect(lang, line.Aspect), LeyText.Round(magic.Leylines.Read(x, z).PowerPerHour));
            }
            line.PointAt(at, out double lx, out double lz);
            attr.SetLong(LineKey, line.Id);
            attr.SetDouble(XKey, lx);
            attr.SetDouble(ZKey, lz);
            slot.MarkDirty();
            return Say("magic:shape-held", LeyText.Aspect(lang, line.Aspect), magic.Config.BendReach);
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            var mode = ModeOf(inSlot.Itemstack);
            dsc.AppendLine(Lang.Get("magic:shaper-does-" + mode.ToString().ToLowerInvariant()));
            if (inSlot.Itemstack.Attributes.HasAttribute(LineKey)) dsc.AppendLine(Lang.Get("magic:shaper-holding"));
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
            => new[]
            {
                new WorldInteraction { ActionLangCode = "magic:shaper-" + ModeOf(inSlot.Itemstack).ToString().ToLowerInvariant(), MouseButton = EnumMouseButton.Right },
                new WorldInteraction { ActionLangCode = "magic:heldhelp-shapermode", HotKeyCode = "toolmodeselect", MouseButton = EnumMouseButton.None }
            }.Append(base.GetHeldInteractionHelp(inSlot));
    }
}
