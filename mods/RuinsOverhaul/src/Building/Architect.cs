using System;
using System.Collections.Generic;
using RuinsOverhaul.Planning;

namespace RuinsOverhaul.Building
{
    /// <summary>Builds each kind of building as it stood on its last good day. <see cref="Collapse"/> does the rest.</summary>
    public class Architect
    {
        const int North = 0, West = 1, South = 2, East = 3;

        readonly TownPlan plan;
        readonly Lot lot;
        readonly Palette pal;
        Hash rand;
        Volume v;
        int w, d;

        Architect(TownPlan plan, Lot lot, Palette pal)
        {
            this.plan = plan; this.lot = lot; this.pal = pal;
            rand = new Hash(lot.Seed, 2);
            w = lot.Width; d = lot.Depth;
        }

        public static Volume Build(TownPlan plan, Lot lot, Palette pal)
        {
            var a = new Architect(plan, lot, pal);
            a.Build();
            return a.v;
        }

        void Build()
        {
            switch (lot.Kind)
            {
                case BuildingKind.Cottage: Dwelling(1, new[] { "bed/bed-straw-ruined1", "table-ruined1", "crate/crate-small-junk", "pile-pottery1", "bucket1", "shelf-empty" }, "household"); break;
                case BuildingKind.House: Dwelling(2, new[] { "bed/bed-ruined2", "table-aged", "chair-ruined1", "wardrobe-small", "pile-cloth2", "shelf-empty", "pile-pottery3", "coatrack-ruined1", "candlestubs-bunch1" }, "household"); break;
                case BuildingKind.Farmhouse: Dwelling(1, new[] { "bed/bed-straw-ruined2", "sacks1", "trough/small1", "tool-hoe", "tool-scythe", "crate/crate-large-rot", "table1x1-crude", "bucket2" }, "farm"); break;
                case BuildingKind.Workshop: Dwelling(1, new[] { "pile-woodworkingtools", "shelf-woodworkingtools", "table-ruined3", "grinding-stone", "pile-cloth4", "crate/large-tools1", "crate/crate-medium-junk", "rubble-wood2" }, "workshop"); break;
                case BuildingKind.Smithy: Smithy(); break;
                case BuildingKind.Granary: Granary(); break;
                case BuildingKind.Tavern: Tavern(); break;
                case BuildingKind.Hall: Hall(); break;
                case BuildingKind.Temple: Temple(); break;
                case BuildingKind.Minehead: Minehead(); break;
            }
        }

        // ---------------------------------------------------------------- the buildings

        void Dwelling(int floors, string[] things, string cache)
        {
            bool cellar = rand.Chance(0.35) && !plan.Buried;
            Shell(floors, 3, cellar ? 4 : 1);
            Door(w / 2, 1);
            Windows(floors, 3, 3);
            if (floors > 1) InnerStairs(3);
            Hearth(w - 2);
            Furnish(0, things, 0.3);
            Store(0, cache, rand.Chance(0.65) ? 1 : 0);
            if (floors > 1) { Furnish(4, things, 0.25); Store(4, cache, rand.Chance(0.4) ? 1 : 0); }
            if (cellar) Cellar("cellar", rand.Int(1, 2));
        }

        void Smithy()
        {
            Shell(1, 4, 1);
            // Open front: the smith worked half in the street.
            for (int x = 2; x < w - 2; x++) for (int y = 1; y <= 3; y++) v.Clear(x, y, 0);
            Windows(1, 4, 4);
            int fx = w - 3, fz = d - 3;
            v.Set(fx, 1, fz, Part.Furniture, pal.Blocks.Get("forge"));
            v.Set(fx + 1, 1, fz, Part.Furniture, pal.Clutter("bellowsagedsmall1", East));
            for (int y = 1; y <= 7; y++) v.Set(fx, y, d - 2, Part.Wall, pal.Blocks.Get("claybricks-damaged-fire"));
            v.Set(fx - 2, 1, fz - 1, Part.Furniture, pal.Clutter("anvil-broken" + rand.Int(1, 3), North));
            v.Set(fx - 3, 1, fz + 1, Part.Furniture, pal.Clutter("bucket1", North));
            Furnish(0, new[] { "pile-tools1", "pile-tools3", "shelf-tools", "crate/crate-large-ore1", "crate/large-metaljunk1", "tool-hammer", "pile-trash-scrap", "grinding-stone" }, 0.4);
            Store(0, "smithy", 2);
        }

