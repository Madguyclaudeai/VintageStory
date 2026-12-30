using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Config;

namespace DebugExport
{
    /// <summary>Where exports go, and small helpers to write them.</summary>
    public class ExportFiles
    {
        public readonly string Root;

        public ExportFiles(string configuredPath)
        {
            Root = string.IsNullOrWhiteSpace(configuredPath) ? DefaultRoot() : configuredPath;
            Directory.CreateDirectory(Root);
        }

        /// <summary>
        /// A game installed at ...\GameFiles\Vintagestory\ exports next to GameFiles, into "Debug exports"
        /// (this project's folder layout). Any other install exports into the game's data folder.
        /// </summary>
        public static string DefaultRoot()
        {
            try
            {
                // Also finds GameFiles\VintageStoryBeta\Vintagestory, a second install one folder deeper.
                var dir = new DirectoryInfo(Path.TrimEndingDirectorySeparator(GamePaths.Binaries)).Parent;
                for (int i = 0; i < 3 && dir != null; i++, dir = dir.Parent)
                {
                    if (dir.Name.Equals("GameFiles", StringComparison.OrdinalIgnoreCase) && dir.Parent != null)
                    {
                        return Path.Combine(dir.Parent.FullName, "Debug exports");
                    }
                }
            }
            catch { }
            return Path.Combine(GamePaths.DataPath, "Debug exports");
        }

        public string PathFor(string relative)
        {
            string full = Path.Combine(Root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            return full;
        }

        public static string Stamp() => DateTime.Now.ToString("yyyyMMdd-HHmmss");

        public string WriteJson(string relative, JToken token)
        {
            string path = PathFor(relative);
            File.WriteAllText(path, token.ToString(Formatting.Indented), Encoding.UTF8);
            return path;
        }

        public string WriteText(string relative, string text)
        {
            string path = PathFor(relative);
            File.WriteAllText(path, text, Encoding.UTF8);
            return path;
        }

        /// <summary>One JSON object per line; good for big registries that tools read line by line.</summary>
        public JsonLinesWriter OpenJsonLines(string relative) => new JsonLinesWriter(PathFor(relative));

        public StreamWriter OpenText(string relative) => new StreamWriter(PathFor(relative), false, new UTF8Encoding(false));

        public static string Csv(object value)
        {
            string s = value switch
            {
                null => "",
                float f => f.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture),
                double d => d.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture),
                IFormattable fm => fm.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
                _ => value.ToString()
            };
            return s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
        }
    }

    public sealed class JsonLinesWriter : IDisposable
    {
        private readonly StreamWriter writer;
        public int Count { get; private set; }

        public JsonLinesWriter(string path)
        {
            writer = new StreamWriter(path, false, new UTF8Encoding(false));
        }

        public void Write(JToken token)
        {
            writer.WriteLine(token.ToString(Formatting.None));
            Count++;
        }

        public void Dispose() => writer.Dispose();
    }
}
