using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;

namespace DebugExport
{
    /// <summary>
    /// Server performance: time between server ticks (TPS and lag spikes), process CPU and memory,
    /// garbage collections, and what is loaded (chunks, entities, block entities by type).
    /// A run samples for a set time and writes a CSV plus a summary; an always-on watcher appends any
    /// tick slower than SpikeWatchMs to perf/spikes.csv.
    /// </summary>
    public class PerfMonitor
    {
        private readonly ICoreServerAPI sapi;
        private readonly ExportFiles files;
        private readonly int spikeWatchMs;
        private readonly Process process = Process.GetCurrentProcess();

        private long tickListener;
        private long lastTickMs;

        private Run run;

        private class Run
        {
            public long StartMs, EndMs, SampleListener;
            public int IntervalMs;
            public int SpikeMs;
            public readonly List<double> WindowTicks = new List<double>();
            public readonly List<double> AllTicks = new List<double>();
            public readonly List<JObject> Spikes = new List<JObject>();
            public readonly List<Dictionary<string, object>> Rows = new List<Dictionary<string, object>>();
            public TimeSpan LastCpu;
            public long LastSampleMs;
            public int Gc0, Gc1, Gc2;
            public string Stamp;
        }

        public PerfMonitor(ICoreServerAPI sapi, ExportFiles files, int spikeWatchMs)
        {
            this.sapi = sapi;
            this.files = files;
            this.spikeWatchMs = spikeWatchMs;
        }

        public bool Running => run != null;

        /// <summary>Called once the world runs: one listener that fires every server tick.</summary>
        public void StartWatching()
        {
            lastTickMs = sapi.World.ElapsedMilliseconds;
            tickListener = sapi.Event.RegisterGameTickListener(OnTick, 1);
        }

        public void StopWatching()
        {
            if (tickListener != 0) sapi.Event.UnregisterGameTickListener(tickListener);
            tickListener = 0;
            if (run != null) try { Finish(); } catch { }
        }

        private void OnTick(float dt)
        {
            long now = sapi.World.ElapsedMilliseconds;
            double ms = now - lastTickMs;
            lastTickMs = now;

            if (run != null)
            {
                run.WindowTicks.Add(ms);
                run.AllTicks.Add(ms);
                if (ms >= run.SpikeMs && run.Spikes.Count < 5000)
                {
                    run.Spikes.Add(new JObject { ["t"] = Math.Round((now - run.StartMs) / 1000.0, 3), ["tickMs"] = ms, ["at"] = DateTime.Now.ToString("HH:mm:ss.fff") });
                }
            }

            if (spikeWatchMs > 0 && ms >= spikeWatchMs)
            {
                try
                {
                    string path = files.PathFor("perf/spikes.csv");
                    bool isNew = !File.Exists(path);
                    using var w = File.AppendText(path);
                    if (isNew) w.WriteLine("time,tickMs,loadedChunks,loadedEntities,players");
                    w.WriteLine(string.Join(",", new object[]
                    {
                        DateTime.Now.ToString("s"), ms, sapi.WorldManager.AllLoadedChunks.Count, sapi.World.LoadedEntities.Count, sapi.World.AllOnlinePlayers.Length
                    }.Select(ExportFiles.Csv)));
                }
                catch { }
            }
        }

        public string Start(double seconds, int intervalMs, int spikeMs)
        {
            if (run != null) return "a perf run is already going; /dbx perf stop first";
            long now = sapi.World.ElapsedMilliseconds;
            process.Refresh();
            run = new Run
            {
                StartMs = now,
                EndMs = now + (long)(Math.Clamp(seconds, 1, 7200) * 1000),
                IntervalMs = Math.Clamp(intervalMs, 100, 60000),
                SpikeMs = Math.Max(1, spikeMs),
                LastCpu = process.TotalProcessorTime,
                LastSampleMs = now,
                Gc0 = GC.CollectionCount(0), Gc1 = GC.CollectionCount(1), Gc2 = GC.CollectionCount(2),
                Stamp = ExportFiles.Stamp(),
            };
            run.SampleListener = sapi.Event.RegisterGameTickListener(_ => Sample(), run.IntervalMs);
            if (tickListener == 0) StartWatching();
            ClientPerf.Request(seconds, run.Stamp, files.Root);
            return $"perf run for {seconds:0.#}s, sampling every {run.IntervalMs}ms, spikes over {run.SpikeMs}ms"
                + (ClientPerf.Present ? " (client FPS recorded too)" : "");
        }

