using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;
using FuncB = System.Func<string, bool>;

namespace TechWeb
{
    /// <summary>One node of the web, from assets/*/config/techweb/nodes/.</summary>
    public class NodeDef
    {
        /// <summary>Unique across all mods.</summary>
        public string Code;
        public string Branch;
        public int Tier = 1;
        /// <summary>The page it is on. Magic and temporal nodes and the hybrids have theirs already; a mundane node without one goes to its first parent's.</summary>
        public string Topic;
        /// <summary>For a node that begins one: copper, bronze, iron or steel. All that rests on it belongs to that age or a later one.</summary>
        public string Age;
        /// <summary>Item or block code of the picture.</summary>
        public string Icon;
        /// <summary>Lang keys. Default to "domain:techweb-code" and "domain:techweb-code-text".</summary>
        public string Title;
        public string Text;
        /// <summary>All of these have to be open first.</summary>
        public string[] Parents = Array.Empty<string>();
        /// <summary>Understanding needed per branch: the summed points of its open nodes.</summary>
        public Dictionary<string, int> Needs = new();
        /// <summary>Understanding this node adds to its branch.</summary>
        public int Points = 1;
        public StepDef[] Steps = Array.Empty<StepDef>();
        /// <summary>Things worth making with this knowledge, shown beside the node; * allowed. It never stops anyone from making them.</summary>
        public string[] Recipes = Array.Empty<string>();
        /// <summary>Entity stats added while the node is open.</summary>
        public Dictionary<string, float> Stats = new();
        /// <summary>The node only exists while all of these mods are enabled.</summary>
        public string[] Mods = Array.Empty<string>();
    }

    /// <summary>Something the player has to find out.</summary>
    public class StepDef
    {
        /// <summary>Lang key.</summary>
        public string Text;
        /// <summary>Any one of these fact patterns ("subject|property", * allowed) does it.</summary>
        public string[] Any = Array.Empty<string>();
        /// <summary>Also accepted when Research and Discovery isn't installed.</summary>
        public string[] Fallback = Array.Empty<string>();

        public bool IsMetBy(string fact, bool withFallback) =>
            Any.Any(pattern => Fits(pattern, fact)) || withFallback && Fallback.Any(pattern => Fits(pattern, fact));

        static bool Fits(string pattern, string fact) => pattern == fact || pattern.Contains('*') && WildcardUtil.Match(pattern, fact);
    }

    public static class Branches
    {
        public const string Mundane = "mundane", Magic = "magic", Temporal = "temporal";
        public const string Artifice = "artifice", Clockwork = "clockwork", Chronomancy = "chronomancy", Convergence = "convergence";
        public static readonly string[] All = { Mundane, Magic, Temporal, Artifice, Clockwork, Chronomancy, Convergence };
    }

    /// <summary>The whole web, checked so that every node in it can be opened.</summary>
    public class WebContent
    {
        public const string Folder = "config/techweb/nodes/";

        public static readonly string[] Ages = { "stone", "copper", "bronze", "iron", "steel" };

        public Dictionary<string, NodeDef> Nodes { get; } = new();
        readonly Dictionary<string, int> ages = new(), depths = new();

        public static WebContent Load(ICoreAPI api) =>
            new(LoadDefs(api), api.ModLoader.IsModEnabled, message => api.Logger.Warning("[techweb] " + message));

        /// <summary>Every node in every mod's files, not yet checked.</summary>
        public static List<NodeDef> LoadDefs(ICoreAPI api)
        {
            var defs = new List<NodeDef>();
            foreach (var (file, nodes) in api.Assets.GetMany<NodeDef[]>(api.Logger, Folder))
            {
                foreach (NodeDef node in nodes)
                {
                    node.Title ??= file.Domain + ":techweb-" + node.Code;
                    node.Text ??= file.Domain + ":techweb-" + node.Code + "-text";
                    defs.Add(node);
                }
            }
            return defs;
        }

