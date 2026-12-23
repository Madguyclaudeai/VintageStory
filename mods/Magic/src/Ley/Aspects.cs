using System;

namespace Magic.Ley
{
    /// <summary>The kinds of energy a leyline can carry. The order is part of the world seed's meaning: only ever add at the end.</summary>
    public static class Aspects
    {
        public static readonly string[] Codes = { "fire", "water", "earth", "air", "frost", "life", "light", "shadow" };

        /// <summary>Colours for the debug map, 0xRRGGBB.</summary>
        public static readonly int[] MapColors = { 0xF0561E, 0x2E7BE6, 0xB07A3A, 0xC9E3EC, 0x7FE0FF, 0x4CD964, 0xFFE27A, 0x8E4FD0 };

        public static int Count => Codes.Length;
        public static int IndexOf(string code) => Array.IndexOf(Codes, code);
    }
}
