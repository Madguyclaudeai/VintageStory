using System;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Sawmill
{
    public class BlockEntitySawmill : BlockEntityOpenableContainer
    {
        /// <summary>Below this the axle counts as standing still.</summary>
        private const float MinSpeed = 0.01f;

        private static readonly SimpleParticleProperties Sawdust = new SimpleParticleProperties(
            1, 2, ColorUtil.ToRgba(255, 214, 178, 121), new Vec3d(), new Vec3d(),
            new Vec3f(-0.25f, -0.1f, -0.25f), new Vec3f(0.25f, 0.2f, 0.25f), 0.8f, 1f, 0.05f, 0.15f, EnumParticleModel.Cube);

        private readonly InventorySawmill inventory;
        private BEBehaviorMPSawmill mech;
        private SawmillModSystem mod;
        private SawmillRenderer renderer;
        private ILoadedSound sound;
        private GuiDialogBlockEntityQuern dialog;
        private bool outputBlocked;

        /// <summary>Seconds of sawing done on the current log, at speed 1.</summary>
        public float SawTime { get; private set; }

        public override InventoryBase Inventory => inventory;
        public override string InventoryClassName => "sawmill";

        public ItemSlot InputSlot => inventory[0];
        public ItemSlot OutputSlot => inventory[1];
        public float Speed => mech?.TrueSpeed ?? 0;
        public SawCut CurrentCut => mod?.Cuts?.Find(InputSlot.Itemstack);

        public bool IsCutting => !outputBlocked && Speed > MinSpeed && CurrentCut != null;

        /// <summary>0 to 1 through the current log.</summary>
        public float Progress => CurrentCut is SawCut cut ? GameMath.Clamp(SawTime / cut.Seconds, 0, 1) : 0;

        private BlockFacing OutputFace => (Block as BlockSawmill)?.OutputFace ?? BlockFacing.NORTH;

        public BlockEntitySawmill()
        {
            inventory = new InventorySawmill(null, null);
            inventory.SlotModified += OnSlotModified;
        }

        public override void Initialize(ICoreAPI api)
        {
            mod = api.ModLoader.GetModSystem<SawmillModSystem>();
            mech = GetBehavior<BEBehaviorMPSawmill>();
            inventory.OutputFace = OutputFace;

            base.Initialize(api);

            if (api is ICoreClientAPI capi)
            {
                renderer = new SawmillRenderer(capi, this, mech);
                RegisterGameTickListener(ClientTick, 100);
            }
            else
            {
                RegisterGameTickListener(ServerTick, 100);
                RegisterGameTickListener(_ => SyncProgress(), 500);
                RegisterGameTickListener(_ => PassOnTimber(), 250);
            }
        }

        #region Sawing

        private void ServerTick(float dt)
        {
            SawCut cut = CurrentCut;
            if (cut == null || Speed <= MinSpeed) return;

            if (SawTime < cut.Seconds) SawTime += dt * Speed;
            if (SawTime < cut.Seconds) return;

            // The log is cut, but it only leaves once the timber has somewhere to go.
            bool placed = TryOutput(cut.Output.Clone());
            if (placed)
            {
                SawTime = 0;
                InputSlot.TakeOut(1);
                InputSlot.MarkDirty();
            }
            if (outputBlocked == placed)
            {
                outputBlocked = !placed;
                MarkDirty();
            }
        }

        /// <summary>
        /// Container in front first, then the output slot, then onto the ground in front.
        /// All or nothing, so that a log never gives only part of its timber.
        /// </summary>
        private bool TryOutput(ItemStack timber)
        {
            int total = timber.StackSize;
            var source = new DummySlot(timber);
            PushIntoContainer(source);
            if (source.Empty) return true;

            if (RoomInOutput(source.Itemstack) >= source.StackSize)
            {
                // Set directly: output slots refuse everything that is put in the normal way.
                if (OutputSlot.Empty) OutputSlot.Itemstack = source.Itemstack;
                else OutputSlot.Itemstack.StackSize += source.StackSize;
                OutputSlot.MarkDirty();
                return true;
            }

            // If the container took part of it, the rest has to go somewhere now.
            return DropInFront(source.Itemstack, source.StackSize < total);
        }

        private int RoomInOutput(ItemStack stack)
        {
            if (OutputSlot.Empty) return stack.Collectible.MaxStackSize;
            return stack.Collectible.GetMergableQuantity(OutputSlot.Itemstack, stack, EnumMergePriority.AutoMerge);
        }

        /// <summary>Chutes and hoppers are left out: they carry one thing at a time, see <see cref="PushIntoChute"/>.</summary>
        private void PushIntoContainer(ItemSlot source)
        {
            BlockPos front = Pos.AddCopy(OutputFace);
            var container = Api.World.BlockAccessor.GetBlock(front).GetBlockEntity<BlockEntityContainer>(front);
            if (container == null || container is BlockEntityItemFlow) return;

            // A stack can span two slots of the container, so ask again while something moves.
            while (!source.Empty)
            {
                ItemSlot target = container.Inventory.GetAutoPushIntoSlot(OutputFace.Opposite, source);
                if (target == null || source.TryPutInto(Api.World, target, source.StackSize) == 0) break;
                target.MarkDirty();
                container.MarkDirty();
            }
        }

        /// <summary>What waits in the mill goes on to a container in front, or a chute or hopper in front or below.</summary>
        private void PassOnTimber()
        {
            if (OutputSlot.Empty) return;
            int before = OutputSlot.StackSize;
            PushIntoContainer(OutputSlot);
            PushIntoChute(OutputFace);
            PushIntoChute(BlockFacing.DOWN);
            if (OutputSlot.StackSize == before) return;
            OutputSlot.MarkDirty();
            MarkDirty();
        }

        /// <summary>
        /// Only chutes that point down pull by themselves. A chute lying flat and a hopper wait to be given something.
        /// </summary>
        private void PushIntoChute(BlockFacing face)
        {
            if (OutputSlot.Empty || Api.World.BlockAccessor.GetBlockEntity(Pos.AddCopy(face)) is not BlockEntityItemFlow chute) return;

            ItemSlot target = chute.Inventory.GetAutoPushIntoSlot(face.Opposite, OutputSlot);
            if (target == null || !target.Empty || OutputSlot.TryPutInto(Api.World, target, 1) == 0) return;

            // The same notes chutes leave for each other, so the item keeps going the way it came.
            target.Itemstack.Attributes.SetInt("chuteQHTravelled", face.IsHorizontal ? 1 : 0);
            target.Itemstack.Attributes.SetInt("chuteDir", face.Index);
            target.MarkDirty();
            chute.MarkDirty();
        }

        private bool DropInFront(ItemStack stack, bool force)
        {
            BlockPos front = Pos.AddCopy(OutputFace);
            if (!force && Api.World.BlockAccessor.GetBlock(front).Replaceable < 6000) return false;

            Vec3f n = OutputFace.Normalf;
            Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5 + n.X * 0.7, 0.5, 0.5 + n.Z * 0.7), new Vec3d(n.X * 0.03, 0, n.Z * 0.03));
            return true;
        }

        private float syncedSawTime;

        private void SyncProgress()
        {
            if (syncedSawTime == SawTime) return;
            syncedSawTime = SawTime;
            MarkDirty();
        }

        private void OnSlotModified(int slotId)
        {
            if (Api == null) return;
            if (slotId == 0 && InputSlot.Empty) SawTime = 0;
            if (Api.Side == EnumAppSide.Server) MarkDirty();
            else renderer?.SetLog(InputSlot.Itemstack);
        }

        #endregion

        #region Client

        private void ClientTick(float dt)
        {
            bool cutting = IsCutting;
            UpdateSound(cutting);
            if (!cutting) return;

            // Between synced updates, so the log glides instead of stepping.
            if (CurrentCut is SawCut cut) SawTime = Math.Min(cut.Seconds, SawTime + dt * Speed);
            dialog?.Update(SawTime, CurrentCut?.Seconds ?? 1);

            Sawdust.MinPos.Set(Pos.X + 0.42, Pos.Y + 0.65, Pos.Z + 0.42);
            Sawdust.AddPos.Set(0.16, 0.05, 0.16);
            Sawdust.AddQuantity = 4 * Math.Min(1.5f, Speed);
            Api.World.SpawnParticles(Sawdust);
        }

        /// <summary>
        /// The chunk mesh holds the still parts only. The block's own shape is the whole machine, for the inventory.
        /// </summary>
        public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
        {
            base.OnTesselation(mesher, tesselator);

            MeshData frame = ObjectCacheUtil.GetOrCreate(Api, "sawmill-frame-" + OutputFace.Code, () =>
            {
                Shape shape = Shape.TryGet(Api, "sawmill:shapes/block/sawmill-frame.json");
                tesselator.TesselateShape(Block, shape, out MeshData mesh, new Vec3f(0, Block.Shape.rotateY, 0));
                return mesh;
            });
            mesher.AddMeshData(frame);
            return true;
        }

        private void UpdateSound(bool on)
        {
            if (!on)
            {
                StopSound();
                return;
            }
            if (sound == null)
            {
                sound = ((ICoreClientAPI)Api).World.LoadSound(new SoundParams
                {
                    Location = new AssetLocation("sounds/block/quern.ogg"),
                    ShouldLoop = true,
                    Position = Pos.ToVec3f().Add(0.5f, 0.5f, 0.5f),
                    DisposeOnFinish = false,
                    Volume = 0.5f
                });
                sound?.Start();
            }
            sound?.SetPitch(GameMath.Clamp(0.7f + Speed * 0.6f, 0.7f, 1.6f));
        }

        private void StopSound()
        {
            sound?.Stop();
            sound?.Dispose();
            sound = null;
        }

        public override bool OnPlayerRightClick(IPlayer byPlayer, BlockSelection blockSel)
        {
            if (Api is ICoreClientAPI capi)
            {
                toggleInventoryDialogClient(byPlayer, () =>
                {
                    // The quern's dialog is exactly this: one slot in, a progress arrow, one slot out.
                    dialog = new GuiDialogBlockEntityQuern(Lang.Get("sawmill:dialog-title"), Inventory, Pos, capi);
                    dialog.Update(SawTime, CurrentCut?.Seconds ?? 1);
                    return dialog;
                });
            }
            return true;
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);

            if (InputSlot.Empty) dsc.AppendLine(Lang.Get("sawmill:info-empty"));
            else
            {
                dsc.AppendLine(Lang.Get("sawmill:info-input", InputSlot.StackSize, InputSlot.GetStackName()));
                if (outputBlocked) dsc.AppendLine(Lang.Get("sawmill:info-blocked"));
                else if (Speed <= MinSpeed) dsc.AppendLine(Lang.Get("sawmill:info-nopower"));
                else dsc.AppendLine(Lang.Get("sawmill:info-progress", (int)(Progress * 100)));
            }
            if (!OutputSlot.Empty) dsc.AppendLine(Lang.Get("sawmill:info-output", OutputSlot.StackSize, OutputSlot.GetStackName()));
        }

        #endregion

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            if (Api != null) inventory.AfterBlocksLoaded(Api.World);

            SawTime = tree.GetFloat("sawTime");
            outputBlocked = tree.GetBool("outputBlocked");

            if (Api?.Side == EnumAppSide.Client)
            {
                renderer?.SetLog(InputSlot.Itemstack);
                dialog?.Update(SawTime, CurrentCut?.Seconds ?? 1);
            }
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetFloat("sawTime", SawTime);
            tree.SetBool("outputBlocked", outputBlocked);
        }

        public override void OnBlockRemoved()
        {
            base.OnBlockRemoved();
            DisposeClient();
        }

        public override void OnBlockUnloaded()
        {
            base.OnBlockUnloaded();
            DisposeClient();
        }

        private void DisposeClient()
        {
            StopSound();
            renderer?.Dispose();
            renderer = null;
        }
    }
}
