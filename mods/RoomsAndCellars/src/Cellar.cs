using System;
using OverhaulCore.Rooms;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace RoomsAndCellars
{
    /// <summary>What keeps a cellar from cooling as well as it could.</summary>
    public enum CellarLoss { None, Size, Walls, Daylight, Draft }

    /// <summary>How well a room cools food. The game's own formula, except that size counts gradually.</summary>
    public readonly struct Cellar
    {
        private const float WallWeight = 0.5f, DaylightWeight = 0.4f;
        private const float DeepSoilTemperature = 5f;

        /// <summary>0 is as warm as outside, 1 is as cool as deep soil.</summary>
        public readonly float Cooling;
        public readonly CellarLoss WorstLoss;

        private readonly float sizeShare, sunny, soilTemperature;
        private readonly bool wasCellar;
        private readonly float gameCooling;

        public Cellar(AirSpace space, RoomUpgrades upgrades, RoomsConfig config)
        {
            int full = upgrades.StrawCeiling ? Math.Max(config.StrawCoolingVolume, config.FullCoolingVolume) : config.FullCoolingVolume;
            sizeShare = GameMath.Clamp(1f - (space.Volume - full) / (float)Math.Max(1, config.FadeVolume), 0f, 1f);
            sunny = space.SunnyShare;
            float warmWalls = GameMath.Clamp(space.OtherFaces / (float)Math.Max(1, space.CoolingFaces), 0f, 1f);
            float draftShare = space.DraftyDoors.Count > 0 ? config.DraftyDoorCooling : 1f;

            float walls = WallWeight * warmWalls, daylight = DaylightWeight * sunny;
            gameCooling = 1f - walls - daylight;
            Cooling = Math.Max(0f, gameCooling) * sizeShare * draftShare;

            // The game's own limit for a cellar. Those never get worse than the game makes them.
            wasCellar = IsGameCellar(space) && space.DraftyDoors.Count == 0;
            soilTemperature = Math.Min(DeepSoilTemperature, Math.Max(config.ColdestCellar,
                DeepSoilTemperature - (upgrades.Vented ? config.VentCooling : 0) - (upgrades.Iced ? config.IceCooling : 0)));

            WorstLoss = CellarLoss.None;
            float worst = 0.03f;
            void Compare(float loss, CellarLoss kind, ref CellarLoss now)
            {
                if (loss <= worst) return;
                worst = loss;
                now = kind;
            }
            Compare(1f - sizeShare, CellarLoss.Size, ref WorstLoss);
            Compare(walls, CellarLoss.Walls, ref WorstLoss);
            Compare(daylight, CellarLoss.Daylight, ref WorstLoss);
            Compare(1f - draftShare, CellarLoss.Draft, ref WorstLoss);
        }

        public static bool IsGameCellar(AirSpace space)
        {
            int x = space.SizeX, y = space.SizeY, z = space.SizeZ;
            if (x <= 7 && y <= 7 && z <= 7) return true;
            if (space.Volume > 150) return false;
            return (x <= 9 && y <= 7 && z <= 7) || (x <= 7 && y <= 9 && z <= 7) || (x <= 7 && y <= 7 && z <= 9);
        }

        /// <summary>How fast food spoils here. 1 is normal, lower is better.</summary>
        public float PerishRate(float outsideTemperature, int sunlight)
        {
            float rate = Rate(TemperatureAt(outsideTemperature, sunlight, Cooling, sizeShare, soilTemperature));
            if (wasCellar) rate = Math.Min(rate, Rate(TemperatureAt(outsideTemperature, sunlight, gameCooling, 1f, DeepSoilTemperature)));
            return rate;
        }

        private float TemperatureAt(float outside, int sunlight, float cooling, float smallness, float soil)
        {
            // Sun on the food warms it; the game makes that count most in a small room.
            float small = 0.3f * cooling + 1.75f * sunny, large = 1.25f * sunny;
            float sunWeight = GameMath.Clamp(0.1f + GameMath.Lerp(large, small, smallness), 0f, 1.5f);
            float air = outside + GameMath.Clamp(sunlight - 11, 0, 10) * sunWeight;
            return Math.Min(air, GameMath.Lerp(air, soil, cooling));
        }

        /// <summary>The game's curve from temperature to spoiling.</summary>
        private static float Rate(float temperature)
        {
            return Math.Max(0.1f, Math.Min(2.4f, (float)Math.Pow(3, temperature / 19 - 1.2) - 0.1f));
        }
    }
}
