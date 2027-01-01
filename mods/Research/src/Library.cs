using System;
using System.Collections.Generic;
using System.Linq;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>Who wrote something down, and when.</summary>
    [ProtoContract]
    public class Credit
    {
        [ProtoMember(1)] public string Author;
        [ProtoMember(2)] public double Day;
    }

    /// <summary>What a library holds: everything its readers found out, whoever it was.</summary>
    [ProtoContract]
    public class Library
    {
        [ProtoMember(1)] public KnowledgeBook Book = new();
        /// <summary>By fact key.</summary>
        [ProtoMember(2)] public Dictionary<string, Credit> Credits = new();

        [ProtoAfterDeserialization]
        void AfterLoad()
        {
            Book ??= new();
            Credits ??= new();
        }

        /// <summary>Writes down whatever is new in someone's journal. Returns how many findings were new or sharper.</summary>
        public int File(KnowledgeBook journal, string author, double day)
        {
            int added = 0;
            foreach (Fact fact in journal.Facts.Values)
            {
                // A note to oneself, not a finding
                if (fact.Property == "examined") continue;
                Fact before = Book.Get(fact.Subject, fact.Property)?.Clone();
                Fact after = Book.Learn(fact);
                if (after == null) continue;
                if (before != null && before.Low == after.Low && before.High == after.High) continue;
                Credits[fact.Key] = new Credit { Author = author, Day = day };
                added++;
            }

            foreach (ExperimentEntry entry in journal.Experiments.ToList())
            {
                bool full = Book.Experiments.Count >= KnowledgeBook.MaxExperiments;
                if (full && entry.Day <= Book.Experiments[0].Day || Book.Experiments.Any(entry.SameAs)) continue;
                Book.Record(entry);
            }
            Book.Experiments = Book.Experiments.OrderBy(entry => entry.Day).ToList();
            return added;
        }

        /// <summary>What someone picks up from reading the page about one thing.</summary>
        public IEnumerable<Fact> FactsAbout(string subject) =>
            Book.Facts.Values.Where(fact => fact.Subject == subject || (fact.Value == subject && fact.Subject.StartsWith("shape:", StringComparison.Ordinal)));

        /// <summary>What someone picks up from reading a topic: for each part they couldn't read before, the finding that opens it.</summary>
        public IEnumerable<Fact> FactsBehind(JournalPageDef page, KnowledgeBook reader) =>
            page.Sections.Where(section => section.IsUnlocked(Book) && !section.IsUnlocked(reader))
                .SelectMany(section => section.All.Append(section.When.FirstOrDefault(Book.Matches)))
                .Where(pattern => pattern != null && !reader.Matches(pattern))
                .Select(pattern => Book.Facts.Values.First(fact => fact.Key == pattern || WildcardUtil.Match(pattern, fact.Key)));
    }

    /// <summary>Server to client: open this library, or say why it can't be used.</summary>
    [ProtoContract]
    public class LibraryPacket
    {
        /// <summary>Lang key, with everything else left out.</summary>
        [ProtoMember(1)] public string Problem;
        [ProtoMember(2)] public BlockPos Desk;
        [ProtoMember(3)] public Library Library;
        /// <summary>Findings the reader just added.</summary>
        [ProtoMember(4)] public int Added;
        [ProtoMember(5)] public int Shelves;
    }

    /// <summary>Client to server: a page was read at this desk.</summary>
    [ProtoContract]
    public class StudyPacket
    {
        [ProtoMember(1)] public BlockPos Desk;
        /// <summary>The thing the page is about...</summary>
        [ProtoMember(2)] public string Subject;
        /// <summary>...or the code of the topic.</summary>
        [ProtoMember(3)] public string Page;
    }

    /// <summary>All libraries of the world. They are stored in the savegame by id, so breaking a desk loses nothing: the desk keeps the id.</summary>
    public class Libraries
    {
        const string SaveKey = "research-library:";
        const double ReadingRange = 8;

        readonly ICoreServerAPI sapi;
        readonly ResearchSystem system;
        readonly IServerNetworkChannel channel;
        readonly Dictionary<string, Library> loaded = new();

        public Libraries(ICoreServerAPI sapi, ResearchSystem system, IServerNetworkChannel channel)
        {
            this.sapi = sapi;
            this.system = system;
            this.channel = channel;
            channel.SetMessageHandler<StudyPacket>(OnStudy);
            sapi.Event.GameWorldSave += Save;
        }

        public Library Get(string id)
        {
            if (!loaded.TryGetValue(id, out Library library))
            {
                byte[] saved = sapi.WorldManager.SaveGame.GetData(SaveKey + id);
                loaded[id] = library = saved == null ? new Library() : SerializerUtil.Deserialize<Library>(saved);
            }
            return library;
        }

        public void Save()
        {
            foreach (var (id, library) in loaded)
            {
                if (!library.Book.Dirty) continue;
                sapi.WorldManager.SaveGame.StoreData(SaveKey + id, SerializerUtil.Serialize(library));
                library.Book.Dirty = false;
            }
        }

        /// <summary>Someone sits down at the desk: what they know is written down, and they get to read everything.</summary>
        public LibraryPacket Open(BlockEntityLibraryDesk desk, string uid, string name)
        {
            string problem = desk.Problem(out int shelves);
            if (problem != null) return new LibraryPacket { Problem = problem };
            Library library = Get(desk.LibraryId);
            int added = library.File(system.Server.BookOf(uid), name, sapi.World.Calendar?.TotalDays ?? 0);
            return new LibraryPacket { Desk = desk.Pos.Copy(), Library = library, Added = added, Shelves = shelves };
        }

        public void OpenFor(BlockEntityLibraryDesk desk, IServerPlayer player) => channel.SendPacket(Open(desk, player.PlayerUID, player.PlayerName), player);

        void OnStudy(IServerPlayer player, StudyPacket packet)
        {
            if (packet.Desk == null || player.Entity.Pos.SquareDistanceTo(packet.Desk.X + 0.5, packet.Desk.Y + 0.5, packet.Desk.Z + 0.5) > ReadingRange * ReadingRange) return;
            if (sapi.World.BlockAccessor.GetBlockEntity(packet.Desk) is not BlockEntityLibraryDesk desk || desk.Problem(out _) != null) return;
            if (!sapi.World.Claims.TryAccess(player, packet.Desk, EnumBlockAccessFlags.Use)) return;
            Study(desk, player.PlayerUID, packet.Subject, packet.Page);
        }

        /// <summary>Reading teaches.</summary>
        public void Study(BlockEntityLibraryDesk desk, string uid, string subject, string pageCode)
        {
            Library library = Get(desk.LibraryId);
            IEnumerable<Fact> facts = subject != null ? library.FactsAbout(subject)
                : system.Content.Pages.Find(page => page.Code == pageCode) is JournalPageDef page ? library.FactsBehind(page, system.Server.BookOf(uid)) : Array.Empty<Fact>();
            foreach (Fact fact in facts.ToList()) system.Server.Learn(uid, fact, true);
        }

        /// <summary>The owner and everyone in a group with them take in all of it by being there.</summary>
        public void Share(BlockEntityLibraryDesk desk, IEnumerable<string> uids)
        {
            var members = uids.Where(uid => IsMember(desk.OwnerUid, uid)).ToList();
            if (members.Count == 0 || desk.Problem(out _) != null) return;
            foreach (Fact fact in Get(desk.LibraryId).Book.Facts.Values.ToList())
            {
                foreach (string uid in members) system.Server.Learn(uid, fact, true);
            }
        }

        bool IsMember(string owner, string uid)
        {
            if (owner == null) return false;
            return owner == uid || GroupsOf(owner).Intersect(GroupsOf(uid)).Any();
        }

        /// <summary>Replaced by the self test, which has no players.</summary>
        internal System.Func<string, IEnumerable<int>> GroupsOverride;

        IEnumerable<int> GroupsOf(string uid) => GroupsOverride != null ? GroupsOverride(uid)
            : sapi.PlayerData.GetPlayerDataByUid(uid)?.PlayerGroupMemberships?.Where(group => group.Value.Level != EnumPlayerGroupMemberShip.None).Select(group => group.Key) ?? Array.Empty<int>();
    }

    /// <summary>The desk keeps its library when it is broken and carried off.</summary>
    public class BlockLibraryDesk : Block
    {
        public override bool DoPlaceBlock(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ItemStack byItemStack)
        {
            bool placed = base.DoPlaceBlock(world, byPlayer, blockSel, byItemStack);
            if (placed && world.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntityLibraryDesk desk)
            {
                desk.OwnerUid = byPlayer?.PlayerUID;
                desk.MarkDirty();
            }
            return placed;
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) return false;
            if (byPlayer is IServerPlayer player && world.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntityLibraryDesk desk) ResearchSystem.Of(world.Api).Server.Libraries.OpenFor(desk, player);
            return true;
        }

        public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1)
        {
            // Always exactly one: with any other number, a library would be lost or doubled
            ItemStack[] drops = base.GetDrops(world, pos, byPlayer, 1);
            if (world.Side == EnumAppSide.Server && drops?.Length > 0 && world.BlockAccessor.GetBlockEntity(pos) is BlockEntityLibraryDesk desk) desk.PackInto(drops[0]);
            return drops;
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, System.Text.StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            int findings = inSlot.Itemstack.Attributes.GetInt("libraryFindings");
            if (findings > 0) dsc.AppendLine(Lang.Get("research:library-packed", findings));
        }
    }

    public class BlockEntityLibraryDesk : BlockEntity
    {
        public string LibraryId { get; private set; }
        /// <summary>Whoever set the desk down.</summary>
        public string OwnerUid { get; set; }

        ResearchSystem System => ResearchSystem.Of(Api);

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side != EnumAppSide.Server) return;
            LibraryId ??= Guid.NewGuid().ToString("N");
            RegisterGameTickListener(_ => System.Server.Libraries.Share(this, System.Server.Observers.Near(Pos)), 10000, api.World.Rand.Next(10000));
        }

        public override void OnBlockPlaced(ItemStack byItemStack = null)
        {
            base.OnBlockPlaced(byItemStack);
            if (byItemStack?.Attributes.GetString("libraryId") is string id) LibraryId = id;
            MarkDirty();
        }

        public void PackInto(ItemStack stack)
        {
            stack.Attributes.SetString("libraryId", LibraryId);
            stack.Attributes.SetInt("libraryFindings", System.Server.Libraries.Get(LibraryId).Book.Facts.Count);
        }

        /// <summary>What keeps this desk from being a library, as a lang key, or null if nothing does.</summary>
        public string Problem(out int shelves)
        {
            shelves = 0;
            ResearchConfig config = System.Config;
            if (!config.LibraryNeedsRoom) return null;
            Room room = Api.ModLoader.GetModSystem<RoomRegistry>()?.GetRoomForPosition(Pos);
            if (room == null || room.ExitCount > 0) return "research:library-no-room";

            IBlockAccessor blocks = Api.World.BlockAccessor;
            var at = new BlockPos(Pos.dimension);
            for (int x = room.Location.X1; x <= room.Location.X2; x++)
            {
                for (int y = room.Location.Y1; y <= room.Location.Y2; y++)
                {
                    for (int z = room.Location.Z1; z <= room.Location.Z2; z++)
                    {
                        at.Set(x, y, z);
                        if (IsShelf(blocks.GetBlock(at)) && room.Contains(at)) shelves++;
                    }
                }
            }
            return shelves < config.LibraryShelves ? "research:library-no-shelves" : null;
        }

        static bool IsShelf(Block block) => block is BlockBookshelf or BlockScrollRack or BlockClutterBookshelf;

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            if (LibraryId != null) tree.SetString("libraryId", LibraryId);
            if (OwnerUid != null) tree.SetString("ownerUid", OwnerUid);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldAccessForResolve)
        {
            base.FromTreeAttributes(tree, worldAccessForResolve);
            LibraryId = tree.GetString("libraryId");
            OwnerUid = tree.GetString("ownerUid");
        }
    }
}
