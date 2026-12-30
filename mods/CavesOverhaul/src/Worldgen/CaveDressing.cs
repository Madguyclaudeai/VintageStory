using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace CavesOverhaul.Worldgen
{
    /// <summary>
    /// Dresses caves once ore, ponds and ruins are in place: dripstone and flowstone where the rock dissolves, crystals,
    /// icicles and rubble, and cave life in layers: moss near the open, pale and rust-coloured fungi further down, glowing
    /// caps in the depths. Only bare natural rock is dressed, so nothing grows on ruins or mine timbers.
    /// </summary>
    public class CaveDressing : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize, Layer = Cs * Cs;

        ICoreServerAPI sapi;
        CavesConfig config;
        CaveWorldgen gen;
        IBlockAccessor blockAccessor;
        NormalizedSimplexNoise patchNoise;
        long seed;
        /// <summary>Ruins and other structures in the chunk being dressed; they are left alone.</summary>
        readonly List<Cuboidi> built = new List<Cuboidi>();

        bool[] isRock, isSoluble;
        int[] rockNumber;
        int[][] drip;   // by rock, then by thickness from thin to thick
        int[] boulders, stones, icicles;
        int travertine, pearls;
        Block pale, rust, glow, moss;
        readonly Dictionary<string, (int[][] byFace, Block layer)> crystals = new Dictionary<string, (int[][], Block)>();

        public long StatChunks, StatErrors, StatTicks, StatDrip, StatFlowstone, StatPearls, StatMoss, StatFungi, StatGlow, StatCrystals, StatRubble;
        public string LastError;
        public double MsPerChunk => StatTicks * 1000.0 / Stopwatch.Frequency / Math.Max(1, StatChunks);
        public string Counts() => $"dripstone {StatDrip}, flowstone {StatFlowstone}, pearls {StatPearls}, moss {StatMoss}, fungi {StatFungi}, glowing caps {StatGlow}, crystals {StatCrystals}, rubble {StatRubble}";

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        // After plants (0.5), before light is worked out (0.95).
        public override double ExecuteOrder() => 0.6;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            config = api.ModLoader.GetModSystem<CavesModSystem>().Config;
            gen = api.ModLoader.GetModSystem<CaveWorldgen>();
            if (!TerraGenConfig.DoDecorationPass) return;
            api.Event.GetWorldgenBlockAccessor(p => blockAccessor = p.GetBlockAccessor(false));
            api.Event.InitWorldGenerator(LoadBlocks, "standard");
            api.Event.ChunkColumnGeneration(OnChunk, EnumWorldGenPass.Vegetation, "standard");
        }

        int Id(string code, string domain = "game") => sapi.World.GetBlock(new AssetLocation(domain, code))?.Id ?? 0;

        void LoadBlocks()
        {
            seed = sapi.WorldManager.SeedWorldgen + 90211;
            patchNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1 / 18.0, 0.5, seed);
            var blocks = sapi.World.Blocks;
            isRock = new bool[blocks.Count];
            isSoluble = new bool[blocks.Count];
            rockNumber = new int[blocks.Count];
            var dripList = new List<int[]>();
            var boulderList = new List<int>();
            var stoneList = new List<int>();
            foreach (var b in blocks)
            {
                if (b?.Code == null || b.Code.Domain != "game" || !b.Code.Path.StartsWith("rock-", StringComparison.Ordinal)) continue;
                string rock = b.Code.Path.Substring(5);
                isRock[b.Id] = true;
                isSoluble[b.Id] = rock == "limestone" || rock == "chalk" || rock == "travertine" || rock.EndsWith("marble", StringComparison.Ordinal);
                rockNumber[b.Id] = dripList.Count;
                dripList.Add(new[] { "04", "06", "08", "10", "12", "14" }.Select(t => Id("stalagsection-" + rock + "-" + t)).ToArray());
                boulderList.Add(Id("looseboulders-" + rock + "-free"));
                stoneList.Add(Id("loosestones-" + rock + "-free"));
            }
            drip = dripList.ToArray();
            boulders = boulderList.ToArray();
            stones = stoneList.ToArray();
            travertine = Id("rock-travertine");
            icicles = new[] { "04", "06", "08" }.Select(t => Id("icicle-" + t, "cavesoverhaul")).ToArray();
            pearls = Id("cavepearls", "cavesoverhaul");
            Block Own(string c) => sapi.World.GetBlock(new AssetLocation("cavesoverhaul", c));
            pale = Own("cavefungus-palecap");
            rust = Own("cavefungus-rustcap");
            glow = Own("cavefungus-glowcap");
            moss = sapi.World.GetBlock(new AssetLocation("attachingplant-spottymoss"));
            crystals.Clear();
        }

        /// <summary>Crystal blocks of one kind: for each face they can sit on (the face of the crystal's own block), all sizes.</summary>
        (int[][] byFace, Block layer) Crystals(string kind)
        {
            lock (crystals)
            {
                if (crystals.TryGetValue(kind, out var c)) return c;
                string[] sizes = { "small1", "small2", "small3", "cluster1", "cluster2", "large1", "large2" };
                // A crystal named "up" stands on the floor and points up.
                var byFace = BlockFacing.ALLFACES.Select(f => sizes.Select(s => Id("crystal-" + kind + "-" + s + "-" + f.Code)).Where(id => id != 0).ToArray()).ToArray();
                c = (byFace, sapi.World.GetBlock(new AssetLocation("crystallayer-" + kind + "-normal")));
                return crystals[kind] = c;
            }
        }

        void OnChunk(IChunkColumnGenerateRequest request)
        {
            if (!gen.EnsureReady()) return;
            Interlocked.Increment(ref StatChunks);
            long start = Stopwatch.GetTimestamp();
            try { Dress(request); }
            catch (Exception e)
            {
                Interlocked.Increment(ref StatErrors);
                LastError = e.ToString();
                Mod.Logger.Error("Dressing caves failed in chunk {0},{1}: {2}", request.ChunkX, request.ChunkZ, e);
            }
            Interlocked.Add(ref StatTicks, Stopwatch.GetTimestamp() - start);
        }

        static int Solid(IServerChunk[] chunks, int index) => chunks[index >> 15].Data.GetBlockId(index & 32767, BlockLayersAccess.Solid);
        static bool Free(IServerChunk[] chunks, int index)
        {
            var data = chunks[index >> 15].Data;
            return data.GetBlockId(index & 32767, BlockLayersAccess.Solid) == 0 && data.GetFluid(index & 32767) == 0;
        }
        static void Set(IServerChunk[] chunks, int index, int id) => chunks[index >> 15].Data[index & 32767] = id;

        double Rand(int x, int y, int z, int salt) => Hash.At(seed + salt, x, y, z);

        void Dress(IChunkColumnGenerateRequest request)
        {
            var chunks = request.Chunks;
            var mapChunk = chunks[0].MapChunk;
            ushort[] ground = mapChunk.WorldGenTerrainHeightMap;
            var caves = gen.CavesOf(request.ChunkX, request.ChunkZ);
            int x0 = request.ChunkX * Cs, z0 = request.ChunkZ * Cs;
            if (blockAccessor is IWorldGenBlockAccessor w) w.BeginColumn();
            int rain = gen.Terrain.Rain(x0 + Cs / 2, z0 + Cs / 2);
            float warmth = gen.Terrain.Temperature(x0 + Cs / 2, z0 + Cs / 2);
            var pos = new BlockPos(Dimensions.NormalWorld);
            built.Clear();
            sapi.World.BlockAccessor.WalkStructures(new BlockPos(x0, 0, z0, Dimensions.NormalWorld), new BlockPos(x0 + Cs, chunks.Length * Cs, z0 + Cs, Dimensions.NormalWorld),
                s => built.Add(s.Location));

            for (int lz = 0; lz < Cs; lz++)
                for (int lx = 0; lx < Cs; lx++)
                {
                    int column = lz * Cs + lx, x = x0 + lx, z = z0 + lz;
                    int top = Math.Min(Math.Max((int)ground[column], SurfaceNear(ground, lx, lz)), chunks.Length * Cs - 4);
                    // Walk up the column; every run of open blocks with rock below or above is a floor or a ceiling.
                    int below = Solid(chunks, 12 * Layer + column);
                    int floorY = -1, floorRock = 0;
                    for (int y = 13; y <= top; y++)
                    {
                        int index = y * Layer + column, here = Solid(chunks, index);
                        if (here == 0)
                        {
                            if (below != 0) { floorY = y; floorRock = isRock[below] ? below : 0; }
                            below = 0;
                            continue;
                        }
                        if (below == 0 && floorY > 0)
                        {
                            Space(chunks, caves, x, z, column, floorY, y - 1, floorRock, isRock[here] ? here : 0, SurfaceNear(ground, lx, lz), rain, warmth, pos);
                            floorY = -1;
                        }
                        below = here;
                    }
                    // Open to the sky: a floor without a ceiling.
                    if (below == 0 && floorY > 0 && floorY <= top)
                        Space(chunks, caves, x, z, column, floorY, top, floorRock, 0, SurfaceNear(ground, lx, lz), rain, warmth, pos);
                }
        }

        /// <summary>The highest ground close by, so the bottom of a shaft still counts as deep.</summary>
        static int SurfaceNear(ushort[] ground, int lx, int lz)
        {
            int best = 0;
            for (int dz = -8; dz <= 8; dz += 8)
                for (int dx = -8; dx <= 8; dx += 8)
                    best = Math.Max(best, ground[GameMath.Clamp(lz + dz, 0, Cs - 1) * Cs + GameMath.Clamp(lx + dx, 0, Cs - 1)]);
            return best;
        }

        /// <summary>One open stretch of a column, from the floor up to the ceiling. The rock is 0 where it isn't natural rock.</summary>
        void Space(IServerChunk[] chunks, ChunkCaves caves, int x, int z, int column, int floor, int ceiling, int floorRock, int ceilingRock,
            int surface, int rain, float warmth, BlockPos pos)
        {
            int cell = caves.At(floor * Layer + column), cellTop = caves.At(ceiling * Layer + column);
            if (cell == 0) cell = cellTop;
            bool ours = cell != 0;
            if (!ours && !config.DressVanillaTunnels) return;
            var kind = ours ? ChunkCaves.KindOf(cell) : (CaveKind)(-1);
            int depth = surface - floor, tall = ceiling - floor + 1;
            bool dryFloor = floorRock != 0 && Free(chunks, floor * Layer + column);
            bool dryCeiling = ceilingRock != 0 && Free(chunks, ceiling * Layer + column);
            if (depth < 3) return;
            foreach (var b in built)
                if (x >= b.X1 && x < b.X2 && z >= b.Z1 && z < b.Z2 && ceiling >= b.Y1 && floor < b.Y2) return;

            if (kind == CaveKind.Crystal) { LineWithCrystals(chunks, caves.Crystal, x, z, column, floor, ceiling); return; }
            if (kind == CaveKind.IceCave) { Icicles(chunks, x, z, column, floor, ceiling, tall); return; }

            double patch = patchNoise.Noise(x, floor * 0.7, z);

            // ---- Dripstone ----
            bool soluble = isSoluble[ceilingRock] || isSoluble[floorRock];
            if (config.Dripstone > 0 && ceilingRock != 0 && kind != CaveKind.LavaTube && kind != CaveKind.SeaCave)
            {
                double amount = (soluble ? 0.2 : 0.012) * (ours ? 1 : 0.5) * config.Dripstone * GameMath.Clamp((patch - 0.42) * 6, 0.05, 1.4);
                bool grew = false;
                if (tall >= 3 && dryCeiling && Rand(x, ceiling, z, 1) < amount) grew = Drip(chunks, x, z, column, floor, ceiling, floorRock, ceilingRock, dryFloor);
                if (soluble && dryFloor && floorRock != travertine && travertine != 0 && patch > 0.56 && Rand(x, floor, z, 2) < 0.75 * config.Dripstone)
                {
                    // Flowstone: where drips gather, the floor is coated.
                    Set(chunks, (floor - 1) * Layer + column, travertine);
                    floorRock = travertine;
                    StatFlowstone++;
                    if (!grew && pearls != 0 && Rand(x, floor, z, 3) < 0.03 * config.Dripstone) { Set(chunks, floor * Layer + column, pearls); StatPearls++; return; }
                }
                if (grew) return;
            }

            // ---- Rubble ----
            if (dryFloor && Free(chunks, floor * Layer + column))
            {
                double rubble = kind == CaveKind.Rift ? 0.09 : kind == CaveKind.Ravine ? 0.05 : ours ? 0.018 : 0.006;
                double roll = Rand(x, floor, z, 4);
                if (roll < rubble)
                {
                    int n = rockNumber[floorRock], id = roll < rubble * 0.35 && tall > 1 ? boulders[n] : stones[n];
                    if (id != 0) { Set(chunks, floor * Layer + column, id); StatRubble++; return; }
                }
            }

            // ---- Life ----
            if (config.CaveLife <= 0 || kind == CaveKind.LavaTube && depth < 25 || warmth < -8) return;
            double damp = GameMath.Clamp((rain - 60) / 130.0, 0.15, 1) + (kind == CaveKind.Karst || kind == CaveKind.River ? 0.4 : 0);
            double life = patchNoise.Noise(x + 5000, floor * 0.7, z - 5000);
            if (depth < 18)
            {
                // Within reach of daylight: moss on floor and ceiling.
                if (moss == null || Rand(x, floor, z, 5) > damp * config.CaveLife * GameMath.Clamp((life - 0.3) * 3, 0, 0.8)) return;
                if (floorRock != 0) { blockAccessor.SetDecor(moss, pos.Set(x, floor - 1, z), BlockFacing.UP); StatMoss++; }
                if (ceilingRock != 0 && tall > 1) blockAccessor.SetDecor(moss, pos.Set(x, ceiling + 1, z), BlockFacing.DOWN);
                return;
            }
            if (!dryFloor || !Free(chunks, floor * Layer + column)) return;
            double here = (ours ? 1 : 0.35) * damp * config.CaveLife;
            double r = Rand(x, floor, z, 6);
            // Deeper than about 45 blocks the glowing kind takes over.
            bool deep = depth > 38 + 14 * Rand(x >> 4, 0, z >> 4, 7);
            if (deep && life > 0.6 && r < 0.13 * here)
            {
                // Through the accessor, so that its light is worked out.
                if (glow != null) { blockAccessor.SetBlock(glow.Id, pos.Set(x, floor, z)); StatGlow++; }
            }
            else if (life < 0.4 && r < 0.1 * here)
            {
                var b = life < 0.33 ? rust : pale;
                if (b != null) { Set(chunks, floor * Layer + column, b.Id); StatFungi++; }
            }
        }

        /// <summary>A stalactite, usually with a stalagmite under it; in low places they meet and form a column.</summary>
        bool Drip(IServerChunk[] chunks, int x, int z, int column, int floor, int ceiling, int floorRock, int ceilingRock, bool dryFloor)
        {
            int[] hang = drip[rockNumber[ceilingRock]];
            if (hang[0] == 0) return false;
            int tall = ceiling - floor + 1;
            double size = Rand(x, ceiling, z, 8);
            int[] stand = floorRock != 0 && dryFloor ? drip[rockNumber[floorRock]] : null;
            if (stand != null && stand[0] != 0 && tall <= 9 && size > 0.72)
            {
                // A column, thinnest in the middle.
                for (int y = floor; y <= ceiling; y++)
                {
                    if (!Free(chunks, y * Layer + column)) return y > floor;
                    int fromEnd = Math.Min(y - floor, ceiling - y);
                    int thick = GameMath.Clamp(4 - fromEnd, 1, 4);
                    Set(chunks, y * Layer + column, (y - floor < tall / 2 ? stand : hang)[thick]);
                }
                StatDrip++;
                return true;
            }
            int length = Math.Min(1 + (int)(size * size * 7), Math.Max(1, (tall - 2) / 2 + 1));
            for (int k = 0; k < length; k++)
            {
                int i = (ceiling - k) * Layer + column;
                if (!Free(chunks, i)) break;
                Set(chunks, i, hang[Math.Min(5, length - 1 - k)]);
            }
            StatDrip++;
            if (stand == null || stand[0] == 0 || Rand(x, floor, z, 9) > 0.7) return true;
            int up = Math.Min(Math.Max(1, length - 1), Math.Max(0, tall - length - 1));
            for (int k = 0; k < up; k++)
            {
                int i = (floor + k) * Layer + column;
                if (!Free(chunks, i)) break;
                // Stalagmites are stouter than what they grow from.
                Set(chunks, i, stand[Math.Min(5, up - k)]);
            }
            return true;
        }

        void Icicles(IServerChunk[] chunks, int x, int z, int column, int floor, int ceiling, int tall)
        {
            if (config.Dripstone <= 0 || tall < 3 || icicles[0] == 0 || Solid(chunks, (ceiling + 1) * Layer + column) == 0) return;
            if (Rand(x, ceiling, z, 1) > 0.13 * config.Dripstone) return;
            int length = 1 + (int)(Rand(x, ceiling, z, 8) * Math.Min(4, tall - 2));
            for (int k = 0; k < length; k++)
            {
                int i = (ceiling - k) * Layer + column;
                if (!Free(chunks, i)) break;
                Set(chunks, i, icicles[Math.Min(2, length - 1 - k)]);
            }
            StatDrip++;
        }

        void LineWithCrystals(IServerChunk[] chunks, string crystal, int x, int z, int column, int floor, int ceiling)
        {
            if (crystal == null) return;
            var (byFace, layer) = Crystals(crystal);
            var pos = new BlockPos(Dimensions.NormalWorld);
            int lx = column % Cs, lz = column / Cs;
            for (int y = floor; y <= ceiling; y++)
            {
                int index = y * Layer + column;
                if (!Free(chunks, index)) continue;
                double roll = Rand(x, y, z, 10);
                int start = (int)(Rand(x, y, z, 11) * 6);
                bool placed = false;
                for (int f = 0; f < 6; f++)
                {
                    var face = BlockFacing.ALLFACES[(start + f) % 6];
                    int nx = lx + face.Normali.X, nz = lz + face.Normali.Z;
                    if (nx < 0 || nz < 0 || nx >= Cs || nz >= Cs) continue;
                    int wall = Solid(chunks, (y + face.Normali.Y) * Layer + nz * Cs + nx);
                    if (wall == 0 || !isRock[wall]) continue;
                    if (!placed && roll < 0.42)
                    {
                        // The crystal grows away from the wall it sits on.
                        var ids = byFace[face.Opposite.Index];
                        if (ids.Length > 0) { Set(chunks, index, ids[(int)(Rand(x, y, z, 12) * ids.Length)]); StatCrystals++; placed = true; }
                    }
                    if (layer != null && Rand(x, y, z, 13 + f) < 0.8)
                        blockAccessor.SetDecor(layer, pos.Set(x + face.Normali.X, y + face.Normali.Y, z + face.Normali.Z), face.Opposite);
                }
            }
        }
    }
}
