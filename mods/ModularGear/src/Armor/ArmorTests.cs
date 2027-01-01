using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.Common;
using Vintagestory.GameContent;

namespace ModularGear
{
    /// <summary>The armour half of /modgeartest. Works on an inventory that belongs to nobody.</summary>
    public class ArmorTests
    {
        private readonly ICoreServerAPI api;
        private readonly ArmorSystem system;
        private readonly Action<bool, string> check;

        public ArmorTests(ICoreServerAPI api, Action<bool, string> check)
        {
            this.api = api;
            this.check = check;
            system = api.ModLoader.GetModSystem<ArmorSystem>();
        }

        public string Summary => $"Armour: {system.PieceCount} pieces, {system.SuitCount} suits, {system.GarmentCount} garments";

        public IEnumerable<Action> All => new Action[] { Zones, Inventory, EveryPiece, EverySuit, OldSuit, Fitting, Hits, BothLayers, Joints, Battered, Balance, Harness, VanillaRecipeGone };

        private InventoryCharacter Body() => new InventoryCharacter("character-modgeartest", api);

        private ItemStack Stack(string code)
        {
            Item item = api.World.GetItem(new AssetLocation(code));
            if (item == null) throw new InvalidOperationException("no item " + code);
            return new ItemStack(item);
        }

        private ItemStack Piece(string kind, string construction = "plate", string material = "iron") => Stack($"modulargear:piece-{kind}-{construction}-{material}");

        private static ItemSlotArmor Slot(IInventory worn, EnumArmorSlot slot) => (ItemSlotArmor)worn[ItemSlotArmor.FirstId + (int)slot];

        private static int Left(ItemStack stack) => stack.Collectible.GetRemainingDurability(stack);

        /// <summary>Always rolls the same.</summary>
        private class FixedRandom : Random
        {
            private readonly double value;
            public FixedRandom(double value) { this.value = value; }
            public override double NextDouble() => value;
        }

        private float Hit(IInventory worn, EnumBodyZone zone, float damage, int tier, double roll = 0.99)
        {
            return new ArmorHit(system, worn, null, new FixedRandom(roll)).Apply(zone, damage, new DamageSource { DamageTier = tier, Type = EnumDamageType.BluntAttack }, out _);
        }

        private InventoryCharacter Wearing(params string[] suits)
        {
            InventoryCharacter worn = Body();
            foreach (string code in suits)
            {
                int id = code.Contains("-head-") ? 12 : code.Contains("-legs-") ? 14 : 13;
                worn[id].Itemstack = Stack(code);
                if (ArmorSystem.GetSuit(worn[id].Itemstack.Collectible) != null) ArmorSystem.TakeApart(api.World, worn, id);
            }
            return worn;
        }

        // --- Tests ---

        private void Zones()
        {
            EnumBodyZone[] zones = Enum.GetValues<EnumBodyZone>();
            double Share(System.Func<EnumBodyZone, bool> which, double? angle) => zones.Where(which).Sum(z => ArmorZones.WeightOf(z, angle)) / zones.Sum(z => ArmorZones.WeightOf(z, angle));

            check(zones.All(z => new double?[] { null, 0, 1.5, 3.1, -1.5 }.All(a => ArmorZones.WeightOf(z, a) >= 0)), "no zone has a negative chance");
            check(Math.Abs(Share(z => ArmorZones.GroupOf(z) == 0, 0) - 0.2) < 0.001, "head is hit as often as in vanilla");
            check(Math.Abs(Share(z => ArmorZones.GroupOf(z) == 1, 0) - 0.5) < 0.001, "body is hit as often as in vanilla");
            check(Share(z => z == EnumBodyZone.TorsoBack, Math.PI) > 2 * Share(z => z == EnumBodyZone.TorsoFront, Math.PI), "attacks from behind hit the back");
            check(Share(z => z == EnumBodyZone.TorsoFront, 0) > 2 * Share(z => z == EnumBodyZone.TorsoBack, 0), "attacks from ahead hit the chest");
            check(Share(z => z == EnumBodyZone.Face, Math.PI) < 0.001, "nobody is hit in the face from behind");
            check(Share(z => z == EnumBodyZone.ForearmLeft, Math.PI / 2) > 3 * Share(z => z == EnumBodyZone.ForearmRight, Math.PI / 2), "attacks from the left hit the left arm");
            check(ArmorZones.Pick(0, null) == EnumBodyZone.Head && ArmorZones.Pick(0.9999, null) == EnumBodyZone.FootLeft, "rolls reach the first and the last zone");
        }

