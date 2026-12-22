using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace IndustryMachines
{
    /// <summary>
    /// Right click with fibre loads the machine, holding right click works it, ctrl + right click picks
    /// what to weave, and sneak + right click with an empty hand takes things out.
    /// </summary>
    public class BlockTextileMachine : Block
    {
        /// <summary>How long a client keeps going before the server's word on freshly loaded fibre has arrived.</summary>
        private const float SyncGraceSeconds = 0.5f;

        private static BlockEntityTextileMachine Machine(IWorldAccessor world, BlockSelection sel)
        {
            return sel == null ? null : world.BlockAccessor.GetBlockEntity(sel.Position) as BlockEntityTextileMachine;
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            BlockEntityTextileMachine be = Machine(world, blockSel);
            if (be == null) return base.OnBlockInteractStart(world, byPlayer, blockSel);
            if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) return false;

            bool server = world.Side == EnumAppSide.Server;
            ItemSlot hand = byPlayer.InventoryManager.ActiveHotbarSlot;
            EntityControls controls = byPlayer.Entity.Controls;

            if (controls.CtrlKey)
            {
                if (be.Choices.Count < 2) return false;
                if (server) be.NextChoice();
                return true;
            }

            if (controls.ShiftKey)
            {
                if (hand?.Empty != true || be.Inventory.Empty) return false;
                if (server) Give(world, byPlayer, be.TakeOut());
                return true;
            }

            if (hand?.Empty == false && be.Accepts(hand.Itemstack))
            {
                if (server && be.TryAdd(hand) > 0)
                {
                    world.PlaySoundAt(new AssetLocation("game:sounds/block/cloth"), blockSel.Position, 0.5, null, true, 16);
                }
                return true;
            }

            if (!be.CanWork) return false;
            be.SetWorker(byPlayer.PlayerUID, true);
            return true;
        }

        private static void Give(IWorldAccessor world, IPlayer player, ItemStack stack)
        {
            if (stack != null && !player.InventoryManager.TryGiveItemstack(stack, true))
            {
                world.SpawnItemEntity(stack, player.Entity.Pos.XYZ);
            }
        }

        public override bool OnBlockInteractStep(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            BlockEntityTextileMachine be = Machine(world, blockSel);
            EntityControls controls = byPlayer.Entity.Controls;
            if (be == null || controls.CtrlKey || controls.ShiftKey) return false;

            if (!be.CanWork) return secondsUsed < SyncGraceSeconds;
            be.SetWorker(byPlayer.PlayerUID, true);
            return true;
        }

        public override void OnBlockInteractStop(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            Machine(world, blockSel)?.SetWorker(byPlayer.PlayerUID, false);
        }

        public override bool OnBlockInteractCancel(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, EnumItemUseCancelReason cancelReason)
        {
            Machine(world, blockSel)?.SetWorker(byPlayer.PlayerUID, false);
            return true;
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            BlockEntityTextileMachine be = Machine(world, selection);
            if (be == null) return base.GetPlacedBlockInteractionHelp(world, selection, forPlayer);

            string machine = Attributes["machine"].AsString();
            return new[]
            {
                new WorldInteraction
                {
                    ActionLangCode = "industrymachines:help-load",
                    MouseButton = EnumMouseButton.Right,
                    Itemstacks = Materials(world, machine),
                    GetMatchingStacks = (wi, bs, es) => be.InputSlot.Empty ? wi.Itemstacks : null
                },
                new WorldInteraction
                {
                    ActionLangCode = "industrymachines:help-work-" + machine,
                    MouseButton = EnumMouseButton.Right,
                    ShouldApply = (wi, bs, es) => be.CanWork
                },
                new WorldInteraction
                {
                    ActionLangCode = "industrymachines:help-choose",
                    HotKeyCode = "ctrl",
                    MouseButton = EnumMouseButton.Right,
                    ShouldApply = (wi, bs, es) => be.Choices.Count > 1
                },
                new WorldInteraction
                {
                    ActionLangCode = "industrymachines:help-takeout",
                    HotKeyCode = "shift",
                    MouseButton = EnumMouseButton.Right,
                    RequireFreeHand = true,
                    ShouldApply = (wi, bs, es) => !be.Inventory.Empty
                }
            }.Append(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer));
        }

        private static ItemStack[] Materials(IWorldAccessor world, string machine)
        {
            return ObjectCacheUtil.GetOrCreate(world.Api, "industrymachines-materials-" + machine, () =>
                world.Api.ModLoader.GetModSystem<IndustryMachinesModSystem>().Recipes.For(machine)
                    .Select(r => r.Input).Distinct()
                    .Select(code => (CollectibleObject)world.GetItem(code) ?? world.GetBlock(code))
                    .Select(collectible => new ItemStack(collectible))
                    .ToArray());
        }
    }
}
