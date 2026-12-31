using System;
using System.Collections.Generic;
using System.Linq;
using Magic.Energy;
using Magic.Ley;
using Magic.Spells;
using Magic.Worldgen;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Magic.Creatures
{
    /// <summary>
    /// Brings out the creatures of a nexus while players are near, and keeps track of its guardian: how much it puts up with,
    /// what it was offered, whose side it is on, and when a new one comes. Server only.
    /// </summary>
    public class GuardianKeeper : ModSystem
    {
        const string SaveKey = "magic:guardians";
        const double ComeOut = 96, GoAway = 128;
        const int TickMs = 2000;
        /// <summary>Seconds of drawing too much until the second warning, and until the guardian attacks.</summary>
        internal const double WatchAfter = 40, AttackAfter = 90;
        /// <summary>A hostile guardian can be dominated below this share of its health.</summary>
        internal const float WeakBelow = 0.25f;
        internal const double BlessingSeconds = 1200;

        /// <summary>Refined shadow crystals that a weakened guardian takes to be dominated.</summary>
        internal static int PriceToDominate(NexusTier tier) => 2 + 2 * (int)tier;

        class Party
        {
            public Nexus Nexus;
            public EntityLeyCreature Guardian;
            public readonly List<EntityLeyCreature> Others = new List<EntityLeyCreature>();
            public long NextMs;
        }

        ICoreServerAPI sapi;
        MagicModSystem magic;
        LeyNetworks networks;
        Dictionary<long, NexusState> states = new Dictionary<long, NexusState>();
        readonly Dictionary<long, Party> parties = new Dictionary<long, Party>();

        /// <summary>Who counts as being there. The self test puts its own visitors here.</summary>
        public Func<IEnumerable<IPlayer>> Visitors;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            magic = api.ModLoader.GetModSystem<MagicModSystem>();
            networks = api.ModLoader.GetModSystem<LeyNetworks>();
            api.Event.SaveGameLoaded += () =>
            {
                var data = api.WorldManager.SaveGame.GetData(SaveKey);
                if (data != null) states = SerializerUtil.Deserialize<List<NexusState>>(data).ToDictionary(s => s.Id);
            };
            api.Event.GameWorldSave += () =>
            {
                foreach (var party in parties.Values) RememberHealth(party.Guardian);
                api.WorldManager.SaveGame.StoreData(SaveKey, SerializerUtil.Serialize(states.Values.ToList()));
            };
            api.Event.RegisterGameTickListener(_ => Tick(), TickMs);

            api.ChatCommands.GetOrCreate("ley").BeginSubCommand("guardian").WithDescription("The guardian of the nexus you stand at").RequiresPrivilege(Privilege.controlserver).RequiresPlayer()
                .HandleWith(a =>
                {
                    var n = magic.Read(a.Caller.Pos.AsBlockPos).Nexus;
                    return TextCommandResult.Success(n == null || !HasGuardian(n) ? "No nexus with a guardian here" : Describe("en", n));
                }).EndSubCommand();
        }

        public static bool HasGuardian(Nexus n) => n.Tier >= NexusTier.Major;

        public NexusState StateOf(Nexus n) => StateOf(n.Id);
        NexusState StateOf(long id) => states.TryGetValue(id, out var s) ? s : states[id] = new NexusState { Id = id };

        /// <summary>Whether this was an overloaded nexus that players repaired.</summary>
        public bool IsRestored(Nexus n) => states.TryGetValue(n.Id, out var s) && s.Restored;

        double Today => sapi.World.Calendar.TotalDays;

        // ---- Taps

        static string Key(BlockPos pos) => pos.X + "," + pos.InternalY + "," + pos.Z;

        public void TapPlaced(Nexus n, BlockPos pos) { if (HasGuardian(n)) StateOf(n).Taps.Add(Key(pos)); }

        public void TapRemoved(long nexusId, BlockPos pos)
        {
            if (states.TryGetValue(nexusId, out var state) && state.Taps.Remove(Key(pos)) && state.Taps.Count == 0) state.UnusedSince = Today;
        }

        // ---- What a guardian thinks of somebody

        public static bool IsFriend(NexusState state, IPlayer player)
            => state.Bond != Bond.None && player != null && (state.Owner == player.PlayerUID || player.Groups?.Any(g => state.OwnerGroups.Contains(g.GroupUid)) == true);

        /// <summary>Whether a guardian attacks somebody on sight; null if that depends on what they did to it.</summary>
        public bool? Opinion(Nexus n, Entity target)
        {
            var state = StateOf(n);
            if (state.Bond != Bond.None)
            {
                if (BlockEntityLeyWard.Repels(target.Properties)) return true;
                if (!(target is EntityPlayer other)) return null;
                if (state.Owner == other.PlayerUID || IsFriend(state, other.Player)) return false;
                return sapi.Server.Config.AllowPvP ? true : (bool?)null;
            }
            return target is EntityPlayer && (state.Angry || state.TemperOf(n) == Temperament.Hostile) ? true : (bool?)null;
        }

        /// <summary>Energy per hour its guardian puts up with.</summary>
        public double Limit(Nexus n) => StateOf(n).Tolerance(n, magic.Config) is double t && t >= 1 ? double.PositiveInfinity : t * magic.Leylines.NexusPower(n);

        public string Describe(string lang, Nexus n)
        {
            var state = StateOf(n);
            if (state.Slain) return Lang.GetL(lang, "magic:guardian-none");
            if (state.Bond != Bond.None) return Lang.GetL(lang, "magic:guardian-" + state.Bond.ToString().ToLowerInvariant(), sapi.PlayerData.GetPlayerDataByUid(state.Owner)?.LastKnownPlayername ?? "?");
            if (state.TemperOf(n) == Temperament.Hostile) return Lang.GetL(lang, "magic:guardian-hostile");
            double limit = Limit(n);
            return double.IsInfinity(limit) ? Lang.GetL(lang, "magic:guardian-content") : Lang.GetL(lang, "magic:guardian-neutral", (int)Math.Round(limit), (int)Math.Round(networks.DrawnFrom(n)));
        }

        // ---- Offerings, bonds and domination

        /// <summary>A player holds out a refined crystal.</summary>
        public void Offer(EntityLeyCreature guardian, IServerPlayer player, ItemSlot slot)
        {
            var n = guardian.Home;
            var state = StateOf(n);
            int aspect = Aspects.IndexOf(slot.Itemstack.Collectible.Variant["aspect"]);
            string lang = player.LanguageCode;
            void Say(string code, params object[] args) => player.SendMessage(GlobalConstants.InfoLogChatGroup, Lang.GetL(lang, "magic:" + code, args), EnumChatType.Notification);
            void Take(int amount) { if (player.WorldData.CurrentGameMode != EnumGameMode.Creative) { slot.TakeOut(amount); slot.MarkDirty(); } }

            if (state.Bond == Bond.None && state.TemperOf(n) == Temperament.Hostile)
            {
                int price = PriceToDominate(n.Tier);
                var health = guardian.GetBehavior<EntityBehaviorHealth>();
                if (Aspects.Codes[aspect] != "shadow") { Say("offer-hostile"); return; }
                if (health.Health > health.MaxHealth * WeakBelow) { Say("offer-toostrong"); return; }
                if (slot.StackSize < price) { Say("offer-toofew", price); return; }
                Take(price);
                Bind(guardian, state, player, Bond.Dominated);
                Say("offer-dominated");
                return;
            }
            if (state.Bond != Bond.None && !IsFriend(state, player)) { Say("offer-taken"); return; }
            if (state.Angry || guardian.HasGrudge(player.Entity)) { Say("offer-angry"); return; }
            if (!n.Aspects.Contains(aspect)) { Say("offer-wrongkind", string.Join(", ", n.Aspects.Select(a => LeyText.Aspect(lang, a)))); return; }

            Take(1);
            state.Offerings++;
            sapi.ModLoader.GetModSystem<SpellStatus>().Apply(player.Entity, StatusKind.Blessed, 0.5f, BlessingSeconds);
            var hp = guardian.GetBehavior<EntityBehaviorHealth>();
            hp.Health = Math.Min(hp.MaxHealth, hp.Health + hp.MaxHealth * 0.2f);
            magic.Learn(player, "guardian:" + n.TierCode, "offered", 5);
            if (state.Bond != Bond.None) { Say("offer-friend"); return; }
            if (state.Offerings < magic.Config.OfferingsToBond) { Say("offer-accepted", magic.Config.OfferingsToBond - state.Offerings); return; }
            if (!player.Entity.Controls.Sneak) { Say("offer-ready"); return; }
            Bind(guardian, state, player, Bond.Bonded);
            Say("offer-bonded");
        }

        void Bind(EntityLeyCreature guardian, NexusState state, IServerPlayer player, Bond bond)
        {
            state.Bond = bond;
            state.Owner = player.PlayerUID;
            state.OwnerGroups = GroupsOf(player);
            state.Angry = false;
            state.Anger = 0;
            guardian.Forgive();
            ShowMood(guardian, state);
            magic.Learn(player, "guardian:" + guardian.Home.TierCode, bond == Bond.Bonded ? "bonded" : "dominated", 40);
        }

        static List<int> GroupsOf(IPlayer player) => player.Groups?.Select(g => g.GroupUid).Where(g => g > 0).ToList() ?? new List<int>();

        // ---- Coming and going

        void Tick()
        {
            if (magic.Leylines == null) return;
            var near = new Dictionary<long, (Nexus nexus, List<IServerPlayer> players)>();
            foreach (var p in Visitors?.Invoke() ?? sapi.World.AllOnlinePlayers)
            {
                if (!(p is IServerPlayer player) || player.Entity == null || player.ConnectionState != EnumClientState.Playing || player.Entity.Pos.Dimension != 0) continue;
                double x = player.Entity.Pos.X, z = player.Entity.Pos.Z;
                foreach (var n in magic.Leylines.NexusesBetween(x - GoAway, z - GoAway, x + GoAway, z + GoAway))
                {
                    if (!near.TryGetValue(n.Id, out var here)) near[n.Id] = here = (n, new List<IServerPlayer>());
                    here.players.Add(player);
                }
            }
            foreach (long id in parties.Keys.Where(id => !near.ContainsKey(id)).ToList()) Dismiss(id);
            foreach (var (n, players) in near.Values) Attend(n, players);
        }

        /// <summary>Looks after a nexus with players near it.</summary>
        public void Attend(Nexus n, List<IServerPlayer> players)
        {
            if (!parties.TryGetValue(n.Id, out var party))
            {
                if (!players.Any(p => p.Entity.Pos.HorDistanceTo(n.X, n.Z) < ComeOut)) return;
                parties[n.Id] = party = new Party { Nexus = n };
            }
            party.Others.RemoveAll(e => !e.Alive);

            if (HasGuardian(n) && magic.Config.Guardians)
            {
                var state = StateOf(n);
                state.TryRespawn(Today, magic.Config.GuardianRespawnDays);
                var owner = players.FirstOrDefault(p => p.PlayerUID == state.Owner);
                if (owner != null) state.OwnerGroups = GroupsOf(owner);
                if (!state.Slain && party.Guardian?.Alive != true) party.Guardian = Bring(n, true, 0, players);
                if (!state.Slain) Feel(n, state, party.Guardian, players);
            }

            long now = sapi.World.ElapsedMilliseconds;
            int wanted = (int)Math.Round((3 + 2 * (int)n.Tier) * GameMath.Clamp(magic.Config.CreatureAmount, 0, 5));
            if (party.Others.Count >= wanted || now < party.NextMs) return;
            // The first ones are there at once; those that were hunted take their time.
            party.NextMs = now + (party.Others.Count == 0 && party.NextMs == 0 ? 0 : 60000);
            do
            {
                var e = Bring(n, false, n.Aspects[sapi.World.Rand.Next(n.Aspects.Length)], players);
                if (e == null) break;
                party.Others.Add(e);
            } while (party.NextMs == now && party.Others.Count < wanted);
        }

        /// <summary>The guardian that is out at a nexus right now, and the creatures around it.</summary>
        public (EntityLeyCreature guardian, IReadOnlyList<EntityLeyCreature> others) PartyAt(Nexus n)
            => parties.TryGetValue(n.Id, out var p) ? (p.Guardian?.Alive == true ? p.Guardian : null, p.Others) : (null, new List<EntityLeyCreature>());

        void Dismiss(long id)
        {
            if (!parties.Remove(id, out var party)) return;
            party.Guardian?.Die(EnumDespawnReason.Expire);
            foreach (var e in party.Others) if (e.Alive) e.Die(EnumDespawnReason.Expire);
        }

        static string BodyOf(int aspect) => Aspects.Codes[aspect] switch { "fire" or "earth" => "golem", "water" or "life" or "frost" => "stag", _ => "wisp" };

        /// <summary>Puts a creature or the guardian down somewhere on the nexus. Null if there is no good place right now.</summary>
        EntityLeyCreature Bring(Nexus n, bool guardian, int aspect, List<IServerPlayer> players)
        {
            if (guardian) aspect = n.Aspects[0];
            var type = sapi.World.GetEntityType(new AssetLocation("magic:" + (guardian ? "leyguardian-" : "ley") + BodyOf(aspect) + "-" + Aspects.Codes[aspect]));
            if (type == null) return null;
            var keepFrom = players.Select(p => p.Entity.Pos.XYZ).ToList();
            // The guardian stands near the heart if there is dry ground, or else on the shore.
            var spot = (guardian ? FindSpot(n, type, 0.6, keepFrom, 10) : null) ?? FindSpot(n, type, 1.25, keepFrom, 14);
            if (spot == null) return null;
            var e = (EntityLeyCreature)sapi.World.ClassRegistry.CreateEntity(type);
            e.Home = n;
            e.Pos.SetPos(spot);
            e.Pos.Yaw = (float)sapi.World.Rand.NextDouble() * GameMath.TWOPI;
            sapi.World.SpawnEntity(e);
            if (guardian)
            {
                var state = StateOf(n);
                var health = e.GetBehavior<EntityBehaviorHealth>();
                health.BaseMaxHealth = (float)((n.Tier == NexusTier.Major ? 140 : n.Tier == NexusTier.Great ? 240 : 400) * magic.Config.GuardianHealth);
                health.UpdateMaxHealth();
                health.Health = Math.Max(1, health.MaxHealth * GameMath.Clamp(state.Health, 0, 1));
                ShowMood(e, state);
            }
            return e;
        }

        Vec3d FindSpot(Nexus n, EntityProperties type, double share, List<Vec3d> keepFrom, double distance)
        {
            var acc = sapi.World.BlockAccessor;
            var rand = sapi.World.Rand;
            for (int i = 0; i < 24; i++)
            {
                double a = rand.NextDouble() * Math.PI * 2, r = n.Radius * share * (0.25 + 0.75 * Math.Sqrt(rand.NextDouble()));
                var pos = new BlockPos((int)(n.X + Math.Cos(a) * r), 1, (int)(n.Z + Math.Sin(a) * r), 0);
                if (acc.GetChunkAtBlockPos(pos) == null) continue;
                pos.Y = acc.GetRainMapHeightAt(pos);
                if (!acc.GetBlock(pos).SideSolid[BlockFacing.UP.Index] || acc.GetBlock(pos.UpCopy(), BlockLayersAccess.Fluid).Id != 0) continue;
                var spot = new Vec3d(pos.X + 0.5, pos.Y + 1.01, pos.Z + 0.5);
                if (keepFrom.Any(k => k.DistanceTo(spot) < distance)) continue;
                if (sapi.World.CollisionTester.IsColliding(acc, type.SpawnCollisionBox, spot, false)) continue;
                return spot;
            }
            return null;
        }

        /// <summary>Drawing too much makes a neutral guardian angry, step by step. Drawing less calms it again.</summary>
        public void Feel(Nexus n, NexusState state, EntityLeyCreature guardian, List<IServerPlayer> players)
        {
            if (state.Bond != Bond.None || state.TemperOf(n) == Temperament.Hostile) return;
            double before = state.Anger, step = TickMs / 1000.0;
            state.Anger = networks.DrawnFrom(n) > Limit(n) + 0.5 ? Math.Min(AttackAfter, before + step) : Math.Max(0, before - step);
            string news = null;
            if (state.Anger > before)
            {
                if (before == 0) news = "anger-first";
                else if (before < WatchAfter && state.Anger >= WatchAfter) news = "anger-second";
                else if (!state.Angry && state.Anger >= AttackAfter) { state.Angry = true; news = "anger-attack"; }
            }
            else if (state.Angry && state.Anger == 0) { state.Angry = false; guardian?.Forgive(); news = "anger-calm"; }
            if (news == null) return;
            if (guardian != null) ShowMood(guardian, state);
            foreach (var p in players) p.SendMessage(GlobalConstants.InfoLogChatGroup, Lang.GetL(p.LanguageCode, "magic:" + news, (int)Limit(n)), EnumChatType.Notification);
        }

        static void ShowMood(EntityLeyCreature guardian, NexusState state)
            => guardian.WatchedAttributes.SetString("magicMood", state.Bond != Bond.None ? state.Bond.ToString().ToLowerInvariant() : state.Angry || state.TemperOf(guardian.Home) == Temperament.Hostile ? "hostile" : state.Anger > 0 ? "uneasy" : "neutral");

        void RememberHealth(EntityLeyCreature guardian)
        {
            if (guardian == null || !guardian.Alive) return;
            var health = guardian.GetBehavior<EntityBehaviorHealth>();
            StateOf(guardian.Home).Health = health.Health / health.MaxHealth;
        }

        /// <summary>A guardian died, or left because nobody is near any more.</summary>
        internal void GuardianGone(EntityLeyCreature guardian, bool killed, Entity by)
        {
            var state = StateOf(guardian.Home);
            if (!killed)
            {
                var health = guardian.GetBehavior<EntityBehaviorHealth>();
                state.Health = health.Health / health.MaxHealth;
                return;
            }
            state.Slain = true;
            state.UnusedSince = Today;
            state.Bond = Bond.None;
            state.Owner = null;
            state.OwnerGroups.Clear();
            state.Angry = false;
            state.Anger = 0;
            if ((by as EntityPlayer)?.Player is IServerPlayer player)
            {
                magic.Learn(player, "guardian:" + guardian.Home.TierCode, "slain", 30 * (int)guardian.Home.Tier);
                player.SendMessage(GlobalConstants.InfoLogChatGroup, Lang.GetL(player.LanguageCode, "magic:guardian-slain"), EnumChatType.Notification);
            }
        }
    }
}