        private void Inventory()
        {
            InventoryCharacter worn = Body();
            check(worn.Count == 34 && worn[15] is ItemSlotArmor && worn[33] is ItemSlotArmor && worn[14] is not ItemSlotArmor, "19 slots behind the vanilla 15");

            Slot(worn, EnumArmorSlot.PauldronLeft).Itemstack = Piece("pauldron");
            worn[2].Itemstack = Stack("game:armor-body-sewn-linen");
            TreeAttribute saved = new TreeAttribute();
            worn.ToTreeAttributes(saved);
            InventoryCharacter loaded = Body();
            loaded.FromTreeAttributes(saved);
            check(loaded.Count == 34 && Slot(loaded, EnumArmorSlot.PauldronLeft).Piece != null && Slot(loaded, EnumArmorSlot.PauldronRight).Empty, "pieces are saved and loaded");

            // An inventory from before the mod
            TreeAttribute old = new TreeAttribute();
            ItemSlot[] fifteen = worn.Take(15).ToArray();
            worn.SlotsToTreeAttributes(fifteen, old);
            loaded = Body();
            loaded.FromTreeAttributes(old);
            check(loaded.Count == 34 && !loaded[2].Empty && loaded.Skip(15).All(s => s.Empty), "an old save keeps its clothes and gains the slots");
        }

        private void EveryPiece()
        {
            foreach (ItemArmorPiece item in api.World.Items.OfType<ItemArmorPiece>().Where(i => i.Code != null))
            {
                ItemSlot slot = new DummySlot(new ItemStack(item));
                var guard = item.GetProtectionModifiers(slot) as LegacyProtectionModifiers;
                bool slots = Enum.GetValues<EnumArmorSlot>().Any(s => item.Fits(s) && item.ZonesIn(s).Length > 0);
                check(guard?.RelativeProtection > 0 && item.GetStatModifiers(slot) != null && item.Durability > 20 && slots, item.Code + " has stats and a slot");
                check(ArmorShapes.Build(api, item, EnumBodySide.Left).Elements.Length > 0 && ArmorShapes.Build(api, item, EnumBodySide.Right).Elements.Length > 0, item.Code + " has a shape");
            }
        }

        private void EverySuit()
        {
            foreach (Item item in api.World.Items.Where(i => ArmorSystem.GetSuit(i) != null))
            {
                SuitStats suit = ArmorSystem.GetSuit(item);
                bool exist = suit.Pieces.Append(suit.Garment).Where(c => c != null).All(c => api.World.GetItem(new AssetLocation(c)) is { Id: > 0 });
                InventoryCharacter worn = Wearing(item.Code.ToString());
                int pieces = worn.OfType<ItemSlotArmor>().Count(s => !s.Empty);
                check(exist && pieces == suit.Pieces.Length, $"{item.Code} comes apart into its {suit.Pieces.Length} pieces, got {pieces}");
            }
        }

        private void OldSuit()
        {
            InventoryCharacter worn = Body();
            Slot(worn, EnumArmorSlot.Backplate).Itemstack = Piece("backplate", material: "steel");
            ItemStack suit = Stack("game:armor-body-plate-iron");
            suit.Collectible.SetDurability(suit, suit.Collectible.GetMaxDurability(suit) / 2);
            worn[13].Itemstack = suit;
            List<ItemStack> rest = ArmorSystem.TakeApart(api.World, worn, 13);

            check(rest.Count == 1 && rest[0].Collectible.Code.Path == "piece-backplate-plate-iron", "a piece without a free slot is handed back");
            check(worn[13].Itemstack?.Collectible.Code.Path == "armingdoublet-iron", "the padding of a plate suit stays on");
            ItemSlotArmor breastplate = Slot(worn, EnumArmorSlot.Breastplate);
            check(Math.Abs(Left(breastplate.Itemstack) * 2 - breastplate.Piece.Durability) <= 2, "pieces are as worn as the suit was");
        }

