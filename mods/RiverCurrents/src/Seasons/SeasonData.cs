using System;
using System.Collections.Generic;
using System.IO;

namespace RiverCurrents
{
    /// <summary>
    /// A dry channel system: every wash that drains to the same end floods together, as if a storm broke over its catchment.
    /// Melt systems carry snowmelt from cold mountains early in the year instead.
    /// </summary>
    public class WashSystem
    {
        public long Key;          // the node where the dry channels end
        public bool Melt;
        public int HeadX, HeadY, HeadZ;   // where snowmelt timing is read (upstream node of the reach)
        public int EndX, EndZ;            // where the flash flood climate is read
    }

    public struct WashCell
    {
        public int Index;     // lz * 32 + lx
        public int WaterY;    // surface of the water when the wash runs
        public int Depth;
        public int Flow;      // index into SeasonData.Flows
        public int System;    // index into the chunk's system list
    }

    /// <summary>Worldgen marks for seasonal rivers, kept in each chunk column's mod data.</summary>
    public class SeasonData
    {
        public const string FloodplainKey = "rivercurrents:floodplain";
        public const string WashKey = "rivercurrents:washes";
        public static readonly string[] Flows = { "n", "ne", "e", "se", "s", "sw", "w", "nw" };

        /// <summary>Floodplain cells: map index | (ground top Y &lt;&lt; 10). The flood sheet stands one above the ground top.</summary>
        public List<int> Floodplain = new List<int>();
        public List<WashSystem> Systems = new List<WashSystem>();
        public List<WashCell> Washes = new List<WashCell>();
        /// <summary>River columns for the reach map (see ReachMap).</summary>
        public List<int> Reach = new List<int>();

        public static int FlowIndex(string flow) => Math.Max(0, Array.IndexOf(Flows, flow));

        public int SystemIndex(WashSystem s)
        {
            for (int i = 0; i < Systems.Count; i++) if (Systems[i].Key == s.Key) return i;
            Systems.Add(s);
            return Systems.Count - 1;
        }

        public byte[] FloodplainBytes()
        {
            var b = new byte[Floodplain.Count * 4];
            Buffer.BlockCopy(Floodplain.ToArray(), 0, b, 0, b.Length);
            return b;
        }

        public static List<int> ReadFloodplain(byte[] b)
        {
            var list = new List<int>();
            if (b == null) return list;
            var a = new int[b.Length / 4];
            Buffer.BlockCopy(b, 0, a, 0, a.Length * 4);
            list.AddRange(a);
            return list;
        }

        public byte[] WashBytes()
        {
            using var ms = new MemoryStream();
            using var w = new BinaryWriter(ms);
            w.Write((byte)1);
            w.Write(Systems.Count);
            foreach (var s in Systems)
            {
                w.Write(s.Key); w.Write(s.Melt); w.Write(s.HeadX); w.Write(s.HeadY); w.Write(s.HeadZ); w.Write(s.EndX); w.Write(s.EndZ);
            }
            w.Write(Washes.Count);
            foreach (var c in Washes)
            {
                w.Write((ushort)c.Index); w.Write((short)c.WaterY); w.Write((byte)c.Depth); w.Write((byte)c.Flow); w.Write((ushort)c.System);
            }
            w.Flush();
            return ms.ToArray();
        }

        public void ReadWashes(byte[] b)
        {
            Systems.Clear();
            Washes.Clear();
            if (b == null || b.Length < 5) return;
            using var r = new BinaryReader(new MemoryStream(b));
            if (r.ReadByte() != 1) return;
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                Systems.Add(new WashSystem
                {
                    Key = r.ReadInt64(), Melt = r.ReadBoolean(), HeadX = r.ReadInt32(), HeadY = r.ReadInt32(), HeadZ = r.ReadInt32(),
                    EndX = r.ReadInt32(), EndZ = r.ReadInt32()
                });
            }
            int m = r.ReadInt32();
            for (int i = 0; i < m; i++)
            {
                Washes.Add(new WashCell { Index = r.ReadUInt16(), WaterY = r.ReadInt16(), Depth = r.ReadByte(), Flow = r.ReadByte(), System = r.ReadUInt16() });
            }
        }
    }
}