        void Granary()
        {
            Shell(1, 4, rand.Chance(0.5) ? 4 : 1);
            Door(w / 2, 2);
            // Bins of planks along both sides.
            for (int z = 2; z < d - 2; z += 3)
                for (int side = 0; side < 2; side++)
                {
                    int x = side == 0 ? 1 : w - 2;
                    v.Set(x, 1, z, Part.Furniture, pal.Clutter("sacks" + rand.Int(1, 3), side == 0 ? West : East));
                    if (rand.Chance(0.6)) v.Set(x, 1, z + 1, Part.Furniture, pal.Clutter("crate/crate-large-rot", West));
                }
            Furnish(0, new[] { "sacks2", "agriculture1", "agriculture3", "crate/crate-large-rot", "crate/crate-small-rot" }, 0.35);
            Store(0, "granary", 2);
            if (v.Deep > 3) Cellar("granary", 1);
        }

        void Tavern()
        {
            Shell(2, 3, 4);
            Door(w / 2, 2);
            Windows(2, 3, 3);
            InnerStairs(3);
            for (int x = 3; x < w - 3; x += 3)
            {
                v.Set(x, 1, 3, Part.Furniture, pal.Clutter("table-tavern-single", North));
                if (rand.Chance(0.6)) v.Set(x, 1, 4, Part.Furniture, pal.Clutter("chair-ruined" + rand.Int(1, 3), South));
            }
            Hearth(w - 2);
            Furnish(0, new[] { "barrel-big", "jars1", "jars3", "barrel-metal1", "pile-pottery5", "candlestubs-bunch2" }, 0.35);
            Furnish(4, new[] { "bed/bed-ruined1", "bed/bed-ruined4", "wardrobe-small", "chair-aged", "pile-cloth1" }, 0.35);
            Store(0, "household", 1);
            Store(4, "household", 1);
            Cellar("cellar", 2);
        }

        void Hall()
        {
            Shell(2, 4, 1);
            Door(w / 2, 2);
            Windows(2, 4, 3);
            InnerStairs(4);
            Pillars(1, 9, 4);
            v.Set(w / 2, 1, d - 4, Part.Furniture, pal.Clutter("table-noble-double", South));
            v.Set(w / 2 - 1, 1, d - 3, Part.Furniture, pal.Clutter("chair-long", South));
            Furnish(0, new[] { "bookshelves/scrollrack-ruined1", "bookshelves/lecturn-ruined", "table-long", "chair-ruined2", "banner-aged-red-bottom", "bookshelves/bookpile-aged3" }, 0.3);
            Furnish(5, new[] { "bookshelves/scrollrack-ruined2", "bookshelves/bookpile-aged1", "wardrobe-small", "table-noble-single", "globe2", "bed/bed-fancy-ruined2" }, 0.35);
            Store(0, "archive", 1);
            Store(5, "archive", 1);
        }

        void Temple()
        {
            // A nave with a high roof and a stair to the crypt behind the altar.
            Shell(1, 7, 1);
            Door(w / 2, 3, 3);
            for (int z = 3; z < d - 2; z += 3)
                for (int y = 3; y <= 5; y++) { Pane(0, y, z, false); Pane(w - 1, y, z, false); }
            for (int z = 4; z < d - 8; z += 3)
                for (int side = 0; side < 2; side++)
                {
                    int x = side == 0 ? 2 : w - 3;
                    for (int y = 1; y <= 7; y++) v.Set(x, y, z, Part.Frame, pal.Foundation(ref rand));
                    v.Set(side == 0 ? 4 : w - 5, 1, z + 1, Part.Furniture, pal.Clutter("chair-long", South));
                }
            for (int x = w / 2 - 1; x <= w / 2 + 1; x++) v.Set(x, 1, d - 9, Part.Stair, pal.Stair(South));
            v.Set(w / 2, 1, d - 8, Part.Furniture, pal.Blocks.Dir("altar-{dir}", North));
            v.Set(w / 2 - 1, 1, d - 8, Part.Furniture, pal.Clutter("candlestubs-bunch3", North));
            v.Set(2, 1, d - 3, Part.Furniture, pal.Clutter("statue01", South));
            v.Set(w - 3, 1, d - 3, Part.Furniture, pal.Clutter("statue01", South));
            Furnish(0, new[] { "brazier2", "candlestubs-bunch4", "censer/metal1-ruined1", "pottery/art3", "banner-aged-blue-bottom" }, 0.18);
            Store(0, "temple", 2);
        }

