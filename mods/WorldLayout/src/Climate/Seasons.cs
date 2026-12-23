using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace WorldLayout.Climate
{
    /// <summary>
    /// One latitude for the whole planet, and seasons that grow with distance from the sea as well as from the equator: mild
    /// years on the coasts, hot summers and hard winters deep inland. Runs the same on server and client.
    /// </summary>
    public class Seasons
    {
        /// <summary>How much of the game's own seasonal swing a coast and a deep interior get.</summary>
        const float CoastSwing = 0.55f, InteriorSwing = 1.15f;

        readonly ICoreAPI api;
        SeasonMap map;

        public Seasons(ICoreAPI api) => this.api = api;
        public SeasonMap Map => map;
        public void Set(SeasonMap newMap) => map = newMap;

        /// <summary>Replaces the game's repeating climate bands, unless another mod already has its own latitude.</summary>
        public void TakeLatitude(ILogger logger)
        {
            if (map == null || api.World.Calendar == null) return;
            string owner = api.World.Calendar.OnGetLatitude?.Method.DeclaringType?.Assembly.GetName().Name;
            if (owner != null && owner != GetType().Assembly.GetName().Name && !owner.StartsWith("VS", StringComparison.Ordinal) && !owner.StartsWith("Vintagestory", StringComparison.Ordinal))
            {
                logger.Warning("{0} already sets the latitude, so World Layout leaves it alone. Day length and seasons follow that mod.", owner);
                return;
            }
            api.World.Calendar.OnGetLatitude = z => map.Latitude(z);
        }

        /// <summary>The game's temperature already holds its full seasonal swing; this adds or takes away the difference.</summary>
        public void OnGetClimate(ref ClimateCondition climate, BlockPos pos, EnumGetClimateMode mode, double totalDays)
        {
            var m = map;
            if (m == null || mode == EnumGetClimateMode.WorldGenValues) return;
            var calendar = api.World.Calendar;
            double latitude = calendar.OnGetLatitude(pos.Z);
            float swing = CoastSwing + (InteriorSwing - CoastSwing) * m.InlandAt(pos.X, pos.Z);

            // As in the game: January is coldest in the north, July in the south. A fixed season is the same everywhere.
            double coldest = 0.5, month = totalDays / calendar.DaysPerYear % 1 * 12;
            if (calendar.SeasonOverride is float fixedSeason) month = fixedSeason * 12;
            else if (latitude <= 0) coldest = 6.5;
            double summer = GameMath.Smootherstep(Math.Abs(GameMath.CyclicValueDistance(coldest, month, 12) / 6));
            climate.Temperature += (float)((swing - 1) * Math.Abs(latitude) * 65 * (summer - 0.5));
        }
    }
}
