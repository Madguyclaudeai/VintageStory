using System;
using System.Collections.Concurrent;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace RiverCurrents
{
    public class RiverCurrentsConfig
    {
        /// <summary>Also bring vanilla pond and lake ice up to date when a chunk loads (vanilla never does).</summary>
        public bool CatchUpVanillaIce = true;

        /// <summary>Fed rivers: river blocks need water from upstream; dams and closed gates drain the reach below,
        /// and river water spreading into a dug channel becomes a flowing canal.</summary>
        public bool FedRivers = true;

        /// <summary>River speed follows the channel: width (narrow fast, wide slow), depth (shallows slower) and falls (rapids below).</summary>
        public bool WidthTiers = true;

        /// <summary>How far to each side a channel's bank may be (blocks). Wider open water is not a channel and doesn't become canal.</summary>
        public int MaxChannelHalfWidth = 48;

        /// <summary>Widest channel water may turn sideways into out of a river (side canals, bends).</summary>
        public int MaxCanalWidth = 7;
        /// <summary>Reservoirs: water backs up behind a dam, fills its basin and spills over the lowest rim.</summary>
        public bool Reservoirs = true;
        /// <summary>A channel dug out of a lake, pond or reservoir becomes a flowing river (an outlet).</summary>
        public bool LakeOutlets = true;
        /// <summary>Worldgen: chance that a reach of a river at least 5 wide gets a ford (half-height crossing).</summary>
        public double WorldgenFordChance = 0.12;
        /// <summary>How far (blocks) a reservoir looks for the walls of its basin in each direction.</summary>
        public int MaxReservoirReach = 48;
        /// <summary>Delay before each new reservoir cell fills (plus up to a second), so a reservoir fills gradually.</summary>
        public int ReservoirFillDelayMs = 2500;
        public int MaxReservoirFillsPerSecond = 100;
        /// <summary>Most reservoir cells one settle step looks at (and fills).</summary>
        public int MaxReservoirCells = 6000;

        /// <summary>Test aid: log why river and reservoir water is lowered or removed (also /rivertest trace on|off).</summary>
        public bool TraceWater = false;

        /// <summary>Server-wide cap on river blocks drained per second when a river loses its feed.</summary>
        public int MaxDrainsPerSecond = 200;

        /// <summary>Generate rivers in newly generated chunks (standard world type).</summary>
        public bool Worldgen = true;

        /// <summary>Share of 64x64 grid cells (high and rainy enough) that start a river.</summary>
        public float WorldgenSpringChance = 0.05f;

        /// <summary>Correction added to the terrain estimate rivers are planned on (real ground runs lower than the estimate).</summary>
        /// <summary>Added to the planned ground height (0.4.4: exact heights, so 0; the old WorldgenHeightOffset key is ignored).</summary>
        public float WorldgenHeightAdjust = 0f;
        /// <summary>Worldgen: river flow (springs upstream) at which a river is about 64 blocks wide (a great river).</summary>
        public float GreatRiverDischarge = 48f;
        /// <summary>Worldgen: widest river (blocks).</summary>
        public int MaxRiverWidth = 96;
        /// <summary>Worldgen: drop per block (water level) at or above which a reach is rapids.</summary>
        public float RapidsSlope = 0.05f;
        /// <summary>Worldgen: drop per block at or above which a reach is calm; below it, slow.</summary>
        public float CalmSlope = 0.006f;
        /// <summary>Worldgen: a river this far below the ground at its node runs in a gorge: narrower and one level faster.</summary>
        public int GorgeDepth = 16;
        /// <summary>Worldgen: calm deep pools below falls and rapids and on the outside of sharp bends (fishing spots).</summary>
        public bool WorldgenPools = true;
        /// <summary>Worldgen: chance that a sharp lowland bend of a river at least 5 wide has an oxbow lake beside it.</summary>
        public double WorldgenOxbowChance = 0.3;

        /// <summary>Seasonal rivers: speed and level change through the year, floods, low water, snowmelt and flash floods.</summary>
        public bool Seasons = true;
        /// <summary>Spring floods put water on worldgen floodplains and wash away fragile things there.</summary>
        public bool SeasonFloods = true;
        /// <summary>Late summer exposes edge shallows and fords (in climates drier than LowWaterMaxRain).</summary>
        public bool SeasonLowWater = true;
        /// <summary>Worldgen: flat floodplains beside wide lowland rivers.</summary>
        public bool WorldgenFloodplains = true;
        /// <summary>Worldgen: dry washes and snowmelt channels (Overhaul Core dry channels).</summary>
        public bool WorldgenWashes = true;
        /// <summary>Chance per wash system and day (outside winter, in a dry climate) of a flash flood.</summary>
        public double FlashFloodChancePerDay = 0.012;
        /// <summary>Flash floods only happen where rainfall is below this (0..1).</summary>
        public float FlashFloodMaxRain = 0.45f;
        /// <summary>Snowmelt (mm of water a day, mean of a week) above which a river floods.</summary>
        public float FloodMelt = 1.5f;
        /// <summary>Snowmelt (mm a day, mean of a week) above which a river runs a tier faster and melt channels run.</summary>
        public float RunMelt = 0.4f;
        /// <summary>Low water in late summer only where rainfall is below this.</summary>
        public float LowWaterMaxRain = 0.6f;
        /// <summary>Climates at least this rainy also flood in early spring without snow.</summary>
        public float WetSpringRain = 0.65f;
        /// <summary>Codes (wildcards, game domain unless given) of things a flood washes away. Fires and torches are put out instead.</summary>
        public string[] FloodFragile = new[]
        {
            "crop-*", "skep-*", "wildbeehive-*", "candle", "bunchocandles-*", "*-raw", "groundstorage", "hay-*", "henbox",
            "egg-*", "sapling-*", "fruitingbushcutting-*", "smallcarpet-*", "mediumcarpet-*", "loosestones-*", "looseflints-*",
            "loosestick-*", "looseboulders-*", "looseores-*", "charcoalpit"
        };
        /// <summary>Nutrients (of 100) a flood or flash flood adds to farmland it covered, up to the soil's own fertility plus this.</summary>
        public float FloodSilt = 25f;
    }

    /// <summary>
    /// Server side of river ice: owns the <see cref="IceModel"/> and brings the surface ice of every chunk column up to date
    /// when it loads, because random ticks only run near players. A chunk that was last seen in winter and is loaded in June
    /// thaws at once; one last seen in summer and loaded in December freezes; early spring loads part-frozen.
    /// </summary>
    public class RiverIceSystem : ModSystem
    {
        const string CheckedKey = "rivercurrents:iceCheckedDay";

        ICoreServerAPI sapi;
        RiverCurrentsConfig config;
        readonly ConcurrentQueue<Vec2i> queue = new ConcurrentQueue<Vec2i>();
        Block vanillaStill;
        Block vanillaIce;

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            try
            {
                config = api.LoadModConfig<RiverCurrentsConfig>("rivercurrents.json");
            }
            catch (Exception e)
            {
                api.Logger.Warning("[rivercurrents] Bad rivercurrents.json, using defaults: {0}", e.Message);
            }
            if (config == null)
            {
                config = new RiverCurrentsConfig();
                api.StoreModConfig(config, "rivercurrents.json");
            }

            RiverRules.Config = config;
            RiverIce.Model = new IceModel(api.World);
            api.Event.ChunkColumnLoaded += (coord, chunks) => queue.Enqueue(new Vec2i(coord.X, coord.Y));
            api.Event.RegisterGameTickListener(_ => ProcessQueue(8), 250);
            api.Event.SaveGameLoaded += () =>
            {
                vanillaStill = api.World.GetBlock(new AssetLocation("game", "water-still-7"));
                vanillaIce = api.World.GetBlock(new AssetLocation("game", "lakeice"));
                RiverRules.OnAssetsLoaded(api.World);
                Reservoir.OnAssetsLoaded(api.World);
            };

            RegisterCommands(api);
        }

        public override void Dispose()
        {
            RiverIce.Model = null;
        }

        void ProcessQueue(int max)
        {
            if (!GlobalConstants.MeltingFreezingEnabled) { while (queue.TryDequeue(out _)) { } return; }
            for (int i = 0; i < max && queue.TryDequeue(out Vec2i c); i++)
            {
                CatchUpColumn(c.X, c.Y, false);
            }
        }

        /// <summary>Freeze or thaw the surface water of one chunk column to match the ice model. Returns blocks changed.</summary>
        public int CatchUpColumn(int cx, int cz, bool force)
        {
            IMapChunk mapChunk = sapi.WorldManager.GetMapChunk(cx, cz);
            if (mapChunk == null) return 0;
            double now = sapi.World.Calendar.TotalDays;
            if (!force && now - mapChunk.GetModdata(CheckedKey, -1000.0) < 0.5) return 0;

            IBlockAccessor ba = sapi.World.BlockAccessor;
            IceModel model = RiverIce.Model;
            ushort[] heights = mapChunk.RainHeightMap;
            int size = GlobalConstants.ChunkSize;
            var pos = new BlockPos(0);
            var above = new BlockPos(0);
            int changed = 0;

            for (int lz = 0; lz < size; lz++)
            {
                for (int lx = 0; lx < size; lx++)
                {
                    int rainY = heights[lz * size + lx];
                    // The rain map may stop on the water or on the bed under it; look a few blocks up for the topmost fluid.
                    for (int y = rainY + 3; y >= Math.Max(1, rainY - 1); y--)
                    {
                        pos.Set(cx * size + lx, y, cz * size + lz);
                        Block fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                        if (fluid.Id == 0) continue;
                        above.Set(pos.X, y + 1, pos.Z);
                        if (ba.GetBlock(above, BlockLayersAccess.Fluid).Id != 0 || ba.GetBlock(above, BlockLayersAccess.Solid).Id != 0) break;
                        if (ba.GetBlock(pos, BlockLayersAccess.Solid).Id != 0) break;
                        changed += Reconcile(ba, model, pos, fluid);
                        break;
                    }
                }
            }

            mapChunk.SetModdata(CheckedKey, now);
            mapChunk.MarkDirty();
            return changed;
        }

        int Reconcile(IBlockAccessor ba, IceModel model, BlockPos pos, Block fluid)
        {
            if (fluid is BlockRiverIce ice)
            {
                if (model.ShouldBeIce(pos, ice.Tier)) return 0;
                Block water = ice.WaterBlock(sapi.World);
                if (water == null) return 0;
                ba.SetBlock(water.Id, pos, BlockLayersAccess.Fluid);
                return 1;
            }

            RiverTier? tier = RiverIce.TierOf(fluid);
            if (tier != null)
            {
                if (!model.ShouldBeIce(pos, tier.Value)) return 0;
                Block riverIce = RiverIce.IceFor(sapi.World, fluid);
                if (riverIce == null) return 0;
                ba.SetBlock(riverIce.Id, pos, BlockLayersAccess.Fluid);
                return 1;
            }

            if (!config.CatchUpVanillaIce || vanillaStill == null || vanillaIce == null) return 0;
            if (fluid.Id == vanillaStill.Id)
            {
                if (!model.ShouldBeIce(pos, RiverTier.Still)) return 0;
                ba.SetBlock(vanillaIce.Id, pos, BlockLayersAccess.Fluid);
                return 1;
            }
            if (fluid.Id == vanillaIce.Id)
            {
                if (model.ShouldBeIce(pos, RiverTier.Still)) return 0;
                ba.SetBlock(vanillaStill.Id, pos, BlockLayersAccess.Fluid);
                return 1;
            }
            return 0;
        }

        void RegisterCommands(ICoreServerAPI api)
        {
            var parsers = api.ChatCommands.Parsers;
            api.ChatCommands.Create("riverice")
                .WithDescription("River ice model: info shows ice thickness here, check re-runs the chunk-load catch-up around you")
                .RequiresPrivilege(Privilege.controlserver)
                .RequiresPlayer()
                .BeginSubCommand("info")
                    .WithDescription("Ice thickness and freezing degree-days at your position for each tier")
                    .HandleWith(args =>
                    {
                        BlockPos p = args.Caller.Player.Entity.Pos.AsBlockPos;
                        IceModel m = RiverIce.Model;
                        string s = string.Format("Day {0:0.0}, temperature now {1:0.0}C, freezing {2}.",
                            api.World.Calendar.TotalDays,
                            api.World.BlockAccessor.GetClimateAt(p, EnumGetClimateMode.NowValues).Temperature,
                            GlobalConstants.MeltingFreezingEnabled ? "on" : "off (snow accumulation is off)");
                        foreach (RiverTier t in IceModel.Tiers)
                        {
                            s += string.Format("\n{0}: ice {1:0.0} cm, AFDD {2:0}, shows here: {3}",
                                RiverIce.TierCode(t), m.ThicknessCm(p, t), m.Afdd(p, t), m.ShouldBeIce(p, t) ? "yes" : "no");
                        }
                        return TextCommandResult.Success(s);
                    })
                .EndSubCommand()
                .BeginSubCommand("check")
                    .WithDescription("Bring surface ice up to date in chunk columns around you, as if they had just loaded")
                    .WithArgs(parsers.OptionalInt("radius", 2))
                    .HandleWith(args =>
                    {
                        int r = GameMath.Clamp((int)args[0], 0, 8);
                        BlockPos p = args.Caller.Player.Entity.Pos.AsBlockPos;
                        int ccx = p.X / GlobalConstants.ChunkSize, ccz = p.Z / GlobalConstants.ChunkSize;
                        int changed = 0, columns = 0;
                        for (int dx = -r; dx <= r; dx++)
                            for (int dz = -r; dz <= r; dz++)
                            {
                                changed += CatchUpColumn(ccx + dx, ccz + dz, true);
                                columns++;
                            }
                        return TextCommandResult.Success(string.Format("Checked {0} chunk columns, changed {1} blocks.", columns, changed));
                    })
                .EndSubCommand();
        }
    }
}