        void Minehead()
        {
            Shell(1, 4, 1);
            Door(w / 2, 2);
            Furnish(0, new[] { "tool-pickaxe", "crate/crate-large-ore2", "crate/crate-large-oldore", "bucket3", "ropecoil1", "lantern/ground2", "wheel-solid-rusty" }, 0.35);
            Store(0, "mine", 1);
        }

        // ---------------------------------------------------------------- the parts

        void Shell(int floors, int high, int deep)
        {
            int top = floors * (high + 1), across = Math.Min(w, d);
            v = new Volume(w, d, top + (pal.FlatRoof ? 2 : across / 2 + 2), deep);
            for (int x = 0; x < w; x++)
                for (int z = 0; z < d; z++)
                {
                    bool edge = x == 0 || z == 0 || x == w - 1 || z == d - 1;
                    bool corner = (x == 0 || x == w - 1) && (z == 0 || z == d - 1);
                    if (edge) for (int y = -1; y <= 0; y++) v.Set(x, y, z, Part.Foundation, pal.Foundation(ref rand));
                    else v.Set(x, 0, z, Part.Floor, pal.Floor(w >= d));
                    for (int y = 1; y <= v.Top; y++) v.Clear(x, y, z);
                    if (!edge) { for (int f = 1; f < floors; f++) v.Set(x, f * (high + 1), z, Part.UpperFloor, pal.Floor(w >= d)); continue; }
                    for (int y = 1; y < top; y++)
                    {
                        bool beam = y % (high + 1) == 0;
                        var post = corner ? pal.Post() : beam ? pal.Beam(z == 0 || z == d - 1) : null;
                        v.Set(x, y, z, post != null ? Part.Frame : Part.Wall, post ?? pal.Wall(y > high, ref rand));
                    }
                }
            if (pal.FlatRoof) FlatRoof(top); else GableRoof(top - 1);
        }

        void FlatRoof(int y)
        {
            for (int x = 0; x < w; x++)
                for (int z = 0; z < d; z++)
                {
                    bool edge = x == 0 || z == 0 || x == w - 1 || z == d - 1;
                    v.Set(x, y, z, edge ? Part.Wall : Part.Roof, edge ? pal.Wall(true, ref rand) : pal.FlatRoofBlock());
                    if (edge) v.Set(x, y + 1, z, Part.Wall, pal.Wall(true, ref rand));
                }
        }

        /// <param name="wallTop">Height of the topmost wall block; the eaves hang beside it.</param>
        void GableRoof(int wallTop)
        {
            bool alongX = w >= d;
            int length = alongX ? w : d, across = alongX ? d : w;
            for (int i = 0; ; i++)
            {
                int a = -1 + i, b = across - i, y = wallTop + i;
                if (a > b) break;
                for (int k = -1; k <= length; k++)
                {
                    if (a == b) { SetRoof(k, y, a, alongX, pal.Ridge(alongX)); continue; }
                    SetRoof(k, y, a, alongX, pal.Slope(alongX ? South : East));
                    SetRoof(k, y, b, alongX, pal.Slope(alongX ? North : West));
                }
                // The gable walls close the ends under the slopes.
                for (int side = 0; side < 2 && i > 0; side++)
                    for (int c = a + 1; c < b; c++)
                    {
                        int k = side == 0 ? 0 : length - 1;
                        v.Set(alongX ? k : c, y, alongX ? c : k, Part.Wall, pal.Wall(true, ref rand));
                    }
            }
        }

        void SetRoof(int along, int y, int across, bool alongX, Piece piece) => v.Set(alongX ? along : across, y, alongX ? across : along, Part.Roof, piece);

        void Door(int x, int wide, int high = 2)
        {
            for (int i = 0; i < wide; i++)
                for (int y = 1; y <= high; y++) { v.Clear(x - wide / 2 + i, y, 0); v.Clear(x - wide / 2 + i, y, -1); }
        }

        void Windows(int floors, int high, int every)
        {
            for (int f = 0; f < floors; f++)
            {
                int y = f * (high + 1) + 2;
                for (int x = 2; x < w - 2; x += every) { if (f > 0 || Math.Abs(x - w / 2) > 1) Pane(x, y, 0, true); Pane(x, y, d - 1, true); }
                for (int z = 3; z < d - 2; z += every) { Pane(0, y, z, false); Pane(w - 1, y, z, false); }
            }
        }

        /// <summary>A window. Most have lost their glass.</summary>
        void Pane(int x, int y, int z, bool alongX)
        {
            v.Clear(x, y, z);
            if (rand.Chance(plan.Buried ? 0.6 : 0.3 * (1 - plan.Age))) v.Set(x, y, z, Part.Furniture, pal.Blocks.Axis("glasspane-leaded-aged-{pane}", alongX));
        }

