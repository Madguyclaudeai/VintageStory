using System;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SawmillRebuild
{
    public enum MillState { NoLog, NoAxle, Still, Full, Sawing }

    public class BlockEntitySawmill : BlockEntityOpenableContainer
    {
        // A network that has stalled still creeps a little. Slower than this counts as standing still.
        const float minSpeed = 0.001f;
        const int freeToFall = 6000;

        readonly InventoryGeneric inventory;
        BEBehaviorSawmillPower power;
        SawRecipes recipes;
        // Sawn, but not put anywhere yet. Only used if a chest takes less than it seemed to have room for.
        ItemStack leftover;
        AssetLocation sawingCode;
        float syncIn;
        SawmillRenderer renderer;
        SawmillDialog dialog;
        ILoadedSound sound;

        /// <summary>How far the log is, 0 to 1.</summary>
        public float Progress { get; private set; }
        public MillState State { get; private set; } = MillState.NoLog;
        public ItemSlot InputSlot => inventory[0];
        public ItemSlot OutputSlot => inventory[1];
        public BlockFacing Front => (Block as BlockSawmill)?.Front ?? BlockFacing.NORTH;
        public float Speed => power?.Network == null ? 0 : power.TrueSpeed;
        public float ShaftAngle => power?.AngleRad ?? 0;

        public override InventoryBase Inventory => inventory;
        public override string InventoryClassName => "sawmillrebuild";

        public BlockEntitySawmill()
        {
            inventory = new InventoryGeneric(2, null, null, (id, inv) => id == 0 ? new ItemSlotSawable(inv, this) : new ItemSlotOutput(inv));
            inventory.OnGetAutoPushIntoSlot = (face, from) => face != Front && face != BlockFacing.DOWN && CanSaw(from.Itemstack) ? InputSlot : null;
            inventory.OnGetAutoPullFromSlot = face => face == Front || face == BlockFacing.DOWN ? OutputSlot : null;
            inventory.SlotModified += onSlotModified;
        }

        public bool CanSaw(ItemStack stack) => find(stack) != null;

        SawResult find(ItemStack stack) => (recipes ??= Api?.ModLoader.GetModSystem<SawmillModSystem>()?.Recipes)?.Find(stack);

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            power = GetBehavior<BEBehaviorSawmillPower>();
            if (api is ICoreClientAPI capi)
            {
                renderer = new SawmillRenderer(capi, this);
                RegisterGameTickListener(clientTick, 100);
            }
            else
            {
                sawingCode = InputSlot.Itemstack?.Collectible?.Code;
                RegisterGameTickListener(sawTick, 100);
                RegisterGameTickListener(_ => unload(), 250);
            }
        }

        // ---- Sawing (server) ----

        void sawTick(float dt)
        {
            MillState before = State;
            SawResult result = find(InputSlot.Itemstack);
            State = result == null ? MillState.NoLog : Speed < minSpeed ? (hasAxle() ? MillState.Still : MillState.NoAxle) : !hasRoomFor(result.Output) ? MillState.Full : MillState.Sawing;
            power?.SetSawing(State == MillState.Sawing);

            if (State == MillState.Sawing)
            {
                Progress += dt * Speed / result.Seconds;
                if (Progress >= 1)
                {
                    Progress = 0;
                    // The planks are made first and the log is taken after, so nothing gets lost on the way.
                    leftover = result.Output.Clone();
                    InputSlot.TakeOut(1);
                    placeLeftover();
                    InputSlot.MarkDirty();
                    MarkDirty();
                }
            }

            syncIn -= dt;
            if (before != State || State == MillState.Sawing && syncIn <= 0)
            {
                syncIn = 0.5f;
                MarkDirty();
            }
        }

        bool hasAxle() => Block is BlockSawmill block && BlockSawmill.FindAxle(Api.World, Pos, block, face => face.Axis != Front.Axis) != null;

        bool frontLoaded(out BlockPos pos)
        {
            pos = Pos.AddCopy(Front);
            return Api.World.BlockAccessor.GetChunkAtBlockPos(pos) != null;
        }

        bool frontIsOpen(BlockPos pos)
        {
            Block block = Api.World.BlockAccessor.GetBlock(pos);
            if (block.Replaceable >= freeToFall) return true;
            Cuboidf[] boxes = block.GetCollisionBoxes(Api.World.BlockAccessor, pos);
            return boxes == null || boxes.Length == 0;
        }

        // A chest, or anything else that keeps items. Chutes are left out: they carry things on, one at a time.
        BlockEntityContainer chestInFront(BlockPos pos)
        {
            var container = Api.World.BlockAccessor.GetBlock(pos).GetBlockEntity<BlockEntityContainer>(pos);
            return container is BlockEntityItemFlow or BlockEntitySawmill ? null : container;
        }

        static int roomIn(ItemSlot slot, ItemStack stack)
        {
            if (slot.Empty) return Math.Min(slot.MaxSlotStackSize, stack.Collectible.MaxStackSize);
            return Math.Max(0, slot.Itemstack.Collectible.GetMergableQuantity(slot.Itemstack, stack, EnumMergePriority.AutoMerge));
        }

        bool hasRoomFor(ItemStack stack)
        {
            if (leftover != null || !frontLoaded(out BlockPos front)) return false;
            if (frontIsOpen(front)) return true;

            int room = roomIn(OutputSlot, stack);
            if (chestInFront(front)?.Inventory is InventoryBase chest)
            {
                var from = new DummySlot(stack.Clone());
                if (chest.GetAutoPushIntoSlot(Front.Opposite, from) != null)
                {
                    foreach (ItemSlot slot in chest) if (slot.CanHold(from)) room += roomIn(slot, stack);
                }
            }
            return room >= stack.StackSize;
        }

        // Chest first, then the mill itself, then the ground in front.
        void placeLeftover()
        {
            if (leftover == null || !frontLoaded(out BlockPos front)) return;
            var from = new DummySlot(leftover);

            pushToChest(from, front);
            if (!from.Empty)
            {
                int amount = Math.Min(from.StackSize, roomIn(OutputSlot, from.Itemstack));
                if (amount > 0)
                {
                    if (OutputSlot.Empty) OutputSlot.Itemstack = from.TakeOut(amount);
                    else { OutputSlot.Itemstack.StackSize += amount; from.TakeOut(amount); }
                    OutputSlot.MarkDirty();
                }
            }
            if (!from.Empty && frontIsOpen(front))
            {
                Vec3d at = Pos.ToVec3d().Add(0.5 + Front.Normalf.X * 0.7, 0.6, 0.5 + Front.Normalf.Z * 0.7);
                Api.World.SpawnItemEntity(from.Itemstack.Clone(), at, new Vec3d(Front.Normalf.X * 0.03, 0, Front.Normalf.Z * 0.03));
                from.Itemstack = null;
            }
            leftover = from.Empty ? null : from.Itemstack;
        }

        bool pushToChest(ItemSlot from, BlockPos front)
        {
            BlockEntityContainer chest = chestInFront(front);
            bool moved = false;
            for (int i = 0; chest != null && !from.Empty && i < 100; i++)
            {
                ItemSlot into = chest.Inventory.GetAutoPushIntoSlot(Front.Opposite, from);
                if (into == null) break;
                var op = new ItemStackMoveOperation(Api.World, EnumMouseButton.Left, 0, EnumMergePriority.AutoMerge, from.StackSize);
                if (from.TryPutInto(into, ref op) <= 0) break;
                into.MarkDirty();
                moved = true;
            }
            if (moved) chest.MarkDirty();
            return moved;
        }

        // Every quarter second: what waits in the mill goes on to a chest or a chute.
        void unload()
        {
            if (leftover != null) { placeLeftover(); MarkDirty(); }
            if (OutputSlot.Empty || !frontLoaded(out BlockPos front)) return;

            if (pushToChest(OutputSlot, front) || pushToChute(front, Front) || pushToChute(Pos.DownCopy(), BlockFacing.DOWN))
            {
                OutputSlot.MarkDirty();
                MarkDirty();
            }
        }

        // Some chutes pull and others, like the straight one lying flat, wait to be given something.
        bool pushToChute(BlockPos pos, BlockFacing face)
        {
            if (OutputSlot.Empty || Api.World.BlockAccessor.GetBlockEntity(pos) is not BlockEntityItemFlow chute) return false;
            ItemSlot into = chute.Inventory.GetAutoPushIntoSlot(face.Opposite, OutputSlot);
            if (into == null || !into.Empty) return false;
            var op = new ItemStackMoveOperation(Api.World, EnumMouseButton.Left, 0, EnumMergePriority.DirectMerge, 1);
            if (OutputSlot.TryPutInto(into, ref op) <= 0) return false;
            into.Itemstack.Attributes.SetInt("chuteQHTravelled", face.IsHorizontal ? 1 : 0);
            into.Itemstack.Attributes.SetInt("chuteDir", face.Index);
            into.MarkDirty();
            chute.MarkDirty();
            return true;
        }

        void onSlotModified(int slot)
        {
            if (slot != 0 || Api == null) return;
            AssetLocation now = InputSlot.Itemstack?.Collectible?.Code;
            if (Api.Side == EnumAppSide.Server)
            {
                if (now == null || now != sawingCode) Progress = 0;
                sawingCode = now;
                MarkDirty();
            }
        }

        // ---- What the player sees (client) ----

        void clientTick(float dt)
        {
            bool sawing = State == MillState.Sawing && Speed >= minSpeed;
            if (sawing)
            {
                // Moves on by itself between two messages of the server.
                SawResult result = find(InputSlot.Itemstack);
                if (result != null) Progress = Math.Min(0.999f, Progress + dt * Speed / result.Seconds);
                SawmillEffects.SpawnDust((ICoreClientAPI)Api, Pos, Front, InputSlot.Itemstack, Speed);
            }
            dialog?.Update(Progress);

            if (sawing && sound == null)
            {
                sound = ((IClientWorldAccessor)Api.World).LoadSound(new SoundParams
                {
                    Location = new AssetLocation("sawmillrebuild", "sounds/sawing.ogg"),
                    ShouldLoop = true,
                    Position = Pos.ToVec3f().Add(0.5f, 0.6f, 0.5f),
                    DisposeOnFinish = false,
                    Volume = 0.6f,
                    Range = 20
                });
                sound?.Start();
            }
            // The recording is made for normal speed.
            if (sawing) sound?.SetPitch(GameMath.Clamp(Speed, 0.4f, 1.6f));
            else stopSound();
        }

        void stopSound()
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
                    dialog = new SawmillDialog(Lang.Get("sawmillrebuild:window-title"), Inventory, Pos, capi);
                    dialog.OnClosed += () => dialog = null;
                    dialog.Update(Progress);
                    return dialog;
                });
            }
            return true;
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            foreach (BlockEntityBehavior behavior in Behaviors) behavior.GetBlockInfo(forPlayer, dsc);

            if (InputSlot.Empty && OutputSlot.Empty) dsc.AppendLine(Lang.Get("sawmillrebuild:info-empty"));
            if (!InputSlot.Empty) dsc.AppendLine(Lang.Get("sawmillrebuild:info-in", InputSlot.StackSize, InputSlot.GetStackName()));
            if (!OutputSlot.Empty) dsc.AppendLine(Lang.Get("sawmillrebuild:info-out", OutputSlot.StackSize, OutputSlot.GetStackName()));

            int percent = (int)(Progress * 100);
            if (State == MillState.Sawing) dsc.AppendLine(Lang.Get("sawmillrebuild:info-sawing", percent));
            else
            {
                if (percent > 0) dsc.AppendLine(Lang.Get("sawmillrebuild:info-waiting", percent));
                dsc.AppendLine(Lang.Get("sawmillrebuild:stop-" + State.ToString().ToLowerInvariant()));
            }
        }

        // ---- Saving ----

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetFloat("progress", Progress);
            tree.SetInt("state", (int)State);
            tree.SetItemstack("leftover", leftover);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            Progress = tree.GetFloat("progress");
            State = (MillState)tree.GetInt("state");
            leftover = tree.GetItemstack("leftover");
            if (leftover?.ResolveBlockOrItem(worldForResolving) == false) leftover = null;
            renderer?.InputChanged();
        }

        public override void OnBlockBroken(IPlayer byPlayer = null)
        {
            if (Api.Side == EnumAppSide.Server && leftover != null) Api.World.SpawnItemEntity(leftover, Pos.ToVec3d().Add(0.5, 0.5, 0.5));
            leftover = null;
            base.OnBlockBroken(byPlayer);
        }

        protected override void Dispose()
        {
            base.Dispose();
            stopSound();
            renderer?.Dispose();
            renderer = null;
        }
    }

    /// <summary>Only takes what the mill can saw.</summary>
    public class ItemSlotSawable : ItemSlot
    {
        readonly BlockEntitySawmill mill;

        public ItemSlotSawable(InventoryBase inventory, BlockEntitySawmill mill) : base(inventory) => this.mill = mill;

        public override bool CanHold(ItemSlot sourceSlot) => mill.CanSaw(sourceSlot.Itemstack) && base.CanHold(sourceSlot);

        public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge) => mill.CanSaw(sourceSlot.Itemstack) && base.CanTakeFrom(sourceSlot, priority);
    }
}