        private void Sample()
        {
            Run r = run;
            if (r == null) return;
            long now = sapi.World.ElapsedMilliseconds;
            process.Refresh();
            TimeSpan cpu = process.TotalProcessorTime;
            double wallMs = Math.Max(1, now - r.LastSampleMs);
            double cpuPercent = (cpu - r.LastCpu).TotalMilliseconds / wallMs / Environment.ProcessorCount * 100;
            r.LastCpu = cpu;
            r.LastSampleMs = now;

            var ticks = r.WindowTicks;
            int g0 = GC.CollectionCount(0), g1 = GC.CollectionCount(1), g2 = GC.CollectionCount(2);
            r.Rows.Add(new Dictionary<string, object>
            {
                ["t"] = Math.Round((now - r.StartMs) / 1000.0, 3),
                ["ticks"] = ticks.Count,
                ["tps"] = ticks.Count == 0 ? 0 : Math.Round(1000.0 / ticks.Average(), 2),
                ["tickMsMean"] = ticks.Count == 0 ? 0 : Math.Round(ticks.Average(), 2),
                ["tickMsMax"] = ticks.Count == 0 ? 0 : ticks.Max(),
                ["cpuPercentOfMachine"] = Math.Round(cpuPercent, 1),
                ["workingSetMb"] = process.WorkingSet64 / 1048576,
                ["privateMb"] = process.PrivateMemorySize64 / 1048576,
                ["gcHeapMb"] = GC.GetTotalMemory(false) / 1048576,
                ["gc0"] = g0 - r.Gc0, ["gc1"] = g1 - r.Gc1, ["gc2"] = g2 - r.Gc2,
                ["threads"] = process.Threads.Count,
                ["loadedChunks"] = sapi.WorldManager.AllLoadedChunks.Count,
                ["loadedMapChunks"] = sapi.WorldManager.AllLoadedMapchunks.Count,
                ["loadedEntities"] = sapi.World.LoadedEntities.Count,
                ["players"] = sapi.World.AllOnlinePlayers.Length,
            });
            r.Gc0 = g0; r.Gc1 = g1; r.Gc2 = g2;
            ticks.Clear();

            if (now >= r.EndMs) Finish();
        }

        public string Stop() => run == null ? "no perf run going" : Finish();

