using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using OpenTK.Graphics.OpenGL;
using SkiaSharp;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace DebugExport
{
    /// <summary>
    /// Talk to a Claude session on this PC from the game's chat: ".claude the river looks wrong".
    /// Everything goes through plain files in "Debug exports/claude/", nothing over the network:
    ///   messages/&lt;id&gt;/message.json, screen.jpg, server.json   written here, one folder per message
    ///   replies/&lt;id&gt;.txt                                       written by Claude, shown in chat, then moved to replies/shown/
    ///   listener.json                                          Claude's sign of life
    /// A message folder is built under a temporary name and renamed when complete, so a reader never
    /// sees half a message.
    /// </summary>
    public class ClaudeChatClient : IRenderer
    {
        private const int PollMs = 500;
        private const int MaxProblems = 40;
        private const int MaxPictureWidth = 1600;
        private const int ListeningSeconds = 30;
        private const int WorkingMinutes = 10;

        private readonly ICoreClientAPI capi;
        private readonly string root;
        private readonly LinkedList<string> problems = new LinkedList<string>();
        private readonly HashSet<string> shown = new HashSet<string>();
        private Pending pending;
        private long nextPollAt;
        private float frameMs = 16;
        private bool pollFailed;

        private class Pending
        {
            public string Id;
            public string Text;
            public int FramesLeft;
        }

        public double RenderOrder => 3; // after the game's own screenshot code
        public int RenderRange => 0;

        public ClaudeChatClient(ICoreClientAPI capi, string exportRoot)
        {
            this.capi = capi;
            root = Path.Combine(exportRoot, "claude");
            Directory.CreateDirectory(Path.Combine(root, "messages"));
            Directory.CreateDirectory(Path.Combine(root, "replies", "shown"));

            capi.Logger.EntryAdded += OnLogEntry;
            capi.Event.RegisterRenderer(this, EnumRenderStage.Done, "debugexport-claude");
            capi.ChatCommands.Create("claude")
                .WithDescription("Send Claude a message with a screenshot and what you are looking at: .claude this river looks wrong")
                .WithArgs(capi.ChatCommands.Parsers.OptionalAll("message"))
                .HandleWith(OnCommand);
        }

        private TextCommandResult OnCommand(TextCommandCallingArgs args)
        {
            string text = (args[0] as string)?.Trim();
            if (string.IsNullOrEmpty(text))
            {
                return TextCommandResult.Success((ClaudeIsThere(out string state) ? "Claude is " + state + "." : "Claude isn't connected right now.")
                    + " Type .claude and your message. A screenshot and what you are looking at go with it.");
            }
            if (pending != null) return TextCommandResult.Error("The last message is still being sent, try again in a second.");

            // A few frames later the chat box has closed and is not in the picture.
            pending = new Pending { Id = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"), Text = text, FramesLeft = 4 };
            string note = ClaudeIsThere(out string st)
                ? (st == "working" ? " (Claude is still on something, this is next)" : "")
                : " (Claude isn't connected, the message waits until it is)";
            // Shown directly: a command result would go through the translation lookup first.
            capi.ShowChatMessage("<strong>You to Claude:</strong> " + Escape(text) + note);
            return new TextCommandResult { Status = EnumCommandStatus.Success };
        }

        public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
        {
            frameMs += (deltaTime * 1000f - frameMs) * 0.05f;

            if (pending != null && --pending.FramesLeft <= 0)
            {
                Pending p = pending;
                pending = null;
                try { Send(p); }
                catch (Exception e)
                {
                    capi.Logger.Error("Debug Export: message to Claude failed: " + e);
                    capi.ShowChatMessage("Could not send that to Claude: " + Escape(e.Message));
                }
            }

            long now = Environment.TickCount64;
            if (now < nextPollAt) return;
            nextPollAt = now + PollMs;
            try { ShowReplies(); pollFailed = false; }
            catch (Exception e)
            {
                if (!pollFailed) capi.Logger.Warning("Debug Export: reading Claude's replies failed: " + e.Message);
                pollFailed = true;
            }
        }

        // ---- sending ----

        private void Send(Pending p)
        {
            JObject message = Describe(p);
            SKBitmap picture = null;
            string pictureError = null;
            try { picture = GrabScreen(); } catch (Exception e) { pictureError = e.Message; }

            BlockPos pos = capi.World.Player.CurrentBlockSelection?.Position?.Copy();
            long entityId = capi.World.Player.CurrentEntitySelection?.Entity?.EntityId ?? 0;
            Task<JObject> server = ClaudeChatServer.Ask(capi.World.Player.PlayerUID, pos, entityId);

            // Shrinking and saving the picture takes a while, so it happens off the render thread.
            Task.Run(() =>
            {
                try
                {
                    string final = Path.Combine(root, "messages", p.Id);
                    string building = Path.Combine(root, "building", p.Id);
                    Directory.CreateDirectory(building);

                    if (picture != null)
                    {
                        try { SavePicture(picture, Path.Combine(building, "screen.jpg")); }
                        catch (Exception e) { pictureError = e.Message; }
                    }
                    message["screenshot"] = pictureError == null ? "screen.jpg" : "failed: " + pictureError;

                    if (server == null) message["server"] = "not available (not single player)";
                    else if (!server.Wait(5000)) message["server"] = "no answer in 5 seconds (game paused?)";
                    else
                    {
                        File.WriteAllText(Path.Combine(building, "server.json"), server.Result.ToString(Formatting.Indented), new UTF8Encoding(false));
                        message["server"] = "server.json";
                    }

                    File.WriteAllText(Path.Combine(building, "message.json"), message.ToString(Formatting.Indented), new UTF8Encoding(false));
                    Directory.Move(building, final);
                }
                catch (Exception e)
                {
                    capi.Event.EnqueueMainThreadTask(() =>
                    {
                        capi.Logger.Error("Debug Export: message to Claude failed: " + e);
                        capi.ShowChatMessage("Could not send that to Claude: " + Escape(e.Message));
                    }, "debugexport-claude-failed");
                }
            });
        }

        private JObject Describe(Pending p)
        {
            IClientPlayer player = capi.World.Player;
            EntityPlayer entity = player.Entity;
            Vec3d at = entity.Pos.XYZ;
            BlockPos feet = entity.Pos.AsBlockPos;
            var spawn = capi.World.DefaultSpawnPosition;

            var o = new JObject
            {
                ["id"] = p.Id,
                ["text"] = p.Text,
                ["sentAt"] = DateTime.Now.ToString("s"),
                ["player"] = player.PlayerName,
                ["gameVersion"] = GameVersion.LongGameVersion,
            };
            Try(o, "position", () => new JObject
            {
                ["shownInGame"] = $"{Math.Round(at.X - spawn.X, 1)}, {Math.Round(at.Y, 1)}, {Math.Round(at.Z - spawn.Z, 1)}",
                ["absolute"] = $"{Math.Round(at.X, 2)}, {Math.Round(at.Y, 2)}, {Math.Round(at.Z, 2)}",
                ["yawDegrees"] = Math.Round(entity.Pos.Yaw * GameMath.RAD2DEG, 1),
                ["pitchDegrees"] = Math.Round(entity.Pos.Pitch * GameMath.RAD2DEG, 1),
                ["looksTowards"] = LooksTowards(entity.Pos.GetViewVector()),
                ["motion"] = $"{entity.Pos.Motion.X:0.###}, {entity.Pos.Motion.Y:0.###}, {entity.Pos.Motion.Z:0.###}",
                ["onGround"] = entity.OnGround,
                ["swimming"] = entity.Swimming,
                ["ridingOn"] = entity.MountedOn?.Entity?.Code?.ToString(),
            });
            Try(o, "lookingAt", () => LookingAt(player));
            Try(o, "surroundings", () => new JObject
            {
                ["atFeet"] = BlocksAt(feet),
                ["belowFeet"] = BlocksAt(feet.DownCopy()),
                ["lightLevel"] = capi.World.BlockAccessor.GetLightLevel(feet, EnumLightLevelType.MaxLight),
                ["terrainHeight"] = capi.World.BlockAccessor.GetTerrainMapheightAt(feet),
            });
            Try(o, "timeAndClimate", () =>
            {
                var cal = capi.World.Calendar;
                ClimateCondition c = capi.World.BlockAccessor.GetClimateAt(feet, EnumGetClimateMode.NowValues, cal.TotalDays);
                return new JObject
                {
                    ["date"] = cal.PrettyDate(),
                    ["season"] = cal.GetSeason(feet).ToString(),
                    ["temperature"] = c == null ? null : Math.Round(c.Temperature, 1),
                    ["rainfallNow"] = c == null ? null : Math.Round(c.Rainfall, 2),
                    ["fertility"] = c == null ? null : Math.Round(c.Fertility, 2),
                    ["forest"] = c == null ? null : Math.Round(c.ForestDensity, 2),
                };
            });
            Try(o, "hands", () => new JObject
            {
                ["right"] = Stack(player.InventoryManager.ActiveHotbarSlot),
                ["left"] = Stack(entity.LeftHandItemSlot),
                ["gameMode"] = player.WorldData.CurrentGameMode.ToString(),
            });
            Try(o, "openWindows", () => new JArray(capi.Gui.OpenedGuis.Where(g => g.DialogType == EnumDialogType.Dialog).Select(g => g.GetType().FullName)));
            Try(o, "performance", () => new JObject
            {
                ["fps"] = Math.Round(1000.0 / Math.Max(0.1, frameMs)),
                ["viewDistance"] = player.WorldData.DesiredViewDistance,
                ["window"] = capi.Render.FrameWidth + "x" + capi.Render.FrameHeight,
            });
            lock (problems) o["recentClientProblems"] = new JArray(problems);
            Try(o, "mods", () => new JArray(capi.ModLoader.Mods.Select(m => m.Info?.ModID + "@" + m.Info?.Version)));
            return o;
        }

        private JToken LookingAt(IClientPlayer player)
        {
            EntitySelection es = player.CurrentEntitySelection;
            if (es?.Entity != null)
            {
                Entity e = es.Entity;
                return new JObject
                {
                    ["entity"] = e.Code?.ToString(),
                    ["name"] = e.GetName(),
                    ["entityId"] = e.EntityId,
                    ["absolute"] = $"{e.Pos.X:0.##}, {e.Pos.Y:0.##}, {e.Pos.Z:0.##}",
                };
            }
            BlockSelection bs = player.CurrentBlockSelection;
            if (bs?.Position == null) return "nothing within reach";
            JObject o = BlocksAt(bs.Position);
            o["name"] = bs.Position == null ? null : capi.World.BlockAccessor.GetBlock(bs.Position).GetPlacedBlockName(capi.World, bs.Position);
            o["face"] = bs.Face?.Code;
            return o;
        }

        private JObject BlocksAt(BlockPos pos)
        {
            IBlockAccessor ba = capi.World.BlockAccessor;
            Block fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);
            return new JObject
            {
                ["block"] = ba.GetBlock(pos, BlockLayersAccess.Solid)?.Code?.ToString(),
                ["fluid"] = fluid == null || fluid.BlockId == 0 ? null : fluid.Code?.ToString(),
                ["absolute"] = $"{pos.X}, {pos.Y}, {pos.Z}",
            };
        }

        private static string LooksTowards(Vec3f v)
        {
            if (v.Y > 0.85) return "up";
            if (v.Y < -0.85) return "down";
            // North is -Z, east is +X.
            string ns = v.Z < -0.38 ? "north" : v.Z > 0.38 ? "south" : "";
            string ew = v.X > 0.38 ? "east" : v.X < -0.38 ? "west" : "";
            return (ns + ew).Length == 0 ? BlockFacing.FromVector(v.X, 0, v.Z)?.Code : ns + ew;
        }

        private static string Stack(ItemSlot slot) => slot?.Itemstack == null ? null : slot.Itemstack.StackSize + "x " + slot.Itemstack.Collectible.Code;

        private static void Try(JObject o, string key, Func<JToken> read)
        {
            try { o[key] = read(); } catch (Exception e) { o[key] = "could not read: " + e.Message; }
        }

        // ---- screenshot ----

        /// <summary>The finished frame, windows and HUD included, as it is about to be shown.</summary>
        private SKBitmap GrabScreen()
        {
            int w = capi.Render.FrameWidth, h = capi.Render.FrameHeight;
            if (w <= 0 || h <= 0) throw new InvalidOperationException("the window is minimized");
            var bmp = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
            int before = GL.GetInteger(GetPName.ReadFramebufferBinding);
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, 0);
            GL.ReadPixels(0, 0, w, h, PixelFormat.Bgra, PixelType.UnsignedByte, bmp.GetPixels());
            GL.BindFramebuffer(FramebufferTarget.ReadFramebuffer, before);
            return bmp;
        }

        private static void SavePicture(SKBitmap raw, string path)
        {
            using (raw)
            {
                float scale = Math.Min(1f, MaxPictureWidth / (float)raw.Width);
                int w = Math.Max(1, (int)(raw.Width * scale)), h = Math.Max(1, (int)(raw.Height * scale));
                using var picture = new SKBitmap(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Opaque));
                using (var canvas = new SKCanvas(picture))
                using (var image = SKImage.FromBitmap(raw))
                {
                    // OpenGL's first row is the bottom one.
                    canvas.Scale(1, -1, 0, h / 2f);
                    canvas.DrawImage(image, new SKRect(0, 0, w, h), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
                }
                using var data = picture.Encode(SKEncodedImageFormat.Jpeg, 88);
                using var file = File.Create(path);
                data.SaveTo(file);
            }
        }

        // ---- replies ----

        private void ShowReplies()
        {
            string dir = Path.Combine(root, "replies");
            foreach (string file in Directory.GetFiles(dir, "*.txt").OrderBy(f => f, StringComparer.Ordinal))
            {
                string name = Path.GetFileName(file);
                string text;
                try { text = File.ReadAllText(file); } catch (IOException) { continue; } // still being written
                if (shown.Add(name + "|" + text.GetHashCode()))
                {
                    capi.ShowChatMessage("<strong>Claude:</strong> " + Escape(text.Trim()));
                }
                try { File.Move(file, Path.Combine(dir, "shown", name), true); } catch (IOException) { }
            }
        }

        private bool ClaudeIsThere(out string state)
        {
            state = null;
            try
            {
                string file = Path.Combine(root, "listener.json");
                if (!File.Exists(file)) return false;
                double age = (DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalSeconds;
                bool working = (string)JObject.Parse(File.ReadAllText(file))["state"] == "working";
                state = working ? "working" : "listening";
                return working ? age < WorkingMinutes * 60 : age < ListeningSeconds;
            }
            catch { return false; }
        }

        /// <summary>Chat text is VTML; show angle brackets as plain characters.</summary>
        private static string Escape(string text) => text?.Replace("<", "&lt;").Replace(">", "&gt;");

        private void OnLogEntry(EnumLogType type, string message, object[] args)
        {
            if (type != EnumLogType.Warning && type != EnumLogType.Error && type != EnumLogType.Fatal) return;
            string text;
            try { text = args == null || args.Length == 0 ? message : string.Format(message, args); } catch { text = message; }
            if (text != null && text.Length > 1500) text = text.Substring(0, 1500) + "...";
            lock (problems)
            {
                problems.AddLast($"{DateTime.Now:HH:mm:ss} [{type}] {text}");
                if (problems.Count > MaxProblems) problems.RemoveFirst();
            }
        }

        public void Dispose()
        {
            capi.Logger.EntryAdded -= OnLogEntry;
        }
    }

    /// <summary>
    /// The server's view of what the player looks at (block entity state, river speed, networks) and its
    /// recent errors. In single player client and server share one process, so this is a plain static call.
    /// </summary>
    public class ClaudeChatServer
    {
        private static volatile ClaudeChatServer instance;

        private readonly ICoreServerAPI sapi;
        private readonly InspectExporter inspect;
        private readonly LogExporter logs;

        public ClaudeChatServer(ICoreServerAPI sapi, InspectExporter inspect, LogExporter logs)
        {
            this.sapi = sapi;
            this.inspect = inspect;
            this.logs = logs;
            instance = this;
        }

        public void Stop()
        {
            if (instance == this) instance = null;
        }

        /// <summary>Null when the server is not in this process.</summary>
        public static Task<JObject> Ask(string playerUid, BlockPos lookPos, long entityId)
        {
            ClaudeChatServer s = instance;
            if (s == null) return null;
            var done = new TaskCompletionSource<JObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            s.sapi.Event.EnqueueMainThreadTask(() =>
            {
                try { done.TrySetResult(s.Describe(playerUid, lookPos, entityId)); }
                catch (Exception e) { done.TrySetResult(new JObject { ["error"] = e.ToString() }); }
            }, "debugexport-claude");
            return done.Task;
        }

        public JObject Describe(string playerUid, BlockPos lookPos, long entityId)
        {
            var dumper = new Dumper { MaxDepth = 4, MaxItems = 300 };
            var o = new JObject { ["recentServerProblems"] = new JArray(logs.LastProblems(40)) };
            IPlayer player = playerUid == null ? null : sapi.World.PlayerByUid(playerUid);
            if (player?.Entity != null) o["atFeet"] = inspect.DescribeBlock(player.Entity.Pos.AsBlockPos, dumper);
            Entity entity = entityId == 0 ? null : sapi.World.GetEntityById(entityId);
            if (entity != null) o["lookingAtEntity"] = inspect.DescribeEntity(entity, dumper);
            else if (lookPos != null) o["lookingAtBlock"] = inspect.DescribeBlock(lookPos, dumper);
            return o;
        }
    }
}
