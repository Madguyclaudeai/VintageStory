namespace CavesOverhaul
{
    /// <summary>ModConfig/cavesoverhaul.json. Changes only affect land that hasn't been generated yet.</summary>
    public class CavesConfig
    {
        /// <summary>How many of the game's own tunnels to keep: 1 = all, 0 = none.</summary>
        public double VanillaTunnels = 1;

        /// <summary>Multiplies the chance of every cave type below.</summary>
        public double Amount = 1;

        // Chance per suitable 256 x 256 area.
        public double KarstCaves = 0.85;
        public double LavaTubes = 0.7;
        public double SeaCaves = 0.6;
        public double IceCaves = 0.5;
        public double CrystalHollows = 0.15;
        public double HugeCaverns = 0.05;
        public double UndergroundRivers = 0.16;
        public double Rifts = 0.22;
        public double Ravines = 0.09;

        /// <summary>With River Currents installed, underground rivers use its flowing water.</summary>
        public bool FlowingRivers = true;

        /// <summary>Dripstone, flowstone, cave pearls and icicles: 1 = normal, 0 = none.</summary>
        public double Dripstone = 1;

        /// <summary>Moss, fungi and glowing caps: 1 = normal, 0 = none.</summary>
        public double CaveLife = 1;

        /// <summary>Also dress the game's own tunnels, not just this mod's caves.</summary>
        public bool DressVanillaTunnels = true;
    }
}
