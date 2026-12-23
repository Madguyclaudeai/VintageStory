using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>
    /// Knapping without a recipe: a surface with no recipe selected can be chipped into any shape.
    /// When what is left matches a recipe, it becomes that tool head and the player has discovered the shape.
    /// </summary>
    public static class FreeKnapping
    {
        static readonly FieldInfo SelectedRecipeId = AccessTools.Field(typeof(BlockEntityKnappingSurface), "selectedRecipeId");
        static readonly FieldInfo Dialog = AccessTools.Field(typeof(BlockEntityKnappingSurface), "dlg");
        static readonly MethodInfo SpawnParticles = AccessTools.Method(typeof(BlockEntityKnappingSurface), "spawnParticles");

        public static List<KnapShape> ShapesFor(ICoreAPI api, ItemStack material)
        {
            if (material?.Collectible == null) return new();
            var cache = ObjectCacheUtil.GetOrCreate(api, "research-knapshapes", () => new Dictionary<string, List<KnapShape>>());
            string code = Subjects.Of(material);
            if (!cache.TryGetValue(code, out var shapes))
            {
                shapes = api.GetKnappingRecipes()
                    .Where(recipe => recipe.Ingredient.SatisfiesAsIngredient(material))
                    .Select(recipe => new KnapShape(recipe))
                    .ToList();
                cache[code] = shapes;
            }
            return shapes;
        }

        public static List<KnapShape> ShapesFor(IPlayer player, ICoreAPI api, ItemStack material) =>
            ShapesFor(api, material).Where(shape => player == null || api.Event.TriggerMatchesRecipe(player, shape.Recipe, new ItemSlot[] { new DummySlot(material) })).ToList();

        public static bool IsFree(BlockEntityKnappingSurface surface) =>
            surface.Api != null && surface.SelectedRecipe == null && ResearchSystem.Of(surface.Api).Config.FreeKnapping;

        /// <summary>One strike of a player on a surface without a recipe. Runs on both sides; only the server finishes tools.</summary>
        public static void Strike(BlockEntityKnappingSurface surface, IPlayer player, Vec3i voxel)
        {
            ICoreAPI api = surface.Api;
            var shapes = ShapesFor(player, api, surface.BaseMaterial);
            var removed = KnapGrid.Chip(surface.Voxels, voxel.X, voxel.Z, shapes);
            if (removed.Count == 0) return;

            BlockPos pos = surface.Pos;
            api.World.PlaySoundAt(new AssetLocation("sounds/player/knap" + (api.World.Rand.Next(2) + 1)), pos.X + voxel.X / 16.0, pos.InternalY, pos.Z + voxel.Z / 16.0, player, true, 12, 1);
            if (api.Side == EnumAppSide.Client)
            {
                foreach (var (x, z) in removed) SpawnParticles.Invoke(surface, new object[] { new Vec3d(pos.X + x / 16.0, pos.Y, pos.Z + z / 16.0) });
            }

            surface.RegenMeshAndSelectionBoxes();
            if (api.Side == EnumAppSide.Server) Finish(surface, player, shapes, ResearchSystem.Of(api).BookOf(player?.PlayerUID));
            else if (!surface.Voxels.Cast<bool>().Any(voxelLeft => voxelLeft)) api.World.BlockAccessor.SetBlock(0, pos);

            surface.MarkDirty();
        }

        /// <summary>Turns the stone into a tool head if its shape is close enough to one. Returns what was made.</summary>
        public static ItemStack Finish(BlockEntityKnappingSurface surface, IPlayer player, List<KnapShape> shapes, KnowledgeBook book)
        {
            IWorldAccessor world = surface.Api.World;
            if (!surface.Voxels.Cast<bool>().Any(voxel => voxel))
            {
                world.BlockAccessor.SetBlock(0, surface.Pos);
                return null;
            }

            bool Knows(string key) => book?.Knows(Subjects.KnapShape(key), "known") == true;
            KnapMatch match = KnapGrid.Nearest(surface.Voxels, shapes, Knows);
            if (match == null || !match.Complete(Knows(match.Shape.Key))) return null;

            ItemStack made = match.Shape.Recipe.Output.ResolvedItemstack.Clone();
            if (match.FinishedPieces > 0) made.StackSize = Math.Max(1, made.StackSize * match.FinishedPieces / match.Shape.PieceCount);

            if (made.StackSize == 1 && made.Class == EnumItemClass.Block)
            {
                world.BlockAccessor.SetBlock(made.Block.BlockId, surface.Pos);
            }
            else
            {
                world.BlockAccessor.SetBlock(0, surface.Pos);
                ItemStack give = made.Clone();
                if (player == null || !player.InventoryManager.TryGiveItemstack(give)) world.SpawnItemEntity(give, surface.Pos.ToVec3d().Add(0.5, 0.2, 0.5));
                else world.PlaySoundAt(new AssetLocation("sounds/player/collect"), player);
            }

            // The same event vanilla sends; the shape is learned from it (see Observers)
            var data = new TreeAttribute();
            data["itemstack"] = new ItemstackAttribute(made.Clone());
            data["byentityid"] = new LongAttribute(player?.Entity?.EntityId ?? 0);
            surface.Api.Event.PushEvent("onitemknapped", data);
            return made;
        }

        // ---- Client: recipe picker and hints ----

        /// <summary>Shows a picker with the shapes this player knows, or nothing if they know none.</summary>
        public static void OpenPicker(BlockEntityKnappingSurface surface, ICoreClientAPI capi, ItemStack material)
        {
            KnowledgeBook book = ResearchSystem.Of(capi).Client.Book;
            var known = ShapesFor(capi.World.Player, capi, material)
                .Where(shape => book.Knows(Subjects.KnapShape(shape.Key), "known"))
                .OrderBy(shape => shape.Recipe.Output.ResolvedItemstack.Collectible.Code.ToString())
                .ToList();

            if (known.Count == 0)
            {
                capi.TriggerIngameDiscovery(surface, "research-knapfree", Lang.Get("research:knap-start"));
                return;
            }

            // The plain stone in front stands for "chip it freely"
            ItemStack plain = material.Clone();
            plain.StackSize = 1;
            var stacks = new List<ItemStack> { plain };
            stacks.AddRange(known.Select(shape => shape.Recipe.Output.ResolvedItemstack));
            BlockPos pos = surface.Pos;

            (Dialog.GetValue(surface) as GuiDialog)?.Dispose();
            var dialog = new GuiDialogBlockEntityRecipeSelector(
                Lang.Get("Select recipe"),
                stacks.ToArray(),
                index =>
                {
                    if (index == 0)
                    {
                        capi.TriggerIngameDiscovery(surface, "research-knapfree", Lang.Get("research:knap-start"));
                        return;
                    }
                    int recipeId = known[index - 1].Recipe.RecipeId;
                    SelectedRecipeId.SetValue(surface, recipeId);
                    capi.Network.SendBlockEntityPacket(pos, (int)EnumClayFormingPacket.SelectRecipe, SerializerUtil.Serialize(recipeId));
                },
                () => capi.Network.SendBlockEntityPacket(pos, (int)EnumClayFormingPacket.CancelSelect),
                pos,
                capi
            );
            Dialog.SetValue(surface, dialog);
            dialog.TryOpen();
        }

        public static string HintFor(BlockEntityKnappingSurface surface, IPlayer player)
        {
            ResearchSystem research = ResearchSystem.Of(surface.Api);
            KnowledgeBook book = research.Client?.Book;
            HintStrength strength = research.Config.KnappingHints;
            if (book == null || strength == HintStrength.Off || surface.BaseMaterial == null) return null;

            KnapMatch match = KnapGrid.Nearest(surface.Voxels, ShapesFor(player, surface.Api, surface.BaseMaterial), key => book.Knows(Subjects.KnapShape(key), "known"));
            Vec3f view = player.Entity.Pos.GetViewVector();
            return DescribeMatch(match, strength, view.X, view.Z);
        }

        public static string DescribeMatch(KnapMatch match, HintStrength strength, double viewX, double viewZ)
        {
            if (match == null) return Lang.Get("research:knap-ruined");
            string name = match.Shape.Recipe.Output.ResolvedItemstack.GetName();
            if (strength == HintStrength.Mild)
            {
                return match.Extra <= 12 ? Lang.Get("research:knap-mild-close", name) : Lang.Get("research:knap-mild-far");
            }

            string side = Lang.Get("research:knap-side-" + SideOf(match.ExtraX, match.ExtraZ, viewX, viewZ));
            if (match.Extra > 30) return Lang.Get("research:knap-far", name, side);
            if (match.Extra > 8) return Lang.Get("research:knap-near", name, (match.Extra + 4) / 5 * 5, side);
            return Lang.Get("research:knap-close", name, match.Extra, side);
        }

        /// <summary>Which side of the stone, as the player looks at it.</summary>
        static string SideOf(double x, double z, double viewX, double viewZ)
        {
            double length = Math.Sqrt(viewX * viewX + viewZ * viewZ);
            if (length < 0.001 || x * x + z * z < 1) return "around";
            double far = (x * viewX + z * viewZ) / length;
            double right = (z * viewX - x * viewZ) / length;
            if (Math.Abs(far) > Math.Abs(right)) return far > 0 ? "far" : "near";
            return right > 0 ? "right" : "left";
        }
    }

    [HarmonyPatch(typeof(BlockEntityKnappingSurface))]
    static class KnappingSurfacePatches
    {
        [HarmonyPrefix, HarmonyPatch("OnBeginUse")]
        static bool BeforeBeginUse(BlockEntityKnappingSurface __instance) => !FreeKnapping.IsFree(__instance);

        [HarmonyPrefix, HarmonyPatch("OpenDialog")]
        static bool BeforeOpenDialog(BlockEntityKnappingSurface __instance, ItemStack baseMaterial)
        {
            if (!FreeKnapping.IsFree(__instance)) return true;
            FreeKnapping.OpenPicker(__instance, (ICoreClientAPI)__instance.Api, baseMaterial);
            return false;
        }

        [HarmonyPrefix, HarmonyPatch("OnUseOver", typeof(IPlayer), typeof(Vec3i), typeof(BlockFacing), typeof(bool))]
        static bool BeforeUseOver(BlockEntityKnappingSurface __instance, IPlayer byPlayer, Vec3i voxelPos, BlockFacing facing, bool mouseMode)
        {
            if (voxelPos == null || !FreeKnapping.IsFree(__instance)) return true;

            // Vanilla's own message: the server applies the same strike when it arrives
            if (__instance.Api.Side == EnumAppSide.Client) __instance.SendUseOverPacket(byPlayer, voxelPos, facing, mouseMode);
            if (mouseMode && byPlayer.InventoryManager.ActiveHotbarSlot?.Itemstack != null) FreeKnapping.Strike(__instance, byPlayer, voxelPos);
            return false;
        }

        /// <summary>A shape has to be known before it can be picked.</summary>
        [HarmonyPrefix, HarmonyPatch("OnReceivedClientPacket")]
        static bool BeforeClientPacket(BlockEntityKnappingSurface __instance, IPlayer player, int packetid, byte[] data)
        {
            if (packetid != (int)EnumClayFormingPacket.SelectRecipe || !FreeKnapping.IsFree(__instance)) return true;

            int recipeId = SerializerUtil.Deserialize<int>(data);
            KnappingRecipe recipe = __instance.Api.GetKnappingRecipes().FirstOrDefault(r => r.RecipeId == recipeId);
            if (recipe == null) return true;
            if (ResearchSystem.Of(__instance.Api).BookOf(player.PlayerUID).Knows(Subjects.KnapShape(KnapShape.KeyOf(recipe)), "known")) return true;

            ((ICoreServerAPI)__instance.Api).Network.SendBlockEntityPacket((IServerPlayer)player, __instance.Pos, (int)EnumClayFormingPacket.CancelSelect);
            return false;
        }

        [HarmonyPostfix, HarmonyPatch("GetBlockInfo")]
        static void AfterBlockInfo(BlockEntityKnappingSurface __instance, IPlayer forPlayer, System.Text.StringBuilder dsc)
        {
            if (__instance.Api.Side != EnumAppSide.Client || !FreeKnapping.IsFree(__instance)) return;
            string hint = FreeKnapping.HintFor(__instance, forPlayer);
            if (hint != null) dsc.AppendLine(hint);
        }
    }
}
