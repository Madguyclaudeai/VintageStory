using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace DebugExport
{
    /// <summary>
    /// Writes every loaded block, item, entity type and recipe as the game holds them after all JSON
    /// patches and all mods have loaded. Big JSON values that many variants share (attributes,
    /// behavior properties) are written once to shared.jsonl and referenced by "#hash".
    /// </summary>
    public class RegistryExporter
    {
        private readonly ICoreServerAPI sapi;
        private readonly ExportFiles files;
        private readonly Dictionary<string, JToken> shared = new Dictionary<string, JToken>();
        private readonly Dumper dumper = new Dumper { MaxDepth = 4, MaxItems = 200 };

        public RegistryExporter(ICoreServerAPI sapi, ExportFiles files)
        {
            this.sapi = sapi;
            this.files = files;
        }

        public string Run(bool includeRecipes)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var counts = new JObject();

            counts["blocks"] = ExportCollectibles("registries/blocks", sapi.World.Blocks.Where(b => b != null && b.Code != null));
            counts["items"] = ExportCollectibles("registries/items", sapi.World.Items.Where(i => i != null && i.Code != null));
            counts["entities"] = ExportEntities();
            if (includeRecipes) counts["recipes"] = ExportRecipes();

            using (var w = files.OpenJsonLines("registries/shared.jsonl"))
            {
                foreach (var kv in shared) w.Write(new JObject { ["ref"] = "#" + kv.Key, ["json"] = kv.Value });
            }
            counts["sharedJson"] = shared.Count;

            var summary = new JObject
            {
                ["exportedAt"] = DateTime.Now.ToString("s"),
                ["gameVersion"] = Vintagestory.API.Config.GameVersion.LongGameVersion,
                ["world"] = sapi.World.SavegameIdentifier,
                ["counts"] = counts,
                ["seconds"] = Math.Round(sw.Elapsed.TotalSeconds, 2),
                ["note"] = "Values starting with # point to an entry in shared.jsonl."
            };
            files.WriteJson("registries/summary.json", summary);
            return $"{counts["blocks"]} blocks, {counts["items"]} items, {counts["entities"]} entity types" +
                   (includeRecipes ? ", recipes" : "") + $" in {sw.Elapsed.TotalSeconds:0.0}s";
        }

        // ---- blocks and items ----

        private int ExportCollectibles(string baseName, IEnumerable<CollectibleObject> objects)
        {
            int n = 0;
            using var jsonl = files.OpenJsonLines(baseName + ".jsonl");
            using var csv = files.OpenText(baseName + ".csv");
            csv.WriteLine("id,code,class,entityClass,material,behaviors,blockEntityBehaviors,collectibleBehaviors,hasAttributes");

            foreach (CollectibleObject obj in objects)
            {
                JObject rec;
                try { rec = Describe(obj); }
                catch (Exception e) { rec = new JObject { ["id"] = obj.Id, ["code"] = obj.Code?.ToString(), ["error"] = e.Message }; }
                jsonl.Write(rec);

                Block block = obj as Block;
                csv.WriteLine(string.Join(",", new object[]
                {
                    obj.Id, obj.Code, obj.Class, block?.EntityClass, block != null ? block.BlockMaterial.ToString() : obj.MatterState.ToString(),
                    block?.BlockBehaviors == null ? "" : string.Join(" ", block.BlockBehaviors.Select(b => BehaviorName(b))),
                    block?.BlockEntityBehaviors == null ? "" : string.Join(" ", block.BlockEntityBehaviors.Select(b => b.Name)),
                    obj.CollectibleBehaviors == null ? "" : string.Join(" ", obj.CollectibleBehaviors.Where(b => !(b is BlockBehavior)).Select(b => BehaviorName(b))),
                    obj.Attributes?.Exists == true
                }.Select(ExportFiles.Csv)));
                n++;
            }
            return n;
        }

        public JObject Describe(CollectibleObject obj)
        {
            var rec = new JObject
            {
                ["id"] = obj.Id,
                ["code"] = obj.Code.ToString(),
                ["class"] = obj.Class,
                ["variant"] = dumper.Dump(obj.Variant),
                ["matterState"] = obj.MatterState.ToString(),
                ["maxStackSize"] = obj.MaxStackSize,
                ["durability"] = obj.Durability,
                ["attributes"] = Shared(obj.Attributes?.Token),
                ["collectibleBehaviors"] = Behaviors(obj.CollectibleBehaviors?.Where(b => !(b is BlockBehavior))),
                ["creativeTabs"] = obj.CreativeInventoryTabs == null ? null : new JArray(obj.CreativeInventoryTabs),
                ["storageFlags"] = obj.StorageFlags.ToString(),
                ["materialDensity"] = obj.MaterialDensity,
                ["tool"] = obj.Tool?.ToString(),
                ["toolTier"] = obj.ToolTier,
                ["attackPower"] = obj.AttackPower,
                ["attackRange"] = obj.AttackRange,
                ["miningSpeed"] = dumper.Dump(obj.MiningSpeed),
                ["lightHsv"] = new JArray((int)obj.LightHsv[0], (int)obj.LightHsv[1], (int)obj.LightHsv[2]),
                ["combustible"] = dumper.Dump(obj.CombustibleProps),
                ["nutrition"] = dumper.Dump(obj.NutritionProps),
                ["transitions"] = dumper.Dump(obj.TransitionableProps),
                ["grinding"] = dumper.Dump(obj.GrindingProps),
                ["crushing"] = dumper.Dump(obj.CrushingProps),
            };

            if (obj is Block block)
            {
                rec["entityClass"] = block.EntityClass;
                rec["material"] = block.BlockMaterial.ToString();
                rec["drawType"] = block.DrawType.ToString();
                rec["renderPass"] = block.RenderPass.ToString();
                rec["lightAbsorption"] = block.LightAbsorption;
                rec["resistance"] = block.Resistance;
                rec["requiredMiningTier"] = block.RequiredMiningTier;
                rec["replaceable"] = block.Replaceable;
                rec["fertility"] = block.Fertility;
                rec["climbable"] = block.Climbable;
                rec["rainPermeable"] = block.RainPermeable;
                rec["walkSpeedMultiplier"] = block.WalkSpeedMultiplier;
                rec["dragMultiplier"] = block.DragMultiplier;
                rec["forFluidsLayer"] = block.ForFluidsLayer;
                rec["liquidCode"] = block.LiquidCode;
                rec["liquidLevel"] = block.LiquidLevel;
                rec["pushVector"] = dumper.Dump(block.PushVector);
                rec["sideSolid"] = Sides(i => block.SideSolid[i]);
                rec["sideOpaque"] = Sides(i => block.SideOpaque[i]);
                rec["collisionBoxes"] = dumper.Dump(block.CollisionBoxes);
                rec["selectionBoxes"] = dumper.Dump(block.SelectionBoxes);
                rec["blockBehaviors"] = Behaviors(block.BlockBehaviors);
                rec["blockEntityBehaviors"] = new JArray((block.BlockEntityBehaviors ?? Array.Empty<BlockEntityBehaviorType>())
                    .Select(b => new JObject { ["name"] = b.Name, ["properties"] = Shared(b.properties?.Token) }));
                rec["drops"] = dumper.Dump(block.Drops?.Select(d => new { code = d.Code?.ToString(), type = d.Type.ToString(), quantity = d.Quantity?.ToString(), d.LastDrop, d.Tool }).ToArray());
                rec["crop"] = dumper.Dump(block.CropProps);
                rec["sounds"] = dumper.Dump(block.Sounds);
                rec["allowSpawnCreatureGroups"] = block.AllowSpawnCreatureGroups == null ? null : new JArray(block.AllowSpawnCreatureGroups);
                rec["shape"] = block.Shape?.Base?.ToString();
            }

            return rec;
        }

        private static JArray Sides(System.Func<int, bool> get)
        {
            var arr = new JArray();
            for (int i = 0; i < 6; i++) arr.Add(get(i));
            return arr;
        }

        private JArray Behaviors(IEnumerable<CollectibleBehavior> behaviors)
        {
            var arr = new JArray();
            if (behaviors == null) return arr;
            foreach (var b in behaviors)
            {
                JToken props = null;
                if (!string.IsNullOrEmpty(b.propertiesAtString))
                {
                    try { props = JToken.Parse(b.propertiesAtString); } catch { props = b.propertiesAtString; }
                }
                arr.Add(new JObject { ["name"] = BehaviorName(b), ["class"] = b.GetType().FullName, ["properties"] = Shared(props) });
            }
            return arr;
        }

        private string BehaviorName(CollectibleBehavior b)
        {
            string name = sapi.ClassRegistry.GetBlockBehaviorClassName(b.GetType());
            if (name == null) name = sapi.ClassRegistry.GetCollectibleBehaviorClassName(b.GetType());
            return name ?? b.GetType().Name;
        }

        /// <summary>Small values inline; larger ones go to shared.jsonl once and are referenced as "#hash".</summary>
        private JToken Shared(JToken token)
        {
            if (token == null || token.Type == JTokenType.Null) return null;
            string text = token.ToString(Formatting.None);
            if (text.Length <= 120) return token.DeepClone();
            string hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text)), 0, 6).ToLowerInvariant();
            if (!shared.ContainsKey(hash)) shared[hash] = token.DeepClone();
            return "#" + hash;
        }

        // ---- entities ----

        private int ExportEntities()
        {
            int n = 0;
            using var jsonl = files.OpenJsonLines("registries/entities.jsonl");
            foreach (EntityProperties type in sapi.World.EntityTypes)
            {
                if (type?.Code == null) continue;
                JObject rec;
                try
                {
                    rec = new JObject
                    {
                        ["id"] = type.Id,
                        ["code"] = type.Code.ToString(),
                        ["class"] = type.Class,
                        ["variant"] = dumper.Dump(type.Variant),
                        ["habitat"] = type.Habitat.ToString(),
                        ["collisionBoxSize"] = dumper.Dump(type.CollisionBoxSize),
                        ["selectionBoxSize"] = dumper.Dump(type.SelectionBoxSize),
                        ["eyeHeight"] = type.EyeHeight,
                        ["weight"] = type.Weight,
                        ["canClimb"] = type.CanClimb,
                        ["fallDamage"] = type.FallDamage,
                        ["knockbackResistance"] = type.KnockbackResistance,
                        ["attributes"] = Shared(type.Attributes?.Token),
                        ["serverBehaviors"] = new JArray((type.Server?.BehaviorsAsJsonObj ?? Array.Empty<Vintagestory.API.Datastructures.JsonObject>()).Select(b => Shared(b.Token))),
                        ["clientBehaviors"] = new JArray((type.Client?.BehaviorsAsJsonObj ?? Array.Empty<Vintagestory.API.Datastructures.JsonObject>()).Select(b => Shared(b.Token))),
                        ["spawnConditions"] = dumper.Dump(type.Server?.SpawnConditions),
                        ["drops"] = dumper.Dump(type.Drops?.Select(d => new { code = d.Code?.ToString(), type = d.Type.ToString(), quantity = d.Quantity?.ToString() }).ToArray()),
                        ["sounds"] = dumper.Dump(type.Sounds),
                        ["shape"] = type.Client?.Shape?.Base?.ToString(),
                    };
                }
                catch (Exception e)
                {
                    rec = new JObject { ["code"] = type.Code.ToString(), ["error"] = e.Message };
                }
                jsonl.Write(rec);
                n++;
            }
            return n;
        }

        // ---- recipes ----

        private JObject ExportRecipes()
        {
            var counts = new JObject();
            var recipeDumper = new Dumper { MaxDepth = 4, MaxItems = 100 };

            void Write(string name, IEnumerable list)
            {
                if (list == null) return;
                int n = 0;
                using var w = files.OpenJsonLines("registries/recipes/" + name + ".jsonl");
                foreach (object r in list)
                {
                    JToken t;
                    try { t = recipeDumper.Dump(r); } catch (Exception e) { t = new JObject { ["error"] = e.Message }; }
                    w.Write(t);
                    n++;
                }
                counts[name] = n;
            }

            Write("grid", sapi.World.GridRecipes);

            var reg = sapi.ModLoader.GetModSystem<RecipeRegistrySystem>();
            if (reg != null)
            {
                Write("cooking", reg.CookingRecipes);
                Write("barrel", reg.BarrelRecipes);
                Write("alloys", reg.MetalAlloys);
                Write("smithing", reg.SmithingRecipes);
                Write("knapping", reg.KnappingRecipes);
                Write("clayforming", reg.ClayFormingRecipes);
            }
            return counts;
        }
    }
}
