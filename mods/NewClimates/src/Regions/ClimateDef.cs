using System.Collections.Generic;

namespace NewClimates.Regions
{
    public enum ClimateGroup { Earthly, Strange, Evil }

    /// <summary>One climate, read from assets/*/config/climates/*.json. Other mods can add their own files.</summary>
    public class ClimateDef
    {
        public string Code;
        public ClimateGroup Group;
        public float Weight = 1;
        public WhereDef Where = new WhereDef();
        public MapsDef Maps = new MapsDef();
        public ShapeDef Shape;
        public RockDef Rock;
        public GroundDef[] Ground = new GroundDef[0];
        /// <summary>Steep ground shows bare rock instead of soil.</summary>
        public bool BareCliffs;
        public FeatureDef[] Features = new FeatureDef[0];
        public LandmarkDef Landmark;
        public AtmosphereDef Atmosphere;
    }

    /// <summary>What the land must be like at the middle of a region. Heights count from sea level, rain is 0 to 1.</summary>
    public class WhereDef
    {
        public float MinTemp = -50, MaxTemp = 50, MinRain = 0, MaxRain = 1;
        public float MinHeight = -4, MaxHeight = 200, MaxRelief = 200;
        /// <summary>Share of the region that is sea.</summary>
        public float MinSea = 0, MaxSea = 0.35f;
    }

    /// <summary>Changes to the game's own maps inside the region, all 0 to 1. The game's plants, animals, grass colour and springs follow.</summary>
    public class MapsDef
    {
        public float? Rain, Forest, Shrubs, GeologicActivity;
    }

    public class ShapeDef
    {
        public string Type = "plain";
        /// <summary>Lowest ground of the region above sea level.</summary>
        public float Above = 2;
        /// <summary>How much of the land's own hills stays, 0 to 1.</summary>
        public float Keep = 0.3f;
        public float Amplitude = 3, Scale = 80;
        /// <summary>For shapes made of single towers, pits or mounds.</summary>
        public float Spacing = 50, Chance = 0.5f;
        public float[] Radius = { 7, 14 }, Height = { 20, 45 };
        /// <summary>Wetlands: how deep pools get and how much of the ground is under water.</summary>
        public float Depth = 2, WaterShare = 0.5f;
        /// <summary>Wetlands: land up to this high above sea level is pressed down to the water.</summary>
        public float Press = 12;
        public string Water = "game:water-still-7";
    }

    public class RockDef
    {
        /// <summary>One rock, or bands from bottom to top as "code*thickness".</summary>
        public string[] Bands;
        public int Depth = 40;
        /// <summary>How far bands bend up and down.</summary>
        public float Bend = 3;
    }

    /// <summary>Top layers of the ground. The first entry whose noise range fits a column is used.</summary>
    public class GroundDef
    {
        /// <summary>From top to bottom, "code*thickness".</summary>
        public string[] Layers;
        /// <summary>land, water or any.</summary>
        public string On = "land";
        public float NoiseMin = 0, NoiseMax = 1, Scale = 30;
        public int MinSlope = 0, MaxSlope = 99;
        /// <summary>Remove the grass the game put on top.</summary>
        public bool Clear = true;
    }

    public class FeatureDef
    {
        public string Type;
        /// <summary>Tries per chunk; fractions are a chance.</summary>
        public float PerChunk = 1;
        /// <summary>land, water, coast (either) or any.</summary>
        public string On = "land";
        public int MinDepth = 1, MaxDepth = 3;
        public int MaxSlope = 3;
        /// <summary>Only where this noise is inside the range, for groves and clearings.</summary>
        public float NoiseMin = 0, NoiseMax = 1, Scale = 60;
        public string[] Blocks, Extra, Leaves;
        public string Liquid;
        public string[] Trees;
        public float[] Radius = { 1, 2 }, Height = { 4, 8 }, Count = { 4, 10 };
        public float Spread = 5, Chance = 0.5f;
    }

    /// <summary>Large single shapes scattered through a region: volcano or crater.</summary>
    public class LandmarkDef
    {
        public string Type = "volcano";
        public int Spacing = 560;
        public float Chance = 0.8f;
        public float[] Radius = { 120, 200 }, Height = { 45, 90 };
    }

    public class AtmosphereDef
    {
        public float Fog;
        public float[] FogColor;
        /// <summary>How strongly the colour takes over, 0 to 1.</summary>
        public float FogColorWeight = 0.6f;
        public float[] LightColor;
        public float Brightness = 1;
        /// <summary>Mist that hangs near the ground, only at dawn when DawnOnly is set.</summary>
        public bool DawnOnly;
    }
}
