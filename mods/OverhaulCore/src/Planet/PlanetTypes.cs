namespace OverhaulCore.Planet
{
    /// <summary>How a landmass is built.</summary>
    public enum LandType : byte { None, Compact, Broken, Island, Archipelago, Polar, Subcontinent, OceanIsland }

    /// <summary>How big a single piece of land is.</summary>
    public enum LandSize : byte { None, SmallIsland, LargeIsland, Subcontinent, Continent }

    /// <summary>One continent, subcontinent or group of ocean islands of the plan.</summary>
    public class Landmass
    {
        public int Id;
        public LandType Type;
        /// <summary>Middle of its land, in blocks.</summary>
        public int X, Z;
        /// <summary>Land area in square blocks, all its islands included.</summary>
        public double Area;
        /// <summary>Its largest single piece, in square blocks.</summary>
        public double MainlandArea;
        /// <summary>Separate pieces of land.</summary>
        public int Pieces;
        /// <summary>Share of its land in mountain ranges.</summary>
        public float MountainShare;
    }

    /// <summary>Everything the plan says about one spot. All of it is known before any land generates.</summary>
    public struct PlanetSpot
    {
        /// <summary>Blocks to the nearest coast: positive on land, negative at sea.</summary>
        public float Shore;
        /// <summary>The game's ocean map value: 0 on land, up to 255 (deepest).</summary>
        public float Ocean;
        /// <summary>Yearly average at sea level, degrees C.</summary>
        public float Temperature;
        /// <summary>Rainfall 0 to 1.</summary>
        public float Rain;
        /// <summary>0 to 1: how mountainous. Half or more is a mountain range.</summary>
        public float Mountain;
        /// <summary>0 for young, sharp ranges (coastal and collision ranges at plate edges) to 1 for old, worn ones. Only means something in mountains.</summary>
        public float RangeAge;
        /// <summary>0 to 1: a rift, where a plate is pulling apart (a rift valley on land, a ridge at sea).</summary>
        public float Rift;
        /// <summary>0 near the sea to 1 deep inland.</summary>
        public float Inland;
        /// <summary>1 at the north pole, 0 at the equator, -1 at the south pole.</summary>
        public float Latitude;
        /// <summary>0 for open ocean, else an id in <see cref="IPlanet.Landmasses"/>.</summary>
        public int Landmass;
        public int Plate;
        public bool IsLand => Shore > 0;
    }

    /// <summary>The layout of the whole world. World Layout provides one; without it the game's own maps answer.</summary>
    public interface IPlanet
    {
        int SizeX { get; }
        int SizeZ { get; }
        /// <summary>False when this only reports the game's own world, which has no plates, continents or mountain plan.</summary>
        bool IsPlanned { get; }
        /// <summary>Continents and larger pieces; empty when not planned.</summary>
        Landmass[] Landmasses { get; }
        /// <summary>1 at the north pole to -1 at the south pole.</summary>
        double Latitude(double z);
        /// <summary>Safe to call from any thread.</summary>
        PlanetSpot At(double x, double z);
    }
}
