using System.Collections.Generic;

namespace RuinsOverhaul.Planning
{
    /// <summary>
    /// How one people built. From config/ruinstyles.json; other mods can patch it or add their own file of the same name.
    /// Block codes may hold {rock} (the local stone), {axis} (ns or we), {dir} (north, east, south, west).
    /// </summary>
    public class Style
    {
        public string Code;
        public float Weight = 1;
        public float MinTemp = -50, MaxTemp = 50;
        public int MinRain = 0, MaxRain = 255;

        public string[] Foundation;
        /// <summary>Sets of wall blocks; a town uses one set, a building mixes the blocks of the set.</summary>
        public string[][] Walls;
        /// <summary>Upper floors and gables. Same as the walls when left out.</summary>
        public string[][] UpperWalls;
        /// <summary>Corner posts and beams, as {axis} log blocks (ud, ns, we). Left out: corners are wall.</summary>
        public string Frame;
        public string Floor;
        /// <summary>Materials of the game's slanted roofing. Left out: flat roofs.</summary>
        public string[] Roof;
        public string FlatRoof;
        public string[] Paving;
        public string TownWall;
        public string Stairs = "cobblestonestairs-{rock}-up-{dir}-free";

        /// <summary>Start of a block code: what it may look like after standing in the weather or shaking.</summary>
        public Dictionary<string, string[]> Mossy = new Dictionary<string, string[]>();
        public Dictionary<string, string[]> Cracked = new Dictionary<string, string[]>();

        public bool Fits(float temp, int rain) => temp >= MinTemp && temp <= MaxTemp && rain >= MinRain && rain <= MaxRain;
    }
}
