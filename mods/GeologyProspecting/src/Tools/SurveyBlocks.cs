using System;
using System.Linq;
using System.Text;
using GeologyProspecting.Prospecting;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace GeologyProspecting.Tools
{
    /// <summary>Shows a nearby reading to everyone who looks at it.</summary>
    public class BlockSurveyStake : Block
    {
        public override bool DoPlaceBlock(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ItemStack byItemStack)
        {
            bool ok = base.DoPlaceBlock(world, byPlayer, blockSel, byItemStack);
            if (ok && byPlayer is IServerPlayer player) world.BlockAccessor.GetBlockEntity<BlockEntitySurveyStake>(blockSel.Position)?.Write(player, false);
            return ok;
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            var be = world.BlockAccessor.GetBlockEntity<BlockEntitySurveyStake>(blockSel.Position);
            if (be == null) return base.OnBlockInteractStart(world, byPlayer, blockSel);
            if (byPlayer is IServerPlayer player && world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) be.Write(player, true);
            return true;
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
            => new[] { new WorldInteraction { ActionLangCode = "geologyprospecting:help-stake", MouseButton = EnumMouseButton.Right } }.Concat(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer)).ToArray();
    }

    public class BlockEntitySurveyStake : BlockEntity
    {
        const double Range = 12;
        string author, ores;
        float[] strengths = Array.Empty<float>();

        /// <summary>Copies the closest reading this player knows onto the stake.</summary>
        public void Write(IServerPlayer player, bool complain)
        {
            var s = Api.ModLoader.GetModSystem<ProspectingSystem>().Store.Nearest(player, Pos.ToVec3d().Add(0.5, 0, 0.5), Range);
            if (s == null)
            {
                if (complain) ProspectingSystem.Tell(player, Lang.GetL(player.LanguageCode, "geologyprospecting:stake-none", (int)Range));
                return;
            }
            var top = s.Reading.OreReadings.Where(o => o.Value.TotalFactor > ProspectingSystem.Faint).OrderByDescending(o => o.Value.TotalFactor).Take(6).ToList();
            author = s.AuthorName;
            ores = string.Join(",", top.Select(o => o.Key));
            strengths = top.Select(o => (float)o.Value.TotalFactor).ToArray();
            MarkDirty(true);
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            if (author == null) return;
            tree.SetString("author", author);
            tree.SetString("ores", ores);
            tree["strengths"] = new FloatArrayAttribute(strengths);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldAccessForResolve)
        {
            base.FromTreeAttributes(tree, worldAccessForResolve);
            author = tree.GetString("author");
            ores = tree.GetString("ores");
            strengths = (tree["strengths"] as FloatArrayAttribute)?.value ?? Array.Empty<float>();
        }

        static readonly string[] Words = { "verypoor", "poor", "decent", "high", "veryhigh", "ultrahigh" };

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);
            if (author == null) { dsc.AppendLine(Lang.Get("geologyprospecting:stake-blank")); return; }
            dsc.AppendLine(Lang.Get("geologyprospecting:stake-by", author));
            var codes = string.IsNullOrEmpty(ores) ? Array.Empty<string>() : ores.Split(',');
            if (codes.Length == 0) dsc.AppendLine(Lang.Get("propick-noreading"));
            for (int i = 0; i < codes.Length && i < strengths.Length; i++)
                dsc.AppendLine(Lang.Get("ore-" + codes[i]) + ": " + Lang.Get("propick-density-" + Words[GameMath.Clamp((int)(strengths[i] * 7.5f), 0, 5)]));
        }
    }

    /// <summary>Strike one with a hammer and the ground between it and the other rods rings. Better with someone listening at the far end.</summary>
    public class BlockSoundingRod : Block
    {
        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            var be = world.BlockAccessor.GetBlockEntity<BlockEntitySoundingRod>(blockSel.Position);
            if (be == null) return base.OnBlockInteractStart(world, byPlayer, blockSel);
            var slot = byPlayer.InventoryManager.ActiveHotbarSlot;
            bool strike = slot?.Itemstack?.Collectible.GetTool(slot) == EnumTool.Hammer;
            if (!(byPlayer is IServerPlayer player)) return true;
            if (!strike) { be.Listen(player); return true; }
            if (!be.TryStrike()) return true;
            world.PlaySoundAt(new AssetLocation("sounds/effect/anvilhit1"), blockSel.Position, 0, null, true, 48);
            slot.Itemstack.Collectible.DamageItem(world, byPlayer.Entity, slot, 1);
            world.Api.ModLoader.GetModSystem<ProspectingSystem>().Strike(player, be);
            return true;
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer) => new[]
        {
            new WorldInteraction { ActionLangCode = "geologyprospecting:help-listen", MouseButton = EnumMouseButton.Right },
            new WorldInteraction { ActionLangCode = "geologyprospecting:help-strike", MouseButton = EnumMouseButton.Right }
        }.Concat(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer)).ToArray();
    }

    public class BlockEntitySoundingRod : BlockEntity
    {
        const int ListenMs = 60000, StrikeMs = 2000;
        long listeningUntil, lastStrike = -StrikeMs;
        public string ListenerUid { get; private set; }

        /// <summary>Someone put their ear to this rod within the last minute and is still beside it.</summary>
        public bool IsListening => Api.World.ElapsedMilliseconds < listeningUntil
            && Api.World.PlayerByUid(ListenerUid)?.Entity is EntityPlayer e && e.Pos.DistanceTo(Pos.ToVec3d()) < 8;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side == EnumAppSide.Server) api.ModLoader.GetModSystem<ProspectingSystem>().AddRod(this);
        }

        public void Listen(IServerPlayer player)
        {
            ListenerUid = player.PlayerUID;
            listeningUntil = Api.World.ElapsedMilliseconds + ListenMs;
            ProspectingSystem.Tell(player, Lang.GetL(player.LanguageCode, "geologyprospecting:sounding-listening"));
        }

        public bool TryStrike()
        {
            if (Api.World.ElapsedMilliseconds - lastStrike < StrikeMs) return false;
            lastStrike = Api.World.ElapsedMilliseconds;
            return true;
        }

        void Forget() { if (Api?.Side == EnumAppSide.Server) Api.ModLoader.GetModSystem<ProspectingSystem>().RemoveRod(this); }
        public override void OnBlockRemoved() { Forget(); base.OnBlockRemoved(); }
        public override void OnBlockUnloaded() { Forget(); base.OnBlockUnloaded(); }
    }

    /// <summary>Reads sealed samples in full, and turns parchment into survey reports.</summary>
    public class BlockAssayTable : Block
    {
        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            var slot = byPlayer.InventoryManager.ActiveHotbarSlot;
            bool sample = slot?.Itemstack?.Collectible is ItemRockSample, paper = slot?.Itemstack?.Collectible.Code.Path == "paper-parchment";
            if (!sample && !paper) return base.OnBlockInteractStart(world, byPlayer, blockSel);
            if (!(byPlayer is IServerPlayer player)) return true;
            if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) return false;
            var system = world.Api.ModLoader.GetModSystem<ProspectingSystem>();
            if (sample)
            {
                if (!system.Assay(player, slot.Itemstack)) return true;
                slot.TakeOut(1);
                slot.MarkDirty();
                return true;
            }
            var report = system.WriteReport(player, blockSel.Position);
            if (report == null) return true;
            slot.TakeOut(1);
            slot.MarkDirty();
            if (!player.InventoryManager.TryGiveItemstack(report, true)) world.SpawnItemEntity(report, blockSel.Position.ToVec3d().Add(0.5, 1.2, 0.5));
            return true;
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer) => new[]
        {
            new WorldInteraction { ActionLangCode = "geologyprospecting:help-assay", MouseButton = EnumMouseButton.Right },
            new WorldInteraction { ActionLangCode = "geologyprospecting:help-write", MouseButton = EnumMouseButton.Right }
        }.Concat(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer)).ToArray();
    }
}
