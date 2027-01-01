using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace DebugExport
{
    /// <summary>
    /// Samples a block (its block entity, behaviors and mechanical network) or an entity (position,
    /// motion, speed, the fluid it is in) at a fixed interval for a set time, then writes a CSV of
    /// every sample and a summary with min/max/mean of every number.
    /// </summary>
    public class Recorder
    {
        public const int MaxRows = 100000;

        private readonly ICoreServerAPI sapi;
        private readonly ExportFiles files;
        private readonly Dictionary<string, Recording> active = new Dictionary<string, Recording>();
        private int counter;

        public Recorder(ICoreServerAPI sapi, ExportFiles files)
        {
            this.sapi = sapi;
            this.files = files;
        }

        public int ActiveCount => active.Count;
        public IEnumerable<string> ActiveNames => active.Keys.ToList();

        private class Recording
        {
            public string Name;
            public string Target;
            public System.Func<double, Dictionary<string, object>> Sample;
            public long ListenerId;
            public long StartMs;
            public long EndMs;
            public readonly List<Dictionary<string, object>> Rows = new List<Dictionary<string, object>>();
            public readonly List<string> Columns = new List<string>();
            public readonly HashSet<string> ColumnSet = new HashSet<string>();
            public string Error;
        }

        // ---- starting ----

        public string StartBlock(BlockPos pos, double seconds, int intervalMs)
        {
            pos = pos.Copy();
            Block block = sapi.World.BlockAccessor.GetBlock(pos);
            string name = $"block_{block?.Code?.Path ?? "unknown"}_{pos.X}_{pos.Y}_{pos.Z}";
            return Start(name, $"block {block?.Code} at {pos.X},{pos.Y},{pos.Z}", t => SampleBlock(pos), seconds, intervalMs);
        }

        public string StartEntity(Entity entity, double seconds, int intervalMs)
        {
            long id = entity.EntityId;
            Vec3d last = null;
            double lastT = 0;
            string name = $"entity_{entity.Code?.Path ?? "unknown"}_{id}";
            return Start(name, $"entity {entity.Code} #{id}", t =>
            {
                Entity e = sapi.World.GetEntityById(id);
                if (e == null) return new Dictionary<string, object> { ["gone"] = true };
                var row = SampleEntity(e);
                Vec3d now = e.Pos.XYZ;
                if (last != null && t > lastT)
                {
                    double dt = (t - lastT) / 1000.0;
                    double dx = now.X - last.X, dy = now.Y - last.Y, dz = now.Z - last.Z;
                    row["speedHorizontal"] = Math.Sqrt(dx * dx + dz * dz) / dt;
                    row["speed3d"] = Math.Sqrt(dx * dx + dy * dy + dz * dz) / dt;
                    row["velX"] = dx / dt;
                    row["velY"] = dy / dt;
                    row["velZ"] = dz / dt;
                }
                last = now;
                lastT = t;
                return row;
            }, seconds, intervalMs);
        }

        private string Start(string baseName, string target, System.Func<double, Dictionary<string, object>> sample, double seconds, int intervalMs)
        {
            intervalMs = GameMath.Clamp(intervalMs, 10, 60000);
            seconds = GameMath.Clamp(seconds, 0.1, 3600);
            string name = baseName + "_" + (++counter);
            long now = sapi.World.ElapsedMilliseconds;
            var rec = new Recording { Name = name, Target = target, Sample = sample, StartMs = now, EndMs = now + (long)(seconds * 1000) };
            active[name] = rec;
            TakeSample(rec);
            rec.ListenerId = sapi.Event.RegisterGameTickListener(_ => Tick(rec), intervalMs);
            return $"recording {name}: {target}, {seconds:0.##}s every {intervalMs}ms";
        }

        private void Tick(Recording rec)
        {
            if (!active.ContainsKey(rec.Name)) return;
            TakeSample(rec);
            if (sapi.World.ElapsedMilliseconds >= rec.EndMs || rec.Rows.Count >= MaxRows || rec.Error != null) Finish(rec);
        }

        private void TakeSample(Recording rec)
        {
            double t = sapi.World.ElapsedMilliseconds - rec.StartMs;
            Dictionary<string, object> row;
            try { row = rec.Sample(t); }
            catch (Exception e) { rec.Error = e.Message; row = new Dictionary<string, object> { ["error"] = e.Message }; }
            var full = new Dictionary<string, object> { ["t"] = t / 1000.0, ["totalHours"] = sapi.World.Calendar.TotalHours };
            foreach (var kv in row) full[kv.Key] = kv.Value;
            foreach (string key in full.Keys)
            {
                if (rec.ColumnSet.Add(key)) rec.Columns.Add(key);
            }
            rec.Rows.Add(full);
        }

        // ---- stopping ----

        public string Stop(string name)
        {
            var targets = name == null || name == "all" ? active.Values.ToList() : active.Values.Where(r => r.Name.Contains(name)).ToList();
            if (targets.Count == 0) return "no active recording matches " + (name ?? "all");
            return string.Join("\n", targets.Select(Finish));
        }

        public void StopAllQuietly()
        {
            foreach (var rec in active.Values.ToList())
            {
                try { Finish(rec); } catch { }
            }
        }

        private string Finish(Recording rec)
        {
            if (!active.Remove(rec.Name)) return rec.Name + " already finished";
            sapi.Event.UnregisterGameTickListener(rec.ListenerId);

            string stamp = ExportFiles.Stamp();
            string csvName = $"recordings/{rec.Name}_{stamp}.csv";
            using (var w = files.OpenText(csvName))
            {
                w.WriteLine(string.Join(",", rec.Columns.Select(ExportFiles.Csv)));
                foreach (var row in rec.Rows)
                {
                    w.WriteLine(string.Join(",", rec.Columns.Select(c => ExportFiles.Csv(row.TryGetValue(c, out var v) ? v : null))));
                }
            }

            var stats = new JObject();
            foreach (string col in rec.Columns)
            {
                var nums = rec.Rows.Select(r => r.TryGetValue(col, out var v) ? ToDouble(v) : null).Where(d => d.HasValue).Select(d => d.Value).ToList();
                if (nums.Count == 0 || col == "t") continue;
                stats[col] = new JObject
                {
                    ["min"] = Math.Round(nums.Min(), 6),
                    ["max"] = Math.Round(nums.Max(), 6),
                    ["mean"] = Math.Round(nums.Average(), 6),
                    ["first"] = Math.Round(nums.First(), 6),
                    ["last"] = Math.Round(nums.Last(), 6),
                };
            }

            var summary = new JObject
            {
                ["name"] = rec.Name,
                ["target"] = rec.Target,
                ["samples"] = rec.Rows.Count,
                ["seconds"] = Math.Round((sapi.World.ElapsedMilliseconds - rec.StartMs) / 1000.0, 3),
                ["csv"] = csvName,
                ["error"] = rec.Error,
                ["stats"] = stats,
            };

            // Net displacement for entities: the honest "how far did it drift" number.
            if (rec.ColumnSet.Contains("x") && rec.Rows.Count > 1)
            {
                var first = rec.Rows.First(r => r.ContainsKey("x"));
                var last = rec.Rows.Last(r => r.ContainsKey("x"));
                double dx = ToDouble(last["x"]).Value - ToDouble(first["x"]).Value;
                double dy = ToDouble(last["y"]).Value - ToDouble(first["y"]).Value;
                double dz = ToDouble(last["z"]).Value - ToDouble(first["z"]).Value;
                double dt = ToDouble(last["t"]).Value - ToDouble(first["t"]).Value;
                summary["displacement"] = new JObject
                {
                    ["dx"] = Math.Round(dx, 4), ["dy"] = Math.Round(dy, 4), ["dz"] = Math.Round(dz, 4),
                    ["horizontal"] = Math.Round(Math.Sqrt(dx * dx + dz * dz), 4),
                    ["averageHorizontalSpeed"] = dt > 0 ? Math.Round(Math.Sqrt(dx * dx + dz * dz) / dt, 4) : 0,
                };
            }

            string summaryName = $"recordings/{rec.Name}_{stamp}.summary.json";
            files.WriteJson(summaryName, summary);
            files.WriteJson("recordings/latest.summary.json", summary);
            return $"{rec.Name}: {rec.Rows.Count} samples, written to {csvName}";
        }

        private static double? ToDouble(object v)
        {
            switch (v)
            {
                case null: return null;
                case bool b: return b ? 1 : 0;
                case string _: return null;
                case Enum _: return null;
                case IConvertible c:
                    try { double d = c.ToDouble(CultureInfo.InvariantCulture); return double.IsFinite(d) ? d : (double?)null; } catch { return null; }
                default: return null;
            }
        }

        // ---- sampling ----

        private Dictionary<string, object> SampleBlock(BlockPos pos)
        {
            IBlockAccessor ba = sapi.World.BlockAccessor;
            var row = new Dictionary<string, object>
            {
                ["block"] = ba.GetBlock(pos, BlockLayersAccess.Solid)?.Code?.ToString(),
                ["fluid"] = ba.GetBlock(pos, BlockLayersAccess.Fluid)?.Code?.ToString(),
            };
            BlockEntity be = ba.GetBlockEntity(pos);
            if (be == null) return row;

            Flatten(be, "be.", row);
            foreach (BlockEntityBehavior beh in be.Behaviors ?? new List<BlockEntityBehavior>())
            {
                string prefix = beh.GetType().Name + ".";
                Flatten(beh, prefix, row);
                var netProp = beh.GetType().GetProperty("Network");
                if (netProp != null)
                {
                    try
                    {
                        object net = netProp.GetValue(beh);
                        if (net != null) Flatten(net, "net.", row);
                    }
                    catch { }
                }
            }
            return row;
        }

        private Dictionary<string, object> SampleEntity(Entity e)
        {
            var row = new Dictionary<string, object>
            {
                ["x"] = e.Pos.X, ["y"] = e.Pos.Y, ["z"] = e.Pos.Z,
                ["yaw"] = e.Pos.Yaw,
                ["motionX"] = e.Pos.Motion.X, ["motionY"] = e.Pos.Motion.Y, ["motionZ"] = e.Pos.Motion.Z,
                ["onGround"] = e.OnGround,
                ["feetInLiquid"] = e.FeetInLiquid,
                ["swimming"] = e.Swimming,
                ["alive"] = e.Alive,
            };
            BlockPos bp = e.Pos.AsBlockPos;
            row["fluidAtFeet"] = sapi.World.BlockAccessor.GetBlock(bp, BlockLayersAccess.Fluid)?.Code?.ToString();
            row["blockAtFeet"] = sapi.World.BlockAccessor.GetBlock(bp, BlockLayersAccess.Solid)?.Code?.ToString();
            ITreeAttribute health = e.WatchedAttributes?.GetTreeAttribute("health");
            if (health != null) row["health"] = health.GetFloat("currenthealth");
            if (e is EntityAgent agent)
            {
                row["mountedOn"] = agent.MountedOn?.GetType().Name;
            }
            return row;
        }

        private static readonly Dictionary<Type, MemberInfo[]> scalarMembers = new Dictionary<Type, MemberInfo[]>();

        /// <summary>Copies every public number, bool, enum and string member (and Vec3 x/y/z) into the row.</summary>
        private static void Flatten(object obj, string prefix, Dictionary<string, object> row)
        {
            Type type = obj.GetType();
            if (!scalarMembers.TryGetValue(type, out var members))
            {
                members = type.GetFields(BindingFlags.Public | BindingFlags.Instance).Cast<MemberInfo>()
                    .Concat(type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanRead && p.GetIndexParameters().Length == 0))
                    .Where(m => IsScalar(MemberType(m)))
                    .GroupBy(m => m.Name).Select(g => g.First())
                    .ToArray();
                scalarMembers[type] = members;
            }

            foreach (MemberInfo m in members)
            {
                object v;
                try { v = m is FieldInfo f ? f.GetValue(obj) : ((PropertyInfo)m).GetValue(obj); }
                catch { continue; }
                switch (v)
                {
                    case Vec3d d: row[prefix + m.Name + ".x"] = d.X; row[prefix + m.Name + ".y"] = d.Y; row[prefix + m.Name + ".z"] = d.Z; break;
                    case Vec3f d: row[prefix + m.Name + ".x"] = d.X; row[prefix + m.Name + ".y"] = d.Y; row[prefix + m.Name + ".z"] = d.Z; break;
                    case Enum en: row[prefix + m.Name] = en.ToString(); break;
                    case BlockFacing face: row[prefix + m.Name] = face.Code; break;
                    default: row[prefix + m.Name] = v; break;
                }
            }
        }

        private static Type MemberType(MemberInfo m) => m is FieldInfo f ? f.FieldType : ((PropertyInfo)m).PropertyType;

        private static bool IsScalar(Type t) =>
            t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) ||
            t == typeof(Vec3d) || t == typeof(Vec3f) || t == typeof(BlockFacing);
    }
}
