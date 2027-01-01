using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace DebugExport
{
    /// <summary>Climate, terrain and block dumps of the loaded world around a position.</summary>
    public class WorldExporter
    {
        private readonly ICoreServerAPI sapi;
        private readonly ExportFiles files;

        public WorldExporter(ICoreServerAPI sapi, ExportFiles files)
        {
            this.sapi = sapi;
            this.files = files;
        }

        /// <summary>
        /// One CSV row per sampled column in a square around the centre: heights, surface blocks and
        /// both the worldgen climate (what generation used) and the climate right now.
        /// </summary>
        public string Climate(BlockPos center, int radius, int step)
        {
            IBlockAccessor ba = sapi.World.BlockAccessor;
            string name = $"world/climate_{center.X}_{center.Z}_r{radius}_{ExportFiles.Stamp()}.csv";
            int rows = 0, skipped = 0;
            using (var w = files.OpenText(name))
            {
                w.WriteLine("x,z,worldgenTerrainY,rainY,surfaceBlock,surfaceFluid,worldgenTemp,worldgenRain,fertility,forest,shrub,geologic,nowTemp,nowRain,distToSeaLevel");
                var pos = new BlockPos(center.dimension);
                for (int dx = -radius; dx <= radius; dx += step)
                {
                    for (int dz = -radius; dz <= radius; dz += step)
                    {
                        int x = center.X + dx, z = center.Z + dz;
                        pos.Set(x, 0, z);
                        IMapChunk mc = ba.GetMapChunkAtBlockPos(pos);
                        if (mc == null) { skipped++; continue; }

                        int lx = GameMath.Mod(x, GlobalConstants.ChunkSize), lz = GameMath.Mod(z, GlobalConstants.ChunkSize);
                        int idx = lz * GlobalConstants.ChunkSize + lx;
                        int terrainY = mc.WorldGenTerrainHeightMap?[idx] ?? 0;
                        int rainY = mc.RainHeightMap?[idx] ?? 0;

                        pos.Set(x, rainY, z);
                        Block solid = ba.GetBlock(pos, BlockLayersAccess.Solid);
                        Block fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                        pos.Set(x, terrainY, z);
                        ClimateCondition gen = ba.GetClimateAt(pos, EnumGetClimateMode.WorldGenValues, 0);
                        ClimateCondition now = ba.GetClimateAt(pos, EnumGetClimateMode.NowValues, sapi.World.Calendar.TotalDays);

                        w.WriteLine(string.Join(",", new object[]
                        {
                            x, z, terrainY, rainY, solid?.Code, fluid?.BlockId == 0 ? "" : fluid?.Code,
                            gen?.WorldGenTemperature, gen?.WorldgenRainfall, gen?.Fertility, gen?.ForestDensity, gen?.ShrubDensity, gen?.GeologicActivity,
                            now?.Temperature, now?.Rainfall, terrainY - sapi.World.SeaLevel
                        }.Select(ExportFiles.Csv)));
                        rows++;
                    }
                }
            }
            return $"{rows} columns" + (skipped > 0 ? $" ({skipped} in unloaded chunks skipped)" : "") + ", written to " + name;
        }

        /// <summary>
        /// Every block in the chunk columns around the centre: block counts per code, every fluid block
        /// with its position, and the column height maps.
        /// </summary>
        public string Chunks(BlockPos center, int chunkRadius)
        {
            IBlockAccessor ba = sapi.World.BlockAccessor;
            int cs = GlobalConstants.ChunkSize;
            int ccx = center.X / cs, ccz = center.Z / cs;
            string dir = $"world/chunks_{ccx}_{ccz}_r{chunkRadius}_{ExportFiles.Stamp()}/";
            var counts = new Dictionary<string, int>();
            var fluidCounts = new Dictionary<string, int>();
            int fluids = 0, columns = 0;
            var pos = new BlockPos(center.dimension);

            using (var fw = files.OpenText(dir + "fluids.csv"))
            using (var hw = files.OpenText(dir + "heightmaps.csv"))
            {
                fw.WriteLine("x,y,z,fluid,solid");
                hw.WriteLine("x,z,worldgenTerrainY,rainY,topRockId");

                for (int cx = ccx - chunkRadius; cx <= ccx + chunkRadius; cx++)
                {
                    for (int cz = ccz - chunkRadius; cz <= ccz + chunkRadius; cz++)
                    {
                        IMapChunk mc = ba.GetMapChunk(cx, cz);
                        if (mc == null) continue;
                        columns++;
                        int ymax = Math.Min(ba.MapSizeY - 1, Math.Max((int)mc.YMax, sapi.World.SeaLevel) + 1);

                        for (int lx = 0; lx < cs; lx++)
                        {
                            for (int lz = 0; lz < cs; lz++)
                            {
                                int x = cx * cs + lx, z = cz * cs + lz, idx = lz * cs + lx;
                                hw.WriteLine(string.Join(",", new object[] { x, z, mc.WorldGenTerrainHeightMap?[idx], mc.RainHeightMap?[idx], mc.TopRockIdMap?[idx] }.Select(ExportFiles.Csv)));

                                for (int y = 0; y <= ymax; y++)
                                {
                                    pos.Set(x, y, z);
                                    Block solid = ba.GetBlock(pos, BlockLayersAccess.Solid);
                                    string code = solid?.Code?.ToString() ?? "null";
                                    counts[code] = counts.TryGetValue(code, out int c) ? c + 1 : 1;

                                    Block fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                                    if (fluid != null && fluid.BlockId != 0)
                                    {
                                        string fcode = fluid.Code.ToString();
                                        fluidCounts[fcode] = fluidCounts.TryGetValue(fcode, out int fc) ? fc + 1 : 1;
                                        fw.WriteLine(string.Join(",", new object[] { x, y, z, fcode, solid?.BlockId == 0 ? "" : code }.Select(ExportFiles.Csv)));
                                        fluids++;
                                    }
                                }
                            }
                        }
                    }
                }
            }

            files.WriteJson(dir + "summary.json", new JObject
            {
                ["centre"] = $"{center.X},{center.Y},{center.Z}",
                ["chunkSize"] = cs,
                ["seaLevel"] = sapi.World.SeaLevel,
                ["chunkColumns"] = columns,
                ["fluidBlocks"] = fluids,
                ["fluidCounts"] = JObject.FromObject(fluidCounts.OrderByDescending(kv => kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value)),
                ["blockCounts"] = JObject.FromObject(counts.OrderByDescending(kv => kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value)),
            });
            return $"{columns} chunk columns, {fluids} fluid blocks, written to {dir}";
        }

        /// <summary>The worldgen maps of the map region holding the position (landform, climate, ocean, rivers...).</summary>
        public string Region(BlockPos center)
        {
            IBlockAccessor ba = sapi.World.BlockAccessor;
            int rx = center.X / ba.RegionSize, rz = center.Z / ba.RegionSize;
            IMapRegion region = ba.GetMapRegion(rx, rz);
            if (region == null) return "Map region not loaded";

            JToken Map(IntDataMap2D map) => map == null ? null : new JObject
            {
                ["size"] = map.Size,
                ["innerSize"] = map.InnerSize,
                ["topLeftPadding"] = map.TopLeftPadding,
                ["bottomRightPadding"] = map.BottomRightPadding,
                ["data"] = map.Data == null ? null : new JArray(map.Data)
            };

            var obj = new JObject
            {
                ["regionX"] = rx,
                ["regionZ"] = rz,
                ["regionSize"] = ba.RegionSize,
                ["landform"] = Map(region.LandformMap),
                ["climate"] = Map(region.ClimateMap),
                ["ocean"] = Map(region.OceanMap),
                ["beach"] = Map(region.BeachMap),
                ["forest"] = Map(region.ForestMap),
                ["shrub"] = Map(region.ShrubMap),
                ["upheaval"] = Map(region.UpheavelMap),
                ["geologicProvince"] = Map(region.GeologicProvinceMap),
                ["oreMaps"] = new JArray(region.OreMaps?.Keys ?? Enumerable.Empty<string>()),
                ["blockPatchMaps"] = new JArray(region.BlockPatchMaps?.Keys ?? Enumerable.Empty<string>()),
                ["modMaps"] = new JArray(region.ModMaps?.Keys ?? Enumerable.Empty<string>()),
                ["generatedStructures"] = new Dumper { MaxDepth = 3 }.Dump(region.GeneratedStructures),
            };
            string name = $"world/region_{rx}_{rz}_{ExportFiles.Stamp()}.json";
            files.WriteJson(name, obj);
            return "region " + rx + "," + rz + ", written to " + name;
        }
    }
}