        private void Fitting()
        {
            InventoryCharacter worn = Body();
            bool Fits(EnumArmorSlot slot, ItemStack stack) => Slot(worn, slot).CanHold(new DummySlot(stack));

            check(Fits(EnumArmorSlot.PauldronLeft, Piece("pauldron")) && Fits(EnumArmorSlot.PauldronRight, Piece("pauldron")), "a pauldron fits either shoulder");
            check(!Fits(EnumArmorSlot.Helmet, Piece("pauldron")) && !worn[13].CanHold(new DummySlot(Piece("breastplate"))), "pieces fit nowhere else");
            check(!Fits(EnumArmorSlot.Breastplate, Stack("game:armor-body-sewn-linen")), "a gambeson is no breastplate");

            Slot(worn, EnumArmorSlot.Breastplate).Itemstack = Piece("coat", "scale");
            check(!Fits(EnumArmorSlot.Backplate, Piece("backplate")), "no backplate over a coat of scales");
            check(Fits(EnumArmorSlot.Breastplate, Piece("breastplate")), "a breastplate can replace it");
        }

        private void Hits()
        {
            InventoryCharacter worn = Body();
            check(Hit(worn, EnumBodyZone.TorsoFront, 10, 0) == 10, "bare skin takes everything");

            Slot(worn, EnumArmorSlot.Breastplate).Itemstack = Piece("breastplate");
            float through = Hit(worn, EnumBodyZone.TorsoFront, 10, 0);
            check(Math.Abs(through - (10 - 1.7f) * 0.04f) < 0.01f, $"a breastplate stops what a plate suit stops, let {through} through");
            check(Hit(worn, EnumBodyZone.TorsoBack, 10, 0) == 10, "it leaves the back open");
            ItemSlotArmor slot = Slot(worn, EnumArmorSlot.Breastplate);
            check(Left(slot.Itemstack) < slot.Piece.Durability, "hits wear it");

            worn = Body();
            worn[13].Itemstack = Stack("game:armor-body-chain-iron");
            check(Hit(worn, EnumBodyZone.HandLeft, 10, 0) < 2 && Hit(worn, EnumBodyZone.ThighLeft, 10, 0) == 10, "a mail shirt covers what it does in vanilla");
        }

        private void BothLayers()
        {
            InventoryCharacter worn = Body();
            Slot(worn, EnumArmorSlot.Breastplate).Itemstack = Piece("breastplate", material: "copper");
            float alone = Hit(worn, EnumBodyZone.TorsoFront, 20, 0);
            worn[13].Itemstack = Stack("game:armor-body-sewn-linen");
            float padded = Hit(worn, EnumBodyZone.TorsoFront, 20, 0);
            check(padded < alone && padded > alone * 0.3f, $"padding adds to the plate without counting in full ({alone} to {padded})");
        }

        private void Joints()
        {
            InventoryCharacter worn = Body();
            Slot(worn, EnumArmorSlot.VambraceRight).Itemstack = Piece("vambrace");
            check(Hit(worn, EnumBodyZone.ForearmRight, 10, 0, 0) == 10, "a hit in the joint misses the plate");

            worn[13].Itemstack = Stack("game:armor-body-sewn-linen");
            float linen = Hit(worn, EnumBodyZone.ForearmRight, 10, 0, 0);
            worn[13].Itemstack = Stack("modulargear:armingdoublet-iron");
            float doublet = Hit(worn, EnumBodyZone.ForearmRight, 10, 0, 0);
            check(linen < 10 && doublet < linen, "the mail of an arming doublet closes the joint");
            check(Hit(worn, EnumBodyZone.UpperArmRight, 10, 0) > doublet + 1, "away from the joints it is only padding");

            worn[13].Itemstack = Stack("modulargear:mailsleeves-iron");
            check(Hit(worn, EnumBodyZone.UpperArmRight, 10, 0) < Hit(worn, EnumBodyZone.TorsoFront, 10, 0) - 0.5f, "mail sleeves protect the arms better than the chest");
        }