        public WebContent(IEnumerable<NodeDef> defs, FuncB isModEnabled, Action<string> warn)
        {
            foreach (NodeDef node in defs.OrderBy(node => node.Tier).ThenBy(node => node.Code, StringComparer.Ordinal))
            {
                if (!node.Mods.All(isModEnabled)) continue;
                if (node.Code == null || !Branches.All.Contains(node.Branch))
                {
                    warn($"Node '{node.Code}' has no code or an unknown branch '{node.Branch}', skipped.");
                    continue;
                }
                if (!Nodes.TryAdd(node.Code, node)) warn($"Node '{node.Code}' is defined twice, the second one is skipped.");
            }

            DropParentsThatAreMissing(warn);
            DropWhatCannotOpen(warn);
            foreach (NodeDef node in Nodes.Values)
            {
                if (node.Topic != null && !Topics.All.Contains(node.Topic)) warn($"Node '{node.Code}' has an unknown topic '{node.Topic}', which is ignored.");
                if (node.Age != null && !Ages.Contains(node.Age)) warn($"Node '{node.Code}' has an unknown age '{node.Age}', which is ignored.");
            }
        }

        public string TopicOf(NodeDef node)
        {
            if (node.Topic != null && Topics.All.Contains(node.Topic)) return node.Topic;
            if (node.Branch is Branches.Magic or Branches.Temporal) return node.Branch;
            if (node.Branch != Branches.Mundane) return Topics.Meeting;
            return node.Parents.Select(parent => Nodes[parent]).FirstOrDefault(parent => parent.Branch == Branches.Mundane) is NodeDef from ? TopicOf(from) : "tools";
        }

        /// <summary>Index in Ages: the latest one that it or anything it rests on begins.</summary>
        public int AgeOf(NodeDef node)
        {
            if (!ages.TryGetValue(node.Code, out int age)) ages[node.Code] = age = Math.Max(Math.Max(0, Array.IndexOf(Ages, node.Age)), node.Parents.Select(parent => AgeOf(Nodes[parent])).DefaultIfEmpty(0).Max());
            return age;
        }

        /// <summary>Length of the longest way to it.</summary>
        public int DepthOf(string code)
        {
            if (!depths.TryGetValue(code, out int depth)) depths[code] = depth = 1 + Nodes[code].Parents.Select(DepthOf).DefaultIfEmpty(0).Max();
            return depth;
        }

        /// <summary>A parent from a mod that isn't installed must not block its children.</summary>
        void DropParentsThatAreMissing(Action<string> warn)
        {
            foreach (NodeDef node in Nodes.Values)
            {
                foreach (string parent in node.Parents.Where(parent => !Nodes.ContainsKey(parent)))
                {
                    warn($"Node '{node.Code}' has an unknown parent '{parent}', which is ignored.");
                }
                node.Parents = node.Parents.Where(Nodes.ContainsKey).ToArray();
            }
        }

        /// <summary>
        /// Opens the web as far as it goes with every step done. Nodes needing more understanding than the installed mods
        /// can give are lowered to what is there; nodes that still can't open are removed.
        /// </summary>
        void DropWhatCannotOpen(Action<string> warn)
        {
            while (true)
            {
                var open = new HashSet<string>();
                while (OpenNext(open)) { }
                var stuck = Nodes.Values.Where(node => !open.Contains(node.Code)).ToList();
                if (stuck.Count == 0) return;

                bool lowered = false;
                foreach (NodeDef node in stuck.Where(node => node.Parents.All(open.Contains)))
                {
                    foreach (var (branch, need) in node.Needs.ToList())
                    {
                        int available = Understanding(open, branch);
                        if (available >= need || available == 0) continue;
                        warn($"Node '{node.Code}' needs {need} {branch} understanding, but only {available} can be reached. Lowered.");
                        node.Needs[branch] = available;
                        lowered = true;
                    }
                }
                if (lowered) continue;

                foreach (NodeDef node in stuck)
                {
                    warn($"Node '{node.Code}' can never open, skipped.");
                    Nodes.Remove(node.Code);
                }
                return;
            }
        }

        bool OpenNext(HashSet<string> open)
        {
            NodeDef next = Nodes.Values.FirstOrDefault(node => !open.Contains(node.Code) && IsReachable(node, open));
            return next != null && open.Add(next.Code);
        }

        /// <summary>Whether parents and understanding allow the node; its own steps are not looked at.</summary>
        public bool IsReachable(NodeDef node, ICollection<string> open) =>
            node.Parents.All(open.Contains) && node.Needs.All(need => Understanding(open, need.Key) >= need.Value);

        public int Understanding(IEnumerable<string> open, string branch) =>
            open.Sum(code => Nodes.TryGetValue(code, out NodeDef node) && node.Branch == branch ? node.Points : 0);
    }
}
