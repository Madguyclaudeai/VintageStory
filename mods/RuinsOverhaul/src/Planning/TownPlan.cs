using System;
using System.Collections.Generic;
using Vintagestory.API.MathTools;

namespace RuinsOverhaul.Planning
{
    public enum Cause { Abandoned, Fire, Earthquake, Flood, Rust, Landslide }

    public enum BuildingKind { Cottage, House, Farmhouse, Workshop, Smithy, Granary, Tavern, Hall, Temple, Minehead }

    /// <summary>One building on its plot. The front faces the street.</summary>
    public class Lot
    {
        public BuildingKind Kind;
        /// <summary>World position of the north west corner, and size along x and z.</summary>
        public int X, Z, SizeX, SizeZ;
        /// <summary>Quarter turns counter-clockwise from "front faces north".</summary>
        public int Turn;
        public long Seed;
        /// <summary>0 to 1: how badly the collapse hit this one.</summary>
        public double Damage;
        /// <summary>Stairs down from inside this building, or null.</summary>
        public Shaft Shaft;

        /// <summary>Width along the street and depth away from it.</summary>
        public int Width => Turn % 2 == 0 ? SizeX : SizeZ;
        public int Depth => Turn % 2 == 0 ? SizeZ : SizeX;
        public int CenterX => X + SizeX / 2;
        public int CenterZ => Z + SizeZ / 2;

        public bool Overlaps(int x1, int z1, int x2, int z2, int gap)
            => X - gap < x2 && X + SizeX + gap > x1 && Z - gap < z2 && Z + SizeZ + gap > z1;

        /// <summary>From a place in the building (front at z = 0) to a place in the world.</summary>
        public (int x, int z) ToWorld(int lx, int lz) => Turn switch
        {
            0 => (X + lx, Z + lz),
            1 => (X + lz, Z + SizeZ - 1 - lx),
            2 => (X + SizeX - 1 - lx, Z + SizeZ - 1 - lz),
            _ => (X + SizeX - 1 - lz, Z + lx)
        };
    }

    /// <summary>A winding stair, 3 by 3 inside a wall.</summary>
    public class Shaft
    {
        public int X, Z;
        /// <summary>Height at which someone at the foot stands.</summary>
        public int Bottom;
        /// <summary>Side the doorway at the foot opens to: 0 north, 1 east, 2 south, 3 west.</summary>
        public int Door;
        /// <summary>Stands by itself and sticks out of the ground as a broken tower.</summary>
        public bool Tower;
    }

    public enum RoomKind { Tunnel, Crypt, Cistern, Vault, Gallery, Street }

    /// <summary>A box of open space below ground, all numbers included. Height is absolute, so every chunk can cut its own part.</summary>
    public class Room
    {
        public RoomKind Kind;
        public int X1, Y1, Z1, X2, Y2, Z2;

        public Room(RoomKind kind, int x1, int y1, int z1, int x2, int y2, int z2)
        {
            Kind = kind;
            X1 = Math.Min(x1, x2); X2 = Math.Max(x1, x2);
            Y1 = Math.Min(y1, y2); Y2 = Math.Max(y1, y2);
            Z1 = Math.Min(z1, z2); Z2 = Math.Max(z1, z2);
        }

        public bool Contains(int x, int y, int z) => x >= X1 && x <= X2 && z >= Z1 && z <= Z2 && y >= Y1 && y <= Y2;
    }

    public enum StreetPart { None, Lane, Main, Square }

    /// <summary>
    /// A whole settlement, decided before any of it is built: where the streets run, which building stands where, who built it
    /// and what ended it. The same for every chunk that asks.
    /// </summary>
    public class TownPlan
    {
        public long Seed;
        public string Name;
        public int X, Z;
        /// <summary>Everything above ground lies within this distance of the middle.</summary>
        public int Radius;
        public bool Buried, Walled;
        public Style Style;
        public Cause Cause;
        /// <summary>0 = fell in living memory, 1 = ancient.</summary>
        public double Age;
        /// <summary>Which way the ground shook, the wind blew or the water came from.</summary>
        public double Heading;
        /// <summary>Height at which someone in the tunnels (or in the streets of a buried town) stands.</summary>
        public int UnderY;

        /// <summary>The main street runs along x when true, else along z. Town coordinates: u along it, v across it.</summary>
        public bool AlongX;
        public double Bend, BendLength, BendPhase;
        public int MainHalf, SquareHalf;
        /// <summary>Side lanes: where they leave the main street, and how far they reach to both sides.</summary>
        public List<(int u, int from, int to)> Lanes = new List<(int, int, int)>();

        public List<Lot> Lots = new List<Lot>();
        /// <summary>Burial ground: north west corner and size, or no size.</summary>
        public int GraveX, GraveZ, GraveSizeX, GraveSizeZ;
        public List<Shaft> Shafts = new List<Shaft>();
        public List<Room> Rooms = new List<Room>();
        /// <summary>Old mine: the line its main gallery follows, or null.</summary>
        public List<Vec3i> Mine;

        /// <summary>Greatest distance from the middle at which this plan changes the world.</summary>
        public int Reach;

        public string Id => X + "," + Z;

        public (int u, int v) ToTown(int x, int z) => AlongX ? (x - X, z - Z) : (z - Z, x - X);
        public (int x, int z) ToWorld(int u, int v) => AlongX ? (X + u, Z + v) : (X + v, Z + u);

        /// <summary>How far the main street swings aside at this point.</summary>
        public double Curve(double u) => Bend * (Math.Sin(u / BendLength + BendPhase) - Math.Sin(BendPhase));

        public StreetPart Street(int x, int z)
        {
            var (u, v) = ToTown(x, z);
            if (Math.Abs(u) <= SquareHalf && Math.Abs(v) <= SquareHalf) return StreetPart.Square;
            if (Math.Abs(u) <= Radius && Math.Abs(v - Curve(u)) <= MainHalf + 0.3) return StreetPart.Main;
            foreach (var lane in Lanes)
                if (Math.Abs(u - lane.u) <= 1 && v >= lane.from && v <= lane.to) return StreetPart.Lane;
            return StreetPart.None;
        }

        /// <summary>Distance of the town wall from the middle in this direction.</summary>
        public double WallRadius(double angle) => Radius + 2.5 * Math.Sin(angle * 3 + BendPhase) + 1.5 * Math.Sin(angle * 5 + 1);

        public bool IsGrave(int x, int z) => x >= GraveX && x < GraveX + GraveSizeX && z >= GraveZ && z < GraveZ + GraveSizeZ;

        public Lot LotAt(int x, int z, int gap = 0)
        {
            foreach (var lot in Lots) if (lot.Overlaps(x, z, x + 1, z + 1, gap)) return lot;
            return null;
        }

        public bool OpenBelow(int x, int y, int z)
        {
            foreach (var room in Rooms) if (room.Contains(x, y, z)) return true;
            foreach (var s in Shafts) if (Math.Abs(x - s.X) <= 1 && Math.Abs(z - s.Z) <= 1 && y >= s.Bottom) return true;
            return false;
        }
    }
}
