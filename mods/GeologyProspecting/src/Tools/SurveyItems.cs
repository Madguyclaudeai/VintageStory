using System.Linq;
using System.Text;
using GeologyProspecting.Prospecting;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace GeologyProspecting.Tools
{
    /// <summary>Rub it on stained rock, an indicator plant or a loose ore stone to learn what it stands for.</summary>
    public class ItemTouchstone : Item
    {
        public static bool CanTest(Block block) => block?.Code != null && (block.Attributes?["oresign"].AsBool(false) == true || block.Code.Path.StartsWith("looseores-"));

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            var block = blockSel == null ? null : byEntity.World.BlockAccessor.GetBlock(blockSel.Position);
            if (!CanTest(block))
            {
                base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
                return;
            }
            handling = EnumHandHandling.PreventDefault;
            if (!firstEvent || !((byEntity as EntityPlayer)?.Player is IServerPlayer player)) return;
            byEntity.World.PlaySoundAt(new AssetLocation("sounds/player/scrape"), blockSel.Position, 0);
            byEntity.World.Api.ModLoader.GetModSystem<ProspectingSystem>().Streak(player, blockSel.Position, block);
            DamageItem(byEntity.World, byEntity, slot, 1);
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
            => new[] { new WorldInteraction { ActionLangCode = "geologyprospecting:help-touchstone", MouseButton = EnumMouseButton.Right } }.Concat(base.GetHeldInteractionHelp(inSlot)).ToArray();
    }

    /// <summary>Hold it on the ground for a while to see the rock below, layer by layer. Better metal reaches deeper.</summary>
    public class ItemCoreDrill : Item
    {
        int Depth => Attributes["drillDepth"].AsInt(40);
        float Seconds => Attributes["drillSeconds"].AsFloat(6);

        static bool CanDrill(EntityAgent byEntity, BlockSelection sel)
        {
            if (sel == null || sel.Face != BlockFacing.UP) return false;
            var m = byEntity.World.BlockAccessor.GetBlock(sel.Position).BlockMaterial;
            return m == EnumBlockMaterial.Stone || m == EnumBlockMaterial.Ore || m == EnumBlockMaterial.Soil || m == EnumBlockMaterial.Gravel || m == EnumBlockMaterial.Sand;
        }

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            if (!CanDrill(byEntity, blockSel))
            {
                base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
                return;
            }
            handling = EnumHandHandling.PreventDefault;
            Sound(byEntity, blockSel.Position);
        }

        static void Sound(EntityAgent byEntity, BlockPos pos) => byEntity.World.PlaySoundAt(new AssetLocation("sounds/block/rock-hit-pickaxe"), pos, 0, (byEntity as EntityPlayer)?.Player);

        public override bool OnHeldInteractStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            if (!CanDrill(byEntity, blockSel)) return false;
            if (byEntity.World is IClientWorldAccessor && (int)(secondsUsed / 0.8f) != (int)((secondsUsed - 0.02f) / 0.8f)) Sound(byEntity, blockSel.Position);
            return secondsUsed < Seconds;
        }

        public override void OnHeldInteractStop(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            if (secondsUsed < Seconds - 0.2f || !CanDrill(byEntity, blockSel) || !((byEntity as EntityPlayer)?.Player is IServerPlayer player)) return;
            byEntity.World.Api.ModLoader.GetModSystem<ProspectingSystem>().Drill(player, blockSel.Position, Depth);
            DamageItem(byEntity.World, byEntity, slot, 1);
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            dsc.AppendLine(Lang.Get("geologyprospecting:drill-depth", Depth));
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
            => new[] { new WorldInteraction { ActionLangCode = "geologyprospecting:help-drill", MouseButton = EnumMouseButton.Right } }.Concat(base.GetHeldInteractionHelp(inSlot)).ToArray();
    }

    /// <summary>A sealed sample from the pick. Anyone can read it at an assay table.</summary>
    public class ItemRockSample : Item
    {
        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            string author = inSlot.Itemstack.Attributes.GetString("authorName");
            dsc.AppendLine(author == null ? Lang.Get("geologyprospecting:sample-blank") : Lang.Get("geologyprospecting:sample-by", author));
        }
    }

    /// <summary>A written set of readings. Reading it puts them on your own map.</summary>
    public class ItemSurveyReport : Item
    {
        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            if (byEntity.Controls.ShiftKey) { base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling); return; }
            handling = EnumHandHandling.PreventDefault;
            if (firstEvent && (byEntity as EntityPlayer)?.Player is IServerPlayer player) byEntity.World.Api.ModLoader.GetModSystem<ProspectingSystem>().ReadReport(player, slot.Itemstack);
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            var t = inSlot.Itemstack.Attributes;
            if (t.GetString("author") == null) return;
            dsc.AppendLine(Lang.Get("geologyprospecting:report-info", t.GetInt("count"), t.GetString("author")));
            string ores = t.GetString("ores");
            if (!string.IsNullOrEmpty(ores)) dsc.AppendLine(string.Join(", ", ores.Split(',').Select(c => Lang.Get("ore-" + c))));
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
            => new[] { new WorldInteraction { ActionLangCode = "geologyprospecting:help-report", MouseButton = EnumMouseButton.Right } }.Concat(base.GetHeldInteractionHelp(inSlot)).ToArray();
    }
}
