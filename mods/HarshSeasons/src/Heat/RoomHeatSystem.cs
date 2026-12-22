using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace HarshSeasons
{
    /// <summary>
    /// Gives rooms with a fire a temperature and a smoke level. Fires heat them, walls leak, and the walls'
    /// own warmth keeps a good house warm after the fire is out. Unloaded rooms catch up when they load.
    /// Other mods can call GetRoomTemperature and GetSmokeLevel.
    /// </summary>
    public class RoomHeatSystem : ModSystem
    {
        private const string SaveKey = "harshseasons:rooms";
        private const string Channel = "harshseasons";
        private const double StepHours = 0.25;
        private const double MaxCatchUpHours = 240;
        private const float HeatUpSpeed = 5f;

        /// <summary>Extra warmth passed through the walls between rooms, so one fire does something for the next room.</summary>
        private const float NeighbourWarmth = 4f;
        private const float MinIntensity = 0.5f;
        private const int RemeasureMs = 10000;

        public const float SmokeHurtsFrom = 0.5f;

        private ICoreAPI api;
        private ICoreServerAPI sapi;
        private RoomRegistry registry;
        private Insulation insulation;
        private List<HeatedRoom> rooms = new List<HeatedRoom>();
        private readonly HashSet<IRoomFire> fires = new HashSet<IRoomFire>();
        private readonly HashSet<string> warnedPlayers = new HashSet<string>();

        public HarshConfig Config { get; private set; }

        /// <summary>For the test command.</summary>
        public double SlowestTickMs { get; private set; }

        public override double ExecuteOrder() => 0.2;

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            Config = api.ModLoader.GetModSystem<HarshSeasonsModSystem>().Config;
            api.Network.RegisterChannel(Channel).RegisterMessageType<RoomStates>();
        }

        public override void StartClientSide(ICoreClientAPI capi)
        {
            registry = capi.ModLoader.GetModSystem<RoomRegistry>();
            capi.Network.GetChannel(Channel).SetMessageHandler<RoomStates>(states => rooms = states.Rooms ?? new List<HeatedRoom>());
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            registry = api.ModLoader.GetModSystem<RoomRegistry>();
            api.Event.SaveGameLoaded += () =>
            {
                insulation = new Insulation(api);
                rooms = api.WorldManager.SaveGame.GetData<RoomStates>(SaveKey)?.Rooms ?? new List<HeatedRoom>();
            };
            api.Event.GameWorldSave += () => api.WorldManager.SaveGame.StoreData(SaveKey, new RoomStates { Rooms = rooms });
            api.Event.RegisterGameTickListener(_ => Tick(), 1000);
            api.Event.RegisterGameTickListener(_ => SendStates(), 3000);
            api.Event.RegisterGameTickListener(_ => SmokeTick(), 5000);
            RegisterCommand();
        }

        public void AddFire(IRoomFire fire) => fires.Add(fire);

        public void RemoveFire(IRoomFire fire)
        {
            fires.Remove(fire);
            foreach (HeatedRoom room in rooms) room.Fires.Remove(fire);
        }

        /// <summary>Temperature of the heated room at this position, or null if it isn't in one.</summary>
        public float? GetRoomTemperature(BlockPos pos) => FindRoom(pos)?.Temperature;

        /// <summary>Smoke in the room at this position, from 0 (clear) to 1.</summary>
        public float GetSmokeLevel(BlockPos pos) => FindRoom(pos)?.Smoke ?? 0;

        /// <summary>The heated room this position is in, or null. Works on both sides.</summary>
        public HeatedRoom FindRoom(BlockPos pos)
        {
            if (rooms.Count == 0 || pos.dimension != 0) return null;

            bool near = false;
            foreach (HeatedRoom room in rooms)
            {
                if (Math.Abs(room.X - pos.X) < 15 && Math.Abs(room.Y - pos.Y) < 15 && Math.Abs(room.Z - pos.Z) < 15) near = true;
            }
            if (!near) return null;

            Room here = registry.GetRoomForPosition(pos);
            if (here.ExitCount > 0) return null;
            foreach (HeatedRoom room in rooms)
            {
                if (Contains(here, room.Anchor)) return room;
            }
            return null;
        }

        private static bool Contains(Room room, BlockPos pos)
        {
            Cuboidi box = room.Location;
            return pos.X >= box.X1 && pos.X <= box.X2 && pos.Y >= box.Y1 && pos.Y <= box.Y2 && pos.Z >= box.Z1 && pos.Z <= box.Z2 && room.Contains(pos);
        }

        private void Tick()
        {
            if (insulation == null) return;
            var watch = Stopwatch.StartNew();
            double now = api.World.Calendar.TotalHours;

            foreach (HeatedRoom room in rooms.ToArray()) Refresh(room);
            AssignFires(now);

            foreach (HeatedRoom room in rooms.ToArray())
            {
                if (room.Room != null) Prepare(room, now);
            }
            Simulate(now);
            rooms.RemoveAll(r => r.Room != null && r.Fires.Count == 0 && r.Smoke < 0.01f && Math.Abs(r.Temperature - r.Outside) < 0.5f && !HasWarmNeighbour(r));
            SlowestTickMs = Math.Max(SlowestTickMs, watch.Elapsed.TotalMilliseconds);
        }

        /// <summary>Finds the room again and measures its walls. Leaves Room null while any of it is unloaded.</summary>
        private void Refresh(HeatedRoom room)
        {
            Room before = room.Room;
            room.Room = null;
            BlockPos anchor = room.Anchor;
            if (api.World.BlockAccessor.GetChunkAtBlockPos(anchor) == null) return;

            if (IsFilled(anchor))
            {
                // Someone built on the spot we remembered; any other free spot in the old room will do.
                BlockPos free = before == null ? null : FreeCell(before);
                if (free == null)
                {
                    rooms.Remove(room);
                    return;
                }
                room.Anchor = anchor = free;
            }

            Room found = registry.GetRoomForPosition(anchor);
            if (found.AnyChunkUnloaded != 0) return;
            room.Room = found;

            HeatedRoom same = rooms.Find(r => r != room && r.Room != null && r.Enclosed && Contains(r.Room, anchor));
            if (same != null && room.Enclosed)
            {
                same.Temperature = (same.Temperature + room.Temperature) / 2;
                same.Smoke = (same.Smoke + room.Smoke) / 2;
                rooms.Remove(room);
                return;
            }

            long ms = api.World.ElapsedMilliseconds;
            if (room.Enclosed && (room.Envelope == null || before != found || ms - room.MeasuredMs > RemeasureMs))
            {
                room.Envelope = RoomEnvelope.Measure(api, registry, insulation, found);
                room.MeasuredMs = ms;
            }
        }

        private bool IsFilled(BlockPos pos)
        {
            Block block = api.World.BlockAccessor.GetBlock(pos);
            return block.Id != 0 && BlockFacing.ALLFACES.All(f => block.GetRetention(pos, f, EnumRetentionType.Heat) != 0);
        }

        private BlockPos FreeCell(Room room)
        {
            Cuboidi box = room.Location;
            for (int x = box.X1; x <= box.X2; x++)
            for (int y = box.Y1; y <= box.Y2; y++)
            for (int z = box.Z1; z <= box.Z2; z++)
            {
                var pos = new BlockPos(x, y, z, 0);
                if (room.Contains(pos) && !IsFilled(pos)) return pos;
            }
            return null;
        }

        private void AssignFires(double now)
        {
            foreach (HeatedRoom room in rooms) room.Fires.Clear();

            foreach (IRoomFire fire in fires.ToArray())
            {
                BlockPos pos = fire.RoomPos;
                if (api.World.BlockAccessor.GetChunkAtBlockPos(pos) == null) continue;

                HeatedRoom room = rooms.Find(r => r.Enclosed && Contains(r.Room, pos));
                if (room == null && fire.Burning)
                {
                    Room found = registry.GetRoomForPosition(pos);
                    if (found.AnyChunkUnloaded != 0) continue;
                    if (found.ExitCount == 0 && !IsFilled(pos)) room = Track(found, pos, now);
                }
                if (room != null) room.Fires.Add(fire);
                else fire.Burn(double.NaN, 1f);
            }
        }

        private HeatedRoom Track(Room found, BlockPos pos, double now)
        {
            var room = new HeatedRoom { Anchor = pos, Room = found, LastHours = now };
            // A room that opened up and was closed again keeps its warmth.
            room.Outside = room.Temperature = OutsideTemperature(pos, now);
            rooms.Add(room);
            room.Envelope = RoomEnvelope.Measure(api, registry, insulation, found);
            room.MeasuredMs = api.World.ElapsedMilliseconds;
            return room;
        }

        private void Prepare(HeatedRoom room, double now)
        {
            if (room.LastHours > now) room.LastHours = now;
            room.WasAway = now - room.LastHours > 1;
            room.LastHours = Math.Max(room.LastHours, now - MaxCatchUpHours);
            if (Config.HeatNeighbourRooms && room.Enclosed && room.Fires.Any(f => f.Burning)) TrackNeighbours(room);
        }

        /// <summary>Always moves the room that is furthest behind, so rooms that warm each other stay in step.</summary>
        private void Simulate(double now)
        {
            List<HeatedRoom> behind = rooms.FindAll(r => r.Room != null && now - r.LastHours >= 0.01);
            while (behind.Count > 0)
            {
                HeatedRoom room = behind.MinBy(r => r.LastHours);
                double hours = Math.Min(StepHours, now - room.LastHours);
                room.LastHours += hours;
                Step(room, hours);
                if (now - room.LastHours <= 0.0001) behind.Remove(room);
            }
        }

        private void TrackNeighbours(HeatedRoom room)
        {
            foreach (var link in room.Envelope.ToRooms)
            {
                if (IsFilled(link.Pos) || rooms.Any(r => r.Room != null && Contains(link.Room, r.Anchor))) continue;
                Track(link.Room, link.Pos, room.LastHours);
            }
        }

        private void Step(HeatedRoom room, double hours)
        {
            float dt = (float)hours;
            room.Outside = OutsideTemperature(room.Anchor, room.LastHours);

            if (!room.Enclosed)
            {
                room.Temperature = Approach(room.Temperature, room.Outside, dt / 0.2f);
                room.Smoke *= (float)Math.Exp(-10 * dt);
                return;
            }

            RoomEnvelope env = room.Envelope;
            float conductance = env.ToOutside + env.ToGround;
            float inflow = env.ToOutside * room.Outside + env.ToGround * GroundTemperature(room.Anchor);
            foreach (var link in env.ToRooms)
            {
                HeatedRoom other = rooms.Find(r => r != room && Contains(link.Room, r.Anchor));
                float shared = link.Conductance * (other != null && Config.HeatNeighbourRooms ? NeighbourWarmth : 1f);
                conductance += shared;
                inflow += shared * (other?.Temperature ?? room.Outside);
            }
            conductance = Math.Max(0.1f, conductance);

            float power = 0, smoke = 0;
            foreach (IRoomFire fire in room.Fires)
            {
                if (!fire.Burning || (room.WasAway && !fire.BurnsWhileAway)) continue;
                power += fire.HeatPower * Config.HeatMultiplier;
                if (Config.Smoke && !Chimney.IsVented(api.World.BlockAccessor, fire.Pos)) smoke += fire.SmokePower;
            }

            // Fires die down once the room is comfortable, so a well built house also saves fuel.
            float intensity = 1f;
            if (power > 0)
            {
                float needed = Config.ComfortTemperature * conductance - inflow;
                if (room.Temperature >= Config.ComfortTemperature - 1) intensity = GameMath.Clamp(needed / power, 0f, 1f);
                power *= intensity;
            }

            float target = (inflow + power) / conductance;
            float capacity = target > room.Temperature ? env.HeatCapacity / HeatUpSpeed : env.HeatCapacity;
            room.Temperature = Approach(room.Temperature, target, dt * conductance / capacity);

            float clearing = 0.15f + env.OpenDoorFaces * 0.75f + (smoke == 0 && room.Fires.Any(f => f.Burning) ? 2f : 0f);
            room.Smoke = GameMath.Clamp(room.Smoke * (float)Math.Exp(-clearing * dt) + smoke * dt / Math.Max(1, env.Volume), 0f, 1f);

            foreach (IRoomFire fire in room.Fires.ToArray())
            {
                if (!fire.Burning) continue;
                fire.Burn(hours, Math.Max(MinIntensity, intensity));
                if (smoke > 0 && room.Smoke >= 0.99f && fire.Burning && !Chimney.IsVented(api.World.BlockAccessor, fire.Pos)) fire.PutOut();
            }
        }

        private static float Approach(float from, float to, float amount) => to + (from - to) * (float)Math.Exp(-amount);

        private bool HasWarmNeighbour(HeatedRoom room)
        {
            return room.Envelope != null && room.Envelope.ToRooms.Any(link => rooms.Any(r => r != room && r.Fires.Any(f => f.Burning) && Contains(link.Room, r.Anchor)));
        }

        private float OutsideTemperature(BlockPos pos, double totalHours)
        {
            return api.World.BlockAccessor.GetClimateAt(pos, EnumGetClimateMode.ForSuppliedDate_TemperatureOnly, totalHours / api.World.Calendar.HoursPerDay).Temperature;
        }

        /// <summary>Deep ground stays near the yearly average.</summary>
        private float GroundTemperature(BlockPos pos)
        {
            return Math.Max(2f, api.World.BlockAccessor.GetClimateAt(pos, EnumGetClimateMode.WorldGenValues)?.Temperature ?? 5f);
        }

        private void SmokeTick()
        {
            foreach (HeatedRoom room in rooms)
            {
                if (room.Smoke < 0.1f || room.Room == null) continue;
                SpawnSmoke(room);
            }

            foreach (IPlayer player in api.World.AllOnlinePlayers)
            {
                EntityPlayer entity = player.Entity;
                if (entity == null || !entity.Alive || player.WorldData.CurrentGameMode != EnumGameMode.Survival) continue;

                float smoke = GetSmokeLevel(entity.Pos.AsBlockPos);
                if (smoke < 0.1f)
                {
                    warnedPlayers.Remove(player.PlayerUID);
                    continue;
                }
                if (smoke > 0.2f && warnedPlayers.Add(player.PlayerUID))
                {
                    (player as IServerPlayer)?.SendMessage(GlobalConstants.GeneralChatGroup,
                        Lang.GetL((player as IServerPlayer).LanguageCode, "harshseasons:smoke-warning"), EnumChatType.Notification);
                }
                if (smoke < SmokeHurtsFrom) continue;
                float damage = GameMath.Lerp(0.25f, 1f, (smoke - SmokeHurtsFrom) / (1f - SmokeHurtsFrom)) * Config.SmokeDamageMultiplier;
                if (damage > 0) entity.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Suicide, Type = EnumDamageType.Suffocation }, damage);
            }
        }

        private void SpawnSmoke(HeatedRoom room)
        {
            Cuboidi box = room.Room.Location;
            var pos = new BlockPos(0);
            for (int i = 0; i < 12; i++)
            {
                pos.Set(api.World.Rand.Next(box.X1, box.X2 + 1), api.World.Rand.Next(box.Y1, box.Y2 + 1), api.World.Rand.Next(box.Z1, box.Z2 + 1));
                if (!Contains(room.Room, pos)) continue;
                int alpha = (int)(30 + 110 * room.Smoke);
                var min = new Vec3d(pos.X, pos.Y + 0.3, pos.Z);
                api.World.SpawnParticles(new SimpleParticleProperties(1, 1 + 3 * room.Smoke, ColorUtil.ToRgba(alpha, 90, 90, 90), min, min.AddCopy(1, 0.6, 1),
                    new Vec3f(-0.05f, 0f, -0.05f), new Vec3f(0.05f, 0.05f, 0.05f), 6f, 0f, 1f, 2.5f, EnumParticleModel.Quad) { WithTerrainCollision = false });
            }
        }

        private void SendStates()
        {
            if (api.World.AllOnlinePlayers.Length == 0) return;
            sapi.Network.GetChannel(Channel).BroadcastPacket(new RoomStates { Rooms = rooms.Where(r => r.Enclosed).ToList() });
        }

        private void RegisterCommand()
        {
            sapi.ChatCommands.Create("roomtemp")
                .WithDescription("How warm the room you are in is, and how well it holds heat")
                .RequiresPrivilege(Privilege.chat)
                .RequiresPlayer()
                .HandleWith(args => TextCommandResult.Success(Describe(args.Caller.Entity.Pos.AsBlockPos, args.LanguageCode)));
        }

        public string Describe(BlockPos pos, string language)
        {
            Room here = registry.GetRoomForPosition(pos);
            if (here.ExitCount > 0) return Lang.GetL(language, "harshseasons:room-open");

            HeatedRoom room = FindRoom(pos);
            RoomEnvelope env = room?.Envelope ?? RoomEnvelope.Measure(api, registry, insulation, here);
            float temperature = room?.Temperature ?? OutsideTemperature(pos, api.World.Calendar.TotalHours);
            return Lang.GetL(language, "harshseasons:room-info", Math.Round(temperature), Math.Round(env.HoldHours, 1), env.Volume, env.OpenDoorFaces > 0 ? Lang.GetL(language, "harshseasons:open-door") : "");
        }
    }
}
