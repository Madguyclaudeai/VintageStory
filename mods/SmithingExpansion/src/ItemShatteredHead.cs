using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace SmithingExpansion
{
    /// <summary>
    /// What is left of a head that broke while quenching: a cracked lump with a bit less metal than an ingot.
    /// It can be forged into anything the metal's ingots can, or chiselled into bits.
    /// </summary>
    public class ItemShatteredHead : Item, IAnvilWorkable
    {
        private const string FromAttribute = "shatteredfrom";

        /// <summary>One layer of the lump, two layers thick. An ingot is a full 7 x 3.</summary>
        private static readonly string[] Lump =
        {
            "##_###_",
            "#######",
            "_###_##",
        };

        private static int VoxelCount => 2 * Lump.Sum(row => row.Count(c => c == '#'));

        private string Metal => Variant["metal"];
        private Item Ingot => api.World.GetItem(new AssetLocation("ingot-" + Metal));

        /// <summary>Null if the metal has no shattered head.</summary>
        public static ItemStack Create(IWorldAccessor world, ItemStack broken)
        {
            string metal = broken.Collectible.Variant["metal"] ?? broken.Collectible.Variant["material"];
            Item item = metal == null ? null : world.GetItem(new AssetLocation("smithingexpansion", "shatteredhead-" + metal));
            if (item == null) return null;

            var stack = new ItemStack(item);
            stack.Attributes.SetString(FromAttribute, broken.Collectible.Code.ToString());
            return stack;
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            string from = inSlot.Itemstack.Attributes.GetString(FromAttribute);
            CollectibleObject broken = from == null ? null : world.GetItem(new AssetLocation(from));
            if (broken != null) dsc.AppendLine(Lang.Get("smithingexpansion:shattered-from", broken.GetHeldItemName(new ItemStack(broken))));
        }

        public int GetRequiredAnvilTier(ItemStack stack) => (Ingot as IAnvilWorkable)?.GetRequiredAnvilTier(new ItemStack(Ingot)) ?? 0;

        public List<SmithingRecipe> GetMatchingRecipes(ItemStack stack)
        {
            return (Ingot as IAnvilWorkable)?.GetMatchingRecipes(new ItemStack(Ingot)) ?? new List<SmithingRecipe>();
        }

        public bool CanWork(ItemStack stack)
        {
            return stack.Collectible.GetTemperature(api.World, stack) >= ForgingHeat.MinTemperature(api.World, new ItemStack(Ingot));
        }

        public ItemStack TryPlaceOn(ItemStack stack, BlockEntityAnvil beAnvil)
        {
            if (!CanWork(stack)) return null;
            Item workItem = api.World.GetItem(new AssetLocation("workitem-" + Metal));
            if (workItem == null) return null;

            if (beAnvil.WorkItemStack == null) beAnvil.Voxels = new byte[16, 6, 16];
            else if (beAnvil.WorkItemStack.Collectible.Variant["metal"] != Metal)
            {
                Error("notequal", Lang.Get("Must be the same metal to add voxels"));
                return null;
            }
            if (!AddLump(beAnvil.Voxels))
            {
                Error("requireshammering", Lang.Get("Try hammering down before adding additional voxels"));
                return null;
            }

            var placed = new ItemStack(workItem);
            placed.Collectible.SetTemperature(api.World, placed, stack.Collectible.GetTemperature(api.World, stack));
            return placed;
        }

        private void Error(string code, string text) => (api as ICoreClientAPI)?.TriggerIngameError(this, code, text);

        /// <summary>All or nothing, so that no metal is lost on a crowded anvil. Same spot as vanilla ingots.</summary>
        private static bool AddLump(byte[,,] voxels)
        {
            var added = new List<(int x, int y, int z)>();
            for (int z = 0; z < Lump.Length; z++)
            {
                for (int x = 0; x < Lump[z].Length; x++)
                {
                    if (Lump[z][x] != '#') continue;
                    int left = 2;
                    for (int y = 0; y < 6 && left > 0; y++)
                    {
                        if (voxels[4 + x, y, 6 + z] != (byte)EnumVoxelMaterial.Empty) continue;
                        added.Add((4 + x, y, 6 + z));
                        left--;
                    }
                    if (left > 0) return false;
                }
            }
            foreach (var (x, y, z) in added) voxels[x, y, z] = (byte)EnumVoxelMaterial.Metal;
            return true;
        }

        public ItemStack GetBaseMaterial(ItemStack stack) => stack;

        public EnumHelveWorkableMode GetHelveWorkableMode(ItemStack stack, BlockEntityAnvil beAnvil) => EnumHelveWorkableMode.NotWorkable;

        public int VoxelCountForHandbook(ItemStack stack) => VoxelCount;
    }
}
