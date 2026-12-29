using System;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace FoodAndCooking
{
    public enum RackState { Drying, DryingIndoors, Raining, Smoking }

    /// <summary>
    /// Four hooks. In open air the food dries. In a closed room with a fire and no chimney above it, smoke
    /// gathers and the food is smoked. One fire's smoke stays for a day, so nobody has to tend it, and time
    /// away counts.
    /// </summary>
    public class BlockEntityHangingRack : BlockEntityDisplay
    {
        public const int Hooks = 4;
        public const int PerHook = 8;
        public const double SmokeLastsHours = 24;

        private const int TickMs = 5000;
        private const float IndoorDrySpeed = 0.5f;
        /// <summary>A longer step than this means the chunk was unloaded, so the weather now says little about it.</summary>
        private const double AwayHours = 2;
        private const float AwayDrySpeed = 0.75f;
        private const float RainThreshold = 0.1f;

        private readonly InventoryGeneric inventory;
        private readonly float[] dried = new float[Hooks];
        private readonly float[] smoked = new float[Hooks];
        private double lastHours;
        private double smokeUntil;

        public RackState State { get; private set; }

        public override InventoryBase Inventory => inventory;
        public override string InventoryClassName => "hangingrack";

        private FoodSystem Food => Api.ModLoader.GetModSystem<FoodSystem>();
        private RackFoods Foods => Food.Rack;

        public BlockEntityHangingRack()
        {
            inventory = new InventoryGeneric(Hooks, "hangingrack-0", null, (id, inv) => new ItemSlotDisplay(inv, "default") { MaxSlotStackSize = PerHook });
        }

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            inventory.OnAcquireTransitionSpeed += TransitionSpeed;
            if (api.Side != EnumAppSide.Server) return;

            if (lastHours == 0) lastHours = api.World.Calendar.TotalHours;
            RegisterGameTickListener(_ => Update(), TickMs);
        }

        /// <summary>Food that is being dried or smoked does not spoil meanwhile.</summary>
        private float TransitionSpeed(EnumTransitionType type, ItemStack stack, float mul)
        {
            return type == EnumTransitionType.Perish && Api != null && Target(stack) != null ? 0 : 1;
        }

        /// <summary>What the food on a hook is turning into now.</summary>
        private RackFood Target(ItemStack stack)
        {
            if (stack == null) return null;
            return (State == RackState.Smoking ? Foods.Smoke(stack) : null) ?? Foods.Dry(stack);
        }

        /// <summary>Brings the food up to the current time.</summary>
        public void Update()
        {
            double now = Api.World.Calendar.TotalHours;
            double from = lastHours;
            double hours = now - from;
            lastHours = now;
            if (hours <= 0) return;

            RackState before = State;
            Room room = Api.ModLoader.GetModSystem<RoomRegistry>().GetRoomForPosition(Pos);
            bool indoors = room.ExitCount == 0;
            if (!indoors) smokeUntil = 0;
            else if (Food.HarshSmoke?.IsSmoky(Pos) == true || HasUnventedFire(room)) smokeUntil = now + SmokeLastsHours;

            double smokeHours = GameMath.Clamp(smokeUntil - from, 0, hours);
            State = smokeUntil > now ? RackState.Smoking : indoors ? RackState.DryingIndoors : RainsOnIt() ? RackState.Raining : RackState.Drying;

            bool changed = State != before;
            for (int i = 0; i < Hooks; i++) changed |= Advance(i, (float)hours, (float)smokeHours);
            if (changed) MarkDirty(true);
        }

        private bool Advance(int hook, float hours, float smokeHours)
        {
            ItemSlot slot = inventory[hook];
            if (slot.Empty) return false;

            RackFood smoke = Foods.Smoke(slot.Itemstack);
            if (smoke != null)
            {
                smoked[hook] += smokeHours;
                if (smoked[hook] >= smoke.Hours) return Finish(hook, smoke);
            }
            else smokeHours = 0;

            RackFood dry = Foods.Dry(slot.Itemstack);
            if (dry == null) return smokeHours > 0;

            // The hours spent smoking do not count twice.
            dried[hook] += (hours - smokeHours) * DrySpeed(hours);
            if (dried[hook] >= dry.Hours) return Finish(hook, dry);
            return true;
        }

        private float DrySpeed(float hours)
        {
            if (State is RackState.Smoking or RackState.DryingIndoors) return IndoorDrySpeed;
            if (hours > AwayHours) return AwayDrySpeed;
            if (State == RackState.Raining) return 0;

            float temperature = Api.World.BlockAccessor.GetClimateAt(Pos, EnumGetClimateMode.NowValues)?.Temperature ?? 15;
            return temperature > 25 ? 1.25f : temperature < 5 ? 0.6f : 1;
        }

        private bool Finish(int hook, RackFood food)
        {
            inventory[hook].Itemstack = new ItemStack(food.Output, inventory[hook].StackSize);
            inventory[hook].MarkDirty();
            dried[hook] = smoked[hook] = 0;
            return true;
        }

        private bool RainsOnIt()
        {
            if (Api.World.BlockAccessor.GetRainMapHeightAt(Pos) > Pos.Y) return false;
            return (Api.World.BlockAccessor.GetClimateAt(Pos, EnumGetClimateMode.NowValues)?.Rainfall ?? 0) > RainThreshold;
        }

        private bool HasUnventedFire(Room room)
        {
            Cuboidi box = room.Location;
            var pos = new BlockPos(Pos.dimension);
            for (int x = box.X1; x <= box.X2; x++)
            {
                for (int y = box.Y1; y <= box.Y2; y++)
                {
                    for (int z = box.Z1; z <= box.Z2; z++)
                    {
                        pos.Set(x, y, z);
                        if (Api.World.BlockAccessor.GetBlock(pos) is not BlockFirepit || !room.Contains(pos)) continue;
                        if (Api.World.BlockAccessor.GetBlockEntity(pos) is BlockEntityFirepit { IsBurning: true } && !HasChimney(pos)) return true;
                    }
                }
            }
            return false;
        }

        /// <summary>Same reach as the smoke a vanilla chimney shows: 8 blocks up, past anything without a solid top.</summary>
        private bool HasChimney(BlockPos fire)
        {
            if (Food.HarshSmoke?.IsVented(fire) == true) return true;
            BlockPos pos = fire.Copy();
            for (int i = 0; i < 8; i++)
            {
                pos.Up();
                Block block = Api.World.BlockAccessor.GetBlock(pos);
                if (block.HasBehavior<BlockBehaviorChimney>()) return true;
                if (block.Id != 0 && block.SideIsSolid(pos, BlockFacing.UP.Index)) return false;
            }
            return false;
        }

        #region Player

        public bool OnInteract(IPlayer byPlayer)
        {
            ItemSlot hand = byPlayer.InventoryManager.ActiveHotbarSlot;
            if (hand == null) return false;
            return hand.Empty ? Take(byPlayer) : Hang(hand);
        }

        /// <summary>Hangs as much of the stack as fits.</summary>
        public bool Hang(ItemSlot source)
        {
            if (!Foods.Accepts(source.Itemstack)) return false;

            bool moved = false;
            for (int i = 0; i < Hooks && !source.Empty; i++)
            {
                int had = inventory[i].StackSize;
                int added = source.TryPutInto(Api.World, inventory[i], source.StackSize);
                if (added == 0) continue;

                // Fresh pieces next to half dried ones: the hook's progress is the average.
                dried[i] *= had / (float)(had + added);
                smoked[i] *= had / (float)(had + added);
                moved = true;
            }
            if (!moved) return false;

            source.MarkDirty();
            Api.World.PlaySoundAt(new AssetLocation("game:sounds/player/build"), Pos, 0.5, null);
            MarkDirty(true);
            return true;
        }

        /// <summary>Takes one hook's food, finished food first.</summary>
        private bool Take(IPlayer byPlayer)
        {
            int hook = Enumerable.Range(0, Hooks).Where(i => !inventory[i].Empty)
                .OrderBy(i => Foods.Accepts(inventory[i].Itemstack) ? 1 : 0).DefaultIfEmpty(-1).First();
            if (hook < 0) return false;

            ItemStack stack = inventory[hook].TakeOutWhole();
            dried[hook] = smoked[hook] = 0;
            if (!byPlayer.InventoryManager.TryGiveItemstack(stack, true)) Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 0.5, 0.5));
            MarkDirty(true);
            return true;
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            dsc.AppendLine(Lang.Get("foodandcooking:rack-" + State.ToString().ToLowerInvariant()));
            for (int i = 0; i < Hooks; i++)
            {
                ItemSlot slot = inventory[i];
                if (slot.Empty) continue;

                RackFood smoke = State == RackState.Smoking ? Foods.Smoke(slot.Itemstack) : null;
                RackFood target = smoke ?? Foods.Dry(slot.Itemstack);
                if (target == null) dsc.AppendLine(Lang.Get("foodandcooking:rack-item", slot.StackSize, slot.GetStackName()));
                else
                {
                    int percent = (int)(100 * (smoke != null ? smoked[i] : dried[i]) / target.Hours);
                    dsc.AppendLine(Lang.Get(smoke != null ? "foodandcooking:rack-item-smoking" : "foodandcooking:rack-item-drying",
                        slot.StackSize, slot.GetStackName(), Math.Min(99, percent)));
                }
            }
        }

        #endregion

        /// <summary>Side by side under the bar, turned to hang down.</summary>
        protected override float[][] genTransformationMatrices()
        {
            var matrices = new float[Hooks][];
            for (int i = 0; i < Hooks; i++)
            {
                matrices[i] = new Matrixf()
                    .Translate(0.5f, 0.6f, 0.5f)
                    .RotateYDeg(Block.Shape.rotateY)
                    .Translate((i - 1.5f) * 0.2f, 0, 0)
                    .RotateYDeg(90)
                    .RotateZDeg(90)
                    .Translate(-0.5f, 0, -0.5f)
                    .Values;
            }
            return matrices;
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            for (int i = 0; i < Hooks; i++)
            {
                dried[i] = tree.GetFloat("dried" + i);
                smoked[i] = tree.GetFloat("smoked" + i);
            }
            lastHours = tree.GetDouble("lastHours");
            smokeUntil = tree.GetDouble("smokeUntil");
            State = (RackState)tree.GetInt("state");
            RedrawAfterReceivingTreeAttributes(worldForResolving);
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            for (int i = 0; i < Hooks; i++)
            {
                tree.SetFloat("dried" + i, dried[i]);
                tree.SetFloat("smoked" + i, smoked[i]);
            }
            tree.SetDouble("lastHours", lastHours);
            tree.SetDouble("smokeUntil", smokeUntil);
            tree.SetInt("state", (int)State);
        }
    }
}
