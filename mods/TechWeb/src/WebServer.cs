using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace TechWeb
{
    /// <summary>Keeps every player's progress and turns facts into open nodes.</summary>
    public class WebServer
    {
        const string SaveKey = "techweb:";
        const string StatCode = "techweb";
        public const string LearnEvent = "research:learn", OpenedEvent = "techweb:unlocked";

        readonly ICoreServerAPI sapi;
        readonly TechWebSystem system;
        readonly Dictionary<string, Progress> players = new();
        /// <summary>Facts already looked at since the server started, so that repeats cost nothing.</summary>
        readonly Dictionary<string, HashSet<string>> seen = new();

        public FactSources Sources { get; }

        /// <summary>With Research and Discovery its journal decides; without it, simpler signs are enough.</summary>
        public bool HasResearch { get; internal set; }

        public WebServer(ICoreServerAPI sapi, TechWebSystem system)
        {
            this.sapi = sapi;
            this.system = system;
            HasResearch = sapi.ModLoader.IsModEnabled("research");
            Sources = new FactSources(sapi, this);

            sapi.Event.RegisterEventBusListener(OnLearnEvent, 0.4, LearnEvent);
            sapi.Event.PlayerNowPlaying += OnPlaying;
            sapi.Event.GameWorldSave += Save;
        }

        public Progress Of(string uid)
        {
            if (!players.TryGetValue(uid, out Progress progress))
            {
                byte[] saved = sapi.WorldManager.SaveGame.GetData(SaveKey + uid);
                players[uid] = progress = saved == null ? new Progress() : SerializerUtil.Deserialize<Progress>(saved);
            }
            return progress;
        }

        /// <summary>The player found something out. A fact is "subject|property", as in Research and Discovery.</summary>
        public void Learn(string uid, string fact)
        {
            if (!seen.TryGetValue(uid, out HashSet<string> known)) seen[uid] = known = new HashSet<string>();
            if (!known.Add(fact)) return;

            Progress progress = Of(uid);
            int steps = progress.Steps.Count;
            List<NodeDef> opened = progress.Learn(system.Web, fact, !HasResearch);
            if (opened.Count > 0 || progress.Steps.Count != steps) Changed(uid, opened);
        }

        /// <summary>Opens a node whatever it still needs.</summary>
        public void ForceOpen(string uid, string node)
        {
            Progress progress = Of(uid);
            if (!progress.Open.Add(node)) return;
            progress.Dirty = true;
            var opened = new List<NodeDef> { system.Web.Nodes[node] };
            opened.AddRange(progress.OpenReady(system.Web));
            Changed(uid, opened);
        }

        public void Reset(string uid)
        {
            players[uid] = new Progress { Dirty = true };
            seen.Remove(uid);
            Changed(uid, new List<NodeDef>());
        }

        void Changed(string uid, List<NodeDef> opened)
        {
            if (sapi.World.PlayerByUid(uid)?.Entity is EntityPlayer entity) Apply(entity, Of(uid));
            foreach (NodeDef node in opened)
            {
                var data = new TreeAttribute();
                data.SetString("playerUid", uid);
                data.SetString("node", node.Code);
                data.SetString("branch", node.Branch);
                sapi.Event.PushEvent(OpenedEvent, data);
            }
        }

        public void Apply(EntityPlayer entity, Progress progress)
        {
            progress.WriteTo(entity);

            // Every stat any node uses, so that a bonus also goes away with its node
            foreach (string stat in system.Web.Nodes.Values.SelectMany(node => node.Stats.Keys).Distinct())
            {
                float bonus = !system.Config.StatBonuses ? 0
                    : progress.Open.Sum(code => system.Web.Nodes.TryGetValue(code, out NodeDef node) && node.Stats.TryGetValue(stat, out float value) ? value : 0);
                if (bonus == 0) entity.Stats.Remove(stat, StatCode);
                else entity.Stats.Set(stat, StatCode, bonus);
            }
        }

        void OnPlaying(IServerPlayer player)
        {
            // The web can have grown since the last visit, through an update or a new mod
            seen.Remove(player.PlayerUID);
            Progress progress = Of(player.PlayerUID);
            List<NodeDef> opened = progress.OpenReady(system.Web);
            Apply(player.Entity, progress);
            if (opened.Count > 0) Changed(player.PlayerUID, opened);
            Sources.Watch(player);
        }

        void OnLearnEvent(string eventName, ref EnumHandling handling, IAttribute data)
        {
            if (data is not ITreeAttribute tree) return;
            string uid = tree.GetString("playerUid"), subject = tree.GetString("subject"), property = tree.GetString("property");
            if (uid != null && subject != null && property != null) Learn(uid, subject + "|" + property);
        }

        public void Save()
        {
            foreach (var (uid, progress) in players)
            {
                if (!progress.Dirty) continue;
                sapi.WorldManager.SaveGame.StoreData(SaveKey + uid, SerializerUtil.Serialize(progress));
                progress.Dirty = false;
            }
        }

        /// <summary>Forgets the copy in memory, so that the next read comes from the savegame.</summary>
        internal void Unload(string uid) => players.Remove(uid);
    }
}
