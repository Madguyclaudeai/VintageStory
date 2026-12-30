using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Datastructures;
using SmoothTerrain.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

/// <summary>
/// /st load x z chunks   generate land and keep it loaded
/// /st dump x z blocks name   write the blocks to a file for tests/SmoothView
/// /st rules x z   check digging, placing, building on layers, snow and collision
/// /st farm x z   dig, till and plant on every kind of layer, and log what happens
/// /st seasons x z   let it snow and melt, then tick the soil
/// </summary>
public class SmoothTest : ModSystem
{
    private ICoreServerAPI api;
    private int failed;
    public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

    public override void StartServerSide(ICoreServerAPI api)
    {
        this.api = api;
        var p = api.ChatCommands.Parsers;
        api.ChatCommands.Create("st").RequiresPrivilege("controlserver")
            .BeginSubCommand("load").WithArgs(p.Int("x"), p.Int("z"), p.Int("chunks")).HandleWith(a => { Load((int)a[0], (int)a[1], (int)a[2]); return TextCommandResult.Success(); }).EndSubCommand()
            .BeginSubCommand("dump").WithArgs(p.Int("x"), p.Int("z"), p.Int("blocks"), p.Word("name")).HandleWith(a => { Dump((int)a[0], (int)a[1], (int)a[2], (string)a[3]); return TextCommandResult.Success(); }).EndSubCommand()
            .BeginSubCommand("rules").WithArgs(p.Int("x"), p.Int("z")).HandleWith(a => { Rules((int)a[0], (int)a[1]); return TextCommandResult.Success(); }).EndSubCommand()
            .BeginSubCommand("top").WithArgs(p.Int("x"), p.Int("z"), p.Int("blocks")).HandleWith(a => { Top((int)a[0], (int)a[1], (int)a[2]); return TextCommandResult.Success(); }).EndSubCommand()
            .BeginSubCommand("farm").WithArgs(p.Int("x"), p.Int("z")).HandleWith(a => { failed = 0; FarmTest.Run(api, (int)a[0], (int)a[1], Check); Mod.Logger.Notification("FARM {0} failed", failed); return TextCommandResult.Success(); }).EndSubCommand()
            .BeginSubCommand("seasons").WithArgs(p.Int("x"), p.Int("z")).HandleWith(a => { Seasons((int)a[0] / 32, (int)a[1] / 32); return TextCommandResult.Success(); }).EndSubCommand();
    }

