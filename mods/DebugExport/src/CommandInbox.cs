using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace DebugExport
{
    /// <summary>
    /// Runs command scripts dropped into "Debug exports/inbox/" (*.txt), one at a time, and writes
    /// what happened to "Debug exports/outbox/". Lets a test be driven from files instead of by
    /// typing in game. Script lines:
    ///   /any chat command          run it (the leading / is optional)
    ///   wait 5                     wait 5 seconds of game time
    ///   waitrecordings             wait until every /dbx record has finished
    ///   as console | as Name       run the following commands as the console or as that player
    ///   stop                       end the script here
    ///   # comment                  ignored, as are blank lines
    /// Commands run as the first online player unless "as" says otherwise.
    /// </summary>
    public class CommandInbox
    {
        private const int CommandTimeoutMs = 30000;

        private readonly ICoreServerAPI sapi;
        private readonly ExportFiles files;
        private readonly Recorder recorder;
        private readonly ILogger logger;
        private long listenerId;

        private Script current;

        public CommandInbox(ICoreServerAPI sapi, ExportFiles files, Recorder recorder, ILogger logger)
        {
            this.sapi = sapi;
            this.files = files;
            this.recorder = recorder;
            this.logger = logger;
            Directory.CreateDirectory(InboxDir);
            WriteReadme();
        }

        private string InboxDir => Path.Combine(files.Root, "inbox");

        private class Script
        {
            public string Name;
            public string[] Lines;
            public int Index;
            public string RunAs; // null = first online player, "console", or a player name
            public long WaitUntilMs;
            public bool WaitRecordings;
            public bool CommandPending;
            public long CommandStartedMs;
            public StreamWriter Log;
            public JArray Results = new JArray();
            public DateTime Started = DateTime.Now;
        }

        public void Start()
        {
            listenerId = sapi.Event.RegisterGameTickListener(_ => Tick(), 500);
        }

        public void Stop()
        {
            if (listenerId != 0) sapi.Event.UnregisterGameTickListener(listenerId);
            listenerId = 0;
            if (current != null) FinishScript("server stopping");
        }

        private void Tick()
        {
            try
            {
                if (current == null) TryPickUp();
                if (current != null) Advance();
            }
            catch (Exception e)
            {
                logger.Error("Command inbox: " + e);
                if (current != null) FinishScript("inbox error: " + e.Message);
            }
        }

        private void TryPickUp()
        {
            var file = new DirectoryInfo(InboxDir).GetFiles("*.txt")
                .Where(f => !f.Name.Equals("README.txt", StringComparison.OrdinalIgnoreCase))
                .Where(f => (DateTime.Now - f.LastWriteTime).TotalSeconds > 1) // let the writer finish
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            if (file == null) return;

            string name = Path.GetFileNameWithoutExtension(file.Name);
            string text;
            try { text = File.ReadAllText(file.FullName); }
            catch (IOException) { return; } // still being written, try again next tick

            string doneDir = Path.Combine(InboxDir, "done");
            Directory.CreateDirectory(doneDir);
            string donePath = Path.Combine(doneDir, name + "_" + ExportFiles.Stamp() + ".txt");
            try { File.Move(file.FullName, donePath); }
            catch (Exception e) { logger.Warning("Command inbox could not move {0}: {1}", file.Name, e.Message); return; }

            current = new Script
            {
                Name = name,
                Lines = text.Replace("\r", "").Split('\n'),
                Log = files.OpenText("outbox/" + name + ".log.txt"),
            };
            current.Log.AutoFlush = true;
            WriteLog($"started {DateTime.Now:s}, {current.Lines.Length} lines");
            logger.Notification("Command inbox: running " + file.Name);
        }

        private void Advance()
        {
            Script s = current;
            long now = sapi.World.ElapsedMilliseconds;

            if (s.CommandPending)
            {
                if (now - s.CommandStartedMs < CommandTimeoutMs) return;
                s.CommandPending = false;
                Record(s.Index - 1, s.Lines[s.Index - 1], "timeout", "no result after " + CommandTimeoutMs / 1000 + "s");
            }
            if (now < s.WaitUntilMs) return;
            if (s.WaitRecordings)
            {
                if (recorder.ActiveCount > 0) return;
                s.WaitRecordings = false;
            }

            // Run lines until one makes us wait (a command whose result comes later, or a wait).
            while (s.Index < s.Lines.Length && current == s && !s.CommandPending && now >= s.WaitUntilMs && !s.WaitRecordings)
            {
                int index = s.Index++;
                string line = s.Lines[index].Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith("//")) continue;

                string lower = line.ToLowerInvariant();
                if (lower == "stop") { FinishScript("stop"); return; }
                if (lower.StartsWith("wait ") || lower == "wait")
                {
                    double secs = 1;
                    double.TryParse(line.Substring(4).Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out secs);
                    s.WaitUntilMs = now + (long)(Math.Max(0, secs) * 1000);
                    Record(index, line, "ok", "waiting");
                    continue;
                }
                if (lower == "waitrecordings")
                {
                    s.WaitRecordings = true;
                    Record(index, line, "ok", "waiting for " + recorder.ActiveCount + " recordings");
                    continue;
                }
                if (lower.StartsWith("as "))
                {
                    s.RunAs = line.Substring(3).Trim();
                    Record(index, line, "ok", "running as " + s.RunAs);
                    continue;
                }

                RunCommand(s, index, line.StartsWith("/") ? line : "/" + line);
            }

            if (current == s && s.Index >= s.Lines.Length && !s.CommandPending && now >= s.WaitUntilMs && !s.WaitRecordings)
            {
                FinishScript("done");
            }
        }

        private void RunCommand(Script s, int index, string command)
        {
            Caller caller = MakeCaller(s, out string error);
            if (caller == null) { Record(index, command, "error", error); return; }

            s.CommandPending = true;
            s.CommandStartedMs = sapi.World.ElapsedMilliseconds;
            bool completedInline = false;
            try
            {
                sapi.ChatCommands.ExecuteUnparsed(command, new TextCommandCallingArgs { Caller = caller }, result =>
                {
                    if (current != s || !s.CommandPending) return; // timed out already
                    s.CommandPending = false;
                    completedInline = true;
                    string msg = result.StatusMessage;
                    if (msg != null && result.MessageParams != null && result.MessageParams.Length > 0)
                    {
                        try { msg = Lang.Get(msg, result.MessageParams); } catch { }
                    }
                    else if (msg != null)
                    {
                        try { msg = Lang.Get(msg); } catch { }
                    }
                    Record(index, command, result.Status.ToString(), msg ?? result.ErrorCode);
                });
            }
            catch (Exception e)
            {
                s.CommandPending = false;
                Record(index, command, "exception", e.Message);
            }
            if (!completedInline && s.CommandPending) WriteLog($"#{index + 1} {command} ... (waiting for result)");
        }

        private Caller MakeCaller(Script s, out string error)
        {
            error = null;
            if (s.RunAs != null && s.RunAs.Equals("console", StringComparison.OrdinalIgnoreCase))
            {
                return new Caller
                {
                    Type = EnumCallerType.Console,
                    CallerRole = "admin",
                    CallerPrivileges = new[] { "*" },
                    FromChatGroupId = GlobalConstants.ConsoleGroup
                };
            }

            IServerPlayer player = sapi.World.AllOnlinePlayers.OfType<IServerPlayer>()
                .Where(p => p.ConnectionState == EnumClientState.Playing || p.ConnectionState == EnumClientState.Connected)
                .FirstOrDefault(p => s.RunAs == null || p.PlayerName.Equals(s.RunAs, StringComparison.OrdinalIgnoreCase));
            if (player == null)
            {
                error = s.RunAs == null ? "no player online (use 'as console' for commands that need no player)" : "player " + s.RunAs + " is not online";
                return null;
            }
            return new Caller
            {
                Type = EnumCallerType.Player,
                Player = player,
                Pos = player.Entity?.Pos.XYZ,
                FromChatGroupId = GlobalConstants.GeneralChatGroup
            };
        }

        private void Record(int index, string line, string status, string message)
        {
            current.Results.Add(new JObject
            {
                ["line"] = index + 1,
                ["command"] = line,
                ["status"] = status,
                ["message"] = message,
                ["at"] = DateTime.Now.ToString("HH:mm:ss.fff"),
            });
            WriteLog($"#{index + 1} {line} => [{status}] {message}");
        }

        private void WriteLog(string text)
        {
            try { current?.Log?.WriteLine(text); } catch { }
        }

        private void FinishScript(string reason)
        {
            Script s = current;
            current = null;
            if (s == null) return;
            var result = new JObject
            {
                ["script"] = s.Name,
                ["started"] = s.Started.ToString("s"),
                ["finished"] = DateTime.Now.ToString("s"),
                ["reason"] = reason,
                ["linesRun"] = s.Index,
                ["results"] = s.Results,
            };
            try
            {
                s.Log.WriteLine($"finished {DateTime.Now:s}: {reason}");
                s.Log.Dispose();
            }
            catch { }
            files.WriteJson("outbox/" + s.Name + ".result.json", result);
            logger.Notification("Command inbox: " + s.Name + " finished (" + reason + ")");
        }

        private void WriteReadme()
        {
            try
            {
                File.WriteAllText(Path.Combine(InboxDir, "README.txt"), new StringBuilder()
                    .AppendLine("Drop a .txt script here while a world is running. Results go to ..\\outbox\\<name>.result.json")
                    .AppendLine("and ..\\outbox\\<name>.log.txt; the script is moved to done\\. One script runs at a time, in name order.")
                    .AppendLine("Lines: a chat command (/ optional) | wait <seconds> | waitrecordings | as console | as <player> | stop | # comment")
                    .AppendLine("The game must not be paused (single player pauses in the Esc menu).")
                    .ToString());
            }
            catch { }
        }
    }
}
