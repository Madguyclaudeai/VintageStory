using System;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace StoneAge
{
    /// <summary>
    /// Four places to hang things. They dry by themselves, except in the rain, and take on smoke while a fire burns beside or
    /// below the rack. Dried hours are caught up after the area was unloaded.
    /// </summary>
    public class BlockEntityDryingRack : BlockEntityDisplay
    {
        const int Slots = 4;
        /// <summary>A fire goes on burning at most this long between two checks.</summary>
        const double MaxSmokeStepHours = 3;
        const int MaxRainSamples = 240;
        const float HungItemScale = 0.55f;

        readonly InventoryGeneric inventory;
        readonly double[] dryHours = new double[Slots], smokeHours = new double[Slots];
        double lastHours = -1;
        bool inRain, inSmoke;
        RackRecipes recipes;
        WeatherSystemBase weather;

        public BlockEntityDryingRack()
        {
            inventory = new InventoryGeneric(Slots, "dryingrack-0", null, (_, inv) => new ItemSlot(inv) { MaxSlotStackSize = 1 });
        }

        public override InventoryBase Inventory => inventory;
        public override string InventoryClassName => "dryingrack";
        public override string AttributeTransformCode => "onDryingRackTransform";

        public override void Initialize(ICoreAPI api)
        {
            recipes = api.ModLoader.GetModSystem<StoneAgeMod>().RackRecipes;
            weather = api.ModLoader.GetModSystem<WeatherSystemBase>();
            base.Initialize(api);
            inventory.OnAcquireTransitionSpeed += TransitionSpeed;
            if (api.Side == EnumAppSide.Server)
            {
                if (lastHours < 0) lastHours = api.World.Calendar.TotalHours;
                RegisterGameTickListener(_ => Advance(), 5000, api.World.Rand.Next(4000));
            }
        }

        float TransitionSpeed(EnumTransitionType type, ItemStack stack, float speed) => type switch
        {
            EnumTransitionType.Perish => 0.5f,
            // Containers slow drying to a quarter, so this is 3 times as fast as in the open. What the rack dries itself is left to it.
            EnumTransitionType.Dry => recipes.Find(RackMode.Dry, stack.Collectible) != null ? 0f : inRain ? 0f : 12f,
            _ => 1f
        };

        public int SlotAt(BlockSelection sel) => sel.SelectionBoxIndex >= 0 && sel.SelectionBoxIndex < Slots ? sel.SelectionBoxIndex : -1;

        public bool CanHang(ItemStack stack)
        {
            if (stack == null) return false;
            if (recipes.Find(RackMode.Dry, stack.Collectible) != null || recipes.Find(RackMode.Smoke, stack.Collectible) != null) return true;
            TransitionableProperties[] props = stack.Collectible.GetTransitionableProperties(Api.World, stack, null);
            return props != null && Array.Exists(props, p => p.Type == EnumTransitionType.Dry);
        }

        public bool OnInteract(IPlayer byPlayer, BlockSelection sel)
        {
            int slot = SlotAt(sel);
            if (slot < 0) return false;
            ItemSlot hand = byPlayer.InventoryManager.ActiveHotbarSlot;

            if (inventory[slot].Empty)
            {
                if (hand.Empty || !CanHang(hand.Itemstack)) return false;
                Hang(slot, hand);
            }
            else
            {
                ItemStack stack = inventory[slot].TakeOutWhole();
                Reset(slot);
                if (!byPlayer.InventoryManager.TryGiveItemstack(stack, true)) Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 0.5, 0.5));
            }
            Api.World.PlaySoundAt(new AssetLocation("game:sounds/player/build"), Pos, 0, byPlayer, true, 16);
            (Api as ICoreClientAPI)?.World.Player.TriggerFpAnimation(EnumHandInteract.HeldItemInteract);
            Changed();
            return true;
        }

        /// <summary>Hangs one item from a slot.</summary>
        public bool Hang(int slot, ItemSlot from)
        {
            // Count what already hangs up to now, so the new item doesn't get their hours
            Advance();
            if (from.TryPutInto(Api.World, inventory[slot], 1) == 0) return false;
            Reset(slot);
            from.MarkDirty();
            Changed();
            return true;
        }

        void Reset(int slot) => dryHours[slot] = smokeHours[slot] = 0;

        void Changed()
        {
            MarkMeshesDirty();
            MarkDirty(true);
        }

        /// <summary>Counts the hours since the last time and turns finished items into what they become.</summary>
        public void Advance()
        {
            if (Api.Side != EnumAppSide.Server) return;
            double now = Api.World.Calendar.TotalHours, passed = now - lastHours;
            if (passed <= 0)
            {
                lastHours = now;
                return;
            }
            bool wasInRain = inRain, wasInSmoke = inSmoke;
            inSmoke = FireNearby();
            double dry = inventory.Empty ? 0 : DryHours(lastHours, now);
            double smoke = inSmoke ? Math.Min(passed, MaxSmokeStepHours) : 0;
            lastHours = now;

            bool finished = false, progressed = false;
            for (int i = 0; i < Slots; i++)
            {
                ItemStack stack = inventory[i].Itemstack;
                if (stack == null) continue;
                finished |= Progress(i, recipes.Find(RackMode.Smoke, stack.Collectible), smokeHours, smoke)
                    || Progress(i, recipes.Find(RackMode.Dry, stack.Collectible), dryHours, dry);
                progressed = true;
            }
            if (finished) Changed();
            else if (progressed || wasInRain != inRain || wasInSmoke != inSmoke) MarkDirty();
        }

        bool Progress(int slot, RackRecipe recipe, double[] hours, double passed)
        {
            if (recipe == null || passed <= 0) return false;
            hours[slot] += passed;
            if (hours[slot] < recipe.Hours) return false;
            inventory[slot].Itemstack = new ItemStack(recipe.Output);
            inventory[slot].MarkDirty();
            Reset(slot);
            return true;
        }

        double DryHours(double from, double to)
        {
            inRain = false;
            if (weather == null || Api.World.BlockAccessor.GetRainMapHeightAt(Pos) > Pos.Y) return to - from;
            int samples = GameMath.Clamp((int)Math.Ceiling(to - from), 1, MaxRainSamples);
            double step = (to - from) / samples, dry = 0;
            double hoursPerDay = Api.World.Calendar.HoursPerDay;
            for (int i = 1; i <= samples; i++)
            {
                inRain = weather.GetPrecipitation(Pos.X, Pos.Y, Pos.Z, (from + i * step) / hoursPerDay) > 0.04;
                if (!inRain) dry += step;
            }
            return dry;
        }

        bool FireNearby()
        {
            for (int dy = 0; dy >= -2; dy--)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (Api.World.BlockAccessor.GetBlockEntity(Pos.AddCopy(dx, dy, dz)) is BlockEntityFirepit { IsBurning: true }) return true;
                    }
                }
            }
            return false;
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetDouble("lastHours", lastHours);
            tree.SetBool("inRain", inRain);
            tree.SetBool("inSmoke", inSmoke);
            for (int i = 0; i < Slots; i++)
            {
                tree.SetDouble("dry" + i, dryHours[i]);
                tree.SetDouble("smoke" + i, smokeHours[i]);
            }
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            lastHours = tree.GetDouble("lastHours", -1);
            inRain = tree.GetBool("inRain");
            inSmoke = tree.GetBool("inSmoke");
            for (int i = 0; i < Slots; i++)
            {
                dryHours[i] = tree.GetDouble("dry" + i);
                smokeHours[i] = tree.GetDouble("smoke" + i);
            }
            RedrawAfterReceivingTreeAttributes(worldForResolving);
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            // Not the base text: it repeats the perish speed for a rack that may hold no food
            foreach (BlockEntityBehavior behavior in Behaviors) behavior.GetBlockInfo(forPlayer, dsc);
            for (int i = 0; i < Slots; i++)
            {
                ItemStack stack = inventory[i].Itemstack;
                if (stack == null) continue;
                dsc.Append(stack.GetName());
                AppendProgress(dsc, "stoneage:rack-dry", recipes.Find(RackMode.Dry, stack.Collectible), dryHours[i]);
                if (inSmoke || smokeHours[i] > 0) AppendProgress(dsc, "stoneage:rack-smoke", recipes.Find(RackMode.Smoke, stack.Collectible), smokeHours[i]);
                dsc.AppendLine();
            }
            if (inventory.Empty) dsc.AppendLine(Lang.Get("stoneage:rack-empty"));
            else if (inSmoke) dsc.AppendLine(Lang.Get("stoneage:rack-insmoke"));
            if (inRain && !inventory.Empty) dsc.AppendLine(Lang.Get("stoneage:rack-inrain"));
        }

        static void AppendProgress(StringBuilder dsc, string lang, RackRecipe recipe, double hours)
        {
            if (recipe != null) dsc.Append(", ").Append(Lang.Get(lang, (int)(100 * hours / recipe.Hours)));
        }

        protected override float[][] genTransformationMatrices()
        {
            var matrices = new float[Slots][];
            for (int i = 0; i < Slots; i++)
            {
                matrices[i] = new Matrixf()
                    .Translate(0.5f, 0, 0.5f).RotateYDeg(Block.Shape.rotateY).Translate(-0.5f, 0, -0.5f)
                    .Translate(0.17f + 0.22f * i, 0.87f, 0.5f)
                    .RotateYDeg(90).RotateXDeg(90)
                    .Scale(HungItemScale, HungItemScale, HungItemScale)
                    .Translate(-0.5f, 0, -0.1f)
                    .Values;
            }
            return matrices;
        }
    }
}
