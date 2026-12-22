using System;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace DebugExport
{
    /// <summary>Dumps the block or entity the player is looking at, with its live state.</summary>
    public class InspectExporter
    {
        private readonly ICoreServerAPI sapi;
        private readonly ExportFiles files;
        private readonly RegistryExporter registry;

        public InspectExporter(ICoreServerAPI sapi, ExportFiles files, RegistryExporter registry)
        {
            this.sapi = sapi;
            this.files = files;
            this.registry = registry;
        }

        public TextCommandResult Look(IServerPlayer player)
        {
            var dumper = new Dumper { MaxDepth = 4, MaxItems = 300 };
            JObject result;
            string label;

            Entity target = player.CurrentEntitySelection?.Entity;
            BlockSelection sel = player.CurrentBlockSelection;

            if (target != null)
            {
                result = DescribeEntity(target, dumper);
                label = "entity " + target.Code;
            }
            else if (sel?.Position != null)
            {
                result = DescribeBlock(sel.Position, dumper);
                result["face"] = sel.Face?.Code;
                result["hitPosition"] = dumper.Dump(sel.HitPosition);
                label = "block " + result["block"]?["code"];
            }
            else
            {
                return TextCommandResult.Error("Look at a block or an entity first");
            }

            result["exportedAt"] = DateTime.Now.ToString("s");
            result["player"] = new JObject
            {
                ["pos"] = dumper.Dump(player.Entity.Pos.XYZ),
                ["totalDays"] = sapi.World.Calendar.TotalDays,
            };

            string name = "inspect/look_" + ExportFiles.Stamp() + ".json";
            files.WriteJson(name, result);
            files.WriteJson("inspect/latest.json", result);
            return TextCommandResult.Success("Exported " + label + " to " + name);
        }

        /// <summary>Like Look, for a given position (for scripts, which cannot aim).</summary>
        public TextCommandResult InspectAt(BlockPos pos)
        {
            var dumper = new Dumper { MaxDepth = 4, MaxItems = 300 };
            JObject result = DescribeBlock(pos, dumper);
            result["exportedAt"] = DateTime.Now.ToString("s");
            string name = "inspect/block_" + pos.X + "_" + pos.Y + "_" + pos.Z + "_" + ExportFiles.Stamp() + ".json";
            files.WriteJson(name, result);
            files.WriteJson("inspect/latest.json", result);
            return TextCommandResult.Success("Exported block " + result["block"]?["code"] + " to " + name);
        }

        /// <summary>Entities near a position, nearest first, as CSV (for finding ids to record).</summary>
        public string ListEntities(Vintagestory.API.MathTools.Vec3d center, int radius)
        {
            var list = sapi.World.GetEntitiesAround(center, radius, radius, e => e != null)
                .OrderBy(e => e.Pos.XYZ.DistanceTo(center)).ToList();
            string name = "inspect/entities_" + ExportFiles.Stamp() + ".csv";
            using (var w = files.OpenText(name))
            {
                w.WriteLine("entityId,code,distance,x,y,z,alive");
                foreach (var e in list)
                {
                    w.WriteLine(string.Join(",", new object[] { e.EntityId, e.Code, e.Pos.XYZ.DistanceTo(center), e.Pos.X, e.Pos.Y, e.Pos.Z, e.Alive }.Select(ExportFiles.Csv)));
                }
            }
            string top = string.Join("; ", list.Take(8).Select(e => e.Code?.Path + " #" + e.EntityId + " at " + Math.Round(e.Pos.XYZ.DistanceTo(center), 1)));
            return list.Count + " entities within " + radius + " (" + top + "), written to " + name;
        }

        public JObject DescribeBlock(BlockPos pos, Dumper dumper)
        {
            IBlockAccessor ba = sapi.World.BlockAccessor;
            Block solid = ba.GetBlock(pos, BlockLayersAccess.Solid);
            Block fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);

            var obj = new JObject
            {
                ["pos"] = $"{pos.X},{pos.Y},{pos.Z}",
                ["block"] = solid == null ? null : registry.Describe(solid),
                ["fluid"] = fluid == null || fluid.BlockId == 0 ? null : registry.Describe(fluid),
                ["light"] = new JObject
                {
                    ["block"] = ba.GetLightLevel(pos, EnumLightLevelType.OnlyBlockLight),
                    ["sun"] = ba.GetLightLevel(pos, EnumLightLevelType.OnlySunLight),
                    ["max"] = ba.GetLightLevel(pos, EnumLightLevelType.MaxLight),
                },
                ["climateNow"] = dumper.Dump(ba.GetClimateAt(pos, EnumGetClimateMode.NowValues, sapi.World.Calendar.TotalDays)),
                ["climateWorldgen"] = dumper.Dump(ba.GetClimateAt(pos, EnumGetClimateMode.WorldGenValues, 0)),
            };

            try { obj["decors"] = dumper.Dump(ba.GetSubDecors(pos)?.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value?.Code?.ToString())); } catch { }

            BlockEntity be = ba.GetBlockEntity(pos);
            if (be != null)
            {
                var beObj = new JObject { ["class"] = be.GetType().FullName };
                try
                {
                    var tree = new TreeAttribute();
                    be.ToTreeAttributes(tree);
                    beObj["savedState"] = Dumper.AttributeToJson(tree);
                }
                catch (Exception e) { beObj["savedState"] = "<error: " + e.Message + ">"; }

                beObj["fields"] = dumper.Dump(be);
                var behaviors = new JArray();
                foreach (BlockEntityBehavior beh in be.Behaviors ?? new System.Collections.Generic.List<BlockEntityBehavior>())
                {
                    var bObj = new JObject { ["class"] = beh.GetType().FullName, ["fields"] = dumper.Dump(beh) };
                    // Mechanical power parts: dump the whole network they belong to.
                    var netProp = beh.GetType().GetProperty("Network");
                    if (netProp != null)
                    {
                        try { bObj["network"] = new Dumper { MaxDepth = 2, MaxItems = 100 }.Dump(netProp.GetValue(beh)); } catch { }
                    }
                    behaviors.Add(bObj);
                }
                beObj["behaviors"] = behaviors;
                obj["blockEntity"] = beObj;
            }

            return obj;
        }

        public JObject DescribeEntity(Entity entity, Dumper dumper)
        {
            var obj = new JObject
            {
                ["entityId"] = entity.EntityId,
                ["code"] = entity.Code?.ToString(),
                ["class"] = entity.GetType().FullName,
                ["pos"] = dumper.Dump(entity.Pos?.XYZ),
                ["motion"] = dumper.Dump(entity.Pos?.Motion),
                ["alive"] = entity.Alive,
                ["onGround"] = entity.OnGround,
                ["feetInLiquid"] = entity.FeetInLiquid,
                ["swimming"] = entity.Swimming,
                ["watchedAttributes"] = Dumper.AttributeToJson(entity.WatchedAttributes),
                ["attributes"] = Dumper.AttributeToJson(entity.Attributes),
            };
            var behaviors = new JArray();
            foreach (EntityBehavior beh in entity.SidedProperties?.Behaviors ?? new System.Collections.Generic.List<EntityBehavior>())
            {
                behaviors.Add(new JObject { ["name"] = beh.PropertyName(), ["class"] = beh.GetType().FullName, ["fields"] = dumper.Dump(beh) });
            }
            obj["behaviors"] = behaviors;
            return obj;
        }
    }
}
