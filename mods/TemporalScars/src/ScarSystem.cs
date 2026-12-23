using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace TemporalScars
{
    /// <summary>
    /// Knows where the scars are, what state they are in, and how unstable every place is because of them.
    /// The server plans them from the world seed; clients are told about the ones near them.
    /// </summary>
    public class ScarSystem : ModSystem
    {
        private const string ConfigFile = "temporalscars.json";
        private const string HarmonyId = "temporalscars";
        private const string Channel = "temporalscars";
        private const string SaveKey = "temporalscars:state";
        private const int AnchorRadius = 12;
        private const string TonicAttribute = "temporalscars:steadyUntil";

        /// <summary>The systems of the running game. In singleplayer both are set, and both know the same places.</summary>
        public static ScarSystem Server { get; private set; }
        public static ScarSystem Client { get; private set; }

        public static ScarSystem Any => Server ?? Client;
        public static ScarSystem For(ICoreAPI api) => api == null ? Any : api.Side == EnumAppSide.Server ? Server : Client;

        private static int patchUsers;

        private ICoreAPI api;
        private ICoreServerAPI sapi;
        private IServerNetworkChannel serverChannel;
        private ScarSave save = new ScarSave();
        private readonly object saveLock = new object();
        private volatile Vec3i[] anchors = Array.Empty<Vec3i>();
        private volatile ScarPacket nearby = new ScarPacket();
        private readonly Dictionary<string, Vec3d> toldAt = new Dictionary<string, Vec3d>();
        private readonly HashSet<string> slowed = new HashSet<string>();
        private readonly Dictionary<string, HashSet<string>> visited = new Dictionary<string, HashSet<string>>();

        public ScarConfig Config { get; private set; } = new ScarConfig();

        /// <summary>Only on the server, once the world has loaded.</summary>
        public ScarPlanner Planner { get; private set; }

        /// <summary>Raised on the server when a heart is caged or gets loose.</summary>
        public event Action<Scar> ContainmentChanged;

        public override double ExecuteOrder() => 0.05;

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            if (api.Side == EnumAppSide.Server) { Server = this; LoadConfig(); }
            else Client = this;

            api.RegisterBlockClass("TemporalScars.BlockHeart", typeof(BlockHeart));
            api.RegisterBlockClass("TemporalScars.BlockCage", typeof(BlockCage));
            api.RegisterBlockClass("TemporalScars.BlockAnchor", typeof(BlockAnchor));
            api.RegisterBlockClass("TemporalScars.BlockCondenser", typeof(BlockCondenser));
            api.RegisterBlockClass("TemporalScars.BlockEngine", typeof(BlockEngine));
            api.RegisterBlockEntityClass("TemporalScars.Heart", typeof(BlockEntityHeart));
            api.RegisterBlockEntityClass("TemporalScars.Anchor", typeof(BlockEntityAnchor));
            api.RegisterBlockEntityClass("TemporalScars.Condenser", typeof(BlockEntityCondenser));
            api.RegisterBlockEntityBehaviorClass("TemporalScars.EngineRotor", typeof(BEBehaviorEngineRotor));
            api.RegisterItemClass("TemporalScars.ItemLozenge", typeof(ItemLozenge));

            // In singleplayer client and server share the process, so patch once and unpatch with the last one out.
            if (patchUsers++ == 0) new Harmony(HarmonyId).PatchAll(typeof(ScarSystem).Assembly);
        }

        private void LoadConfig()
        {
            try
            {
                Config = api.LoadModConfig<ScarConfig>(ConfigFile) ?? new ScarConfig();
                api.StoreModConfig(Config, ConfigFile);
            }
            catch (Exception e)
            {
                // Leave the broken file for its owner to fix.
                Mod.Logger.Error("ModConfig/{0} could not be read, using defaults: {1}", ConfigFile, e.Message);
                Config = new ScarConfig();
            }
            Config.ScarSpacing = Math.Max(Config.ScarSpacing, (int)(Config.ScarMaxRadius * 2.5f) + 128);
            Config.PocketSpacing = Math.Max(Config.PocketSpacing, 200);
        }

        public override void StartClientSide(ICoreClientAPI capi)
        {
            capi.Network.RegisterChannel(Channel).RegisterMessageType<ScarPacket>().SetMessageHandler<ScarPacket>(packet =>
            {
                Config = packet.Config ?? Config;
                nearby = packet;
                anchors = packet.Anchors.ToArray();
            });
            capi.Event.LevelFinalize += () => capi.Event.OnGetClimate += OnGetClimate;
        }

        public override void StartServerSide(ICoreServerAPI sapi)
        {
            this.sapi = sapi;
            serverChannel = sapi.Network.RegisterChannel(Channel).RegisterMessageType<ScarPacket>();
            sapi.Event.SaveGameLoaded += OnSaveGameLoaded;
            sapi.Event.GameWorldSave += () => { lock (saveLock) sapi.WorldManager.SaveGame.StoreData(SaveKey, save); };
            sapi.Event.PlayerNowPlaying += Tell;
            sapi.Event.PlayerDisconnect += p => { toldAt.Remove(p.PlayerUID); visited.Remove(p.PlayerUID); slowed.Remove(p.PlayerUID); };
            sapi.Event.RegisterGameTickListener(OnPlayerTick, 1000);
            // After the weather system, which works out the ordinary temperature.
            sapi.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () => sapi.Event.OnGetClimate += OnGetClimate);
            new ScarCommands(sapi, this).Register();
        }

        private void OnSaveGameLoaded()
        {
            save = sapi.WorldManager.SaveGame.GetData<ScarSave>(SaveKey) ?? new ScarSave();
            anchors = save.Anchors.ToArray();
            Planner = new ScarPlanner(sapi.WorldManager.SaveGame.Seed, Config, sapi.WorldManager.MapSizeX, sapi.WorldManager.MapSizeZ)
            {
                OnPlanned = scar =>
                {
                    lock (saveLock)
                    {
                        if (!save.Scars.TryGetValue(scar.Key, out var state)) return;
                        scar.HeartY = state.HeartY;
                        scar.Contained = state.Contained;
                    }
                }
            };
        }

        public override void Dispose()
        {
            if (Server == this) Server = null;
            if (Client == this) Client = null;
            if (patchUsers > 0 && --patchUsers == 0) new Harmony(HarmonyId).UnpatchAll(HarmonyId);
        }

        // ---- What is where ----

        /// <summary>The scar this place is in, or null.</summary>
        public Scar ScarAt(double x, double z)
        {
            if (Planner != null)
            {
                var scar = Planner.Near(x, z);
                return scar != null && scar.Depth(x, z) > 0 ? scar : null;
            }
            foreach (var scar in nearby.Scars) if (scar.Depth(x, z) > 0) return scar;
            return null;
        }

        /// <summary>The scar whose heart is within a distance of this place, or null.</summary>
        public Scar ScarByHeart(BlockPos pos, double distance)
        {
            var scar = ScarAt(pos.X, pos.Z);
            if (scar == null || scar.HeartY == 0) return null;
            return scar.HeartPos.DistanceTo(pos) <= distance ? scar : null;
        }

        public SeasonPocket PocketAt(double x, double z)
        {
            if (Planner != null)
            {
                var pocket = Planner.PocketInCell(Planner.PocketCell(x), Planner.PocketCell(z));
                return pocket != null && pocket.Depth(x, z) > 0 && ScarAt(x, z) == null ? pocket : null;
            }
            foreach (var pocket in nearby.Pockets) if (pocket.Depth(x, z) > 0) return pocket;
            return null;
        }

        /// <summary>The time anomaly at this place. Caging the heart calms it, and an anchor keeps it out.</summary>
        public AnomalyKind? AnomalyAt(double x, double y, double z)
        {
            var scar = ScarAt(x, z);
            if (scar == null || scar.Contained) return null;
            var anomaly = scar.AnomalyAt(x, z);
            return anomaly == null || AnchorStrength(x, y, z) > 0 ? null : anomaly.Kind;
        }

        /// <summary>Whether a scar turns rain and currents around here.</summary>
        public bool IsReversed(double x, double z)
        {
            var scar = ScarAt(x, z);
            return scar != null && !scar.Contained;
        }

        // ---- Stability ----

        /// <summary>0 when it is the season the place is stuck in, 1 half a year away from it.</summary>
        public double SeasonOpposition(float lockedSeason, double x, double z)
        {
            float now = TrueSeason(api.World.Calendar.TotalDays, new BlockPos((int)x, 0, (int)z, 0));
            return (1 - Math.Cos((now - lockedSeason) * GameMath.TWOPI)) / 2;
        }

        /// <summary>How much stability scars and season pockets take away here. An ordinary surface has about 1.5 and needs 1 to be safe.</summary>
        public double Drain(double x, double z)
        {
            var scar = ScarAt(x, z);
            if (scar != null)
            {
                double depth = scar.Depth(x, z);
                double drain = depth < 0.25 ? depth * 1.6 : 0.4 + (depth - 0.25) / 0.75 * 3.4;
                return drain * (0.65 + 0.7 * SeasonOpposition(scar.LockedSeason, x, z)) * (scar.Contained ? 0.03 : 1) * Config.Severity;
            }
            var pocket = PocketAt(x, z);
            if (pocket == null) return 0;
            double opposition = SeasonOpposition(pocket.LockedSeason, x, z);
            return 2.2 * opposition * opposition * Math.Min(1, pocket.Depth(x, z) * 2) * Config.Severity;
        }

        /// <summary>How well an anchor protects this place, 0 to 1. Its reach shrinks towards the heart.</summary>
        public double AnchorStrength(double x, double y, double z)
        {
            double best = 0;
            foreach (var a in anchors)
            {
                double dx = x - a.X - 0.5, dy = y - a.Y - 0.5, dz = z - a.Z - 0.5, distSq = dx * dx + dy * dy + dz * dz;
                if (distSq > AnchorRadius * AnchorRadius) continue;
                var scar = ScarAt(a.X, a.Z);
                double reach = AnchorRadius * (1 - 0.5 * (scar == null || scar.Contained ? 0 : scar.Depth(a.X, a.Z)));
                best = Math.Max(best, GameMath.Clamp((reach - Math.Sqrt(distSq)) / 2, 0, 1));
            }
            return best;
        }

        public float AdjustStability(float stability, double x, double y, double z)
        {
            double drain = Drain(x, z);
            if (drain > 0) stability -= (float)drain;
            if (anchors.Length > 0 && stability < 1.2f)
            {
                double anchored = AnchorStrength(x, y, z);
                if (anchored > 0) stability += (float)((1.2 - stability) * anchored);
            }
            return stability;
        }

        // ---- Seasons ----

        [ThreadStatic] private static bool askingClimate;

        /// <summary>The time of year without what this mod does to it.</summary>
        public float TrueSeason(double totalDays, BlockPos pos)
        {
            var calendar = api.World.Calendar;
            double rel = calendar.YearRel + (totalDays - calendar.TotalDays) / calendar.DaysPerYear;
            if (calendar.SeasonOverride.HasValue) return calendar.SeasonOverride.Value;
            if (calendar.GetHemisphere(pos) != EnumHemisphere.North) rel += 0.5;
            return (float)(rel - Math.Floor(rel));
        }

        private void OnGetClimate(ref ClimateCondition climate, BlockPos pos, EnumGetClimateMode mode, double totalDays)
        {
            if (askingClimate || climate == null || mode == EnumGetClimateMode.WorldGenValues) return;
            var pocket = PocketAt(pos.X, pos.Z);
            if (pocket == null) return;
            var calendar = api.World.Calendar;
            if (mode == EnumGetClimateMode.NowValues) totalDays = calendar.TotalDays;
            float shift = pocket.LockedSeason - TrueSeason(totalDays, pos);
            shift -= (float)Math.Round(shift);
            askingClimate = true;
            try
            {
                var locked = api.World.BlockAccessor.GetClimateAt(pos, EnumGetClimateMode.ForSuppliedDate_TemperatureOnly, totalDays + shift * calendar.DaysPerYear);
                if (locked != null) climate.Temperature = locked.Temperature;
            }
            finally { askingClimate = false; }
        }

        // ---- Changes, on the server ----

        private ScarState StateOf(Scar scar)
        {
            if (!save.Scars.TryGetValue(scar.Key, out var state)) save.Scars[scar.Key] = state = new ScarState();
            return state;
        }

        /// <summary>Called by world generation, from its own thread.</summary>
        public void SetHeart(Scar scar, int y)
        {
            lock (saveLock) StateOf(scar).HeartY = scar.HeartY = y;
            sapi.Event.EnqueueMainThreadTask(TellEveryone, "temporalscars-heart");
        }

        public void SetContained(Scar scar, bool contained)
        {
            if (scar.Contained == contained) return;
            lock (saveLock) StateOf(scar).Contained = scar.Contained = contained;
            TellEveryone();
            ContainmentChanged?.Invoke(scar);
            foreach (IServerPlayer player in sapi.World.AllOnlinePlayers)
            {
                if (player.Entity == null || scar.Depth(player.Entity.Pos.X, player.Entity.Pos.Z) <= 0) continue;
                Say(player, contained ? "temporalscars:contained" : "temporalscars:uncontained");
                if (contained) Learn(player, "process:temporalscar", "contained", scar.Origin.ToString().ToLowerInvariant());
            }
        }

        public void SetAnchor(BlockPos pos, bool present)
        {
            var at = new Vec3i(pos.X, pos.Y, pos.Z);
            lock (saveLock)
            {
                bool changed = save.Anchors.RemoveAll(a => a.Equals(at)) > 0 != present;
                if (present) save.Anchors.Add(at);
                if (!changed) return;
                anchors = save.Anchors.ToArray();
            }
            TellEveryone();
        }

        // ---- Players ----

        private void TellEveryone()
        {
            foreach (IServerPlayer player in sapi.World.AllOnlinePlayers) if (player.ConnectionState == EnumClientState.Playing) Tell(player);
        }

        private void Tell(IServerPlayer player)
        {
            var pos = player.Entity.Pos;
            var packet = new ScarPacket { Config = Config };
            int cx = Planner.ScarCell(pos.X), cz = Planner.ScarCell(pos.Z), px = Planner.PocketCell(pos.X), pz = Planner.PocketCell(pos.Z);
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    var scar = Planner.InCell(cx + dx, cz + dz);
                    if (scar != null) packet.Scars.Add(scar);
                    var pocket = Planner.PocketInCell(px + dx, pz + dz);
                    if (pocket != null && ScarAt(pocket.X, pocket.Z) == null) packet.Pockets.Add(pocket);
                }
            packet.Anchors.AddRange(anchors.Where(a => Math.Abs(a.X - pos.X) < 3000 && Math.Abs(a.Z - pos.Z) < 3000));
            serverChannel.SendPacket(packet, player);
            toldAt[player.PlayerUID] = pos.XYZ;
        }

        private void OnPlayerTick(float dt)
        {
            foreach (IServerPlayer player in sapi.World.AllOnlinePlayers)
            {
                if (player.ConnectionState != EnumClientState.Playing || player.Entity == null) continue;
                var pos = player.Entity.Pos;
                if (!toldAt.TryGetValue(player.PlayerUID, out var last) || last.HorizontalSquareDistanceTo(pos.X, pos.Z) > 500 * 500) Tell(player);
                var anomaly = AnomalyAt(pos.X, pos.Y, pos.Z);
                Notice(player, anomaly);
                bool slow = anomaly == AnomalyKind.Still;
                if (slow && slowed.Add(player.PlayerUID)) player.Entity.Stats.Set("walkspeed", "temporalscars", -0.4f);
                else if (!slow && slowed.Remove(player.PlayerUID)) player.Entity.Stats.Remove("walkspeed", "temporalscars");
                Protect(player, dt);
            }
        }

        /// <summary>A line the first time a player comes across something each session, and a fact for the Research and tech web mods.</summary>
        private void Notice(IServerPlayer player, AnomalyKind? anomaly)
        {
            var pos = player.Entity.Pos;
            if (!visited.TryGetValue(player.PlayerUID, out var seen)) visited[player.PlayerUID] = seen = new HashSet<string>();
            var scar = ScarAt(pos.X, pos.Z);
            if (scar != null)
            {
                if (scar.Depth(pos.X, pos.Z) > 0.04 && seen.Add("scar" + scar.Key))
                {
                    if (!scar.Contained) Say(player, "temporalscars:enter-scar");
                    Learn(player, "process:temporalscar", "entered", "yes");
                }
                if (anomaly != null && seen.Add(anomaly + "" + scar.Key))
                {
                    string kind = anomaly.ToString().ToLowerInvariant();
                    Say(player, "temporalscars:enter-" + kind);
                    Learn(player, "process:anomaly-" + kind, "entered", "yes");
                }
                if (scar.HeartY != 0 && scar.HeartPos.DistanceTo(pos.AsBlockPos) < 20 && seen.Add("heart" + scar.Key))
                {
                    Say(player, "temporalscars:origin-" + scar.Origin.ToString().ToLowerInvariant());
                    Learn(player, "process:temporalscar", "epicentre", scar.Origin.ToString().ToLowerInvariant());
                }
                return;
            }
            var pocket = PocketAt(pos.X, pos.Z);
            if (pocket != null && seen.Add("pocket" + pocket.Key))
            {
                Say(player, "temporalscars:enter-pocket-" + SeasonName(pocket.LockedSeason));
                Learn(player, "process:seasonpocket", "entered", SeasonName(pocket.LockedSeason));
            }
        }

        public static string SeasonName(float rel) => rel < 0.2164f || rel >= 0.9726f ? "winter" : rel < 0.4685f ? "spring" : rel < 0.726f ? "summer" : "autumn";

        private static void Say(IServerPlayer player, string key) => player.SendMessage(GlobalConstants.GeneralChatGroup, Lang.GetL(player.LanguageCode, key), EnumChatType.Notification);

        public void Learn(IPlayer player, string subject, string property, string value)
        {
            var fact = new TreeAttribute();
            fact.SetString("playerUid", player.PlayerUID);
            fact.SetString("subject", subject);
            fact.SetString("property", property);
            fact.SetString("value", value);
            api.Event.PushEvent("research:learn", fact);
        }

        /// <summary>Gives back part of what a scar takes, to players with a charm in their hotbar or a lozenge in their system.</summary>
        private void Protect(IServerPlayer player, float dt)
        {
            var entity = player.Entity;
            double drain = Drain(entity.Pos.X, entity.Pos.Z);
            if (drain <= 0 || !entity.Alive || !entity.WatchedAttributes.HasAttribute("temporalStability")) return;
            double share = SteadyShare(player);
            if (share <= 0) return;
            // The game takes (1 - stability here) / 800 a second. Only make up for the part that comes from the scar.
            double here = api.ModLoader.GetModSystem<Vintagestory.GameContent.SystemTemporalStability>().GetTemporalStability(entity.Pos.X, entity.Pos.Y, entity.Pos.Z);
            double lost = Math.Min(drain, 1 - here) / 800 * Math.Min(dt, 2);
            if (lost <= 0) return;
            double own = entity.WatchedAttributes.GetDouble("temporalStability", 1);
            entity.WatchedAttributes.SetDouble("temporalStability", Math.Min(1, own + lost * share));
        }

        private double SteadyShare(IServerPlayer player)
        {
            if (player.Entity.WatchedAttributes.GetDouble(TonicAttribute) > api.World.Calendar.TotalHours) return 1;
            var hotbar = player.InventoryManager.GetHotbarInventory();
            return hotbar != null && hotbar.Any(slot => slot.Itemstack?.Collectible.Attributes?["steadiesInScars"].AsBool() == true) ? 0.6 : 0;
        }

        public void Steady(EntityPlayer entity, double hours, double restore)
        {
            double now = api.World.Calendar.TotalHours, until = Math.Max(now, entity.WatchedAttributes.GetDouble(TonicAttribute));
            entity.WatchedAttributes.SetDouble(TonicAttribute, Math.Min(until + hours, now + 3 * hours));
            entity.WatchedAttributes.SetDouble("temporalStability", Math.Min(1, entity.WatchedAttributes.GetDouble("temporalStability", 1) + restore));
        }
    }
}
