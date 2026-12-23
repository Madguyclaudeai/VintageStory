using System;
using GeologyProspecting.Prospecting;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace GeologyProspecting.Tools
{
    /// <summary>The prospecting pick, reading ore that is really there. Three modes: survey, close-up, and a sealed sample for the assay table.</summary>
    public class ItemSurveyPick : ItemProspectingPick
    {
        const int Survey = 0, CloseUp = 1, Sample = 2;
        SkillItem[] modes;

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            modes = ObjectCacheUtil.GetOrCreate(api, "geologyprospecting-pickmodes", () =>
            {
                var m = new[]
                {
                    new SkillItem { Code = new AssetLocation("geologyprospecting", "survey"), Name = Lang.Get("geologyprospecting:mode-survey") },
                    new SkillItem { Code = new AssetLocation("geologyprospecting", "closeup"), Name = Lang.Get("geologyprospecting:mode-closeup") },
                    new SkillItem { Code = new AssetLocation("geologyprospecting", "sample"), Name = Lang.Get("geologyprospecting:mode-sample") }
                };
                if (api is ICoreClientAPI capi)
                {
                    m[Survey].WithIcon(capi, capi.Gui.LoadSvgWithPadding(new AssetLocation("textures/icons/heatmap.svg"), 48, 48, 5, ColorUtil.WhiteArgb));
                    m[CloseUp].WithIcon(capi, capi.Gui.LoadSvgWithPadding(new AssetLocation("textures/icons/rocks.svg"), 48, 48, 5, ColorUtil.WhiteArgb));
                    m[Sample].WithIcon(capi, capi.Gui.LoadSvgWithPadding(new AssetLocation("geologyprospecting", "textures/icons/sample.svg"), 48, 48, 5, ColorUtil.WhiteArgb));
                    foreach (var mode in m) mode.TexturePremultipliedAlpha = false;
                }
                return m;
            });
        }

        public override void OnUnloaded(ICoreAPI api)
        {
            base.OnUnloaded(api);
            foreach (var m in modes ?? Array.Empty<SkillItem>()) m?.Dispose();
            modes = null;
            ObjectCacheUtil.Delete(api, "geologyprospecting-pickmodes");
        }

        public override SkillItem[] GetToolModes(ItemSlot slot, IClientPlayer forPlayer, BlockSelection blockSel) => modes;

        public override int GetToolMode(ItemSlot slot, IPlayer byPlayer, BlockSelection blockSel) => GameMath.Clamp(slot.Itemstack.Attributes.GetInt("toolMode"), 0, Sample);

        public override bool OnBlockBrokenWith(IWorldAccessor world, Entity byEntity, ItemSlot itemslot, BlockSelection blockSel, float dropQuantityMultiplier = 1)
        {
            var player = (byEntity as EntityPlayer)?.Player;
            int mode = GetToolMode(itemslot, player, blockSel);
            var block = world.BlockAccessor.GetBlock(blockSel.Position);
            bool rock = block.BlockMaterial == EnumBlockMaterial.Ore || block.BlockMaterial == EnumBlockMaterial.Stone;
            var pos = blockSel.Position.Copy();
            block.OnBlockBroken(world, pos, player, rock ? 0 : 1);

            if (block.Attributes?["propickable"].AsBool(false) == true && player is IServerPlayer splayer)
            {
                var system = world.Api.ModLoader.GetModSystem<ProspectingSystem>();
                switch (mode)
                {
                    case CloseUp when system.Config.CloseUpRange > 0: system.CloseUp(splayer, pos); break;
                    case Sample:
                        var stack = system.MakeSample(splayer, pos);
                        if (stack != null && !splayer.InventoryManager.TryGiveItemstack(stack, true)) world.SpawnItemEntity(stack, pos.ToVec3d().Add(0.5, 0.5, 0.5));
                        break;
                    default: system.TakeSurvey(splayer, pos); break;
                }
            }
            if (DamagedBy != null && Array.IndexOf(DamagedBy, EnumItemDamageSource.BlockBreaking) >= 0) DamageItem(world, byEntity, itemslot, mode == CloseUp ? 2 : 1);
            return true;
        }
    }
}
