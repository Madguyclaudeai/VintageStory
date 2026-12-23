using System;
using System.Collections.Generic;
using System.Linq;
using RuinsOverhaul.Planning;
using Vintagestory.API.Common;

namespace RuinsOverhaul.Building
{
    /// <summary>A block in a building that hasn't been turned to face its street yet: one block id for each quarter turn.</summary>
    public class Piece
    {
        public Block[] Blocks = new Block[4];
        /// <summary>Type of the game's clutter block, or null; and the quarter turns it stands at.</summary>
        public string Clutter;
        public int Angle;
        public Block Block => Blocks[0];
        public bool Wooden => Blocks[0].BlockMaterial == EnumBlockMaterial.Wood || Blocks[0].BlockMaterial == EnumBlockMaterial.Plant || Blocks[0].BlockMaterial == EnumBlockMaterial.Leaves;
    }

    /// <summary>Finds blocks by code. One per kind of rock, shared by all buildings on it.</summary>
    public class BlockSource
    {
        // Counter-clockwise, as buildings turn.
        static readonly string[] Dirs = { "north", "west", "south", "east" };
        static readonly Dictionary<string, string> RockStandIn = new Dictionary<string, string> { ["scoria"] = "basalt", ["tuff"] = "andesite", ["halite"] = "sandstone", ["travertine"] = "limestone", ["obsidian"] = "basalt", ["kimberlite"] = "peridotite", ["suevite"] = "granite" };

        readonly IWorldAccessor world;
        readonly ILogger log;
        readonly Dictionary<string, Piece> pieces = new Dictionary<string, Piece>();
        readonly HashSet<string> missing;
        public readonly string Rock;

        public BlockSource(IWorldAccessor world, ILogger log, string rock, HashSet<string> missing)
        {
            this.world = world; this.log = log; this.missing = missing;
            Rock = rock != null && RockStandIn.TryGetValue(rock, out string other) ? other : rock ?? "granite";
        }

        Block Find(string code)
        {
            var block = world.GetBlock(new AssetLocation(code.Replace("{rock}", Rock)));
            if (block == null && code.Contains("{rock}")) block = world.GetBlock(new AssetLocation(code.Replace("{rock}", "granite")));
            if (block == null && missing.Add(code)) log.Warning("Ruins: no block '{0}', leaving it out.", code);
            return block;
        }

        /// <summary>A block that looks the same from all sides. Null when there is no such block.</summary>
        public Piece Get(string code) => Cached(code, _ => code);
        /// <summary>{axis}: beams and planks; {pane}: window panes. <paramref name="alongX"/> as seen by the building.</summary>
        public Piece Axis(string code, bool alongX) => Cached(code + (alongX ? "|x" : "|z"), turn =>
        {
            bool x = alongX == (turn % 2 == 0);
            // Panes are named after the way one looks through them.
            return code.Replace("{axis}", x ? "we" : "ns").Replace("{pane}", x ? "ns" : "ew");
        });
        /// <summary>{dir}: 0 north, 1 west, 2 south, 3 east, as seen by the building.</summary>
        public Piece Dir(string code, int dir) => Cached(code + "|" + dir, turn => code.Replace("{dir}", Dirs[(dir + turn) % 4]));

        Piece Cached(string key, System.Func<int, string> code)
        {
            if (pieces.TryGetValue(key, out var piece)) return piece;
            piece = new Piece();
            for (int turn = 0; turn < 4; turn++) piece.Blocks[turn] = Find(code(turn));
            if (piece.Blocks.Any(b => b == null)) piece = null;
            return pieces[key] = piece;
        }

        /// <summary>One of the game's clutter shapes with its back to a side of the building.</summary>
        public Piece Clutter(string type, int back)
        {
            string key = "clutter:" + type + "|" + back;
            if (pieces.TryGetValue(key, out var piece)) return piece;
            var block = Find("clutter");
            return pieces[key] = block == null ? null : new Piece { Blocks = new[] { block, block, block, block }, Clutter = type, Angle = back };
        }
    }

    /// <summary>What one building is made of: its people's style, the local rock, and the wear of the years.</summary>
    public class Palette
    {
        readonly Style style;
        readonly string[] walls, upper;
        readonly string roof;
        readonly double age;
        readonly bool wet, shaken;
        public readonly BlockSource Blocks;

        public Palette(TownPlan plan, BlockSource blocks, bool wet)
        {
            style = plan.Style;
            Blocks = blocks;
            var rand = new Hash(plan.Seed, 77);
            walls = rand.Pick(style.Walls);
            upper = style.UpperWalls == null ? walls : rand.Pick(style.UpperWalls);
            roof = style.Roof == null ? null : rand.Pick(style.Roof);
            age = plan.Buried ? plan.Age * 0.3 : plan.Age;
            this.wet = wet && !plan.Buried;
            shaken = plan.Cause == Cause.Earthquake || plan.Cause == Cause.Landslide;
        }

        public bool FlatRoof => roof == null;

        /// <summary>The block as the weather and the collapse left it.</summary>
        Piece Worn(string code, ref Hash rand)
        {
            double roll = rand.Next();
            if (wet && roll < age * 0.35) { var p = Variant(style.Mossy, code, ref rand); if (p != null) return p; }
            else if (roll > 1 - (shaken ? 0.25 : 0.1)) { var p = Variant(style.Cracked, code, ref rand); if (p != null) return p; }
            return Blocks.Get(code);
        }

        Piece Variant(Dictionary<string, string[]> variants, string code, ref Hash rand)
        {
            foreach (var kv in variants) if (code.StartsWith(kv.Key, StringComparison.Ordinal)) return Blocks.Get(rand.Pick(kv.Value));
            return null;
        }

        public Piece Foundation(ref Hash rand) => Worn(rand.Pick(style.Foundation), ref rand);
        public Piece Wall(bool upperFloor, ref Hash rand) => Worn(rand.Pick(upperFloor ? upper : walls), ref rand);
        public Piece TownWall(ref Hash rand) => Worn(style.TownWall ?? style.Foundation[0], ref rand);
        public Piece Paving(ref Hash rand) => Blocks.Get(rand.Pick(style.Paving));
        public Piece Post() => style.Frame == null ? null : Blocks.Get(style.Frame.Replace("{axis}", "ud"));
        public Piece Beam(bool alongX) => style.Frame == null ? null : Blocks.Axis(style.Frame, alongX);
        public Piece Floor(bool alongX) => Blocks.Axis(style.Floor, alongX);
        public Piece FlatRoofBlock() => Blocks.Get(style.FlatRoof ?? style.Floor.Replace("{axis}", "ns"));
        /// <summary>A roof slope that rises toward a side.</summary>
        public Piece Slope(int highSide) => Blocks.Dir("slantedroofing-" + roof + "-{dir}-free", highSide);
        public Piece Ridge(bool alongX) => Blocks.Axis("slantedroofingridge-" + roof + "-{axis}-free", alongX);
        /// <summary>A step that rises toward a side.</summary>
        public Piece Stair(int highSide) => Blocks.Dir(style.Stairs, highSide);
        public Piece Clutter(string type, int back) => Blocks.Clutter(type, back);
        public Piece Cache(string type) => Blocks.Get("ruinsoverhaul:cache-" + type);
    }
}