        void InnerStairs(int high)
        {
            // Up along the back wall, from west to east.
            int z = d - 2;
            for (int i = 1; i <= high + 1; i++)
            {
                v.Clear(i, high + 1, z);
                v.Set(i, i, z, Part.Stair, pal.Blocks.Dir("plankstairs-aged-up-{dir}-free", East));
            }
        }

        void Pillars(int from, int to, int every)
        {
            for (int x = every; x < w - 2; x += every)
                for (int z = every; z < d - 2; z += every)
                    for (int y = from; y <= to && y < v.Top; y++)
                        if (v.At(x, y, z) == Part.Air) v.Set(x, y, z, Part.Frame, pal.Post() ?? pal.Foundation(ref rand));
        }

        void Hearth(int x)
        {
            int z = d / 2;
            v.Set(x, 1, z, Part.Furniture, pal.Clutter("firepit/extinct-normal", East));
            var stone = pal.Foundation(ref rand);
            for (int y = 1; y <= Math.Min(v.Top, 5); y++) { v.Set(x, y, z - 1, Part.Wall, stone); v.Set(x, y, z + 1, Part.Wall, stone); }
        }

        /// <summary>Free places along the inside of the walls, with the side the wall is on.</summary>
        List<(int x, int z, int back)> WallPlaces(int y)
        {
            var places = new List<(int, int, int)>();
            void Try(int x, int z, int back)
            {
                if (v.At(x, y + 1, z) != Part.Air || v.Open(x, y, z)) return;
                if (z == 1 && Math.Abs(x - w / 2) <= 1) return;   // keep the doorway clear
                if (lot.Shaft != null && y == 0 && NearShaft(x, z)) return;
                places.Add((x, z, back));
            }
            for (int x = 1; x < w - 1; x++) { Try(x, 1, North); Try(x, d - 2, South); }
            for (int z = 2; z < d - 2; z++) { Try(1, z, West); Try(w - 2, z, East); }
            return places;
        }

        bool NearShaft(int x, int z)
        {
            var (wx, wz) = lot.ToWorld(x, z);
            return Math.Abs(wx - lot.Shaft.X) <= 2 && Math.Abs(wz - lot.Shaft.Z) <= 2;
        }

        void Furnish(int y, string[] things, double chance)
        {
            foreach (var (x, z, back) in WallPlaces(y))
                if (rand.Chance(chance)) v.Set(x, y + 1, z, Part.Furniture, pal.Clutter(rand.Pick(things), back));
        }

        void Store(int y, string cache, int count)
        {
            var places = WallPlaces(y);
            for (int i = 0; i < count && places.Count > 0; i++)
            {
                int k = rand.Int(0, places.Count - 1);
                v.Set(places[k].x, y + 1, places[k].z, Part.Furniture, pal.Cache(cache));
                places.RemoveAt(k);
            }
        }

        /// <summary>A small vaulted room under the floor, reached by a ladder. The weather never got in.</summary>
        void Cellar(string cache, int caches)
        {
            int x2 = Math.Min(w - 2, 6), z2 = Math.Min(d - 2, 6);
            for (int x = 0; x <= x2 + 1; x++)
                for (int z = 0; z <= z2 + 1; z++)
                {
                    bool edge = x == 0 || z == 0 || x > x2 || z > z2;
                    v.Set(x, -4, z, Part.Cellar, pal.Foundation(ref rand));
                    for (int y = -3; y <= -1; y++) if (edge) v.Set(x, y, z, Part.Cellar, pal.Foundation(ref rand)); else v.Clear(x, y, z);
                }
            for (int y = -3; y <= 0; y++) v.Set(1, y, 2, Part.Cellar, pal.Blocks.Dir("ladder-wood-aged-{dir}", West));
            v.Clear(1, 1, 2);
            for (int i = 0; i < caches; i++) v.Set(rand.Int(2, x2), -3, i % 2 == 0 ? 1 : z2, Part.Cellar, pal.Cache(cache));
            for (int i = 0; i < 4; i++)
            {
                int x = rand.Int(2, x2), z = rand.Int(1, z2);
                if (v.At(x, -3, z) != Part.Air) continue;
                v.Set(x, -3, z, Part.Cellar, rand.Chance(0.4) ? pal.Blocks.Get("spiderweb") : pal.Clutter(rand.Pick(new[] { "jars2", "crate/crate-small-ruined1", "pile-pottery2", "barrel-metal3", "sacks3" }), North));
            }
        }
    }
}
