using System;
using System.Collections.Concurrent;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace HarshSeasons
{
    /// <summary>
    /// Says how deep snow may get at a place, from how cold the middle of winter is there. Called from the
    /// game's snow thread.
    /// </summary>
    public class SnowDepthSystem : ModSystem
    {
        public const int VanillaLayers = 3;
        private const int HeightBand = 8;

        public static SnowDepthSystem Instance { get; private set; }

        private readonly ConcurrentDictionary<(int, int, int, int), float> winterTemperature = new ConcurrentDictionary<(int, int, int, int), float>();
        private ICoreServerAPI sapi;

        public HarshConfig Config { get; private set; }
        public ICoreServerAPI Api => sapi;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            Config = api.ModLoader.GetModSystem<HarshSeasonsModSystem>().Config;
            Instance = this;
        }

        public override void Dispose()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>Most layers snow can reach in this chunk column at this height; 3 is the vanilla depth.</summary>
        public int MaxLayersAt(int chunkX, int y, int chunkZ)
        {
            if (Config.MaxSnowLayers <= VanillaLayers) return VanillaLayers;
            float winter = MidwinterTemperature(chunkX, y, chunkZ);
            float span = Math.Max(0.1f, Config.DeepSnowStartsBelow - Config.FullDepthBelow);
            float t = GameMath.Clamp((Config.DeepSnowStartsBelow - winter) / span, 0f, 1f);
            return VanillaLayers + (int)Math.Round(t * (Config.MaxSnowLayers - VanillaLayers));
        }

        /// <summary>
        /// Average temperature of the coldest time of this year. January and July are both looked at, because
        /// the coldest one depends on the hemisphere.
        /// </summary>
        public float MidwinterTemperature(int chunkX, int y, int chunkZ)
        {
            IGameCalendar cal = sapi.World.Calendar;
            int year = (int)(cal.TotalDays / cal.DaysPerYear);
            var key = (chunkX, y / HeightBand, chunkZ, year);
            if (winterTemperature.TryGetValue(key, out float cached)) return cached;

            if (winterTemperature.Count > 50000) winterTemperature.Clear();
            var pos = new BlockPos(chunkX * GlobalConstants.ChunkSize + 16, y / HeightBand * HeightBand, chunkZ * GlobalConstants.ChunkSize + 16, 0);
            float january = DayAverage(pos, (year + 0.5 / 12) * cal.DaysPerYear);
            float july = DayAverage(pos, (year + 6.5 / 12) * cal.DaysPerYear);
            return winterTemperature[key] = Math.Min(january, july);
        }

        /// <summary>For the test command, after it changes the weather.</summary>
        public void ForgetClimate() => winterTemperature.Clear();

        private float DayAverage(BlockPos pos, double totalDays)
        {
            double day = Math.Floor(totalDays);
            float sum = 0;
            // 4 AM is the coldest hour and 4 PM the warmest.
            foreach (double hour in new[] { 4.0, 10.0, 16.0, 22.0 })
            {
                sum += sapi.World.BlockAccessor.GetClimateAt(pos, EnumGetClimateMode.ForSuppliedDate_TemperatureOnly, day + hour / 24).Temperature;
            }
            return sum / 4;
        }
    }
}
