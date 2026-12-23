using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RiverFishing
{
    /// <summary>One file in config/fishruns. Any mod can add its own.</summary>
    [JsonObject(MemberSerialization.OptOut)]
    public class FishRun
    {
        public string Code;
        /// <summary>Entity type of the fish that comes up the river.</summary>
        public AssetLocation Fish;
        [JsonConverter(typeof(StringEnumConverter))]
        public EnumSeason Season;
        /// <summary>Yearly average temperature.</summary>
        public float MinTemp = -50, MaxTemp = 50;
        /// <summary>How much of the catch is this fish.</summary>
        public float Share = 0.7f;
        /// <summary>How many times better the fishing is.</summary>
        public float Abundance = 2.5f;

        [JsonIgnore]
        public EntityProperties Type;
    }

    /// <summary>Knows which fish live in a place, and which run is on.</summary>
    public class FishStock
    {
        private const float LargestTrapFish = 0.65f;    // hitbox; keeps pike and larger out of traps

        private readonly ICoreServerAPI sapi;
        private List<EntityProperties> riverFish, freshFish, seaFish;
        private List<FishRun> runs;

        public FishStock(ICoreServerAPI sapi, ILogger logger)
        {
            this.sapi = sapi;
            sapi.Event.ServerRunPhase(EnumServerRunPhase.GameReady, () => Load(logger));
        }

        public IReadOnlyList<FishRun> Runs => runs;
        public IReadOnlyList<EntityProperties> RiverFish => riverFish;

        private void Load(ILogger logger)
        {
            var fish = sapi.World.EntityTypes.Where(t => t.Class == "EntityFish" && t.Server?.SpawnConditions?.Climate != null && ItemOf(t) != null).ToList();
            riverFish = fish.Where(t => t.Attributes?["riverOnly"].AsBool() == true).ToList();
            freshFish = fish.Where(t => t.Code.Path.Contains("-freshwater-")).ToList();
            seaFish = fish.Where(t => t.Code.Path.Contains("-saltwater-")).ToList();

            runs = new List<FishRun>();
            foreach (var (file, run) in sapi.Assets.GetMany<FishRun>(logger, "config/fishruns"))
            {
                run.Type = run.Fish == null ? null : sapi.World.GetEntityType(run.Fish);
                if (run.Type == null || ItemOf(run.Type) == null) logger.Warning("Fish run " + file + " skipped: no fish " + run.Fish);
                else runs.Add(run);
            }
        }

        public static CollectibleObject ItemOf(EntityProperties type) => type.Drops is { Length: > 0 } ? type.Drops[0].ResolvedItemstack?.Collectible : null;

        private ClimateCondition Climate(BlockPos pos)
        {
            // The same height the game uses for fish, so that a deep valley isn't warmer.
            var at = new BlockPos(pos.X, (int)(sapi.World.SeaLevel * 1.09), pos.Z, 0);
            return sapi.World.BlockAccessor.GetClimateAt(at, EnumGetClimateMode.WorldGenValues);
        }

        private static List<EntityProperties> Suited(List<EntityProperties> fish, ClimateCondition climate)
        {
            return climate == null ? new List<EntityProperties>() : fish.Where(t => t.Server.SpawnConditions.Climate.MatchesClimate(climate)).ToList();
        }

        public List<EntityProperties> RiverFishAt(BlockPos pos) => Suited(riverFish, Climate(pos));

        public FishRun RunAt(BlockPos pos) => RunAt(pos, sapi.World.Calendar.GetSeason(pos));

        public FishRun RunAt(BlockPos pos, EnumSeason season)
        {
            if (!RiverFishingModSystem.Config.SeasonalRuns) return null;
            ClimateCondition climate = Climate(pos);
            if (climate == null) return null;
            return runs.Find(r => r.Season == season && climate.WorldGenTemperature >= r.MinTemp && climate.WorldGenTemperature <= r.MaxTemp);
        }

        /// <summary>A fish for a trap at this place, or null if nothing small enough lives here.</summary>
        public ItemStack PickForTrap(BlockPos pos, RiverSpot spot, FishRun run)
        {
            Random rand = sapi.World.Rand;
            EntityProperties type = null;
            if (run != null && rand.NextDouble() < run.Share) type = run.Type;
            if (type == null)
            {
                List<EntityProperties> choice = null;
                if (spot.Fresh && spot.River && rand.NextDouble() < RiverFishingModSystem.Config.RiverFishShare) choice = RiverFishAt(pos);
                if (choice == null || choice.Count == 0) choice = Suited(spot.Fresh ? freshFish : seaFish, Climate(pos));
                choice.RemoveAll(t => t.CollisionBoxSize.X > LargestTrapFish);
                if (choice.Count == 0) return null;
                type = choice[rand.Next(choice.Count)];
            }

            CollectibleObject item = ItemOf(type);
            // Half of them are young ones, except in a run: only grown fish swim up to spawn.
            if (type != run?.Type && rand.Next(2) == 0) item = sapi.World.GetItem(item.CodeWithVariant("age", "juvenile")) ?? item;
            return new ItemStack(item);
        }
    }
}
