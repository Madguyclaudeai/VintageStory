using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Magic.Energy;
using Magic.Ley;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Magic.Alchemy
{
    /// <summary>Brews potions from water, ley shards and glowpetals, over a fire or with ley energy.</summary>
    public class BlockEntityCauldron : BlockEntityLeyDevice
    {
        public const int ShardsPerEffect = 4, PetalsPerTrait = 2;
        internal const float Litres = 4;

        bool water, hot;
        readonly List<int> effects = new List<int>();
        Trait traits;
        double hours;
        /// <summary>Potions left to fill into vials. Above 0 the brew is done.</summary>
        public int Servings { get; private set; }

        PotionDesign Brew => new PotionDesign(effects, traits);
        bool Brewing => water && Servings == 0 && effects.Count > 0;
        /// <summary>It only draws energy when there is no fire under it.</summary>
        public override double Demand => Brewing && !hot ? config.CauldronPowerPerHour : 0;

        bool Heated()
        {
            var below = Pos.DownCopy();
            var block = Api.World.BlockAccessor.GetBlock(below);
            if (block.BlockMaterial == EnumBlockMaterial.Lava) return true;
            var source = Api.World.BlockAccessor.GetBlockEntity(below) as IHeatSource ?? block.GetInterface<IHeatSource>(Api.World, below);
            return source != null && source.GetHeatStrength(Api.World, below, Pos) >= 1;
        }

        protected override void Work(double passed, LeyNetwork net)
        {
            if (Brewing)
            {
                hours += passed * (hot ? 1 : Fed);
                if (hours >= config.BrewHours) { Servings = Brew.Servings; hours = 0; Show(); }
                MarkDirty();
            }
            bool now = Heated();
            if (now == hot) return;
            hot = now;
            MarkDirty();
        }

        /// <summary>The block shows what is inside.</summary>
        void Show()
        {
            string state = !water ? "empty" : Servings > 0 ? Aspects.Codes[Brew.Effects[0]] : "plain";
            var block = Api.World.GetBlock(new AssetLocation("magic:cauldron-" + state));
            if (block != null && block.Id != Block.Id)
            {
                Api.World.BlockAccessor.ExchangeBlock(block.Id, Pos);
                Block = block;
            }
            MarkDirty(true);
        }

        static string Part(ItemStack stack, string start, string variant)
            => stack?.Collectible.Code.Domain == "magic" && stack.Collectible.Code.PathStartsWith(start) ? stack.Collectible.Variant[variant] : null;

        /// <summary>Whether a click with this does something here. Known on both sides.</summary>
        static bool Useful(ItemStack stack)
            => stack == null || stack.Collectible is BlockLiquidContainerBase || Part(stack, "leyshard-", "aspect") != null || Part(stack, "glowpetal-", "palette") != null || stack.Collectible.Code.Equals(new AssetLocation("magic:vial"));

        public bool OnInteract(IPlayer player)
        {
            var slot = player.InventoryManager.ActiveHotbarSlot;
            if (slot == null || !Useful(slot.Itemstack)) return false;
            if (!(player is IServerPlayer splr)) return true;
            Update();
            string problem = Use(splr, slot);
            if (problem != null) splr.SendIngameError(problem, Lang.GetL(splr.LanguageCode, problem, ShardsPerEffect, PetalsPerTrait));
            return true;
        }

        /// <summary>Returns the lang code of what is wrong, or null.</summary>
        string Use(IServerPlayer player, ItemSlot slot)
        {
            var stack = slot.Itemstack;
            bool free = player.WorldData.CurrentGameMode == EnumGameMode.Creative;
            void Spend(int amount) { if (!free) { slot.TakeOut(amount); slot.MarkDirty(); } }

            if (stack == null)
            {
                if (Servings > 0) return "magic:cauldron-needsvial";
                foreach (var part in TakeParts()) Give(player, part);
                return null;
            }
            if (stack.Collectible is BlockLiquidContainerBase container)
            {
                if (water) return "magic:cauldron-full";
                int took = container.SplitStackAndPerformAction(player.Entity, slot, one =>
                {
                    var liquid = container.GetContent(one);
                    if (liquid?.Collectible.Code.PathStartsWith("waterportion") != true || container.GetCurrentLitres(one) < Litres) return 0;
                    return free ? 1 : container.TryTakeLiquid(one, Litres)?.StackSize ?? 0;
                });
                if (took == 0) return "magic:cauldron-needswater";
                slot.MarkDirty();
                water = true;
                Show();
                return null;
            }
            if (stack.Collectible.Code.Path == "vial")
            {
                if (Servings == 0) return "magic:cauldron-notready";
                int count = Math.Min(Servings, stack.StackSize);
                var potion = Brew;
                Spend(count);
                Servings -= count;
                if (Servings == 0) { water = false; effects.Clear(); traits = Trait.None; }
                Show();
                Give(player, ItemPotion.Make(Api.World, potion, count));
                foreach (int effect in potion.Effects) Api.ModLoader.GetModSystem<MagicModSystem>().Learn(player, "potion:" + Aspects.Codes[effect], "brewed", 3 * count);
                return null;
            }

            if (Servings > 0) return "magic:cauldron-needsvial";
            if (!water) return "magic:cauldron-needswater";
            if (Part(stack, "leyshard-", "aspect") is string aspect)
            {
                int effect = Aspects.IndexOf(aspect);
                if (effects.Contains(effect) || effects.Count >= PotionDesign.MaxEffects) return "magic:cauldron-enough";
                if (stack.StackSize < ShardsPerEffect) return "magic:cauldron-toofew";
                Spend(ShardsPerEffect);
                effects.Add(effect);
            }
            else
            {
                var trait = PotionDesign.TraitOf(Part(stack, "glowpetal-", "palette"));
                if ((traits & trait) != 0 || Count(traits) >= PotionDesign.MaxTraits) return "magic:cauldron-enough";
                if (stack.StackSize < PetalsPerTrait) return "magic:cauldron-toofew";
                Spend(PetalsPerTrait);
                traits |= trait;
            }
            // Something new in the pot starts the brew over.
            hours = 0;
            networks.Changed();
            MarkDirty();
            return null;
        }

        static int Count(Trait value) => System.Numerics.BitOperations.PopCount((uint)value);

        void Give(IPlayer player, ItemStack stack)
        {
            if (!player.InventoryManager.TryGiveItemstack(stack, true)) Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 1.1, 0.5));
        }

        /// <summary>Takes everything out that hasn't become a potion yet.</summary>
        List<ItemStack> TakeParts()
        {
            var parts = new List<ItemStack>();
            if (Servings > 0) return parts;
            foreach (int effect in effects) parts.Add(new ItemStack(Api.World.GetItem(new AssetLocation("magic:leyshard-" + Aspects.Codes[effect])), ShardsPerEffect));
            foreach (string palette in PotionDesign.Palettes.Where(p => (traits & PotionDesign.TraitOf(p)) != 0)) parts.Add(new ItemStack(Api.World.GetItem(new AssetLocation("magic:glowpetal-" + palette)), PetalsPerTrait));
            effects.Clear();
            traits = Trait.None;
            hours = 0;
            MarkDirty();
            return parts;
        }

        public override void OnBlockBroken(IPlayer byPlayer = null)
        {
            base.OnBlockBroken(byPlayer);
            if (Api.Side == EnumAppSide.Server) foreach (var part in TakeParts()) Api.World.SpawnItemEntity(part, Pos.ToVec3d().Add(0.5, 0.5, 0.5));
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetBool("water", water);
            tree.SetBool("hot", hot);
            tree["effects"] = new IntArrayAttribute(effects.ToArray());
            tree.SetInt("traits", (int)traits);
            tree.SetDouble("hours", hours);
            tree.SetInt("servings", Servings);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
        {
            base.FromTreeAttributes(tree, world);
            water = tree.GetBool("water");
            hot = tree.GetBool("hot");
            effects.Clear();
            effects.AddRange((tree["effects"] as IntArrayAttribute)?.value ?? Array.Empty<int>());
            traits = (Trait)tree.GetInt("traits");
            hours = tree.GetDouble("hours");
            Servings = tree.GetInt("servings");
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);
            if (!water) { dsc.AppendLine(Lang.Get("magic:cauldron-empty", (int)Litres)); return; }
            if (Servings > 0) { dsc.AppendLine(Lang.Get("magic:cauldron-done", Servings, Brew.Name(Lang.CurrentLocale))); return; }
            foreach (int effect in effects) dsc.AppendLine(ShardsPerEffect + "x " + Lang.Get("magic:item-leyshard-" + Aspects.Codes[effect]));
            foreach (string palette in PotionDesign.Palettes.Where(p => (traits & PotionDesign.TraitOf(p)) != 0)) dsc.AppendLine(PetalsPerTrait + "x " + Lang.Get("magic:item-glowpetal-" + palette));
            if (effects.Count == 0) dsc.AppendLine(Lang.Get("magic:cauldron-needsshards", ShardsPerEffect));
            else if (hot || Fed > 0) dsc.AppendLine(Lang.Get("magic:cauldron-brewing", (int)(100 * hours / config.BrewHours)));
            else dsc.AppendLine(Lang.Get("magic:cauldron-cold"));
        }
    }
}
