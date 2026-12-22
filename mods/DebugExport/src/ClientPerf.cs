using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace DebugExport
{
    /// <summary>
    /// Client frame times. In single player (and for the host) client and server share one process, so
    /// a server perf run asks this through static fields instead of the network; the render thread
    /// picks the request up on its next frame. Clients of a remote server are not recorded.
    /// </summary>
    public class ClientPerf : IRenderer
    {
        private static volatile ClientPerf instance;
        private static readonly object requestLock = new object();
        private static (double seconds, string stamp, string root)? pendingStart;
        private static volatile bool pendingStop;

        public static bool Present => instance != null;

        public static void Request(double seconds, string stamp, string root)
        {
            if (instance == null) return;
            lock (requestLock) pendingStart = (seconds, stamp, root);
        }

        public static void RequestStop()
        {
            if (instance != null) pendingStop = true;
        }

        private readonly ICoreClientAPI capi;
        private List<float> frames;
        private List<long> frameAt;
        private long startMs, endMs;
        private string stamp, root;

        public ClientPerf(ICoreClientAPI capi)
        {
            this.capi = capi;
            instance = this;
        }

        public double RenderOrder => 0;
        public int RenderRange => 0;

        public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
        {
            (double seconds, string stamp, string root)? start = null;
            if (pendingStart != null)
            {
                lock (requestLock) { start = pendingStart; pendingStart = null; }
            }
            long now = capi.ElapsedMilliseconds;

            if (start != null)
            {
                if (frames != null) Finish();
                frames = new List<float>();
                frameAt = new List<long>();
                startMs = now;
                endMs = now + (long)(start.Value.seconds * 1000);
                stamp = start.Value.stamp;
                root = start.Value.root;
                return;
            }
            if (frames == null) return;

            frames.Add(deltaTime * 1000f);
            frameAt.Add(now - startMs);
            if (pendingStop || now >= endMs)
            {
                pendingStop = false;
                Finish();
            }
        }

        private void Finish()
        {
            var f = frames;
            var at = frameAt;
            frames = null;
            frameAt = null;
            if (f == null || f.Count == 0) return;
            try
            {
                string dir = Path.Combine(root, "perf");
                Directory.CreateDirectory(dir);
                var sb = new StringBuilder("tMs,frameMs\n");
                for (int i = 0; i < f.Count; i++) sb.Append(at[i]).Append(',').Append(f[i].ToString("0.###", CultureInfo.InvariantCulture)).Append('\n');
                File.WriteAllText(Path.Combine(dir, "client_" + stamp + ".csv"), sb.ToString());

                var sorted = f.OrderBy(x => x).ToList();
                double mean = sorted.Average();
                var worst1 = sorted.Skip((int)(sorted.Count * 0.99)).ToList();
                var summary = new JObject
                {
                    ["frames"] = f.Count,
                    ["seconds"] = Math.Round((at.Last()) / 1000.0, 2),
                    ["fpsMean"] = Math.Round(1000.0 / mean, 1),
                    ["fps1PercentLow"] = worst1.Count == 0 ? 0 : Math.Round(1000.0 / worst1.Average(), 1),
                    ["frameMs"] = new JObject
                    {
                        ["mean"] = Math.Round(mean, 2),
                        ["p50"] = sorted[sorted.Count / 2],
                        ["p99"] = sorted[Math.Min(sorted.Count - 1, (int)(sorted.Count * 0.99))],
                        ["max"] = sorted.Last(),
                    },
                    ["framesOver50ms"] = f.Count(x => x > 50),
                    ["framesOver100ms"] = f.Count(x => x > 100),
                    ["note"] = "Includes time paused in menus if the run spans them.",
                };
                File.WriteAllText(Path.Combine(dir, "client_" + stamp + ".summary.json"), summary.ToString(Formatting.Indented));
            }
            catch (Exception e)
            {
                capi.Logger.Warning("Debug Export: could not write client perf: " + e.Message);
            }
        }

        public void Dispose()
        {
            if (instance == this) instance = null;
        }
    }
}
