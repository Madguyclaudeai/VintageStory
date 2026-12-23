using System;
using System.Collections.Generic;
using System.Linq;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Skills
{
    /// <summary>Server to client: where the player stands, and what was just earned.</summary>
    [ProtoContract]
    public class SkillsPacket
    {
        /// <summary>Only sent when joining.</summary>
        [ProtoMember(1)] public SkillsConfig Config;
        [ProtoMember(2)] public Dictionary<string, double> Xp = new();
        [ProtoMember(3)] public double General;
        /// <summary>Rank by perk.</summary>
        [ProtoMember(4)] public Dictionary<string, int> Ranks = new();
        /// <summary>Experience by category since the last packet.</summary>
        [ProtoMember(5)] public Dictionary<string, double> Gained = new();
    }

    [ProtoContract]
    public class LearnPacket
    {
        [ProtoMember(1)] public string Perk;
        /// <summary>The rank the player saw on the button, so that a double click doesn't buy two.</summary>
        [ProtoMember(2)] public int Rank;
    }

    [ProtoContract]
    public class UnlearnPacket
    {
        [ProtoMember(1)] public string Category;
    }

    /// <summary>Keeps every player's skills. Books are stored in the savegame by player UID, so a kiln can earn experience for someone who is away.</summary>
    public class SkillsServer
    {
        /// <summary>The key of this mod's part in a player's stats.</summary>
        public const string StatCode = "skills";
        const string SaveKey = "skills:";

        readonly ICoreServerAPI sapi;
        readonly SkillsSystem system;
        readonly IServerNetworkChannel channel;
        readonly Dictionary<string, SkillBook> books = new();
        readonly Dictionary<string, Dictionary<string, double>> outgoing = new();
        readonly Dictionary<string, Dictionary<string, float>> appliedStats = new();

        public Activities Activities { get; }

        public SkillsServer(ICoreServerAPI sapi, SkillsSystem system, IServerNetworkChannel channel)
        {
            this.sapi = sapi;
            this.system = system;
            this.channel = channel;
            Activities = new Activities(sapi, this, system.Content);

            channel.SetMessageHandler<LearnPacket>(OnLearn);
            channel.SetMessageHandler<UnlearnPacket>((player, packet) => Unlearn(player.PlayerUID, packet.Category));
            sapi.Event.PlayerNowPlaying += OnPlaying;
            sapi.Event.PlayerDisconnect += player => appliedStats.Remove(player.PlayerUID);
            sapi.Event.GameWorldSave += Save;
            sapi.Event.RegisterGameTickListener(_ => SendChanges(), 500);
            sapi.Event.RegisterEventBusListener(OnXpEvent, 0.5, "skills:xp");
        }

        public SkillBook BookOf(string uid)
        {
            if (!books.TryGetValue(uid, out SkillBook book))
            {
                byte[] saved = sapi.WorldManager.SaveGame.GetData(SaveKey + uid);
                books[uid] = book = saved == null ? new SkillBook() : SerializerUtil.Deserialize<SkillBook>(saved);
            }
            return book;
        }

        public void Save()
        {
            foreach (var (uid, book) in books)
            {
                if (!book.Dirty) continue;
                sapi.WorldManager.SaveGame.StoreData(SaveKey + uid, SerializerUtil.Serialize(book));
                book.Dirty = false;
            }
        }

        // ---- Earning ----

        /// <summary>A player did something. Gives experience in every category that has a rule for it.</summary>
        public void Did(string uid, string activity, string code, double quantity = 1)
        {
            if (string.IsNullOrEmpty(uid) || quantity <= 0) return;
            foreach (XpRule rule in system.Content.RulesFor(activity, code))
            {
                Earn(uid, rule.Category, rule.Xp * quantity, rule.Task ?? activity + ":" + code, quantity, rule.Free);
            }
        }

        public void Earn(string uid, string category, double xp, string task, double quantity, double free)
        {
            if (!(xp > 0) || !double.IsFinite(xp) || system.Content.Category(category) == null) return;
            IPlayer player = sapi.World.PlayerByUid(uid);
            // The game reports players who are away as spectators
            bool away = player is not IServerPlayer { ConnectionState: EnumClientState.Playing };
            EnumGameMode? mode = player?.WorldData?.CurrentGameMode;
            if (mode == EnumGameMode.Creative || (mode == EnumGameMode.Spectator && !away)) return;

            SkillsConfig config = system.Config;
            SkillBook book = BookOf(uid);
            xp *= config.XpRate * book.Practise(config, category, task, quantity, free, sapi.World.Calendar?.TotalDays ?? 0);
            ClassDef playerClass = system.Content.Classes.Get(player?.Entity?.WatchedAttributes.GetString("characterClass") ?? "");
            if (playerClass?.Categories.Contains(category) == true) xp *= 1 + config.ClassBonus;
            xp *= Stat(uid, SkillStats.XpGain);
            if (xp <= 0) return;

            double share = config.GeneralShare + (playerClass?.GeneralShare ?? 0) + Stat(uid, SkillStats.GeneralShare) - 1;
            book.Earn(category, xp, xp * Math.Max(0, share));
            var gained = Outgoing(uid);
            gained[category] = gained.Get(category) + xp;
        }

        /// <summary>
        /// Lets other mods give experience without depending on this one: push "skills:xp" with playerUid, category, amount
        /// and source, which names the task for the rule that repeating it is worth less.
        /// </summary>
        void OnXpEvent(string eventName, ref EnumHandling handling, IAttribute data)
        {
            if (data is not ITreeAttribute tree) return;
            string uid = tree.GetString("playerUid"), category = tree.GetString("category");
            if (string.IsNullOrEmpty(uid) || category == null) return;
            Earn(uid, category, tree.GetDecimal("amount"), tree.GetString("source", "event"), 1, tree.GetDecimal("free", 10));
        }

        // ---- Perks ----

        void OnLearn(IServerPlayer player, LearnPacket packet)
        {
            if (packet.Perk != null && BookOf(player.PlayerUID).RankOf(packet.Perk) == packet.Rank) Learn(player.PlayerUID, packet.Perk);
        }

        public LearnResult Learn(string uid, string perk)
        {
            LearnResult result = BookOf(uid).Learn(system.Content, perk);
            if (result == LearnResult.Learned) Changed(uid);
            return result;
        }

        public void Unlearn(string uid, string category)
        {
            if (category != null && BookOf(uid).Unlearn(category, system.Config.RefundShare) > 0) Changed(uid);
        }

        /// <summary>Gives experience as it is, to a category or as general experience.</summary>
        public void Give(string uid, string category, double amount)
        {
            if (category == null) BookOf(uid).General += amount;
            else BookOf(uid).Earn(category, amount, 0);
            BookOf(uid).Dirty = true;
            Outgoing(uid);
        }

        public void Reset(string uid)
        {
            books[uid] = new SkillBook { Dirty = true };
            Changed(uid);
        }

        void Changed(string uid)
        {
            Outgoing(uid);
            if (sapi.World.PlayerByUid(uid)?.Entity is EntityPlayer entity) ApplyStats(uid, entity);
        }

        /// <summary>
        /// A stat of this player, 1 when nothing changes it. Works for players who are away too, but then only counts perks.
        /// </summary>
        public float Stat(string uid, string stat) =>
            sapi.World.PlayerByUid(uid)?.Entity?.Stats.GetBlended(stat) ?? 1 + BookOf(uid).StatBonuses(system.Content).Get(stat);

        /// <summary>Perks work through the player's stats, which the game keeps in step with the client.</summary>
        public void ApplyStats(string uid, EntityPlayer entity)
        {
            var bonuses = BookOf(uid).StatBonuses(system.Content);
            var before = appliedStats.Get(uid) ?? new Dictionary<string, float>();
            foreach (string stat in before.Keys.Where(stat => !bonuses.ContainsKey(stat))) entity.Stats.Remove(stat, StatCode);
            foreach (var (stat, bonus) in bonuses)
            {
                if (!before.TryGetValue(stat, out float old) || old != bonus) entity.Stats.Set(stat, StatCode, bonus);
            }
            appliedStats[uid] = bonuses;
            if (bonuses.ContainsKey("maxhealthExtraPoints") || before.ContainsKey("maxhealthExtraPoints")) entity.GetBehavior<EntityBehaviorHealth>()?.MarkDirty();
        }

        // ---- Network ----

        Dictionary<string, double> Outgoing(string uid)
        {
            if (!outgoing.TryGetValue(uid, out var gained)) outgoing[uid] = gained = new Dictionary<string, double>();
            return gained;
        }

        void OnPlaying(IServerPlayer player)
        {
            // The stats aren't saved with the player, so nothing is left behind if the mod is removed
            appliedStats.Remove(player.PlayerUID);
            ApplyStats(player.PlayerUID, player.Entity);
            outgoing.Remove(player.PlayerUID);
            SkillsPacket packet = PacketFor(player.PlayerUID);
            packet.Config = system.Config;
            channel.SendPacket(packet, player);
        }

        public SkillsPacket PacketFor(string uid)
        {
            SkillBook book = BookOf(uid);
            return new SkillsPacket { Xp = book.Xp, General = book.General, Ranks = book.Perks.ToDictionary(perk => perk.Key, perk => perk.Value.Rank) };
        }

        void SendChanges()
        {
            if (outgoing.Count == 0) return;
            foreach (var (uid, gained) in outgoing)
            {
                if (sapi.World.PlayerByUid(uid) is not IServerPlayer { ConnectionState: EnumClientState.Playing } player) continue;
                SkillsPacket packet = PacketFor(uid);
                packet.Gained = gained;
                channel.SendPacket(packet, player);
            }
            outgoing.Clear();
        }
    }
}
