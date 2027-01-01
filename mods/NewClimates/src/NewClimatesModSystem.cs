using System;
using System.Collections.Generic;
using System.Linq;
using NewClimates.Blocks;
using NewClimates.Entities;
using NewClimates.Regions;
using NewClimates.Terrain;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace NewClimates
{
    /// <summary>Tells a player's game which climate they stand in, for fog and light.</summary>
    [ProtoContract]
    public class ClimatePacket
    {
        [ProtoMember(1)] public string Code;
        [ProtoMember(2)] public float Strength;
    }

    public class NewClimatesModSystem : ModSystem
    {
        public const string Channel = "newclimates";

        ICoreServerAPI sapi;
        ClimateWorldgen gen;
        readonly Dictionary<string, ClimatePacket> sent = new Dictionary<string, ClimatePacket>();

        public NewClimatesConfig Config { get; private set; } = new NewClimatesConfig();

        // Before the world generation parts, which need the settings.
        public override double ExecuteOrder() => 0.02;

        public override void Start(ICoreAPI api)
        {
            Config = LoadConfig(api);
            api.RegisterBlockClass("NewClimatesVent", typeof(BlockVent));
            api.RegisterBlockClass("NewClimatesGas", typeof(BlockVolcanicGas));
            api.RegisterBlockClass("NewClimatesThorns", typeof(BlockThorns));
            api.RegisterItemClass("NewClimatesPurifier", typeof(ItemPurifier));
            api.RegisterEntity("NewClimatesGator", typeof(EntityGator));
            if (!AiTaskRegistry.TaskTypes.ContainsKey("newclimates-lieinwait")) AiTaskRegistry.Register<AiTaskLieInWait>("newclimates-lieinwait");
            api.Network.RegisterChannel(Channel).RegisterMessageType<ClimatePacket>();
        }

        static NewClimatesConfig LoadConfig(ICoreAPI api)
        {
            const string file = "newclimates.json";
            NewClimatesConfig cfg;
            try { cfg = api.LoadModConfig<NewClimatesConfig>(file); }
            catch (Exception e)
            {
                api.Logger.Error("[newclimates] ModConfig/{0} could not be read, using defaults: {1}", file, e.Message);
                return new NewClimatesConfig();   // leave the broken file for its owner to fix
            }
            cfg ??= new NewClimatesConfig();
            api.StoreModConfig(cfg, file);
            return cfg;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            gen = api.ModLoader.GetModSystem<ClimateWorldgen>();
            api.Event.RegisterGameTickListener(SendClimates, 1000);
            api.Event.PlayerDisconnect += p => sent.Remove(p.PlayerUID);
            api.Event.OnTrySpawnEntity += MaySpawn;
            ClimateCommands.Register(api, gen);
        }

        /// <summary>The climate at a block position, or null. For other mods.</summary>
        public ClimateDef ClimateAt(double x, double z, out float strength)
        {
            strength = 0;
            if (gen == null || !gen.EnsureReady()) return null;
            var hit = gen.Regions.At(x, z);
            strength = hit.Strength;
            return hit.Def;
        }

        void SendClimates(float dt)
        {
            if (!gen.EnsureReady()) return;
            foreach (IServerPlayer player in sapi.World.AllOnlinePlayers)
            {
                if (player.ConnectionState != EnumClientState.Playing || player.Entity == null) continue;
                var def = ClimateAt(player.Entity.Pos.X, player.Entity.Pos.Z, out float strength);
                var packet = new ClimatePacket { Code = def?.Code, Strength = def == null ? 0 : (float)Math.Round(strength, 2) };
                if (sent.TryGetValue(player.PlayerUID, out var last) && last.Code == packet.Code && last.Strength == packet.Strength) continue;
                sent[player.PlayerUID] = packet;
                sapi.Network.GetChannel(Channel).SendPacket(packet, player);
            }
        }

        /// <summary>Creatures with a "newclimates" attribute only appear by themselves in the climates it lists.</summary>
        bool MaySpawn(IBlockAccessor blockAccessor, ref EntityProperties properties, Vec3d position, long herdId)
        {
            if (properties.Code.Domain != "newclimates") return true;
            var climates = properties.Attributes?["climates"].AsArray<string>();
            if (climates == null || climates.Length == 0) return true;
            var def = ClimateAt(position.X, position.Z, out float strength);
            return def != null && strength > 0.4f && climates.Contains(def.Code);
        }
    }
}
