using System;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace SmithingExpansion
{
    /// <summary>
    /// Turns metal stock into another shape while its axle turns, or while someone cranks it if it has a crank.
    /// What it makes is set by its profile, see <see cref="FormingRecipes"/>.
    /// </summary>
    public class BlockEntityFormingMachine : BlockEntityContainer
    {
        /// <summary>Below this the axle counts as standing still.</summary>
        private const float MinSpeed = 0.01f;

        private readonly InventoryFormingMachine inventory;
        private BEBehaviorMPForming mech;
        private SmithingExpansionModSystem mod;
        private FormingMachineRenderer renderer;
        private ILoadedSound sound;

        private string profile;
        private string crankedBy;
        private bool outputBlocked;
        private float syncedWorkTime;

        /// <summary>Seconds of work done on the current piece, at speed 1.</summary>
        public float WorkTime { get; private set; }

        public override InventoryBase Inventory => inventory;
        public override string InventoryClassName => "formingmachine";

        public ItemSlot InputSlot => inventory[0];
        public ItemSlot OutputSlot => inventory[1];

        private BlockFormingMachine MachineBlock => Block as BlockFormingMachine;
        public BlockFacing OutputFace => MachineBlock?.OutputFace ?? BlockFacing.NORTH;
        public BEBehaviorMPForming Mech => mech;

        public bool IsCranked => crankedBy != null;
        public float Speed => Math.Max(mech?.TrueSpeed ?? 0, IsCranked ? MachineBlock?.HandSpeed ?? 0 : 0);

        public bool HasChoice => mod?.Forming.Profiles(MachineBlock?.Machine).Length > 1;

        public string Profile
        {
            get
            {
                var all = mod?.Forming.Profiles(MachineBlock?.Machine);
                if (all == null || all.Length == 0) return null;
                return profile != null && all.Contains(profile) ? profile : all[0];
            }
        }

        public FormingRecipe CurrentRecipe => mod?.Forming.Find(MachineBlock?.Machine, Profile, InputSlot.Itemstack);

        private bool HasEnoughStock => CurrentRecipe is FormingRecipe recipe && InputSlot.StackSize >= recipe.InputQuantity;
        private bool IsTooCold => CurrentRecipe is { Hot: true } && Temperature(InputSlot.Itemstack) < ForgingHeat.MinTemperature(Api.World, InputSlot.Itemstack);

        public bool IsWorking => !outputBlocked && Speed > MinSpeed && HasEnoughStock && !IsTooCold;

        /// <summary>0 to 1 through the current piece.</summary>
        public float Progress => CurrentRecipe is FormingRecipe recipe ? GameMath.Clamp(WorkTime / recipe.Seconds, 0, 1) : 0;

        public BlockEntityFormingMachine()
        {
            inventory = new InventoryFormingMachine(null, null) { Machine = this };
            inventory.SlotModified += OnSlotModified;
        }

        public override void Initialize(ICoreAPI api)
        {
            mod = api.ModLoader.GetModSystem<SmithingExpansionModSystem>();
            mech = GetBehavior<BEBehaviorMPForming>();
            base.Initialize(api);
            inventory.LateInitialize(InventoryClassName + "-" + Pos, api);

            if (api is ICoreClientAPI capi)
            {
                renderer = new FormingMachineRenderer(capi, this);
                RegisterGameTickListener(ClientTick, 100);
            }
            else
            {
                RegisterGameTickListener(ServerTick, 100);
                RegisterGameTickListener(_ => SyncProgress(), 500);
            }
        }

        public bool Accepts(ItemStack stack) => mod?.Forming.Accepts(MachineBlock?.Machine, stack) == true;

        private float Temperature(ItemStack stack) => stack.Collectible.GetTemperature(Api.World, stack);

        #region Working

        private void ServerTick(float dt)
        {
            CheckCrank();
            FormingRecipe recipe = CurrentRecipe;
            // A blocked machine keeps trying, so it goes on by itself once there is room.
            if (recipe == null || !HasEnoughStock || Speed <= MinSpeed) return;
            if (WorkTime < recipe.Seconds)
            {
                if (IsTooCold) return;
                WorkTime += dt * Speed;
            }
            if (WorkTime < recipe.Seconds) return;

            // The stock only leaves once the finished piece has somewhere to go.
            ItemStack output = recipe.Output.Clone();
            if (recipe.Hot) output.Collectible.SetTemperature(Api.World, output, Temperature(InputSlot.Itemstack));
            bool placed = TryOutput(output);
            if (placed)
            {
                WorkTime = 0;
                InputSlot.TakeOut(recipe.InputQuantity);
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
        /// All or nothing, so that stock never gives only part of its output.
        /// </summary>
        private bool TryOutput(ItemStack stack)
        {
            int total = stack.StackSize;
            var source = new DummySlot(stack);
            PushIntoContainer(source);
            if (source.Empty) return true;

            if (RoomInOutput(source.Itemstack) >= source.StackSize)
            {
                AddToOutput(source.Itemstack);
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

        /// <summary>Set directly: output slots refuse everything that is put in the normal way.</summary>
        private void AddToOutput(ItemStack stack)
        {
            if (OutputSlot.Empty) OutputSlot.Itemstack = stack;
            else
            {
                ItemStack there = OutputSlot.Itemstack;
                float average = (Temperature(there) * there.StackSize + Temperature(stack) * stack.StackSize) / (there.StackSize + stack.StackSize);
                there.StackSize += stack.StackSize;
                if (Temperature(there) != average) there.Collectible.SetTemperature(Api.World, there, average);
            }
            OutputSlot.MarkDirty();
        }

        /// <summary>Chutes and hoppers are left out: they pull from the output slot themselves.</summary>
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

        private bool DropInFront(ItemStack stack, bool force)
        {
            BlockPos front = Pos.AddCopy(OutputFace);
            if (!force && Api.World.BlockAccessor.GetBlock(front).Replaceable < 6000) return false;

            Vec3f n = OutputFace.Normalf;
            Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5 + n.X * 0.7, 0.5, 0.5 + n.Z * 0.7), new Vec3d(n.X * 0.03, 0, n.Z * 0.03));
            return true;
        }

        private void SyncProgress()
        {
            if (syncedWorkTime == WorkTime) return;
            syncedWorkTime = WorkTime;
            MarkDirty();
        }

        private void OnSlotModified(int slotId)
        {
            if (Api == null) return;
            if (slotId == 0 && InputSlot.Empty) WorkTime = 0;
            if (Api.Side == EnumAppSide.Server) MarkDirty();
        }

        #endregion

        #region Interaction

        public bool OnInteractStart(IPlayer byPlayer)
        {
            ItemSlot hand = byPlayer.InventoryManager.ActiveHotbarSlot;
            if (!hand.Empty) return TryPut(byPlayer, hand);

            if (byPlayer.Entity.Controls.ShiftKey && HasChoice)
            {
                NextProfile();
                return true;
            }
            if (!OutputSlot.Empty) return TryTake(byPlayer, OutputSlot);
            if (MachineBlock.HandSpeed > 0 && HasEnoughStock)
            {
                if (Api.Side == EnumAppSide.Server) SetCrankedBy(byPlayer.PlayerUID);
                return true;
            }
            return TryTake(byPlayer, InputSlot);
        }

        public bool OnInteractStep(IPlayer byPlayer)
        {
            // The client learns who is cranking a moment after it starts, so it only checks what it knows.
            return MachineBlock.HandSpeed > 0 && byPlayer.InventoryManager.ActiveHotbarSlot.Empty && HasEnoughStock;
        }

        public void StopCranking(IPlayer byPlayer)
        {
            if (Api.Side == EnumAppSide.Server && crankedBy == byPlayer.PlayerUID) SetCrankedBy(null);
        }

        /// <summary>In case the stop never arrives, for example when the player disconnects.</summary>
        private void CheckCrank()
        {
            if (crankedBy == null) return;
            IPlayer player = Api.World.PlayerByUid(crankedBy);
            if (player?.Entity == null || !player.Entity.Controls.RightMouseDown || player.CurrentBlockSelection?.Position.Equals(Pos) != true) SetCrankedBy(null);
        }

        private void SetCrankedBy(string playerUid)
        {
            crankedBy = playerUid;
            MarkDirty();
        }

        private bool TryPut(IPlayer byPlayer, ItemSlot hand)
        {
            if (!Accepts(hand.Itemstack)) return false;
            int quantity = byPlayer.Entity.Controls.CtrlKey ? hand.StackSize : 1;
            if (hand.TryPutInto(Api.World, InputSlot, quantity) == 0) return false;

            hand.MarkDirty();
            InputSlot.MarkDirty();
            Api.World.PlaySoundAt(new AssetLocation("sounds/block/ingot"), Pos, 0.5, byPlayer);
            return true;
        }

        private bool TryTake(IPlayer byPlayer, ItemSlot slot)
        {
            if (slot.Empty) return false;
            if (Api.Side == EnumAppSide.Client) return true;

            ItemStack stack = slot.TakeOutWhole();
            slot.MarkDirty();
            Api.World.Logger.Audit("{0} Took {1}x{2} from {3} at {4}.", byPlayer.PlayerName, stack.StackSize, stack.Collectible.Code, Block.Code, Pos);
            if (byPlayer.InventoryManager.TryGiveItemstack(stack, true))
            {
                Api.ModLoader.GetModSystem<ModSystemSubTongsDurability>()?.OnItemPickedUp(byPlayer.Entity, stack);
            }
            else
            {
                Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 1, 0.5));
            }
            return true;
        }

        private void NextProfile()
        {
            Api.World.PlaySoundAt(new AssetLocation("sounds/block/ingot"), Pos, 0.5);
            if (Api.Side == EnumAppSide.Client) return;

            var all = mod.Forming.Profiles(MachineBlock.Machine);
            SetProfile(all[(all.IndexOf(Profile) + 1) % all.Length]);
        }

        public void SetProfile(string newProfile)
        {
            profile = newProfile;
            WorkTime = 0;
            outputBlocked = false;
            MarkDirty();
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            if (Profile == null) return;
            if (HasChoice) dsc.AppendLine(Lang.Get("smithingexpansion:info-profile", Lang.Get("smithingexpansion:profile-" + Profile)));

            if (!InputSlot.Empty)
            {
                dsc.AppendLine(Lang.Get("smithingexpansion:info-input", InputSlot.StackSize, InputSlot.GetStackName()));
                if (CurrentRecipe == null) dsc.AppendLine(Lang.Get("smithingexpansion:info-wrongprofile"));
                else if (!HasEnoughStock) dsc.AppendLine(Lang.Get("smithingexpansion:info-needs", CurrentRecipe.InputQuantity));
                else if (outputBlocked) dsc.AppendLine(Lang.Get("smithingexpansion:info-blocked"));
                else if (IsTooCold)
                {
                    dsc.AppendLine(Lang.Get("smithingexpansion:info-toocold", (int)Temperature(InputSlot.Itemstack), (int)Math.Ceiling(ForgingHeat.MinTemperature(Api.World, InputSlot.Itemstack))));
                }
                else if (Speed <= MinSpeed) dsc.AppendLine(Lang.Get("smithingexpansion:info-nopower"));
                else dsc.AppendLine(Lang.Get("smithingexpansion:info-progress", (int)(Progress * 100)));
            }
            if (!OutputSlot.Empty) dsc.AppendLine(Lang.Get("smithingexpansion:info-output", OutputSlot.StackSize, OutputSlot.GetStackName()));
        }

        #endregion

        #region Client

        private void ClientTick(float dt)
        {
            bool working = IsWorking;
            UpdateSound(working);
            // Between synced updates, so the work glides instead of stepping.
            if (working) WorkTime = Math.Min(CurrentRecipe.Seconds, WorkTime + dt * Speed);
        }

        /// <summary>
        /// The chunk mesh holds the still parts only. The block's own shape is the whole machine, for the inventory.
        /// </summary>
        public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
        {
            base.OnTesselation(mesher, tesselator);

            string shapeCode = Block.Attributes["frameShape"].AsString();
            MeshData frame = ObjectCacheUtil.GetOrCreate(Api, "smithingexpansion-frame-" + Block.Code, () =>
            {
                Shape shape = Shape.TryGet(Api, AssetLocation.Create(shapeCode, Block.Code.Domain).WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json"));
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
            sound?.SetPitch(GameMath.Clamp(0.6f + Speed * 0.5f, 0.6f, 1.4f));
        }

        private void StopSound()
        {
            sound?.Stop();
            sound?.Dispose();
            sound = null;
        }

        private void DisposeClient()
        {
            StopSound();
            renderer?.Dispose();
            renderer = null;
        }

        #endregion

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            WorkTime = tree.GetFloat("workTime");
            outputBlocked = tree.GetBool("outputBlocked");
            profile = tree.GetString("profile");
            // Nobody is cranking a machine that has just been loaded from disk.
            crankedBy = worldForResolving.Side == EnumAppSide.Client ? tree.GetString("crankedBy") : null;
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetFloat("workTime", WorkTime);
            tree.SetBool("outputBlocked", outputBlocked);
            if (profile != null) tree.SetString("profile", profile);
            if (crankedBy != null) tree.SetString("crankedBy", crankedBy);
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
    }
}
