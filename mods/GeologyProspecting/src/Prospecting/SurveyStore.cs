using System;
using System.Collections.Generic;
using System.Linq;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace GeologyProspecting.Prospecting
{
    /// <summary>One sample a player has taken.</summary>
    [ProtoContract]
    public class Survey
    {
        [ProtoMember(1)] public long Id;
        [ProtoMember(2)] public string AuthorUid;
        [ProtoMember(3)] public string AuthorName;
        /// <summary>The second pair of eyes: who assayed the sample, if that was someone else.</summary>
        [ProtoMember(4)] public string HelperUid;
        /// <summary>Player groups the author was in at the time.</summary>
        [ProtoMember(5)] public int[] Groups = Array.Empty<int>();
        [ProtoMember(6)] public PropickReading Reading;

        public Vec3d Position => Reading.Position;
    }

    [ProtoContract]
    public class SurveyData
    {
        [ProtoMember(1)] public long NextId = 1;
        [ProtoMember(2)] public List<Survey> Surveys = new List<Survey>();
        /// <summary>By player: the surveys already put on their map. A reading they delete there doesn't come back.</summary>
        [ProtoMember(3)] public Dictionary<string, SeenSurveys> Seen = new Dictionary<string, SeenSurveys>();
    }

    [ProtoContract]
    public class SeenSurveys
    {
        [ProtoMember(1)] public HashSet<long> Ids = new HashSet<long>();
    }

    /// <summary>All samples of the world, and who may see them. Readings go on the game's own prospecting map layer.</summary>
    public class SurveyStore
    {
        const string SaveKey = "geologyprospecting-surveys";
        const int MaxSurveys = 20000;

        readonly ICoreServerAPI sapi;
        readonly GeologyConfig config;
        SurveyData data = new SurveyData();

        public SurveyStore(ICoreServerAPI sapi, GeologyConfig config)
        {
            this.sapi = sapi;
            this.config = config;
            sapi.Event.SaveGameLoaded += () => data = sapi.WorldManager.SaveGame.GetData<SurveyData>(SaveKey) ?? new SurveyData();
            sapi.Event.GameWorldSave += () => sapi.WorldManager.SaveGame.StoreData(SaveKey, data);
            sapi.Event.PlayerNowPlaying += p => CatchUp(p);
            // Someone who has just joined a group gets its earlier readings too.
            sapi.Event.RegisterGameTickListener(_ => { foreach (var p in sapi.World.AllOnlinePlayers) if (p is IServerPlayer sp && sp.ConnectionState == EnumClientState.Playing) CatchUp(sp); }, 60000);
        }

        public IReadOnlyList<Survey> All => data.Surveys;

        static int[] GroupsOf(IPlayer player)
            => player.Groups?.Where(g => g.Level != EnumPlayerGroupMemberShip.None).Select(g => g.GroupUid).ToArray() ?? Array.Empty<int>();

        public bool CanSee(IPlayer player, Survey s) => CanSee(player.PlayerUID, GroupsOf(player), s);

        bool CanSee(string uid, int[] groups, Survey s)
            => s.AuthorUid == uid || s.HelperUid == uid || config.ShareWithGroups && s.Groups != null && s.Groups.Any(g => groups.Contains(g));

        public Survey Add(IPlayer author, IPlayer helper, PropickReading reading) => Add(author.PlayerUID, author.PlayerName, GroupsOf(author), helper, reading);

        public Survey Add(string authorUid, string authorName, int[] groups, IPlayer helper, PropickReading reading)
        {
            var s = new Survey { Id = data.NextId++, AuthorUid = authorUid, AuthorName = authorName, HelperUid = helper?.PlayerUID == authorUid ? null : helper?.PlayerUID, Groups = groups, Reading = reading };
            data.Surveys.Add(s);
            if (data.Surveys.Count > MaxSurveys) data.Surveys.RemoveRange(0, MaxSurveys / 10);
            return s;
        }

        /// <summary>Puts a survey on a player's map. False if they already had it.</summary>
        public bool Give(IServerPlayer player, Survey s)
        {
            if (!data.Seen.TryGetValue(player.PlayerUID, out var seen)) data.Seen[player.PlayerUID] = seen = new SeenSurveys();
            if (!seen.Ids.Add(s.Id)) return false;
            sapi.ModLoader.GetModSystem<ModSystemOreMap>()?.DidProbe(s.Reading, player);
            return true;
        }

        int CatchUp(IServerPlayer player)
        {
            int n = 0;
            var groups = GroupsOf(player);
            foreach (var s in data.Surveys) if (CanSee(player.PlayerUID, groups, s) && Give(player, s)) n++;
            return n;
        }

        /// <summary>Online players other than the author who share this survey.</summary>
        public IEnumerable<IServerPlayer> Audience(Survey s)
            => sapi.World.AllOnlinePlayers.OfType<IServerPlayer>().Where(p => p.PlayerUID != s.AuthorUid && p.ConnectionState == EnumClientState.Playing && CanSee(p, s));

        public Survey Nearest(IPlayer player, Vec3d at, double maxDistance)
            => data.Surveys.Where(s => CanSee(player, s) && Flat(s.Position, at) <= maxDistance).OrderBy(s => Flat(s.Position, at)).ThenByDescending(s => s.Id).FirstOrDefault();

        public List<Survey> Within(IPlayer player, Vec3d at, double distance) => data.Surveys.Where(s => Flat(s.Position, at) <= distance && CanSee(player, s)).ToList();

        public Survey ById(long id) => data.Surveys.FirstOrDefault(s => s.Id == id);

        public static double Flat(Vec3d a, Vec3d b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Z - b.Z) * (a.Z - b.Z));
    }
}
