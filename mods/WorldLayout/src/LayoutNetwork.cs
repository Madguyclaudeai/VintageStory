using ProtoBuf;
using Vintagestory.API.Common;
using WorldLayout.Climate;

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