        private string Finish()
        {
            Run r = run;
            run = null;
            sapi.Event.UnregisterGameTickListener(r.SampleListener);
            ClientPerf.RequestStop();

            string baseName = "perf/server_" + r.Stamp;
            var cols = r.Rows.Count > 0 ? r.Rows[0].Keys.ToList() : new List<string>();
            using (var w = files.OpenText(baseName + ".csv"))
            {
                w.WriteLine(string.Join(",", cols));
                foreach (var row in r.Rows) w.WriteLine(string.Join(",", cols.Select(c => ExportFiles.Csv(row[c]))));
            }

            var sorted = r.AllTicks.OrderBy(x => x).ToList();
            double Pct(double p) => sorted.Count == 0 ? 0 : sorted[Math.Min(sorted.Count - 1, (int)(p * sorted.Count))];
            var summary = new JObject
            {
                ["seconds"] = Math.Round((sapi.World.ElapsedMilliseconds - r.StartMs) / 1000.0, 2),
                ["ticks"] = sorted.Count,
                ["tpsMean"] = sorted.Count == 0 ? 0 : Math.Round(1000.0 / sorted.Average(), 2),
                ["tickMs"] = new JObject
                {
                    ["mean"] = sorted.Count == 0 ? 0 : Math.Round(sorted.Average(), 2),
                    ["p50"] = Pct(0.5), ["p95"] = Pct(0.95), ["p99"] = Pct(0.99),
                    ["max"] = sorted.Count == 0 ? 0 : sorted.Last(),
                },
                ["spikeThresholdMs"] = r.SpikeMs,
                ["spikes"] = new JArray(r.Spikes),
                ["memoryMb"] = r.Rows.Count == 0 ? null : new JObject
                {
                    ["workingSetMax"] = r.Rows.Max(x => Convert.ToInt64(x["workingSetMb"])),
                    ["gcHeapMax"] = r.Rows.Max(x => Convert.ToInt64(x["gcHeapMb"])),
                },
                ["cpuPercentOfMachineMean"] = r.Rows.Count == 0 ? 0 : Math.Round(r.Rows.Average(x => Convert.ToDouble(x["cpuPercentOfMachine"])), 1),
                ["gcCollections"] = new JObject
                {
                    ["gen0"] = r.Rows.Sum(x => Convert.ToInt32(x["gc0"])),
                    ["gen1"] = r.Rows.Sum(x => Convert.ToInt32(x["gc1"])),
                    ["gen2"] = r.Rows.Sum(x => Convert.ToInt32(x["gc2"])),
                },
                ["note"] = "tickMs is the time between server ticks; vanilla aims for about 33ms (30 TPS). In single player CPU and memory are for the whole game process (client and server).",
                ["load"] = Snapshot(),
                ["csv"] = baseName + ".csv",
                ["clientCsv"] = ClientPerf.Present ? "perf/client_" + r.Stamp + ".csv" : null,
            };
            files.WriteJson(baseName + ".summary.json", summary);
            files.WriteJson("perf/latest.summary.json", summary);
            return $"perf: {summary["tpsMean"]} TPS, tick p99 {summary["tickMs"]["p99"]}ms, max {summary["tickMs"]["max"]}ms, {r.Spikes.Count} spikes, written to {baseName}.summary.json";
        }

        /// <summary>What is loaded right now: counts of chunks, entities and block entities by type.</summary>
        public JObject Snapshot()
        {
            var entityCounts = new Dictionary<string, int>();
            foreach (Entity e in sapi.World.LoadedEntities.Values)
            {
                string code = e?.Code?.ToString() ?? "null";
                entityCounts[code] = entityCounts.TryGetValue(code, out int c) ? c + 1 : 1;
            }

            var beCounts = new Dictionary<string, int>();
            int beTotal = 0;
            foreach (var chunk in sapi.WorldManager.AllLoadedChunks.Values)
            {
                var bes = chunk?.BlockEntities;
                if (bes == null) continue;
                foreach (var be in bes.Values)
                {
                    if (be == null) continue;
                    string cls = be.GetType().Name;
                    beCounts[cls] = beCounts.TryGetValue(cls, out int c) ? c + 1 : 1;
                    beTotal++;
                }
            }

            JObject Top(Dictionary<string, int> d) => JObject.FromObject(d.OrderByDescending(kv => kv.Value).Take(40).ToDictionary(kv => kv.Key, kv => kv.Value));
            return new JObject
            {
                ["at"] = DateTime.Now.ToString("s"),
                ["loadedChunks"] = sapi.WorldManager.AllLoadedChunks.Count,
                ["loadedMapChunks"] = sapi.WorldManager.AllLoadedMapchunks.Count,
                ["loadedMapRegions"] = sapi.WorldManager.AllLoadedMapRegions.Count,
                ["entities"] = sapi.World.LoadedEntities.Count,
                ["blockEntities"] = beTotal,
                ["players"] = sapi.World.AllOnlinePlayers.Length,
                ["entitiesByType"] = Top(entityCounts),
                ["blockEntitiesByType"] = Top(beCounts),
            };
        }

        public string WriteSnapshot()
        {
            JObject snap = Snapshot();
            string name = "perf/snapshot_" + ExportFiles.Stamp() + ".json";
            files.WriteJson(name, snap);
            return $"{snap["loadedChunks"]} chunks, {snap["entities"]} entities, {snap["blockEntities"]} block entities, written to {name}";
        }
    }
}
