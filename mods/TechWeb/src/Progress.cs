using System.Collections.Generic;
using System.Linq;
using ProtoBuf;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;

namespace TechWeb
{
    /// <summary>How far one player has come. Kept in the savegame by player UID.</summary>
    [ProtoContract]
    public class Progress
    {
        [ProtoMember(1)] public HashSet<string> Open = new();
        /// <summary>Finished steps, as StepKey.</summary>
        [ProtoMember(2)] public HashSet<string> Steps = new();

        public bool Dirty;

        public static string StepKey(string node, int step) => node + "#" + step;
        public bool IsDone(NodeDef node, int step) => Steps.Contains(StepKey(node.Code, step));

        /// <summary>
        /// Applies one fact and opens whatever it makes possible. Steps count even while their node is out of reach,
        /// so nothing ever has to be done twice.
        /// </summary>
        public List<NodeDef> Learn(WebContent web, string fact, bool withFallback)
        {
            foreach (NodeDef node in web.Nodes.Values)
            {
                if (Open.Contains(node.Code)) continue;
                for (int i = 0; i < node.Steps.Length; i++)
                {
                    if (!IsDone(node, i) && node.Steps[i].IsMetBy(fact, withFallback)) Dirty |= Steps.Add(StepKey(node.Code, i));
                }
            }
            return OpenReady(web);
        }

        public List<NodeDef> OpenReady(WebContent web)
        {
            var opened = new List<NodeDef>();
            NodeDef next;
            while ((next = web.Nodes.Values.FirstOrDefault(node => IsReady(web, node))) != null)
            {
                Open.Add(next.Code);
                opened.Add(next);
                Dirty = true;
            }
            return opened;
        }

        bool IsReady(WebContent web, NodeDef node)
        {
            if (Open.Contains(node.Code)) return false;
            for (int i = 0; i < node.Steps.Length; i++)
            {
                if (!IsDone(node, i)) return false;
            }
            return web.IsReachable(node, Open);
        }

        // ---- Copy on the player entity, which the game syncs to the client and which other mods can read ----

        public const string Attribute = "techweb";
        const string OpenKey = "unlocked", StepsKey = "steps";

        public void WriteTo(Entity entity)
        {
            var tree = new TreeAttribute { [OpenKey] = Flags(Open), [StepsKey] = Flags(Steps) };
            entity.WatchedAttributes[Attribute] = tree;
            entity.WatchedAttributes.MarkPathDirty(Attribute);
        }

        public static Progress ReadFrom(Entity entity)
        {
            var progress = new Progress();
            ITreeAttribute tree = entity?.WatchedAttributes.GetTreeAttribute(Attribute);
            if (tree?.GetTreeAttribute(OpenKey) is TreeAttribute open) progress.Open.UnionWith(open.Keys);
            if (tree?.GetTreeAttribute(StepsKey) is TreeAttribute steps) progress.Steps.UnionWith(steps.Keys);
            return progress;
        }

        public static bool IsOpen(Entity entity, string node) =>
            entity.WatchedAttributes.GetTreeAttribute(Attribute)?.GetTreeAttribute(OpenKey)?.GetBool(node) == true;

        static TreeAttribute Flags(IEnumerable<string> keys)
        {
            var tree = new TreeAttribute();
            foreach (string key in keys) tree.SetBool(key, true);
            return tree;
        }
    }
}
