using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using SmoothTerrain.Blocks;
using Vintagestory.API.Client;
using Vintagestory.API.Client.Tesselation;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

namespace SmoothTerrain.Patches
{
    /// <summary>How the client draws layers: grass-covered layers, and whatever stands on a layer. Client only.</summary>
    public static class ClientPatches
    {
        /// <summary>Blocks between a cell and the one above it in the tesselator's extended chunk.</summary>
        private const int Up = TCTCache.extMovey;

        // The game keeps these to itself.
        private static readonly AccessTools.FieldRef<ChunkTesselator, Block[]> BlocksAround =
            AccessTools.FieldRefAccess<ChunkTesselator, Block[]>("currentChunkBlocksExt");
        private delegate long FaceLight(TCTCache vars, int side, int neighbourIndex);
        private static readonly FaceLight CalcFaceLight =
            AccessTools.MethodDelegate<FaceLight>(AccessTools.Method(typeof(TCTCache), "CalcBlockFaceLight"));

        public static void Apply(Harmony harmony)
        {
            harmony.Patch(TesselateBlockMethod(), transpiler: new HarmonyMethod(typeof(ClientPatches), nameof(LowerTranspiler)));
            harmony.Patch(AccessTools.Method(typeof(TopsoilTesselator), nameof(TopsoilTesselator.Tesselate)),
                prefix: new HarmonyMethod(typeof(ClientPatches), nameof(TopsoilPrefix)));
        }

        public static MethodInfo TesselateBlockMethod() =>
            AccessTools.GetDeclaredMethods(typeof(ChunkTesselator))
                .Single(m => m.Name == "TesselateBlock" && m.GetParameters()[0].ParameterType == typeof(Block));

        /// <summary>The game works out where a block is drawn and stores Z last. Right after that, lower what rides on a layer.</summary>
        public static IEnumerable<CodeInstruction> LowerTranspiler(IEnumerable<CodeInstruction> code)
        {
            var finalZ = AccessTools.Field(typeof(TCTCache), nameof(TCTCache.finalZ));
            var vars = AccessTools.Field(typeof(ChunkTesselator), "vars");
            bool done = false;
            foreach (var instruction in code)
            {
                yield return instruction;
                if (done || instruction.opcode != OpCodes.Stfld || !Equals(instruction.operand, finalZ)) continue;
                done = true;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Ldfld, vars);
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ClientPatches), nameof(Lower)));
            }
            if (!done) throw new InvalidOperationException("ChunkTesselator.TesselateBlock has changed");
        }

        public static void Lower(TCTCache vars)
        {
            if (!LayerTable.Rides(vars.block.Id)) return;
            int layer = LayerTable.Height(BlocksAround(vars.tct)[vars.extIndex3d - Up].Id);
            if (layer > 0) vars.finalY += layer / 8f - 1;
        }

        /// <summary>Draws soil with grass at a layer's height. Full blocks go on to the game's own code.</summary>
        public static bool TopsoilPrefix(TCTCache vars)
        {
            int layer = LayerTable.Height(vars.blockId);
            if (layer == 0) return true;

            var block = vars.block;
            float height = layer / 8f;
            int grass = vars.fastBlockTextureSubidsByFace[6];
            int colorMap = vars.ColorMapData.Value;
            var above = BlocksAround(vars.tct)[vars.extIndex3d + Up];
            if ((above.BlockMaterial == EnumBlockMaterial.Snow || above.snowLevel > 0) && block.Textures.TryGetValue("snowed", out var snowed))
            {
                grass = snowed.Baked.TextureSubId;
                colorMap = 0;
            }
            var alternates = block.HasAlternates ? block.FastTextureVariants : null;
            uint pick = alternates == null ? 0 : GameMath.oaatHashU(vars.posX, vars.posY, vars.posZ);
            int turn = GameMath.MurmurHash3Mod(vars.posX, vars.posY, vars.posZ, 4);
            var pools = vars.tct.GetPoolForPass(vars.RenderPass, 1);

            for (int side = 0; side < 6; side++)
            {
                if ((vars.drawFaceFlags & TileSideEnum.ToFlags(side)) == 0) continue;
                CalcFaceLight(vars, side, vars.extIndex3d + TileSideEnum.MoveIndex[side]);
                var choices = alternates?[side];
                int soil = choices != null ? choices[pick % choices.Length].TextureSubId : vars.fastBlockTextureSubidsByFace[side];
                var soilPos = vars.textureAtlasPositionsByTextureSubId[soil];
                DrawFace(pools[soilPos.atlasNumber], vars, side, height, soilPos, vars.textureAtlasPositionsByTextureSubId[grass],
                    vars.VertexFlags | BlockFacing.ALLFACES[side].NormalPackedFlags, colorMap, side == BlockFacing.indexUP ? turn : 0);
            }
            return false;
        }

        // Corner order and texture corners of the game's own faces: bottom right, top right, top left, bottom left.
        private static readonly int[] CornerIndex = { 7, 5, 4, 6 };
        private static readonly int[] LightIndex = { 3, 1, 0, 2 };
        private static readonly bool[] Right = { true, true, false, false };
        private static readonly bool[] Bottom = { true, false, false, true };
        // The same corners of the grass texture for each of the four turns.
        private static readonly bool[][] GrassRight = { Right, new[] { false, false, true, true }, new[] { true, true, false, false }, new[] { false, false, true, true } };
        private static readonly bool[][] GrassBottom = { Bottom, Bottom, new[] { false, true, true, false }, new[] { false, true, true, false } };

        /// <summary>One face with the soil texture and the grass texture over it. Sides are cut off at the bottom, so grass still hangs from the top edge.</summary>
        public static void DrawFace(MeshData mesh, TCTCache vars, int side, float height, TextureAtlasPosition soil, TextureAtlasPosition grass, int flags, int colorMap, int turn)
        {
            bool vertical = side < 4;
            float cut = vertical ? height : 1f;
            float soilBottom = soil.y1 + (soil.y2 - soil.y1) * cut;
            float grassBottom = grass.y1 + (grass.y2 - grass.y1) * cut;
            float grassRight = grass.x1 + (grass.x2 - grass.x1) / 2f;
            var corners = vars.blockFaceVertices[side];
            int first = mesh.VerticesCount;
            for (int i = 0; i < 4; i++)
            {
                var c = corners[CornerIndex[i]];
                mesh.AddVertexWithFlags(vars.lx + c.X, vars.ly + c.Y * height, vars.lz + c.Z,
                    Right[i] ? soil.x2 : soil.x1, Bottom[i] ? soilBottom : soil.y1, vars.CurrentLightRGBByCorner[LightIndex[i]], flags);
            }
            for (int i = 0; i < 4; i++)
            {
                bool r = GrassRight[turn][i], b = GrassBottom[turn][i];
                mesh.CustomShorts.AddPackedUV(r ? grassRight : grass.x1, b ? grassBottom : grass.y1, r, b);
            }
            mesh.CustomInts.Add4(colorMap);
            mesh.AddQuadIndices(first);
            vars.UpdateChunkMinMax(vars.lx, vars.ly, vars.lz);
            vars.UpdateChunkMinMax(vars.lx + 1f, vars.ly + height, vars.lz + 1f);
        }
    }
}
