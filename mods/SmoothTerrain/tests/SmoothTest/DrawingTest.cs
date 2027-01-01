using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using SmoothTerrain.Blocks;
using SmoothTerrain.Patches;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.Client.NoObf;

/// <summary>Runs the game's own grass block drawing and ours on a stand-in chunk and compares the corners.</summary>
public static class DrawingTest
{
    private static void Set(object o, string field, object value) => AccessTools.Field(o.GetType(), field).SetValue(o, value);

    public static void Run(IWorldAccessor world, Action<string, bool, object> check)
    {
        var tct = (ChunkTesselator)RuntimeHelpers.GetUninitializedObject(typeof(ChunkTesselator));
        int size = 34 * 34 * 34, at = (6 * 34 + 6) * 34 + 6;
        var air = world.Blocks[0];
        var blocks = new Block[size]; Array.Fill(blocks, air);
        var light = new int[size]; Array.Fill(light, 0x10203040);
        Set(tct, "currentChunkBlocksExt", blocks); Set(tct, "currentChunkFluidBlocksExt", blocks); Set(tct, "currentChunkRgbsExt", light);
        var pools = new MeshData[1];
        int passes = Enum.GetValues(typeof(EnumChunkRenderPass)).Length;
        var byLod = AccessTools.Field(typeof(ChunkTesselator), "currentModeldataByRenderPassByLodLevel");
        var lods = new MeshData[4][][];
        for (int i = 0; i < 4; i++) { lods[i] = new MeshData[passes][]; for (int j = 0; j < passes; j++) lods[i][j] = pools; }
        byLod.SetValue(tct, lods);

        var vars = new TCTCache(tct) { lx = 5, ly = 5, lz = 5, posX = 5, posY = 5, posZ = 5, extIndex3d = at, drawFaceFlags = 63 };
        vars.textureAtlasPositionsByTextureSubId = new[] { new TextureAtlasPosition { x1 = 0.1f, y1 = 0.2f, x2 = 0.3f, y2 = 0.4f }, new TextureAtlasPosition { x1 = 0.5f, y1 = 0.6f, x2 = 0.7f, y2 = 0.8f } };
        vars.fastBlockTextureSubidsByFace = new[] { 0, 0, 0, 0, 0, 0, 1 };

        MeshData Draw(string code, bool ours)
        {
            var block = world.GetBlock(new AssetLocation(code));
            pools[0] = new MeshData(64, 96, false, true, true, true) { CustomInts = new CustomMeshDataPartInt(64), CustomShorts = new CustomMeshDataPartShort(256) };
            blocks[at] = block; vars.block = block; vars.blockId = block.Id; vars.RenderPass = block.RenderPass;
            if (ours) check("our drawing takes " + code, !ClientPatches.TopsoilPrefix(vars), null);
            else new TopsoilTesselator().Tesselate(vars);
            return pools[0];
        }

        var full = Draw("game:soil-low-normal", false);
        check("full blocks stay with the game", ClientPatches.TopsoilPrefix(vars), null);
        var half = Draw("smoothterrain:soillayer-4-low-normal", true);
        bool places = full.VerticesCount == 24 && half.VerticesCount == 24, uvs = true, shorts = half.CustomShorts.Count == full.CustomShorts.Count && half.CustomInts.Count == full.CustomInts.Count;
        for (int i = 0; i < 24 && places; i++)
        {
            places &= full.xyz[i * 3] == half.xyz[i * 3] && full.xyz[i * 3 + 2] == half.xyz[i * 3 + 2] && Math.Abs((full.xyz[i * 3 + 1] - 5) / 2 - (half.xyz[i * 3 + 1] - 5)) < 1e-5;
            float v = full.Uv[i * 2 + 1], want = i < 16 && Math.Abs(v - 0.4f) < 1e-5 ? 0.3f : v;
            uvs &= full.Uv[i * 2] == half.Uv[i * 2] && Math.Abs(want - half.Uv[i * 2 + 1]) < 1e-5;
        }
        for (int i = 0; i < full.CustomShorts.Count && shorts; i++)
        {
            bool cutV = i < 32 && i % 2 == 1 && (ushort)full.CustomShorts.Values[i] / 32768f > 0.79f;
            shorts &= cutV ? Math.Abs((ushort)half.CustomShorts.Values[i] / 32768f - 0.7f) < 1e-3 : full.CustomShorts.Values[i] == half.CustomShorts.Values[i];
        }
        check("a half layer has the corners of a full block at half the height", places, full.VerticesCount + "/" + half.VerticesCount);
        check("its soil texture is cut off at the bottom", uvs, null);
        check("its grass texture too", shorts, null);

        blocks[at - 34 * 34] = world.GetBlock(new AssetLocation("smoothterrain:soillayer-2-low-normal"));
        foreach (var code in new[] { "game:tallgrass-medium-free", "game:snowlayer-1", "game:loosestones-granite-free", "game:chest-east" })
        {
            vars.block = world.GetBlock(new AssetLocation(code)); vars.finalY = 5;
            ClientPatches.Lower(vars);
            float want = code.Contains("chest") ? 5 : 4.25f;
            check(code + " is drawn at " + want, vars.finalY == want, vars.finalY);
        }
    }
}
