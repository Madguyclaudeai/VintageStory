using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace DebugExport
{
    /// <summary>
    /// Keeps every warning and error the server logs after this mod starts, records how long each
    /// server start-up phase took, and exports both with the loaded mod list and copies of the game's
    /// own log files (which also hold anything logged before this mod loaded).
    /// </summary>
    public class LogExporter
    {
        private readonly ICoreServerAPI sapi;
        private readonly ExportFiles files;
        private readonly List<string> problems = new List<string>();
        private readonly List<(string phase, DateTime at)> phases = new List<(string, DateTime)>();
        private readonly DateTime started = DateTime.Now;

        public LogExporter(ICoreServerAPI sapi, ExportFiles files)
        {
            this.sapi = sapi;
            this.files = files;

            sapi.Logger.EntryAdded += OnLogEntry;
            phases.Add(("ModStartServerSide", started));
            foreach (EnumServerRunPhase phase in new[]
            {
                EnumServerRunPhase.AssetsFinalize, EnumServerRunPhase.ModsAndConfigReady,
                EnumServerRunPhase.GameReady, EnumServerRunPhase.WorldReady, EnumServerRunPhase.RunGame
            })
            {
                var p = phase;
                sapi.Event.ServerRunPhase(p, () => { lock (phases) phases.Add((p.ToString(), DateTime.Now)); });
            }
        }

        public void Dispose()
        {
            sapi.Logger.EntryAdded -= OnLogEntry;
        }

        private void OnLogEntry(EnumLogType type, string message, object[] args)
        {
            if (type != EnumLogType.Warning && type != EnumLogType.Error && type != EnumLogType.Fatal) return;
            string text;
            try { text = args == null || args.Length == 0 ? message : string.Format(message, args); } catch { text = message; }
            lock (problems)
            {
                if (problems.Count < 20000) problems.Add($"{DateTime.Now:HH:mm:ss} [{type}] {text}");
            }
        }

        public string[] LastProblems(int count)
        {
            lock (problems) return problems.Skip(Math.Max(0, problems.Count - count)).ToArray();
        }

        public string Run()
        {
            // Mods
            var mods = new JArray();
            foreach (Mod mod in sapi.ModLoader.Mods)
            {
                ModInfo info = mod.Info;
                mods.Add(new JObject
                {
                    ["modid"] = info?.ModID,
                    ["name"] = info?.Name,
                    ["version"] = info?.Version,
                    ["type"] = info?.Type.ToString(),
                    ["side"] = info?.Side.ToString(),
                    ["source"] = mod.SourceType.ToString(),
                    ["file"] = mod.FileName,
                    ["dependencies"] = new JArray((info?.Dependencies ?? Array.Empty<ModDependency>()).Select(d => d.ModID + "@" + d.Version)),
                    ["systems"] = new JArray((mod.Systems ?? Array.Empty<ModSystem>()).Select(s => s.GetType().FullName)),
                });
            }
            files.WriteJson("logs/mods.json", mods);

            // Phase timing
            var timing = new JArray();
            lock (phases)
            {
                DateTime prev = started;
                foreach (var (phase, at) in phases)
                {
                    timing.Add(new JObject { ["phase"] = phase, ["at"] = at.ToString("HH:mm:ss.fff"), ["secondsSincePrevious"] = Math.Round((at - prev).TotalSeconds, 3) });
                    prev = at;
                }
            }
            files.WriteJson("logs/startup-timing.json", new JObject
            {
                ["gameVersion"] = GameVersion.LongGameVersion,
                ["note"] = "Times start when this mod's server side starts; earlier loading is in the copied server-main log.",
                ["phases"] = timing
            });

            // Warnings and errors seen by this mod
            lock (problems) files.WriteText("logs/problems-since-start.txt", string.Join(Environment.NewLine, problems));

            // Copies of the game's own logs
            int copied = 0;
            try
            {
                string logDir = GamePaths.Logs;
                foreach (string file in Directory.GetFiles(logDir, "*.log").Concat(Directory.GetFiles(logDir, "*.txt")))
                {
                    try
                    {
                        // Open with sharing: the game keeps its logs open for writing.
                        using var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        using var dst = File.Create(files.PathFor("logs/game/" + Path.GetFileName(file)));
                        src.CopyTo(dst);
                        copied++;
                    }
                    catch { }
                }
            }
            catch { }

            int problemCount;
            lock (problems) problemCount = problems.Count;
            return $"{mods.Count} mods, {problemCount} warnings/errors since start, {copied} game log files copied";
        }
    }
}
