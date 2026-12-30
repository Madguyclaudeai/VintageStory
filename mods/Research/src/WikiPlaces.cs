using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Research
{
    /// <summary>What the depth of a deposit is measured from.</summary>
    public enum WikiDepth { None, Surface, SeaLevel, WorldHeight, BlocksDown }

    /// <summary>Where the world generator puts a thing. The files it works from never reach the client.</summary>
    [ProtoContract]
    public class WikiPlace
    {
        public const string Ore = "ore", Plant = "plant", Tree = "tree";

        [ProtoMember(1)] public string Kind;
        /// <summary>The name of the file it comes from, such as "metalore".</summary>
        [ProtoMember(2)] public string Group;
        /// <summary>The game's code of a deposit.</summary>
        [ProtoMember(3)] public string Code;
        /// <summary>A block that is put there.</summary>
        [ProtoMember(4)] public string Block;
        /// <summary>The handbook page the game itself connects with a deposit, or null.</summary>
        [ProtoMember(5)] public string Page;
        [ProtoMember(6)] public List<string> Rocks = new();
        /// <summary>The rocks in which it can have the highest grade, or empty if that makes no difference.</summary>
        [ProtoMember(7)] public List<string> BestRocks = new();
        /// <summary>The code of the deposit it is a part of, or null.</summary>
        [ProtoMember(8)] public string Inside;
        [ProtoMember(9)] public WikiDepth Depth;
        /// <summary>From 0 at the bottom to 1 at the top, or blocks below the surface.</summary>
        [ProtoMember(10)] public float From;
        [ProtoMember(11)] public float To;
        /// <summary>Usual width in blocks.</summary>
        [ProtoMember(12)] public float Width;
        [ProtoMember(13)] public bool OnPick;

        [ProtoMember(14)] public float MinTemp = Coldest;
        [ProtoMember(15)] public float MaxTemp = Warmest;
        [ProtoMember(16)] public float MinRain;
        [ProtoMember(17)] public float MaxRain = 1;
        [ProtoMember(18)] public float MinForest;
        [ProtoMember(19)] public float MaxForest = 1;
        /// <summary>In or by water, on trees and the like; null on open ground.</summary>
        [ProtoMember(20)] public string Where;

        /// <summary>Beyond these a limit means nothing.</summary>
        public const float Coldest = -30, Warmest = 40;

        // ---- Server ----

        public static List<WikiPlace> Collect(ICoreServerAPI sapi)
        {
            var found = new List<WikiPlace>();
            void Read(string folder, Action<string, JsonObject> read)
            {
                foreach (var (file, content) in sapi.Assets.GetMany<JToken>(sapi.Logger, folder))
                {
                    foreach (JToken entry in content is JArray list ? list : new JArray(content))
                    {
                        try { read(file.Path.Split('/')[^2] is var parent && file.Path.StartsWith(folder + parent + "/") ? parent : file.Path.Split('/')[^1].Split('.')[0], new JsonObject(entry)); }
                        catch (Exception e) { sapi.Logger.Warning("[research] Can't tell where things of {0} are found: {1}", file, e.Message); }
                    }
                }
            }
            Read("worldgen/deposits/", (group, entry) => ReadDeposit(sapi, group, entry, null, found));
            Read("worldgen/blockpatches/", (group, entry) => ReadPatch(sapi, group, entry, found));
            foreach (var (file, content) in sapi.Assets.GetMany<JToken>(sapi.Logger, "worldgen/treengenproperties"))
            {
                var trees = new JsonObject(content);
                foreach (JsonObject tree in (trees["treegens"].AsArray() ?? Array.Empty<JsonObject>()).Concat(trees["shrubgens"].AsArray() ?? Array.Empty<JsonObject>())) ReadTree(sapi, tree, found);
            }
            return found;
        }

        static string FindBlock(ICoreServerAPI sapi, string pattern) => sapi.World.SearchBlocks(new AssetLocation(pattern)).FirstOrDefault()?.Code.ToString();

        static void ReadDeposit(ICoreServerAPI sapi, string group, JsonObject entry, WikiPlace parent, List<WikiPlace> found)
        {
            JsonObject its = entry["attributes"], places = its["placeblock"], rocks = its["inblock"], climate = entry["climate"];
            string code = places["code"].AsString();
            if (code == null) return;

            // "ore-*-limonite-{rock}": any block of that kind will do
            var place = new WikiPlace
            {
                Kind = Ore, Group = group, Code = entry["code"].AsString(), Page = entry["handbookPageCode"].AsString(), Inside = parent?.Code, OnPick = entry["withOreMap"].AsBool(),
                Block = FindBlock(sapi, System.Text.RegularExpressions.Regex.Replace(code, @"\{[^}]*\}", "*")), Width = its["radius"].AsObject<NatFloat>()?.avg * 2 ?? 0
            };
            if (place.Block == null) return;
            if (climate.Exists)
            {
                place.MinTemp = climate["minTemp"].AsFloat(Coldest);
                place.MaxTemp = climate["maxTemp"].AsFloat(Warmest);
                place.MinRain = climate["minRain"].AsFloat();
                place.MaxRain = climate["maxRain"].AsFloat(1);
            }
            bool inRock = rocks["code"].AsString()?.StartsWith("rock-") == true;
            if (inRock) place.Rocks.AddRange(rocks["allowedVariants"].AsArray<string>() ?? new[] { rocks["code"].AsString().Substring("rock-".Length) }.Where(rock => rock != "*"));

            string[] grades = { "poor", "medium", "rich", "bountiful" };
            if (inRock && places["allowedVariantsByInBlock"].Token is JObject byRock)
            {
                // The game's files also grade rocks that the ore never lies in
                var best = byRock.Properties().Where(rock => place.Rocks.Count == 0 || place.Rocks.Contains(rock.Name.Split('-')[^1])).ToDictionary(rock => rock.Name.Split('-')[^1], rock => rock.Value.Max(grade => Array.IndexOf(grades, (string)grade)));
                if (best.Count > 0 && best.Values.Distinct().Count() > 1) place.BestRocks.AddRange(best.Where(rock => rock.Value == best.Values.Max()).Select(rock => rock.Key));
            }

            string generator = entry["generator"].AsString() ?? "";
            NatFloat height = its["yPosRel"].AsObject<NatFloat>(), down = its["depth"].AsObject<NatFloat>();
            place.Depth = generator switch
            {
                "disc-followsurface" => WikiDepth.Surface,
                "disc-followsealevel" => WikiDepth.SeaLevel,
                "disc-anywhere" => WikiDepth.WorldHeight,
                "disc-followsurfacebelow" or "disc-alluvialdeposit" => WikiDepth.BlocksDown,
                _ => WikiDepth.None
            };
            NatFloat range = place.Depth == WikiDepth.BlocksDown ? down : height;
            if (range == null) place.Depth = WikiDepth.None;
            else (place.From, place.To) = (range.avg - range.var, range.avg + range.var);

            if (parent != null)
            {
                if (place.Rocks.Count == 0) place.Rocks.AddRange(parent.Rocks);
                (place.Depth, place.From, place.To, place.Width) = (parent.Depth, parent.From, parent.To, parent.Width);
                (place.MinTemp, place.MaxTemp, place.MinRain, place.MaxRain) = (parent.MinTemp, parent.MaxTemp, parent.MinRain, parent.MaxRain);
            }
            found.Add(place);
            foreach (JsonObject child in entry["childDeposits"].AsArray() ?? Array.Empty<JsonObject>()) ReadDeposit(sapi, group, child, place, found);
        }

        static void ReadPatch(ICoreServerAPI sapi, string group, JsonObject entry, List<WikiPlace> found)
        {
            string where = entry["placement"].AsString("OnSurface");
            foreach (string code in entry["blockCodes"].AsArray<string>() ?? Array.Empty<string>())
            {
                string block = FindBlock(sapi, code.Replace("{rocktype}", "*"));
                if (block == null) continue;
                found.Add(new WikiPlace
                {
                    Kind = Plant, Group = group, Block = block, Where = where is "OnSurface" or "ReplaceSurface" or "Anywhere" or "OnSurfacePlusUnderTrees" ? null : where.ToLowerInvariant(),
                    MinTemp = entry["minTemp"].AsFloat(Coldest), MaxTemp = entry["maxTemp"].AsFloat(Warmest), MinRain = entry["minRain"].AsFloat(), MaxRain = entry["maxRain"].AsFloat(1),
                    MinForest = entry["minForest"].AsFloat(), MaxForest = entry["maxForest"].AsFloat(1)
                });
            }
        }

        static void ReadTree(ICoreServerAPI sapi, JsonObject entry, List<WikiPlace> found)
        {
            string code = entry["generator"].AsString();
            if (code == null) return;
            var generator = new AssetLocation(code);
            // Some, such as bamboo, are blocks that grow by themselves
            JToken shape = sapi.Assets.TryGet(new AssetLocation(generator.Domain, "worldgen/treegen/" + generator.Path + ".json"))?.ToObject<JToken>();
            string log = shape == null ? null : new JsonObject(shape)["treeBlocks"]["logBlockCode"].AsString();
            string block = FindBlock(sapi, log ?? code + "*");
            if (block == null) return;
            found.Add(new WikiPlace
            {
                Kind = Tree, Code = code, Block = block, Where = entry["habitat"].AsString("Land") == "Land" ? null : "underwater",
                MinTemp = entry["minTemp"].AsFloat(-40), MaxTemp = entry["maxTemp"].AsFloat(Warmest), MinRain = entry["minRain"].AsFloat() / 255, MaxRain = entry["maxRain"].AsFloat(255) / 255,
                MinForest = entry["minForest"].AsFloat() / 255, MaxForest = entry["maxForest"].AsFloat(255) / 255
            });
        }
    }
}
