using System;
using OverhaulCore.Planet;
using ProtoBuf;
using Vintagestory.API.Common;
using WorldLayout.Climate;
using WorldLayout.Plan;

namespace WorldLayout
{
    /// <summary>To every client on joining: what it needs for latitude, seasons and the polar edge.</summary>
    [ProtoContract]
    public class PlanetInfo
    {
        [ProtoMember(1)] public SeasonMap Map;
    }

    /// <summary>To the player who picks the start.</summary>
    [ProtoContract]
    public class PlanetPicture
    {
        [ProtoMember(1)] public byte[] Png;
        [ProtoMember(2)] public int SizeX;
        [ProtoMember(3)] public int SizeZ;
        [ProtoMember(4)] public int StartX;
        [ProtoMember(5)] public int StartZ;

        // A coarse grid of what each place is like, for the text under the map.
        [ProtoMember(6)] public int Cols;
        [ProtoMember(7)] public int Rows;
        /// <summary>A <see cref="LandType"/>; none at sea.</summary>
        [ProtoMember(8)] public byte[] Kind;
        /// <summary>Degrees above -60.</summary>
        [ProtoMember(9)] public byte[] Temperature;
        /// <summary>Percent.</summary>
        [ProtoMember(10)] public byte[] Rain;

        public void Describe(PlanetPlan plan)
        {
            Rows = 160;
            Cols = Math.Clamp((int)(160L * plan.SizeX / plan.SizeZ), 40, 640);
            Kind = new byte[Cols * Rows];
            Temperature = new byte[Cols * Rows];
            Rain = new byte[Cols * Rows];
            for (int j = 0; j < Rows; j++)
                for (int i = 0; i < Cols; i++)
                {
                    var p = plan.At((i + 0.5) * SizeX / Cols, (j + 0.5) * SizeZ / Rows);
                    int c = j * Cols + i;
                    Kind[c] = (byte)(!p.IsLand ? LandType.None : p.Landmass == 0 ? LandType.OceanIsland : plan.Landmasses[p.Landmass - 1].Type);
                    Temperature[c] = (byte)Math.Clamp(p.Temperature + 60, 0, 255);
                    Rain[c] = (byte)Math.Clamp(p.Rain * 100, 0, 100);
                }
        }

        /// <summary>The land at a spot or right next to it, null at sea.</summary>
        public (LandType Kind, int Temperature, float Rain)? PlaceAt(int x, int z)
        {
            int i = (int)((long)x * Cols / SizeX), j = (int)((long)z * Rows / SizeZ);
            foreach (var (di, dj) in new[] { (0, 0), (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                int a = i + di, b = j + dj;
                if (a < 0 || b < 0 || a >= Cols || b >= Rows) continue;
                int c = b * Cols + a;
                if (Kind[c] != 0) return ((LandType)Kind[c], Temperature[c] - 60, Rain[c] / 100f);
            }
            return null;
        }
    }

    [ProtoContract]
    public class StartChoice
    {
        /// <summary>Stay with the start the world has.</summary>
        [ProtoMember(1)] public bool Keep;
        [ProtoMember(2)] public int X;
        [ProtoMember(3)] public int Z;
    }

    public class LayoutNetwork : ModSystem
    {
        public const string Channel = "worldlayout";

        public override double ExecuteOrder() => 0.1;

        public override void Start(ICoreAPI api) => api.Network.RegisterChannel(Channel)
            .RegisterMessageType<PlanetInfo>().RegisterMessageType<PlanetPicture>().RegisterMessageType<StartChoice>();
    }
}
