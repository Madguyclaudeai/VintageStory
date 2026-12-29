using System.Collections.Generic;
using System.Linq;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace Research
{
    /// <summary>Server to client: everything on join, afterwards only what changed.</summary>
    [ProtoContract]
    public class KnowledgePacket
    {
        /// <summary>Only sent with a full copy, which replaces what the client had.</summary>
        [ProtoMember(1)] public ResearchConfig Config;
        [ProtoMember(2)] public List<Fact> Facts = new();
        [ProtoMember(3)] public List<ExperimentEntry> Experiments = new();
        /// <summary>With a full copy, see <see cref="KnowledgeBook.LastLooked"/>.</summary>
        [ProtoMember(4)] public double LastLooked;
        [ProtoMember(5)] public Dictionary<string, double> Opened;
        [ProtoMember(6)] public double LastVisit;
        [ProtoMember(7)] public List<string> Bookmarks;
    }

    /// <summary>Client to server: the player takes a close look at something.</summary>
    [ProtoContract]
    public class ExaminePacket
    {
        /// <summary>The block looked at, or null for something carried.</summary>
        [ProtoMember(1)] public BlockPos Block;
        [ProtoMember(2)] public string Subject;
        /// <summary>The creature looked at, or 0.</summary>
        [ProtoMember(3)] public long Entity;
    }

    /// <summary>Client to server: the player has opened the journal, which was up to date until this day.</summary>
    [ProtoContract]
    public class LookedPacket
    {
        [ProtoMember(1)] public double Day;
        /// <summary>The page that was opened, or null.</summary>
        [ProtoMember(2)] public string Page;
        /// <summary>Nothing is new any more.</summary>
        [ProtoMember(3)] public bool All;
    }

    /// <summary>Keeps every player's knowledge. Books are stored in the savegame by player UID, so players can learn while they are away.</summary>
    public class ResearchServer
    {
        const string SaveKey = "research:";
        const double ExamineRange = 8;

        readonly ICoreServerAPI sapi;
        readonly ResearchSystem system;
        readonly IServerNetworkChannel channel;
        CreaturePacket nature;
        readonly Dictionary<string, KnowledgeBook> books = new();
        readonly Dictionary<string, KnowledgePacket> outgoing = new();

        public Observers Observers { get; }
        public Libraries Libraries { get; }
        public ResearchConfig Config => system.Config;

        public ResearchServer(ICoreServerAPI sapi, ResearchSystem system, IServerNetworkChannel channel)
        {
            this.sapi = sapi;
            this.system = system;
            this.channel = channel;
            Observers = new Observers(sapi, this);
            Libraries = new Libraries(sapi, system, channel);

            channel.SetMessageHandler<ExaminePacket>(OnExamine);
            channel.SetMessageHandler<LookedPacket>((player, packet) =>
            {
                KnowledgeBook book = BookOf(player.PlayerUID);
                packet.Day = System.Math.Min(packet.Day, book.NewestDay);
                book.Look(packet);
            });
            channel.SetMessageHandler<BookmarkPacket>((player, packet) => BookOf(player.PlayerUID).Mark(packet));
            sapi.Event.PlayerJoin += SendAll;
            sapi.Event.PlayerDeath += OnPlayerDeath;
            sapi.Event.GameWorldSave += Save;
            sapi.Event.RegisterGameTickListener(_ => SendChanges(), 250);
            sapi.Event.RegisterEventBusListener(OnLearnEvent, 0.5, "research:learn");
        }

        public KnowledgeBook BookOf(string uid)
        {
            if (uid == null) return new KnowledgeBook();
            if (!books.TryGetValue(uid, out KnowledgeBook book))
            {
                byte[] saved = sapi.WorldManager.SaveGame.GetData(SaveKey + uid);
                books[uid] = book = saved == null ? new KnowledgeBook { LastLooked = -1, LastVisit = -1 } : SerializerUtil.Deserialize<KnowledgeBook>(saved);
            }
            return book;
        }

        /// <param name="read">Read in a library rather than found out.</param>
        public void Learn(string uid, Fact fact, bool read = false)
        {
            fact = fact.Clone();
            fact.Day = sapi.World.Calendar?.TotalDays ?? 0;
            KnowledgeBook book = BookOf(uid);
            Fact before = book.Get(fact.Subject, fact.Property)?.Clone();
            // Someone's own latest finding stands; reading only adds to it
            if (read && before != null) fact.Value = null;
            Fact learned = book.Learn(fact);
            if (learned == null) return;
            Outgoing(uid).Facts.Add(learned.Clone());

            // For other mods; the counterpart of research:learn below
            var data = new TreeAttribute();
            data.SetString("playerUid", uid);
            data.SetString("subject", fact.Subject);
            data.SetString("property", fact.Property);
            data.SetBool("isNew", before == null);
            data.SetBool("narrowed", before != null && (learned.Low != before.Low || learned.High != before.High));
            data.SetBool("read", read);
            sapi.Event.PushEvent("research:learned", data);
        }

        public void Record(string uid, ExperimentEntry entry)
        {
            entry.Day = sapi.World.Calendar?.TotalDays ?? 0;
            BookOf(uid).Record(entry);
            Outgoing(uid).Experiments.Add(entry);
        }

        public void Forget(string uid)
        {
            Observers.ForgetNoticed();
            // Bookmarks aren't knowledge
            books[uid] = new KnowledgeBook { Dirty = true, LastLooked = -1, LastVisit = -1, Bookmarks = BookOf(uid).Bookmarks };
            Resend(uid);
        }

        /// <summary>Drops each fact with the given chance. Returns how many were lost.</summary>
        public int ForgetSome(string uid, double chance)
        {
            KnowledgeBook book = BookOf(uid);
            var lost = book.Facts.Keys.Where(_ => sapi.World.Rand.NextDouble() < chance).ToList();
            foreach (string key in lost) book.Facts.Remove(key);
            if (chance >= 1) book.Experiments.Clear();
            Observers.ForgetNoticed();
            book.Dirty = true;
            Resend(uid);
            return lost.Count;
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

        // ---- Network ----

        KnowledgePacket Outgoing(string uid)
        {
            if (!outgoing.TryGetValue(uid, out KnowledgePacket packet)) outgoing[uid] = packet = new KnowledgePacket();
            return packet;
        }

        void SendAll(IServerPlayer player)
        {
            KnowledgeBook book = BookOf(player.PlayerUID);
            outgoing.Remove(player.PlayerUID);
            channel.SendPacket(new KnowledgePacket { Config = Config, Facts = book.Facts.Values.ToList(), Experiments = book.Experiments, LastLooked = book.LastLooked ?? -1, Opened = book.Opened, LastVisit = book.LastVisit ?? -1, Bookmarks = book.Bookmarks }, player);
            channel.SendPacket(nature ??= new CreaturePacket { Creatures = WikiCreature.Collect(sapi), Places = WikiPlace.Collect(sapi) }, player);
        }

        void Resend(string uid)
        {
            outgoing.Remove(uid);
            if (sapi.World.PlayerByUid(uid) is IServerPlayer { ConnectionState: EnumClientState.Playing } player) SendAll(player);
        }

        void SendChanges()
        {
            if (outgoing.Count == 0) return;
            foreach (var (uid, packet) in outgoing)
            {
                if (sapi.World.PlayerByUid(uid) is IServerPlayer { ConnectionState: EnumClientState.Playing } player) channel.SendPacket(packet, player);
            }
            outgoing.Clear();
        }

        // ---- Events ----

        void OnExamine(IServerPlayer player, ExaminePacket packet)
        {
            if (packet.Entity != 0)
            {
                if (sapi.World.GetEntityById(packet.Entity) is { } creature && creature is not EntityPlayer && creature.Pos.SquareDistanceTo(player.Entity.Pos) <= ExamineRange * ExamineRange) Learn(player.PlayerUID, new Fact(Subjects.Creature(creature.Code.ToString()), Subjects.Met));
                return;
            }
            CollectibleObject target;
            if (packet.Block != null)
            {
                if (player.Entity.Pos.SquareDistanceTo(packet.Block.X + 0.5, packet.Block.Y + 0.5, packet.Block.Z + 0.5) > ExamineRange * ExamineRange) return;
                target = Subjects.At(sapi.World, packet.Block);
                if (target.Id == 0) return;
            }
            else
            {
                target = packet.Subject == null ? null : Subjects.Resolve(sapi.World, packet.Subject);
                bool carried = target != null && player.InventoryManager.Inventories.Values.Any(inventory => inventory.Any(slot => slot?.Itemstack?.Collectible == target));
                if (!carried) return;
            }
            Examine(player.PlayerUID, target);
        }

        public void Examine(string uid, CollectibleObject target)
        {
            string subject = Subjects.Of(target);
            Learn(uid, new Fact(subject, "examined"));
            Notice(uid, target);
        }

        /// <summary>What strikes a player about a thing at first sight.</summary>
        public void Notice(string uid, CollectibleObject target)
        {
            string subject = Subjects.Of(target);
            foreach (ObservationDef observation in system.Content.Observations)
            {
                if (observation.Fits(target)) Learn(uid, new Fact(subject, "observed/" + observation.Code, observation.Text));
            }
        }

        void OnPlayerDeath(IServerPlayer player, DamageSource damageSource)
        {
            string setting = sapi.World.Config.GetString("researchDeathLoss", "off");
            if (setting != "some" && setting != "all") return;
            int lost = ForgetSome(player.PlayerUID, setting == "all" ? 1 : Config.SomeLossChance);
            if (lost > 0) player.SendMessage(GlobalConstants.GeneralChatGroup, Lang.GetL(player.LanguageCode, "research:death-forgot", lost), EnumChatType.Notification);
        }

        /// <summary>
        /// Lets other mods teach players something without depending on this mod:
        /// push "research:learn" with playerUid, subject, property and optionally value, low and high.
        /// </summary>
        void OnLearnEvent(string eventName, ref EnumHandling handling, IAttribute data)
        {
            if (data is not ITreeAttribute tree) return;
            string uid = tree.GetString("playerUid"), subject = tree.GetString("subject"), property = tree.GetString("property");
            if (uid == null || subject == null || property == null) return;
            Learn(uid, new Fact(subject, property, tree.GetString("value"), tree.TryGetDouble("low"), tree.TryGetDouble("high")));
        }
    }
}
