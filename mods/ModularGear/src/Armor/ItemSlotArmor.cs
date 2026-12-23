using System;
using System.Linq;
using Vintagestory.API.Common;

namespace ModularGear
{
    /// <summary>A slot of the character inventory for one outer piece.</summary>
    public class ItemSlotArmor : ItemSlotCharacter
    {
        public const int FirstId = 15;
        public static readonly int Count = Enum.GetValues<EnumArmorSlot>().Length;

        public EnumArmorSlot ArmorSlot { get; }
        public ItemArmorPiece Piece => itemstack?.Collectible as ItemArmorPiece;

        public ItemSlotArmor(EnumArmorSlot slot, InventoryBase inventory) : base((EnumCharacterDressType)(FirstId + (int)slot), inventory)
        {
            ArmorSlot = slot;
            string name = slot.ToString().ToLowerInvariant();
            BackgroundIcon = "modulargear-" + (name.EndsWith("right") ? name.Substring(0, name.Length - 5) : name.EndsWith("left") ? name.Substring(0, name.Length - 4) : name);
        }

        /// <summary>Two pieces can't cover the same zone, like a coat of plates and a backplate.</summary>
        protected override bool CheckDressType(IItemStack stack, EnumCharacterDressType dressType)
        {
            if (stack?.Collectible is not ItemArmorPiece piece || !piece.Fits(ArmorSlot)) return false;

            EnumBodyZone[] zones = piece.ZonesIn(ArmorSlot);
            return !inventory.OfType<ItemSlotArmor>().Any(s => s != this && s.Piece != null && s.Piece.ZonesIn(s.ArmorSlot).Intersect(zones).Any());
        }
    }
}
