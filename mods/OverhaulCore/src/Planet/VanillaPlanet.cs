using System;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace OverhaulCore.Planet
{
    /// <summary>
    /// The game's own world seen as a planet, for worlds without a planned one. It knows sea, climate and latitude from the
    /// game's maps; there are no continents, plates or mountain plan, and <see cref="PlanetSpot.Shore"/> only says land (1) or
    /// sea (-1).
    /// </summary>
    public class VanillaPlanet : IPlanet
    {
        readonly ICoreServerAPI sapi;
        readonly GenMaps maps;
        readonly object genLock = new object();

        public VanillaPlanet(ICoreServerAPI sapi)
        {
            this.sapi = sapi;
            maps = sapi.ModLoader.GetModSystem<GenMaps>();
        }

        public bool Ready => maps?.oceanGen != null && maps.climateGen != null;
        public int SizeX => sapi.WorldManager.MapSizeX;
        public int SizeZ => sapi.WorldManager.MapSizeZ;
        public bool IsPlanned => false;
        public Landmass[] Landmasses { get; } = Array.Empty<Landmass>();
        public double Latitude(double z) => sapi.World.Calendar?.OnGetLatitude?.Invoke(z) ?? 0;

        public PlanetSpot At(double x, double z)
        {
            int ocean, climate;
            // The game's layers keep their random state in fields, so only one thread may use them at a time.
            lock (genLock)
            {
                ocean = Pixel(maps.oceanGen, maps.noiseSizeOcean, x, z);
                climate = Pixel(maps.climateGen, maps.noiseSizeClimate, x, z);
            }
            // The game makes salt water where the map lowers the land by more than a block.
            bool sea = ocean * (sapi.WorldManager.MapSizeY / 256) * 0.33333f > 1;
            return new PlanetSpot
            {
                Shore = sea ? -1 : 1,
                Ocean = ocean,
                Temperature = Climate.GetScaledAdjustedTemperatureFloat((climate >> 16) & 0xff, 0),
                Rain = ((climate >> 8) & 0xff) / 255f,
                Latitude = (float)Latitude(z)
            };
        }

        int Pixel(MapLayerBase layer, int perRegion, double x, double z)
        {
            double blocks = (double)sapi.WorldManager.RegionSize / perRegion;
            return layer.GenLayer((int)Math.Floor(x / blocks), (int)Math.Floor(z / blocks), 1, 1)[0];
        }
    }
}