        private void Battered()
        {
            InventoryCharacter worn = Body();
            ItemSlotArmor slot = Slot(worn, EnumArmorSlot.Breastplate);
            slot.Itemstack = Piece("breastplate");
            float whole = Hit(worn, EnumBodyZone.TorsoFront, 10, 0);
            for (int i = 0; i < 2000 && Left(slot.Itemstack) > 0; i++) Hit(worn, EnumBodyZone.TorsoFront, 10, 5);

            check(slot.Piece != null && Left(slot.Itemstack) == 0, "a worn-out piece stays on");
            float battered = Hit(worn, EnumBodyZone.TorsoFront, 10, 0);
            check(battered > whole && battered < 8, $"it protects less, but still a bit ({battered})");
        }

        /// <summary>Average damage over every zone and roll, compared with the vanilla suit.</summary>
        private void Balance()
        {
            foreach (string construction in new[] { "plate", "scale", "brigandine" })
            {
                string[] suit = new[] { "head", "body", "legs" }.Select(p => $"game:armor-{p}-{construction}-iron").ToArray();
                var vanilla = (LegacyProtectionModifiers)system.ProtectionOf(new AssetLocation(suit[1]));
                float before = (10 - vanilla.FlatDamageReduction) * (1 - vanilla.RelativeProtection);

                double after = 0;
                const int rolls = 50;
                foreach (EnumBodyZone zone in Enum.GetValues<EnumBodyZone>())
                {
                    InventoryCharacter worn = Wearing(suit);
                    if (construction != "plate") worn[13].Itemstack = Stack("game:armor-body-sewn-linen");
                    if (worn[12].Empty) worn[12].Itemstack = Stack("game:armor-head-sewn-linen");
                    if (worn[14].Empty) worn[14].Itemstack = Stack("game:armor-legs-sewn-linen");
                    for (int i = 0; i < rolls; i++) after += Hit(worn, zone, 10, 0, (i + 0.5) / rolls) * ArmorZones.WeightOf(zone, null) / 100 / rolls;
                }
                check(after < before * 1.25 + 0.05, $"full {construction} with padding protects like the vanilla suit ({before:0.00} before, {after:0.00} now)");

                // What it costs to wear
                float speed = Wearing(suit).Where(s => !s.Empty).Sum(s => s.Itemstack.Collectible.GetCollectibleInterface<IWearableStatsSupplier>()?.GetStatModifiers(s)?.walkSpeed ?? 0);
                float vanillaSpeed = suit.Sum(c => { ItemStack s = Stack(c); return s.Collectible.GetCollectibleInterface<IWearableStatsSupplier>().GetStatModifiers(new DummySlot(s)).walkSpeed; });
                check(speed >= vanillaSpeed - 0.001f && speed < 0, $"full {construction} is no heavier than the vanilla suit ({vanillaSpeed:0.000} before, {speed:0.000} now)");
            }
        }

        private void Harness()
        {
            check(ArmorHit.HarnessOf(Body()) == EnumHarness.None, "bare is no harness");
            InventoryCharacter worn = Wearing("game:armor-head-plate-iron", "game:armor-body-plate-iron");
            check(ArmorHit.HarnessOf(worn) == EnumHarness.Half, "plate without legs is a half harness");
            Slot(worn, EnumArmorSlot.CuisseLeft).Itemstack = Piece("cuisse", material: "steel");
            Slot(worn, EnumArmorSlot.CuisseRight).Itemstack = Piece("cuisse");
            check(ArmorHit.HarnessOf(worn) == EnumHarness.ThreeQuarter, "with cuisses it is three-quarter");
            check(ArmorHit.HarnessOf(Wearing("game:armor-head-plate-iron", "game:armor-body-plate-iron", "game:armor-legs-plate-iron")) == EnumHarness.Full, "all of it is a full harness");
        }

        private void VanillaRecipeGone()
        {
            check(!api.World.GridRecipes.Any(r => r.Enabled && r.Name?.Path.Contains("repair") != true && r.Output?.Code?.Path.StartsWith("armor-body-plate-") == true), "vanilla plate suits are no longer crafted");
        }
    }
}
