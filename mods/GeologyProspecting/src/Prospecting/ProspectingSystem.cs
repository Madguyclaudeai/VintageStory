using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GeologyProspecting.Tools;
using GeologyProspecting.Worldgen;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace GeologyProspecting.Prospecting
{
    /// <summary>Everything the prospecting tools do, on the server.</summary>
    public class ProspectingSystem : ModSystem
    {
        ICoreServerAPI sapi;
        GeologyConfig config;
        OreScanner scanner;
        readonly HashSet<BlockEntitySoundingRod> rods = new HashSet<BlockEntitySoundingRod>();

        public GeologyConfig Config => config;
        public OreScanner Scanner => scanner ??= new OreScanner(sapi);
        public SurveyStore Store { get; private set; }

        public override double ExecuteOrder() => 1.1;   // after the game's ore map system

        public override void Start(ICoreAPI api)
        {
            string id = Mod.Info.ModID;
            api.RegisterItemClass(id + ".ProspectingPick", typeof(ItemSurveyPick));
            api.RegisterItemClass(id + ".Touchstone", typeof(ItemTouchstone));
            api.RegisterItemClass(id + ".CoreDrill", typeof(ItemCoreDrill));
            api.RegisterItemClass(id + ".RockSample", typeof(ItemRockSample));
            api.RegisterItemClass(id + ".SurveyReport", typeof(ItemSurveyReport));
            api.RegisterBlockClass(id + ".SurveyStake", typeof(BlockSurveyStake));
            api.RegisterBlockClass(id + ".SoundingRod", typeof(BlockSoundingRod));
            api.RegisterBlockClass(id + ".AssayTable", typeof(BlockAssayTable));
            api.RegisterBlockEntityClass(id + ".SurveyStake", typeof(BlockEntitySurveyStake));
            api.RegisterBlockEntityClass(id + ".SoundingRod", typeof(BlockEntitySoundingRod));
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            config = api.ModLoader.GetModSystem<GeologyModSystem>().Config;
            Store = new SurveyStore(api, config);
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, AddPageCodes);
            api.Event.RegisterEventBusListener(OnUpstreamOres, 0.5, "riverpanning:upstreamores");
        }

        /// <summary>Ores without an ore map (quartz, olivine) have no handbook link in the game's readings; give them one.</summary>
        void AddPageCodes()
        {
            var ws = ObjectCacheUtil.TryGet<ProPickWorkSpace>(sapi, "propickworkspace");
            if (ws?.pageCodes == null) return;
            foreach (string code in Scanner.Index.Codes) if (!ws.pageCodes.ContainsKey(code)) ws.pageCodes[code] = "item-ore-" + code;
        }

        Dictionary<string, string> PageCodes => ObjectCacheUtil.TryGet<ProPickWorkSpace>(sapi, "propickworkspace")?.pageCodes ?? new Dictionary<string, string>();

        static string L(IServerPlayer p, string key, params object[] args) => Lang.GetL(p.LanguageCode, "geologyprospecting:" + key, args);

        public static void Tell(IServerPlayer player, string text) => player.SendMessage(GlobalConstants.InfoLogChatGroup, text, EnumChatType.Notification);

        // ---- Samples with the pick ----

        public PropickReading ToReading(Vec3d at, IEnumerable<OreSignal> signals)
        {
            var reading = new PropickReading { Position = at.Clone(), Guid = Guid.NewGuid().ToString() };
            foreach (var s in signals)
                reading.OreReadings[s.Code] = new OreReading { DepositCode = s.Code, TotalFactor = s.Strength, PartsPerThousand = s.PartsPerThousand };
            return reading;
        }

        /// <summary>A sample read on the spot: real ore in range, on the map of the player and their groups, with hints from earlier samples.</summary>
        public void TakeSurvey(IServerPlayer player, BlockPos pos)
        {
            var at = pos.ToVec3d().Add(0.5, 0.5, 0.5);
            var signals = Scanner.Read(at, config.SurveyRange);
            Publish(player, Store.Add(player, null, ToReading(at, signals)), signals, Faint);
        }

        /// <summary>Below this the game calls a reading minuscule.</summary>
        public const double Faint = 0.025;

        /// <param name="threshold">Signals weaker than this get no hints.</param>
        void Publish(IServerPlayer player, Survey survey, List<OreSignal> signals, double threshold)
        {
            Store.Give(player, survey);
            Tell(player, survey.Reading.ToHumanReadable(player.LanguageCode, PageCodes).TrimEnd() + HintText(player, survey, signals, threshold));
            foreach (var other in Store.Audience(survey))
            {
                Store.Give(other, survey);
                string names = string.Join(", ", signals.Where(s => s.Strength > Faint).Take(3).Select(s => Hints.OreName(other.LanguageCode, s.Code)));
                Tell(other, names == "" ? L(other, signals.Count > 0 ? "shared-faint" : "shared-nothing", survey.AuthorName) : L(other, "shared", survey.AuthorName, names));
            }
        }

        string HintText(IServerPlayer player, Survey survey, List<OreSignal> signals, double threshold)
        {
            var strong = signals.Where(s => s.Strength > threshold).Take(4).ToList();
            if (strong.Count == 0) return "";
            var near = Store.Within(player, survey.Position, config.CombineRange);
            var sb = new StringBuilder();
            foreach (var s in strong)
            {
                string hint = Hints.Describe(player.LanguageCode, survey.Position, s, Hints.Knowledge(s.Code, survey, near));
                if (hint != null) sb.Append('\n').Append(hint);
            }
            if (sb.Length == 0) sb.Append('\n').Append(L(player, "hint-more", (int)Hints.Apart));
            return sb.ToString();
        }

        public void CloseUp(IServerPlayer player, BlockPos pos)
        {
            var at = pos.ToVec3d().Add(0.5, 0.5, 0.5);
            var signals = Scanner.Read(at, config.CloseUpRange, true, true);
            if (signals.Count == 0) Tell(player, L(player, "close-nothing", config.CloseUpRange));
            else Tell(player, string.Join("\n", signals.Select(s => Hints.CloseUp(player.LanguageCode, at, s))));
        }

        // ---- Sealed samples and the assay table ----

        public ItemStack MakeSample(IServerPlayer player, BlockPos pos)
        {
            var item = sapi.World.GetItem(new AssetLocation(Mod.Info.ModID, "rocksample"));
            if (item == null) return null;
            var stack = new ItemStack(item);
            var at = pos.ToVec3d().Add(0.5, 0.5, 0.5);
            var t = stack.Attributes;
            t.SetDouble("x", at.X); t.SetDouble("y", at.Y); t.SetDouble("z", at.Z);
            t.SetString("authorUid", player.PlayerUID);
            t.SetString("authorName", player.PlayerName);
            t["groups"] = new IntArrayAttribute(player.Groups?.Where(g => g.Level != EnumPlayerGroupMemberShip.None).Select(g => g.GroupUid).ToArray() ?? Array.Empty<int>());
            var ores = t.GetOrAddTreeAttribute("ores");
            foreach (var s in Scanner.Read(at, config.SurveyRange))
            {
                var o = ores.GetOrAddTreeAttribute(s.Code);
                o.SetDouble("strength", s.Strength);
                o.SetDouble("ppt", s.PartsPerThousand);
                o.SetInt("blocks", s.Blocks);
                o["grades"] = new IntArrayAttribute(s.Grades);
                o.SetDouble("tx", s.Target.X); o.SetDouble("ty", s.Target.Y); o.SetDouble("tz", s.Target.Z);
            }
            return stack;
        }

        /// <summary>A full reading of a sealed sample: amounts, grades and depth. If someone else took it, it counts as the work of two people.</summary>
        public bool Assay(IServerPlayer player, ItemStack stack)
        {
            var t = stack.Attributes;
            if (!t.HasAttribute("authorUid")) { Tell(player, L(player, "sample-blank")); return false; }
            var at = new Vec3d(t.GetDouble("x"), t.GetDouble("y"), t.GetDouble("z"));
            var signals = new List<OreSignal>();
            if (t.GetTreeAttribute("ores") is TreeAttribute ores)
                foreach (var kv in ores)
                    if (kv.Value is ITreeAttribute o)
                        signals.Add(new OreSignal
                        {
                            Code = kv.Key, Strength = o.GetDouble("strength"), PartsPerThousand = o.GetDouble("ppt"), Blocks = o.GetInt("blocks"),
                            Grades = (o["grades"] as IntArrayAttribute)?.value ?? new int[4], Target = new Vec3d(o.GetDouble("tx"), o.GetDouble("ty"), o.GetDouble("tz"))
                        });
            signals = signals.OrderByDescending(s => s.Strength).ToList();

            string authorUid = t.GetString("authorUid"), authorName = t.GetString("authorName");
            var survey = Store.Add(authorUid, authorName, (t["groups"] as IntArrayAttribute)?.value ?? Array.Empty<int>(), player, ToReading(at, signals));
            var lines = new List<string> { L(player, "assay-title", authorName) };
            foreach (var s in signals.Take(6))
            {
                string grades = s.Grades.Sum() > 0 && s.Grades[0] != s.Grades.Sum() ? " (" + Hints.Grades(player.LanguageCode, s.Grades) + ")" : "";
                lines.Add(L(player, "assay-line", Hints.OreName(player.LanguageCode, s.Code), Hints.Roughly(s.Blocks), grades, Hints.DepthBand(player.LanguageCode, at.Y - s.Target.Y)));
            }
            if (signals.Count == 0) lines.Add(L(player, "assay-nothing"));
            Tell(player, string.Join("\n", lines));
            Publish(player, survey, signals, 0);
            return true;
        }

        // ---- Reports ----

        public ItemStack WriteReport(IServerPlayer player, BlockPos at)
        {
            var surveys = Store.Within(player, at.ToVec3d(), 512).OrderByDescending(s => s.Id).Take(100).ToList();
            if (surveys.Count == 0) { Tell(player, L(player, "report-empty")); return null; }
            var item = sapi.World.GetItem(new AssetLocation(Mod.Info.ModID, "surveyreport"));
            if (item == null) return null;
            var stack = new ItemStack(item);
            stack.Attributes.SetBytes("surveys", SerializerUtil.Serialize(surveys.Select(s => s.Id).ToArray()));
            stack.Attributes.SetInt("count", surveys.Count);
            stack.Attributes.SetString("author", player.PlayerName);
            stack.Attributes.SetString("ores", string.Join(",", surveys.SelectMany(s => s.Reading.OreReadings.Where(o => o.Value.TotalFactor > 0.1).Select(o => o.Key)).GroupBy(c => c).OrderByDescending(g => g.Count()).Take(5).Select(g => g.Key)));
            Tell(player, L(player, "report-written", surveys.Count));
            return stack;
        }

        public void ReadReport(IServerPlayer player, ItemStack stack)
        {
            byte[] bytes = stack.Attributes.GetBytes("surveys");
            if (bytes == null) return;
            int added = 0;
            foreach (long id in SerializerUtil.Deserialize<long[]>(bytes))
            {
                var s = Store.ById(id);
                if (s != null && Store.Give(player, s)) added++;
            }
            Tell(player, L(player, added > 0 ? "report-read" : "report-known", added));
        }

        // ---- Touchstone on surface signs ----

        /// <summary>What a stained rock, an indicator plant or a loose ore stone points to.</summary>
        public void Streak(IServerPlayer player, BlockPos pos, Block block)
        {
            HashSet<string> wanted;
            if (block.Code.Domain == Mod.Info.ModID) wanted = sapi.ModLoader.GetModSystem<OreWorldgen>()?.OresWithSign(block.Code) ?? new HashSet<string>();
            else wanted = new HashSet<string> { OreIndex.CodeFor(block.Variant["ore"]) };
            var at = pos.ToVec3d().Add(0.5, 0, 0.5);
            var found = Scanner.Read(at, 28).Where(s => wanted.Contains(s.Code)).Take(2).ToList();
            if (found.Count == 0) Tell(player, L(player, "streak-nothing"));
            foreach (var s in found) Tell(player, L(player, "streak-line", Hints.OreName(player.LanguageCode, s.Code), Hints.DepthBand(player.LanguageCode, at.Y - s.Target.Y)));
        }

        // ---- Core drill ----

        /// <summary>The rock and ore straight below, in steps of five blocks.</summary>
        public string DrillLog(string lang, BlockPos top, int depth)
        {
            var ba = sapi.World.BlockAccessor;
            var pos = top.Copy();
            var layers = new List<(string name, int to)>();
            var ores = new SortedDictionary<int, HashSet<string>>();
            for (int d = 0; d < depth && top.Y - d > 0; d++)
            {
                var b = ba.GetBlock(pos.Set(top.X, top.Y - d, top.Z), BlockLayersAccess.Solid);
                string name = b.Id == 0 ? Lang.GetL(lang, "geologyprospecting:core-hollow")
                    : b.Variant.TryGetValue("rock", out string rock) ? Lang.GetL(lang, "rock-" + rock)
                    : b.BlockMaterial == EnumBlockMaterial.Soil ? Lang.GetL(lang, "geologyprospecting:core-soil") : null;
                if (name != null)
                {
                    if (layers.Count > 0 && layers[layers.Count - 1].name == name) layers[layers.Count - 1] = (name, d + 1);
                    else layers.Add((name, d + 1));
                }
                for (int dx = -2; dx <= 2; dx++)
                    for (int dz = -2; dz <= 2; dz++)
                    {
                        int ore = Scanner.Index.OreOf[ba.GetBlock(pos.Set(top.X + dx, top.Y - d, top.Z + dz), BlockLayersAccess.Solid).Id];
                        if (ore == 0) continue;
                        if (!ores.TryGetValue(d / 5, out var set)) ores[d / 5] = set = new HashSet<string>();
                        set.Add(Scanner.Index.Codes[ore - 1]);
                    }
            }
            var sb = new StringBuilder(Lang.GetL(lang, "geologyprospecting:core-title", Math.Min(depth, top.Y)));
            sb.Append('\n').Append(string.Join("; ", layers.Select(l => Lang.GetL(lang, "geologyprospecting:core-layer", l.name, Math.Max(5, (int)Math.Round(l.to / 5.0) * 5)))));
            if (ores.Count == 0) sb.Append('\n').Append(Lang.GetL(lang, "geologyprospecting:core-noore"));
            foreach (string code in ores.Values.SelectMany(s => s).Distinct())
            {
                var bands = ores.Where(o => o.Value.Contains(code)).Select(o => o.Key).ToList();
                sb.Append('\n').Append(Lang.GetL(lang, "geologyprospecting:core-ore", Hints.OreName(lang, code), string.Join(", ", Runs(bands).Select(r => r.from * 5 + "-" + (r.to + 1) * 5))));
            }
            return sb.ToString();
        }

        static IEnumerable<(int from, int to)> Runs(List<int> sorted)
        {
            int start = sorted[0], last = start;
            foreach (int i in sorted.Skip(1))
            {
                if (i != last + 1) { yield return (start, last); start = i; }
                last = i;
            }
            yield return (start, last);
        }

        public void Drill(IServerPlayer player, BlockPos pos, int depth)
        {
            Tell(player, DrillLog(player.LanguageCode, pos, depth));
            if (!config.ShareWithGroups) return;
            var groups = player.Groups?.Where(g => g.Level != EnumPlayerGroupMemberShip.None).Select(g => g.GroupUid).ToHashSet() ?? new HashSet<int>();
            foreach (var other in sapi.World.AllOnlinePlayers.OfType<IServerPlayer>())
            {
                if (other.PlayerUID == player.PlayerUID || other.Entity == null || other.Groups?.Any(g => g.Level != EnumPlayerGroupMemberShip.None && groups.Contains(g.GroupUid)) != true) continue;
                if (other.Entity.Pos.DistanceTo(player.Entity.Pos.XYZ) > 200) continue;
                Tell(other, L(other, "core-shared", player.PlayerName) + "\n" + DrillLog(other.LanguageCode, pos, depth));
            }
        }

        // ---- Sounding rods ----

        public void AddRod(BlockEntitySoundingRod rod) => rods.Add(rod);
        public void RemoveRod(BlockEntitySoundingRod rod) => rods.Remove(rod);

        /// <summary>Strike one rod; the shock travels through the ground to every other rod in range.</summary>
        public void Strike(IServerPlayer player, BlockEntitySoundingRod struck)
        {
            var a = struck.Pos.ToVec3d().Add(0.5, 0, 0.5);
            var others = rods.Where(r => r != struck && r.Pos.dimension == struck.Pos.dimension)
                .Select(r => (rod: r, d: SurveyStore.Flat(a, r.Pos.ToVec3d().Add(0.5, 0, 0.5)))).Where(r => r.d >= 12 && r.d <= config.SoundingRange).OrderBy(r => r.d).Take(4).ToList();
            if (others.Count == 0) { Tell(player, L(player, "sounding-alone", 12, config.SoundingRange)); return; }
            foreach (var (rod, _) in others)
            {
                var b = rod.Pos.ToVec3d().Add(0.5, 0, 0.5);
                var line = Scanner.ReadLine(a, b, 8);
                var listener = sapi.World.PlayerByUid(rod.ListenerUid ?? "") as IServerPlayer;
                bool listening = listener != null && listener.PlayerUID != player.PlayerUID && rod.IsListening;
                Tell(player, SoundingText(player.LanguageCode, line, a.Y, Hints.Direction(a, b), listening));
                if (listening) Tell(listener, SoundingText(listener.LanguageCode, Flip(line), b.Y, Hints.Direction(b, a), true));
            }
        }

        static Dictionary<string, (double[] thirds, double y)> Flip(Dictionary<string, (double[] thirds, double y)> line)
            => line.ToDictionary(kv => kv.Key, kv => (new[] { kv.Value.thirds[2], kv.Value.thirds[1], kv.Value.thirds[0] }, kv.Value.y));

        public string SoundingText(string lang, Dictionary<string, (double[] thirds, double y)> line, double y, string direction, bool listening)
        {
            string M(string key, params object[] args) => Lang.GetL(lang, "geologyprospecting:" + key, args);
            string title = M("sounding-title", M("dir-" + direction));
            if (!listening)
            {
                var sum = new double[3];
                foreach (var l in line.Values) for (int i = 0; i < 3; i++) sum[i] += l.thirds[i];
                return title + "\n" + (sum.Sum() < 12 ? M("sounding-nothing") : M("sounding-something", M("third-" + Array.IndexOf(sum, sum.Max())))) + "\n" + M("sounding-hint");
            }
            var parts = line.Where(l => l.Value.thirds.Sum() >= 12).OrderByDescending(l => l.Value.thirds.Sum()).Take(4)
                .Select(l => M("sounding-ore", Hints.OreName(lang, l.Key), M("third-" + Array.IndexOf(l.Value.thirds, l.Value.thirds.Max())), Hints.DepthBand(lang, y - l.Value.y))).ToList();
            return title + "\n" + (parts.Count == 0 ? M("sounding-nothing") : string.Join("\n", parts));
        }

        // ---- For other mods ----

        /// <summary>
        /// River panning asks which ores lie upstream: ints x, z and radius in, a sub-tree "ores" out with the nugget's
        /// ore code and 0 to 1 for how much. Comes from the plan, so the land needn't exist yet.
        /// </summary>
        void OnUpstreamOres(string eventName, ref EnumHandling handling, IAttribute data)
        {
            var planner = sapi.ModLoader.GetModSystem<OreWorldgen>()?.Planner;
            if (planner == null || !(data is ITreeAttribute tree)) return;
            var ores = new TreeAttribute();
            foreach (var kv in planner.Around(tree.GetInt("x"), tree.GetInt("z"), GameMath.Clamp(tree.GetInt("radius"), 16, 512)))
            {
                string nugget = kv.Key == "gold" ? "nativegold" : kv.Key == "silver" ? "nativesilver" : kv.Key;
                if (sapi.World.GetItem(new AssetLocation("nugget-" + nugget)) != null) ores.SetFloat(nugget, kv.Value);
            }
            tree["ores"] = ores;
            handling = EnumHandling.Handled;
        }
    }
}
