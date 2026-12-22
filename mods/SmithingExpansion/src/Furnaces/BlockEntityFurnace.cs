using System;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SmithingExpansion
{
    /// <summary>
    /// Blast furnace and finery forge. Work goes exactly as fast as air is blown in, by any bellows. Once lit it
    /// stays lit: without air, ore or fuel it only waits, and nothing in it is lost.
    /// </summary>
    public class BlockEntityFurnace : BlockEntityContainer, IBellowsAirReceiver
    {
        /// <summary>Air it can hold, so that hand bellows, which come in puffs, work as well.</summary>
        private const float MaxAir = 1;
        /// <summary>Most air it burns in a second, about what three large bellows give.</summary>
        private const float MaxAirPerSecond = 1;
        /// <summary>For this long after the last air it still counts as blown.</summary>
        private const float BlownSeconds = 2;

        private static readonly SimpleParticleProperties smoke = new SimpleParticleProperties(
            1, 1, ColorUtil.ToRgba(128, 90, 90, 90), new Vec3d(), new Vec3d(),
            new Vec3f(-0.2f, 0.4f, -0.2f), new Vec3f(0.2f, 0.6f, 0.2f), 3, 0, 0.6f, 1.2f, EnumParticleModel.Quad)
        {
            SelfPropelled = true,
            OpacityEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -255),
            SizeEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, 2)
        };

        private readonly InventoryFurnace inventory;
        private SmithingExpansionModSystem mod;

        private float air;
        private float sinceAir = BlownSeconds;
        private int piecesLeftInFuel;
        private bool wasWorking;

        /// <summary>Air burned on the current piece.</summary>
        public float AirUsed { get; private set; }

        public override InventoryBase Inventory => inventory;
        public override string InventoryClassName => "smithingfurnace";

        private ItemSlot Ore => inventory[InventoryFurnace.Ore];
        private ItemSlot Fuel => inventory[InventoryFurnace.Fuel];
        private ItemSlot Flux => inventory[InventoryFurnace.Flux];
        private ItemSlot Metal => inventory[InventoryFurnace.Metal];
        private ItemSlot Slag => inventory[InventoryFurnace.Slag];

        private string Machine => Block?.Attributes?["machine"].AsString();
        public BlockFacing OutputFace => BlockFacing.FromCode(Block?.Variant["side"]) ?? BlockFacing.NORTH;
        public bool IsLit => Block?.Variant["state"] == "lit";
        public bool IsBlown => sinceAir < BlownSeconds;

        public SmeltingRecipe CurrentRecipe => mod?.Smelting.Find(Machine, Ore.Itemstack);

        private bool HasOre => CurrentRecipe is SmeltingRecipe recipe && Ore.StackSize >= recipe.InputQuantity;
        private bool HasFuel => piecesLeftInFuel > 0 || !Fuel.Empty;
        private bool HasFlux => CurrentRecipe is SmeltingRecipe recipe && (recipe.Json.Flux == null || !Flux.Empty && SmeltingRecipes.Takes(recipe, Flux.Itemstack));
        private bool HasRoom => Metal.Empty || CurrentRecipe is SmeltingRecipe recipe
            && Metal.Itemstack.Collectible == recipe.Output.Collectible && Metal.StackSize + recipe.Output.StackSize <= Metal.Itemstack.Collectible.MaxStackSize;

        public BlockEntityFurnace()
        {
            inventory = new InventoryFurnace(null, null) { Furnace = this };
            inventory.SlotModified += OnSlotModified;
        }

        public override void Initialize(ICoreAPI api)
        {
            mod = api.ModLoader.GetModSystem<SmithingExpansionModSystem>();
            base.Initialize(api);
            inventory.LateInitialize(InventoryClassName + "-" + Pos, api);

            if (api.Side == EnumAppSide.Server) RegisterGameTickListener(ServerTick, 250);
            else RegisterGameTickListener(ClientTick, 150);
        }

        public int SlotIdFor(ItemStack stack)
        {
            if (stack == null || mod == null) return -1;
            if (mod.Smelting.Find(Machine, stack) != null) return InventoryFurnace.Ore;
            if (SmeltingRecipes.IsFuel(stack)) return InventoryFurnace.Fuel;
            return mod.Smelting.IsFlux(Machine, stack) ? InventoryFurnace.Flux : -1;
        }

        /// <summary>How many shaft blocks are missing on top of the hearth.</summary>
        public int MissingShafts
        {
            get
            {
                int needed = Block?.Attributes?["shaftHeight"].AsInt() ?? 0;
                if (needed == 0) return 0;
                var shaft = new AssetLocation(Block.Attributes["shaftBlock"].AsString());
                int standing = 0;
                while (standing < needed && Api.World.BlockAccessor.GetBlock(Pos.UpCopy(standing + 1)).Code.Equals(shaft)) standing++;
                return needed - standing;
            }
        }

        public void BlowAirInto(IWorldAccessor world, BlockPos pos, float amount, BlockFacing direction)
        {
            if (!IsLit) return;
            air = Math.Min(MaxAir, air + amount);
            sinceAir = 0;
        }

        public bool CanIgnite => !IsLit && !Fuel.Empty && MissingShafts == 0;

        public void Ignite()
        {
            if (!CanIgnite || Api.Side != EnumAppSide.Server) return;
            Block lit = Api.World.GetBlock(Block.CodeWithVariant("state", "lit"));
            Api.World.BlockAccessor.ExchangeBlock(lit.Id, Pos);
            Block = lit;
            MarkDirty(true);
        }

        #region Working

        private void ServerTick(float dt)
        {
            sinceAir = Math.Min(BlownSeconds, sinceAir + dt);
            // Metal made while the chest in front was full.
            if (!Metal.Empty) MoveOut(Metal);
            if (!Slag.Empty) MoveOut(Slag);

            bool working = Work(dt);
            if (working != wasWorking || working)
            {
                wasWorking = working;
                MarkDirty();
            }
        }

        private bool Work(float dt)
        {
            if (!IsLit || !HasOre || !HasFuel || !HasFlux || !HasRoom || air <= 0 || MissingShafts > 0) return false;

            SmeltingRecipe recipe = CurrentRecipe;
            float burned = Math.Min(air, dt * MaxAirPerSecond);
            air -= burned;
            AirUsed += burned;
            if (AirUsed < recipe.Json.Air) return true;

            AirUsed -= recipe.Json.Air;
            TakeCharge(recipe);

            ItemStack made = recipe.Output.Clone();
            made.Collectible.SetTemperature(Api.World, made, recipe.Json.OutputTemperature, false);
            Store(Metal, made);
            // Slag that has no room left is thrown out, so it can never stop the furnace.
            if (recipe.Slag != null) Store(Slag, recipe.Slag.Clone());
            return true;
        }

        private void TakeCharge(SmeltingRecipe recipe)
        {
            if (piecesLeftInFuel <= 0)
            {
                Fuel.TakeOut(1);
                Fuel.MarkDirty();
                piecesLeftInFuel = recipe.Json.PiecesPerFuel;
            }
            piecesLeftInFuel--;

            if (recipe.Json.Flux != null)
            {
                Flux.TakeOut(1);
                Flux.MarkDirty();
            }
            Ore.TakeOut(recipe.InputQuantity);
            Ore.MarkDirty();
        }

        private void MoveOut(ItemSlot slot)
        {
            int before = slot.StackSize;
            MachineOutput.PushIntoContainer(Api.World, Pos, OutputFace, slot);
            if (slot.StackSize != before) slot.MarkDirty();
        }

        /// <summary>Set directly: output slots refuse everything that is put in the normal way.</summary>
        private void Store(ItemSlot slot, ItemStack stack)
        {
            if (slot.Empty) slot.Itemstack = stack;
            else
            {
                ItemStack there = slot.Itemstack;
                if (there.Collectible != stack.Collectible || there.StackSize + stack.StackSize > there.Collectible.MaxStackSize) return;
                float temperature = stack.Collectible.GetTemperature(Api.World, stack);
                there.StackSize += stack.StackSize;
                // The hot piece keeps the pile warm.
                if (temperature > there.Collectible.GetTemperature(Api.World, there)) there.Collectible.SetTemperature(Api.World, there, temperature, false);
            }
            slot.MarkDirty();
        }

        private void OnSlotModified(int slotId)
        {
            if (Api?.Side == EnumAppSide.Server) MarkDirty();
        }

        #endregion

        #region Interaction

        public bool OnInteract(IPlayer byPlayer)
        {
            ItemSlot hand = byPlayer.InventoryManager.ActiveHotbarSlot;
            if (!hand.Empty)
            {
                ItemSlot target = inventory.SlotFor(hand.Itemstack);
                if (target == null) return false;
                int quantity = byPlayer.Entity.Controls.CtrlKey ? hand.StackSize : 1;
                if (hand.TryPutInto(Api.World, target, quantity) == 0) return false;
                hand.MarkDirty();
                target.MarkDirty();
                Api.World.PlaySoundAt(new AssetLocation(target == Fuel ? "sounds/block/charcoal" : "sounds/block/loosestone"), Pos, 0, byPlayer);
                return true;
            }

            if (!Metal.Empty) return Take(byPlayer, Metal);
            if (!Slag.Empty) return Take(byPlayer, Slag);
            // Taking the charge back out needs sneak, so that a click too many doesn't empty the furnace.
            if (!byPlayer.Entity.Controls.ShiftKey) return false;
            return Take(byPlayer, Ore) || Take(byPlayer, Flux) || Take(byPlayer, Fuel);
        }

        private bool Take(IPlayer byPlayer, ItemSlot slot)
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
                Vec3f n = OutputFace.Normalf;
                Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5 + n.X * 0.7, 0.5, 0.5 + n.Z * 0.7));
            }
            return true;
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            int missing = MissingShafts;
            if (missing > 0) dsc.AppendLine(Lang.Get("smithingexpansion:furnace-needs-shaft", missing));

            foreach (ItemSlot slot in new[] { Ore, Fuel, Flux })
            {
                if (!slot.Empty) dsc.AppendLine(Lang.Get("smithingexpansion:furnace-holds", slot.StackSize, slot.GetStackName()));
            }

            if (Ore.Empty) dsc.AppendLine(Lang.Get("smithingexpansion:furnace-empty-" + Machine));
            else if (!HasOre) dsc.AppendLine(Lang.Get("smithingexpansion:info-needs", CurrentRecipe?.InputQuantity ?? 1));
            else if (!HasFuel) dsc.AppendLine(Lang.Get("smithingexpansion:furnace-needs-fuel"));
            else if (!HasFlux) dsc.AppendLine(Lang.Get("smithingexpansion:furnace-needs-flux"));
            else if (!IsLit) dsc.AppendLine(Lang.Get("smithingexpansion:furnace-needs-fire"));
            else if (!HasRoom) dsc.AppendLine(Lang.Get("smithingexpansion:info-blocked"));
            else if (!wasWorking) dsc.AppendLine(Lang.Get("smithingexpansion:furnace-needs-air"));
            else dsc.AppendLine(Lang.Get("smithingexpansion:info-progress", (int)(100 * GameMath.Clamp(AirUsed / CurrentRecipe.Json.Air, 0, 1))));

            foreach (ItemSlot slot in new[] { Metal, Slag })
            {
                if (!slot.Empty) dsc.AppendLine(Lang.Get("smithingexpansion:info-output", slot.StackSize, slot.GetStackName()));
            }
        }

        #endregion

        private void ClientTick(float dt)
        {
            if (!IsLit || Api.World.Rand.Next(wasWorking ? 2 : 12) > 0) return;
            float top = Block.Attributes["smokeHeight"].AsFloat(1);
            smoke.MinPos.Set(Pos.X + 0.35, Pos.Y + top, Pos.Z + 0.35);
            smoke.AddPos.Set(0.3, 0, 0.3);
            Api.World.SpawnParticles(smoke);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            AirUsed = tree.GetFloat("airUsed");
            piecesLeftInFuel = tree.GetInt("piecesLeftInFuel");
            wasWorking = tree.GetBool("working");
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetFloat("airUsed", AirUsed);
            tree.SetInt("piecesLeftInFuel", piecesLeftInFuel);
            tree.SetBool("working", wasWorking);
        }
    }
}
