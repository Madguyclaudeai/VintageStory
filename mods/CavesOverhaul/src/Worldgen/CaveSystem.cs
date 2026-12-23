using System;
using System.Collections.Generic;

namespace CavesOverhaul.Worldgen
{
    public enum CaveKind { Karst, LavaTube, SeaCave, IceCave, Crystal, Cavern, River, Rift, Ravine }

    /// <summary>
    /// A stretched, slanting hollow between two points: horizontal radius R, reaching Up above and Down below the line, all
    /// blending from end A to end B. A pillar is the opposite: rock left standing.
    /// </summary>
    public struct Hollow
    {
        public float Ax, Ay, Az, Bx, By, Bz;
        public float Ra, Rb, Ua, Ub, Da, Db;
        /// <summary>How uneven the walls are, 0 to about 0.6.</summary>
        public float Rough;
        /// <summary>Rock left standing: from Ay up to By, radius Ra at the narrowest, wider toward both ends.</summary>
        public bool Pillar;
        /// <summary>A heap of fallen rock: a cone from Ay up to By, radius Ra at the foot.</summary>
        public bool Heap;

        public float Reach => Math.Max(Ra, Rb) * (1 + Rough) + 1;
        public float MinX => Math.Min(Ax, Bx) - Reach;
        public float MaxX => Math.Max(Ax, Bx) + Reach;
        public float MinZ => Math.Min(Az, Bz) - Reach;
        public float MaxZ => Math.Max(Az, Bz) + Reach;
    }

    /// <summary>One block of the length of an underground river, at the middle of the stream.</summary>
    public struct StreamPoint
    {
        public float X, Z, Tx, Tz, Width;
        /// <summary>The top water block.</summary>
        public int Y;
        public bool Rapids, Spring;
    }

    public struct CaveEntrance
    {
        public int X, Y, Z;
        public string What;
    }

    /// <summary>A planned cave: everything needed to carve any chunk of it, the same from whichever chunk asks.</summary>
    public class CaveSystem
    {
        public CaveKind Kind;
        public int X, Y, Z;
        /// <summary>Every hollow of the system at or below this height is under water. -1: dry.</summary>
        public int WaterY = -1;
        public bool Salt;
        public long Seed;
        /// <summary>The crystal lining a crystal hollow.</summary>
        public string Crystal;
        public readonly List<Hollow> Hollows = new List<Hollow>();
        public readonly List<Hollow> Standing = new List<Hollow>();
        public readonly List<StreamPoint> Stream = new List<StreamPoint>();
        public readonly List<CaveEntrance> Entrances = new List<CaveEntrance>();
        public float MinX = float.MaxValue, MaxX = float.MinValue, MinZ = float.MaxValue, MaxZ = float.MinValue;

        public void Add(Hollow h)
        {
            Hollows.Add(h);
            MinX = Math.Min(MinX, h.MinX); MaxX = Math.Max(MaxX, h.MaxX);
            MinZ = Math.Min(MinZ, h.MinZ); MaxZ = Math.Max(MaxZ, h.MaxZ);
        }

        /// <summary>A round or oval room.</summary>
        public void Room(float x, float y, float z, float r, float up, float down, float rough = 0.35f)
            => Add(new Hollow { Ax = x, Ay = y, Az = z, Bx = x, By = y, Bz = z, Ra = r, Rb = r, Ua = up, Ub = up, Da = down, Db = down, Rough = rough });

        public void Passage(Node a, Node b, float rough = 0.3f)
            => Add(new Hollow
            {
                Ax = a.X, Ay = a.Y, Az = a.Z, Bx = b.X, By = b.Y, Bz = b.Z,
                Ra = a.R, Rb = b.R, Ua = a.Up, Ub = b.Up, Da = a.Down, Db = b.Down, Rough = rough
            });

        public void Pillar(float x, float z, float bottom, float top, float r)
            => Standing.Add(new Hollow { Ax = x, Az = z, Bx = x, Bz = z, Ay = bottom, By = top, Ra = r, Rb = r * 2.6f, Pillar = true });

        public void Heap(float x, float z, float bottom, float height, float r)
            => Standing.Add(new Hollow { Ax = x, Az = z, Bx = x, Bz = z, Ay = bottom, By = bottom + height, Ra = r, Rb = r, Heap = true });

        public void Entrance(double x, double y, double z, string what)
            => Entrances.Add(new CaveEntrance { X = (int)x, Y = (int)y, Z = (int)z, What = what });
    }

    /// <summary>A corner of a passage.</summary>
    public struct Node
    {
        public float X, Y, Z, R, Up, Down;
        public Node(float x, float y, float z, float r, float up, float down) { X = x; Y = y; Z = z; R = r; Up = up; Down = down; }
    }
}
