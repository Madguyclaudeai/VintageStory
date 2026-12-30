using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace GeologyProspecting.Prospecting
{
    /// <summary>
    /// Turns real ore positions into words. More samples, spread out, say more: first a direction, then a rough
    /// distance, then whether it lies above or below. Samples by different people count extra. Never an exact place.
    /// </summary>
    public static class Hints
    {
        /// <summary>Samples closer together than this don't add anything.</summary>
        public const double Apart = 10;

        /// <summary>
        /// How much a set of samples says about one ore: the number of samples that noticed it, counting only those
        /// far enough apart, plus one for each extra person who helped.
        /// </summary>
        public static int Knowledge(string ore, Survey newest, IEnumerable<Survey> others)
        {
            var used = new List<Survey> { newest };
            foreach (var s in others.OrderByDescending(s => s.Id))
            {
                if (s.Id == newest.Id || !s.Reading.OreReadings.ContainsKey(ore)) continue;
                if (used.All(u => SurveyStore.Flat(u.Position, s.Position) >= Apart)) used.Add(s);
            }
            int people = used.SelectMany(s => new[] { s.AuthorUid, s.HelperUid }).Where(u => u != null).Distinct().Count();
            return used.Count + people - 1;
        }

        static readonly string[] Compass = { "north", "northeast", "east", "southeast", "south", "southwest", "west", "northwest" };

        /// <summary>One of eight directions from a to b; north is toward smaller z.</summary>
        public static string Direction(Vec3d a, Vec3d b)
        {
            double angle = Math.Atan2(b.X - a.X, a.Z - b.Z);
            return Compass[((int)Math.Round(angle / (Math.PI / 4)) + 8) % 8];
        }

        static string L(string lang, string key, params object[] args) => Lang.GetL(lang, "geologyprospecting:" + key, args);

        public static string OreName(string lang, string code) => Lang.GetL(lang, "ore-" + code);

        /// <summary>The hint for one ore, or null if one sample is all there is.</summary>
        public static string Describe(string lang, Vec3d at, OreSignal signal, int knowledge)
        {
            if (knowledge < 2) return null;
            double flat = SurveyStore.Flat(at, signal.Target), up = signal.Target.Y - at.Y;
            string text = flat < 8 ? L(lang, "hint-here") : L(lang, "hint-direction", L(lang, "dir-" + Direction(at, signal.Target)));
            if (knowledge >= 3 && flat >= 8) text += ", " + L(lang, flat < 18 ? "distance-near" : flat < 32 ? "distance-middle" : "distance-far");
            if (knowledge >= 4 || flat < 8) text += ", " + L(lang, Math.Abs(up) < 10 ? "height-level" : up < 0 ? (up < -40 ? "height-deep" : "height-below") : "height-above");
            return L(lang, "hint-line", OreName(lang, signal.Code), text);
        }

        /// <summary>Close-up reading: above, below or beside, and how much.</summary>
        public static string CloseUp(string lang, Vec3d at, OreSignal s)
        {
            double flat = SurveyStore.Flat(at, s.Target), up = s.Target.Y - at.Y;
            string where = Math.Abs(up) > flat ? (up > 0 ? "close-above" : "close-below") : "close-beside";
            int n = s.Blocks;
            string amount = n < 10 ? "trace" : n < 20 ? "small" : n < 40 ? "medium" : n < 80 ? "large" : n < 160 ? "verylarge" : "huge";
            return L(lang, "close-line", Lang.GetL(lang, "propick-nodesearch-" + amount + "amount", OreName(lang, s.Code)), L(lang, where));
        }

        public static string DepthBand(string lang, double depth) => L(lang, depth < 20 ? "depth-shallow" : depth < 60 ? "depth-middle" : "depth-deep");

        /// <summary>About how many: one leading digit.</summary>
        public static int Roughly(int n)
        {
            if (n < 10) return n;
            int p = (int)Math.Pow(10, (int)Math.Log10(n));
            return (int)Math.Round(n / (double)p) * p;
        }

        public static string Grades(string lang, int[] grades)
        {
            int total = grades.Sum();
            if (total == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < grades.Length; i++)
            {
                int percent = (int)Math.Round(100.0 * grades[i] / total);
                if (percent == 0) continue;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(percent).Append("% ").Append(L(lang, "grade-" + i));
            }
            return sb.ToString();
        }
    }
}
