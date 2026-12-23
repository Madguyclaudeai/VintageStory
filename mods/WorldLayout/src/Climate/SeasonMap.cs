using System;
using System.Threading.Tasks;
using ProtoBuf;
using WorldLayout.Plan;

namespace WorldLayout.Climate
{
    /// <summary>
    /// A coarse picture of how far inland each place is. Server and client use the same one, so both show the same temperature
    /// without the client having to plan the planet.
    /// </summary>
    [ProtoContract]
    public class SeasonMap
    {
        [ProtoMember(1)] public int SizeX;
        [ProtoMember(2)] public int SizeZ;
        [ProtoMember(3)] public int Cols;
        [ProtoMember(4)] public int Rows;
        /// <summary>0 at the sea to 255 deep inland.</summary>
        [ProtoMember(5)] public byte[] Inland;

        public static SeasonMap From(PlanetPlan plan)
        {
            int rows = 200, cols = Math.Clamp((int)(200L * plan.SizeX / plan.SizeZ), 50, 800);
            var map = new SeasonMap { SizeX = plan.SizeX, SizeZ = plan.SizeZ, Cols = cols, Rows = rows, Inland = new byte[cols * rows] };
            Parallel.For(0, rows, j =>
            {
                for (int i = 0; i < cols; i++)
                    map.Inland[j * cols + i] = (byte)(255 * plan.At((i + 0.5) * plan.SizeX / cols, (j + 0.5) * plan.SizeZ / rows).Inland);
            });
            return map;
        }

        public double Latitude(double z) => Math.Clamp(1 - 2 * z / SizeZ, -1, 1);

        public float InlandAt(double x, double z)
        {
            double cx = Math.Clamp(x / SizeX * Cols - 0.5, 0, Cols - 1), cz = Math.Clamp(z / SizeZ * Rows - 0.5, 0, Rows - 1);
            int i = Math.Min((int)cx, Cols - 2), j = Math.Min((int)cz, Rows - 2);
            float fx = (float)(cx - i), fz = (float)(cz - j);
            int c = j * Cols + i;
            float a = Inland[c] + (Inland[c + 1] - Inland[c]) * fx, b = Inland[c + Cols] + (Inland[c + Cols + 1] - Inland[c + Cols]) * fx;
            return (a + (b - a) * fz) / 255f;
        }
    }
}