    private void Load(int x, int z, int r)
    {
        int cx = x / 32, cz = z / 32;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        api.WorldManager.LoadChunkColumnPriority(cx - r, cz - r, cx + r, cz + r, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => Mod.Logger.Notification("LOADED {0},{1} in {2} ms", x, z, watch.ElapsedMilliseconds) });
    }

    private void Top(int x, int z, int r)
    {
        var ba = api.World.BlockAccessor;
        int lo = 999, hi = 0, bx = 0, bz = 0, steep = 0;
        for (int dx = -r; dx < r; dx += 4)
            for (int dz = -r; dz < r; dz += 4)
            {
                int a = ba.GetTerrainMapheightAt(new BlockPos(x + dx, 0, z + dz, 0)), b = ba.GetTerrainMapheightAt(new BlockPos(x + dx + 4, 0, z + dz, 0));
                if (Math.Abs(a - b) > steep) { steep = Math.Abs(a - b); bx = x + dx; bz = z + dz; }
                lo = Math.Min(lo, a); hi = Math.Max(hi, a);
            }
        Mod.Logger.Notification("TOP sea {0} low {1} high {2} steepest {3} at {4},{5}", api.World.SeaLevel, lo, hi, steep, bx, bz);
    }

    private void Dump(int x, int z, int size, string name)
    {
        var ba = api.World.BlockAccessor;
        int lo = 9999, hi = 0;
        for (int i = 0; i < size * size; i++)
        {
            var q = new BlockPos(x + i % size, 0, z + i / size, 0);
            lo = Math.Min(lo, ba.GetTerrainMapheightAt(q)); hi = Math.Max(hi, ba.GetRainMapHeightAt(q));
        }
        lo = Math.Max(1, lo - 8); hi = Math.Min(ba.MapSizeY - 1, hi + 3);
        string dir = api.GetOrCreateDataPath("SmoothDump");
        using (var w = new BinaryWriter(new GZipStream(File.Create(Path.Combine(dir, name + ".bin")), CompressionLevel.Fastest)))
        {
            var ids = new Dictionary<int, int>(); var codes = new List<string>();
            int Id(int id) { if (!ids.TryGetValue(id, out int k)) { ids[id] = k = codes.Count; codes.Add(api.World.Blocks[id].Code.Path + "|" + api.World.Blocks[id].BlockMaterial); } return k; }
            Id(0);
            w.Write(size); w.Write(hi - lo + 1); w.Write(lo);
            for (int dz = 0; dz < size; dz++) for (int dx = 0; dx < size; dx++) for (int y = lo; y <= hi; y++)
            {
                var pos = new BlockPos(x + dx, y, z + dz, 0);
                w.Write((ushort)Id(ba.GetBlock(pos, BlockLayersAccess.Solid).Id)); w.Write((ushort)Id(ba.GetBlock(pos, BlockLayersAccess.Fluid).Id));
            }
            w.Write(codes.Count); foreach (var c in codes) w.Write(c);
        }
        Mod.Logger.Notification("DUMPED {0} heights {1}-{2}", name, lo, hi);
    }

    private void Check(string what, bool ok, object got = null)
    {
        if (!ok) failed++;
        Mod.Logger.Notification("{0} {1}{2}", ok ? "PASS" : "FAIL", what, ok ? "" : " got " + got);
    }

    private Block B(string code) => api.World.GetBlock(new AssetLocation(code)) ?? throw new Exception("no block " + code);

    private void Rules(int x, int z)
    {
        failed = 0;
        var w = api.World; var ba = w.BlockAccessor;
        int y = ba.MapSizeY - 20;
        // a floor in the sky, well away from the land
        for (int dx = -3; dx < 30; dx++) for (int dz = -3; dz < 4; dz++) ba.SetBlock(B("soil-low-none").Id, new BlockPos(x + dx, y - 1, z + dz, 0));
        BlockPos At(int i) => new BlockPos(x + i * 2, y, z, 0);
        string Code(BlockPos p) => ba.GetBlock(p, BlockLayersAccess.Solid).Code.ToString();
        // SetBlock alone does not wake the neighbours; the game does that after a player places or breaks
        void Put(BlockPos p, string code) { ba.SetBlock(B(code).Id, p); ba.TriggerNeighbourBlockUpdate(p); }

        foreach (var c in new[] { "smoothterrain:soillayer-3-low-normal", "smoothterrain:forestfloorlayer-5-7", "sand-granite-4", "gravel-granite-land-6" })
            Check(c + " is a layer", LayerTable.Height(B(c).Id) == int.Parse(B(c).Variant["layer"]) && B(c) is ILayerBlock, LayerTable.Height(B(c).Id));

        // building
        Put(At(0), "smoothterrain:soillayer-6-low-normal"); Put(At(0).UpCopy(), "chest-east"); 
        Put(At(1), "smoothterrain:soillayer-6-low-normal"); Put(At(1).UpCopy(), "tallgrass-medium-free");
        Put(At(2), "sand-granite-6"); Put(At(2).UpCopy(), "firepit-construct1");
        Check("low layers are built into", B("smoothterrain:soillayer-3-low-none").IsReplacableBy(B("planks-oak-ud")) && !B("smoothterrain:soillayer-6-low-none").IsReplacableBy(B("planks-oak-ud")));
        Check("flowers go on top", !B("smoothterrain:soillayer-2-low-none").IsReplacableBy(B("flower-cornflower-free")));

        // boxes
        Put(At(3), "smoothterrain:soillayer-4-low-normal"); Put(At(3).UpCopy(), "snowlayer-3");
        var snow = B("snowlayer-3"); var col = snow.GetCollisionBoxes(ba, At(3).UpCopy());
        Check("snow is bumped into where it is drawn", col != null && Math.Abs(col[0].Y1 + 0.5f) < 0.001f, col?[0].Y1);
        Check("snow selection box moves", Math.Abs(snow.GetSelectionBoxes(ba, At(3).UpCopy())[0].Y1 + 0.5f) < 0.001f);
        Check("snow may lie on layers", B("smoothterrain:soillayer-4-low-normal").AllowSnowCoverage(w, At(3)) && B("sand-granite-4").AllowSnowCoverage(w, At(3)));

        // losing the ground
        Put(At(4), "smoothterrain:soillayer-5-low-none"); ba.SetBlock(0, At(4).DownCopy()); ba.TriggerNeighbourBlockUpdate(At(4).DownCopy());

        // drops
        var drops = B("smoothterrain:soillayer-5-medium-normal").GetDrops(w, At(5), null);
        Check("5 layers hold 5 clumps", drops.Length == 1 && drops[0].StackSize == 5 && drops[0].Collectible.Code.Path == "soilclump-medium", drops.Length);
        int sand = 0; for (int i = 0; i < 4000; i++) sand += B("sand-granite-4").GetDrops(w, At(5), null).Length;
        Check("half a block of sand drops half the time", Math.Abs(sand - 2000) < 150, sand);
        double stones = 0; for (int i = 0; i < 2000; i++) stones += B("smoothterrain:rockpiece-granite-half-north").GetDrops(w, At(5), null).Sum(s => s.StackSize);
        Check("a piece drops half the stones", Math.Abs(stones / 2000 - 1.25) < 0.1, stones / 2000);

        // clumps
        var clump = (SoilClump)w.GetItem(new AssetLocation("smoothterrain:soilclump-low"));
        Put(At(6), "smoothterrain:soillayer-7-low-none");
        var next = clump.Next(w, new BlockSelection { Position = At(6), Face = BlockFacing.UP }, out var at);
        Check("the 8th clump makes a full block", next?.Code.ToString() == "game:soil-low-none" && at.Equals(At(6)), next?.Code);
        next = clump.Next(w, new BlockSelection { Position = At(7).DownCopy(), Face = BlockFacing.UP }, out at);
        Check("a clump on the ground makes one layer", next?.Code.Path == "soillayer-1-low-none" && at.Equals(At(7)), next?.Code);
        next = clump.Next(w, new BlockSelection { Position = At(1).UpCopy(), Face = BlockFacing.UP }, out at);
        Check("a clump on grass raises the layer below", next?.Code.Path == "soillayer-7-low-none" && at.Equals(At(1)), next?.Code);
        var medium = (SoilClump)w.GetItem(new AssetLocation("smoothterrain:soilclump-medium"));
        Put(At(8), "smoothterrain:soillayer-3-low-none");
        Check("fertilities don't mix", medium.Next(w, new BlockSelection { Position = At(8), Face = BlockFacing.UP }, out at) == null);

        // recipes and the hoe
        Check("both recipes load", w.GridRecipes.Count(r => r.Name?.Path.Contains("soilclump") == true) >= 2, w.GridRecipes.Count(r => r.Name?.Path.Contains("soilclump") == true));
        var layer = B("smoothterrain:soillayer-3-medium-normal");
        Check("a hoe finds the farmland", w.GetBlock(new AssetLocation("farmland-dry-" + layer.LastCodePart(1))) != null && layer.Code.PathStartsWith("soil"));

        // pieces
        foreach (var b in w.Blocks.OfType<RockPiece>().Where(b => b.Code?.Path.StartsWith("rockpiece-granite") == true))
        {
            float area = b.CollisionBoxes.Sum(c => (c.X2 - c.X1) * (c.Z2 - c.Z1)); int bits = System.Numerics.BitOperations.PopCount((uint)b.Corners);
            Check(b.Code.Path + " fills its corners", bits > 0 && Math.Abs(area - bits / 4f) < 0.001f, area);
        }
        Drawing();
        Put(At(9), "smoothterrain:soillayer-6-low-normal"); Put(At(9).UpCopy(), "leaves-grown3-oak");
        // the game passes neighbour updates on in the next ticks
        api.Event.RegisterCallback(dt =>
        {
            Check("a chest on a layer fills it", Code(At(0)) == "game:soil-low-normal", Code(At(0)));
            Check("grass on a layer leaves it", Code(At(1)) == "smoothterrain:soillayer-6-low-normal" && Code(At(1).UpCopy()) == "game:tallgrass-medium-free", Code(At(1)));
            Check("a firepit fills sand", Code(At(2)) == "game:sand-granite", Code(At(2)));
            Check("a layer without ground breaks", Code(At(4)) == "game:air", Code(At(4)));
            Check("leaves over a layer leave it", Code(At(9)) == "smoothterrain:soillayer-6-low-normal", Code(At(9)));
            Mod.Logger.Notification("RULES done, {0} failed", failed);
        }, 1500);
    }

    /// <summary>The client's drawing code can't run here, but the patches can be applied and a face can be built.</summary>
    private void Drawing()
    {
        try
        {
            var h = new HarmonyLib.Harmony("smoothtest");
            SmoothTerrain.Patches.ClientPatches.Apply(h);
            Check("the drawing patches fit the game", h.GetPatchedMethods().Count() == 2, h.GetPatchedMethods().Count());
            h.UnpatchAll("smoothtest");
        }
        catch (Exception e) { Check("the drawing patches fit the game", false, e); }
        try { DrawingTest.Run(api.World, Check); } catch (Exception e) { Check("a face is drawn", false, e); }
    }

    /// <summary>Snows on 3x3 chunks, melts it again and then ticks every soil block and layer, using the game's own code.</summary>
    private void Seasons(int cx, int cz)
    {
        failed = 0;
        var ba = api.World.BlockAccessor;
        var weather = api.ModLoader.GetModSystem<WeatherSystemServer>();
        var accum = (WeatherSimulationSnowAccum)typeof(WeatherSystemServer).GetField("snowSimSnowAccu", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(weather);
        var apply = typeof(WeatherSimulationSnowAccum).GetMethod("processBlockUpdates", BindingFlags.Instance | BindingFlags.NonPublic);
        var bulk = api.World.GetBlockAccessorBulkMinimalUpdate(true, false);
        void Weather(float amount)
        {
            int n = WeatherSimulationRegion.snowAccumResolution;
            var sum = new SnowAccumSnapshot { SnowAccumulationByRegionCorner = new FloatDataMap3D(n, n, n) };
            Array.Fill(sum.SnowAccumulationByRegionCorner.Data, amount);
            for (int i = 0; i < 9; i++)
            {
                var at = new Vec2i(cx + i % 3 - 1, cz + i / 3 - 1);
                var map = (IServerMapChunk)ba.GetMapChunk(at);
                var update = accum.UpdateSnowLayer(sum, false, map, at, null);
                update.Coords = at;
                apply.Invoke(accum, new object[] { map, update, bulk });
                bulk.Commit();
            }
        }
        (int layers, int covered, int wrong) Look()
        {
            int layers = 0, covered = 0, wrong = 0;
            for (int x = cx * 32 - 32; x < cx * 32 + 64; x++) for (int z = cz * 32 - 32; z < cz * 32 + 64; z++)
            {
                var pos = new BlockPos(x, 0, z, 0);
                for (pos.Y = ba.GetRainMapHeightAt(pos) + 2; pos.Y > ba.GetTerrainMapheightAt(pos) - 1 && pos.Y > 1; pos.Y--)
                {
                    if (LayerTable.Height(ba.GetBlock(pos, BlockLayersAccess.Solid).Id) == 0) continue;
                    var up = pos.UpCopy();
                    if (ba.GetRainMapHeightAt(up) > up.Y) continue; // under a tree
                    layers++; var above = ba.GetBlock(up, BlockLayersAccess.Solid);
                    if (above.GetSnowLevel(up) > 0 && ++covered <= 2) Mod.Logger.Notification("snow at terrain height {5}: {0} at {1} on {2}, rain height {3}, over it {4}", above.Code, up, ba.GetBlock(pos).Code, ba.GetRainMapHeightAt(up), ba.GetBlock(up.UpCopy()).Code, ba.GetTerrainMapheightAt(up));
                    if (above.Id != 0 && !LayerTable.Rides(above.Id) && !LayerRules.HeldElsewhere(above)) wrong++;
                }
            }
            return (layers, covered, wrong);
        }
        var start = Look();
        Weather(6); var winter = Look();
        Weather(-14); var spring = Look();
        Check("snow lies on layers", winter.covered > winter.layers / 2, winter);
        Check("snow on layers melts", spring.covered == 0, spring);
        Check("snow changes no layers", start.layers == spring.layers && spring.wrong == 0, start + " " + spring);

        var rand = new Random(1); int ticks = 0, errors = 0;
        for (int round = 0; round < 20; round++)
            for (int x = cx * 32; x < cx * 32 + 32; x++) for (int z = cz * 32; z < cz * 32 + 32; z++)
                for (int y = ba.GetTerrainMapheightAt(new BlockPos(x, 0, z, 0)) + 1, k = 0; k < 4; k++, y--)
                {
                    var pos = new BlockPos(x, y, z, 0); var block = ba.GetBlock(pos, BlockLayersAccess.Solid);
                    try { if (block.ShouldReceiveServerGameTicks(api.World, pos, rand, out var extra)) { block.OnServerGameTick(api.World, pos, extra); ticks++; } }
                    catch (Exception e) { if (errors++ == 0) Mod.Logger.Error(e); }
                }
        var end = Look();
        Check("ticking gives no errors", errors == 0, errors);
        Check("ticking changes no layers", end.layers == spring.layers && end.wrong == 0, end);
        Mod.Logger.Notification("SEASONS done, {0} failed. start {1}, snow {2}, melted {3}, {4} ticks", failed, start, winter, spring, ticks);
    }
}
