using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RiverCurrents
{
    /// <summary>Test aid: a capped log of why water was lowered or removed, for headless tests.</summary>
    public static class Trace
    {
        public static ILogger Logger;
        static int lines;
        public const int MaxLines = 20000;

        public static bool On => RiverRules.Config.TraceWater && Logger != null && lines < MaxLines;

        public static void Reset() { lines = 0; }

        public static void Log(string what, BlockPos pos, Block b, string why)
        {
            if (!On) return;
            lines++;
            Logger.Notification("[rctrace] {0} {1} {2} {3} {4}: {5}", what, pos.X, pos.Y, pos.Z, b?.Code?.Path ?? "air", why);
        }
    }
}
