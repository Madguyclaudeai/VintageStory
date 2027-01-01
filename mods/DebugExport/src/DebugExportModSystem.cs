using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;

namespace DebugExport
{
    public class DebugExportConfig
    {
        /// <summary>Folder to write into. Empty: "Debug exports" next to GameFiles, else the game data folder.</summary>
        public string ExportPath = "";
        /// <summary>Export registries, recipes, mods and logs once the world is running.</summary>
        public bool AutoExportOnStart = true;
        /// <summary>Export mods and logs again when the server shuts down (catches errors from the session).</summary>
        public bool ExportLogsOnShutdown = true;
        /// <summary>Run command scripts dropped into the inbox folder (see inbox/README.txt).</summary>
        public bool EnableCommandInbox = true;
        /// <summary>Always append server ticks slower than this to perf/spikes.csv (0 turns it off).</summary>
        public int SpikeWatchMs = 250;
    }

    public class DebugExportModSystem : ModSystem
    {
        private ICoreServerAPI sapi;
        private DebugExportConfig config;
        private ExportFiles files;
        private RegistryExporter registry;
        private WorldExporter world;
        private InspectExporter inspect;
        private LogExporter logs;
        private Recorder recorder;
        private CommandInbox inbox;
        private PerfMonitor perf;
        private ClientPerf clientPerf;
        private TravelCommands travel;
        private TestPanelClient panel;
        private ClaudeChatClient claude;
        private ClaudeChatServer claudeServer;

        public override bool ShouldLoad(EnumAppSide forSide) => true;

        public override void StartClientSide(Vintagestory.API.Client.ICoreClientAPI capi)
        {
            clientPerf = new ClientPerf(capi);
            capi.Event.RegisterRenderer(clientPerf, Vintagestory.API.Client.EnumRenderStage.Before, "debugexport-perf");
            panel = new TestPanelClient(capi);

            // Same folder as the server side's exports, also when this game is only a client.
            string path = "";
            try { path = capi.LoadModConfig<DebugExportConfig>("debugexport.json")?.ExportPath; } catch { }
            try { claude = new ClaudeChatClient(capi, new ExportFiles(path).Root); }
            catch (Exception e) { Mod.Logger.Error("Chat with Claude is off: " + e); }
        }

        public override double ExecuteOrder() => 0; // start early so the log hook sees as much as possible

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            try { config = api.LoadModConfig<DebugExportConfig>("debugexport.json"); } catch { }
            if (config == null) config = new DebugExportConfig();
            api.StoreModConfig(config, "debugexport.json");

            files = new ExportFiles(config.ExportPath);
            registry = new RegistryExporter(api, files);
            world = new WorldExporter(api, files);
            inspect = new InspectExporter(api, files, registry);
            logs = new LogExporter(api, files);
            recorder = new Recorder(api, files);
            perf = new PerfMonitor(api, files, config.SpikeWatchMs);
            travel = new TravelCommands(api);
            claudeServer = new ClaudeChatServer(api, inspect, logs);
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () => perf.StartWatching());
            if (config.EnableCommandInbox)
            {
                inbox = new CommandInbox(api, files, recorder, Mod.Logger);
                api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () => inbox.Start());
            }
            Mod.Logger.Notification("Debug exports go to " + files.Root);

            if (config.AutoExportOnStart)
            {
                api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, () =>
                {
                    Safe("registries", () => registry.Run(true));
                    Safe("logs", () => logs.Run());
                });
            }
            if (config.ExportLogsOnShutdown)
            {
                api.Event.ServerRunPhase(EnumServerRunPhase.Shutdown, () => Safe("logs", () => logs.Run()));
            }
            api.Event.ServerRunPhase(EnumServerRunPhase.Shutdown, () =>
            {
                inbox?.Stop();
                perf.StopWatching();
                recorder.StopAllQuietly();
            });

            RegisterCommands();
        }

        public override void Dispose()
        {
            clientPerf?.Dispose();
            claude?.Dispose();
            claudeServer?.Stop();
            logs?.Dispose();
        }

        private string Safe(string what, System.Func<string> action)
        {
            try
            {
                string msg = action();
                Mod.Logger.Notification("Exported " + what + ": " + msg);
                WriteIndex(what, msg);
                return msg;
            }
            catch (Exception e)
            {
                Mod.Logger.Error("Export of " + what + " failed: " + e);
                return "failed: " + e.Message;
            }
        }

        /// <summary>index.json in the export root lists the last run of each export.</summary>
        private void WriteIndex(string what, string msg)
        {
            JObject index;
            try { index = JObject.Parse(File.ReadAllText(files.PathFor("index.json"))); } catch { index = new JObject(); }
            index["root"] = files.Root;
            index["gameVersion"] = Vintagestory.API.Config.GameVersion.LongGameVersion;
            index["world"] = sapi.World.SavegameIdentifier;
            index[what] = new JObject { ["at"] = DateTime.Now.ToString("s"), ["result"] = msg };
            files.WriteJson("index.json", index);
        }

        private TextCommandResult Reply(string what, System.Func<string> action)
        {
            string msg = Safe(what, action);
            return msg.StartsWith("failed:") ? TextCommandResult.Error(ChatSafe(what + " " + msg)) : TextCommandResult.Success(ChatSafe(what + ": " + msg));
        }

        /// <summary>Chat text is parsed as VTML, so angle brackets (from exception messages, for example) would break it.</summary>
        public static string ChatSafe(string text) => text?.Replace('<', '(').Replace('>', ')');

        private void RegisterCommands()
        {
            var p = sapi.ChatCommands.Parsers;
            sapi.ChatCommands.Create("dbx")
                .WithDescription("Debug exports: write game data to the Debug exports folder")
                .RequiresPrivilege(Privilege.controlserver)
                .HandleWith(_ => TextCommandResult.Success("Exports go to " + files.Root + ". Subcommands: all, registries, logs, look, inspect, entities, record, perf, go, goto, back, forward, up, heal, climate, chunks, region, find"))

                .BeginSubCommand("registries")
                    .WithDescription("Every block, item, entity type and recipe as loaded (after patches)")
                    .HandleWith(_ => Reply("registries", () => registry.Run(true)))
                .EndSubCommand()

                .BeginSubCommand("logs")
                    .WithDescription("Mod list, start-up timing, warnings/errors and copies of the game logs")
                    .HandleWith(_ => Reply("logs", () => logs.Run()))
                .EndSubCommand()

                .BeginSubCommand("look")
                    .WithDescription("The block (with block entity and mechanical network) or entity you are looking at")
                    .RequiresPlayer()
                    .HandleWith(args =>
                    {
                        try { var r = inspect.Look(args.Caller.Player as IServerPlayer); r.StatusMessage = ChatSafe(r.StatusMessage); return r; }
                        catch (Exception e) { Mod.Logger.Error(e.ToString()); return TextCommandResult.Error(ChatSafe("look failed: " + e.Message)); }
                    })
                .EndSubCommand()

                .BeginSubCommand("inspect")
                    .WithDescription("Like look, for a position: /dbx inspect =X =Y =Z (absolute), ~ ~-1 ~ (relative to you)")
                    .WithArgs(p.WorldPosition("pos"))
                    .HandleWith(args =>
                    {
                        try { var r = inspect.InspectAt(((Vintagestory.API.MathTools.Vec3d)args[0]).AsBlockPos); r.StatusMessage = ChatSafe(r.StatusMessage); return r; }
                        catch (Exception e) { Mod.Logger.Error(e.ToString()); return TextCommandResult.Error(ChatSafe("inspect failed: " + e.Message)); }
                    })
                .EndSubCommand()

                .BeginSubCommand("entities")
                    .WithDescription("List entities near you with their ids, nearest first")
                    .RequiresPlayer()
                    .WithArgs(p.OptionalIntRange("radius", 1, 256, 32))
                    .HandleWith(args => Reply("entities", () => inspect.ListEntities(args.Caller.Entity.Pos.XYZ, (int)args[0])))
                .EndSubCommand()

                .BeginSubCommand("record")
                    .WithDescription("Sample a block or entity over time to recordings/*.csv")
                    .BeginSubCommand("block")
                        .WithDescription("/dbx record block <pos> [seconds=30] [intervalMs=100]: block entity, behaviors and mechanical network")
                        .WithArgs(p.WorldPosition("pos"), p.OptionalDouble("seconds", 30), p.OptionalIntRange("intervalMs", 10, 60000, 100))
                        .HandleWith(args => Reply("record", () => recorder.StartBlock(((Vintagestory.API.MathTools.Vec3d)args[0]).AsBlockPos, (double)args[1], (int)args[2])))
                    .EndSubCommand()
                    .BeginSubCommand("entity")
                        .WithDescription("/dbx record entity <selector> [seconds=30] [intervalMs=100]: position, motion, speed; selector like e[type=boat,range=20] or s for yourself")
                        .WithArgs(p.Entities("target"), p.OptionalDouble("seconds", 30), p.OptionalIntRange("intervalMs", 10, 60000, 100))
                        .HandleWith(args =>
                        {
                            var targets = (args[0] as Entity[]) ?? Array.Empty<Entity>();
                            if (targets.Length == 0) return TextCommandResult.Error("No entity matches");
                            return Reply("record", () => string.Join("\n", targets.Take(10).Select(e => recorder.StartEntity(e, (double)args[1], (int)args[2]))));
                        })
                    .EndSubCommand()
                    .BeginSubCommand("look")
                        .WithDescription("/dbx record look [seconds=30] [intervalMs=100]: the block or entity you look at")
                        .RequiresPlayer()
                        .WithArgs(p.OptionalDouble("seconds", 30), p.OptionalIntRange("intervalMs", 10, 60000, 100))
                        .HandleWith(args =>
                        {
                            var player = args.Caller.Player;
                            if (player.CurrentEntitySelection?.Entity != null)
                                return Reply("record", () => recorder.StartEntity(player.CurrentEntitySelection.Entity, (double)args[0], (int)args[1]));
                            if (player.CurrentBlockSelection?.Position != null)
                                return Reply("record", () => recorder.StartBlock(player.CurrentBlockSelection.Position, (double)args[0], (int)args[1]));
                            return TextCommandResult.Error("Look at a block or an entity first");
                        })
                    .EndSubCommand()
                    .BeginSubCommand("stop")
                        .WithDescription("/dbx record stop [name|all]: finish recordings now and write them")
                        .WithArgs(p.OptionalWord("name"))
                        .HandleWith(args => Reply("record stop", () => recorder.Stop(args[0] as string)))
                    .EndSubCommand()
                    .BeginSubCommand("list")
                        .WithDescription("Active recordings")
                        .HandleWith(_ => TextCommandResult.Success(recorder.ActiveCount == 0 ? "No active recordings" : string.Join(", ", recorder.ActiveNames)))
                    .EndSubCommand()
                .EndSubCommand()

                .BeginSubCommand("perf")
                    .WithDescription("Performance monitor: /dbx perf (60 s), /dbx perf start [seconds] [intervalMs] [spikeMs], stop, snapshot")
                    .HandleWith(_ => Reply("perf", () => perf.Start(60, 1000, 100)))
                    .BeginSubCommand("start")
                        .WithDescription("/dbx perf start [seconds=60] [intervalMs=1000] [spikeMs=100]: TPS, tick times, lag spikes, CPU, memory, GC, loaded counts, and client FPS in single player")
                        .WithArgs(p.OptionalDouble("seconds", 60), p.OptionalIntRange("intervalMs", 100, 60000, 1000), p.OptionalIntRange("spikeMs", 1, 60000, 100))
                        .HandleWith(args => Reply("perf", () => perf.Start((double)args[0], (int)args[1], (int)args[2])))
                    .EndSubCommand()
                    .BeginSubCommand("stop")
                        .WithDescription("Finish the perf run now and write it")
                        .HandleWith(_ => Reply("perf", () => perf.Stop()))
                    .EndSubCommand()
                    .BeginSubCommand("snapshot")
                        .WithDescription("Counts of loaded chunks, entities and block entities by type")
                        .HandleWith(_ => Reply("perf snapshot", () => perf.WriteSnapshot()))
                    .EndSubCommand()
                .EndSubCommand()

                .BeginSubCommand("go")
                    .WithDescription("/dbx go X Z: stand on the ground there (X Z as the game shows them, =X =Z absolute), loading the land first")
                    .RequiresPlayer()
                    .WithArgs(p.WorldPosition2D("pos"))
                    .HandleWith(args =>
                    {
                        var v = (Vintagestory.API.MathTools.Vec2i)args[0];
                        return travel.GoSurface(args.Caller.Player as IServerPlayer, v.X + 0.5, v.Y + 0.5);
                    })
                .EndSubCommand()
                .BeginSubCommand("goto")
                    .WithDescription("/dbx goto X Y Z: exact teleport (like /tp) that /dbx back can undo")
                    .RequiresPlayer()
                    .WithArgs(p.WorldPosition("pos"))
                    .HandleWith(args => travel.GoExact(args.Caller.Player as IServerPlayer, (Vintagestory.API.MathTools.Vec3d)args[0]))
                .EndSubCommand()
                .BeginSubCommand("back")
                    .WithDescription("Return to where you were before the last /dbx teleport")
                    .RequiresPlayer()
                    .HandleWith(args => travel.Back(args.Caller.Player as IServerPlayer))
                .EndSubCommand()
                .BeginSubCommand("forward")
                    .WithDescription("/dbx forward [blocks=100]: land on the ground that far in the direction you look")
                    .RequiresPlayer()
                    .WithArgs(p.OptionalIntRange("blocks", 1, 1000000, 100))
                    .HandleWith(args => travel.Forward(args.Caller.Player as IServerPlayer, (int)args[0]))
                .EndSubCommand()
                .BeginSubCommand("up")
                    .WithDescription("Go up to the surface above you (out of caves)")
                    .RequiresPlayer()
                    .HandleWith(args => travel.Up(args.Caller.Player as IServerPlayer))
                .EndSubCommand()
                .BeginSubCommand("heal")
                    .WithDescription("Full health and food, normal body temperature and temporal stability, fire out")
                    .RequiresPlayer()
                    .HandleWith(args => travel.Heal(args.Caller.Player as IServerPlayer))
                .EndSubCommand()

                .BeginSubCommand("climate")
                    .WithDescription("Terrain height, surface blocks and climate per column around you")
                    .RequiresPlayer()
                    .WithArgs(p.OptionalIntRange("radius", 1, 1024, 128), p.OptionalIntRange("step", 1, 64, 4))
                    .HandleWith(args => Reply("climate", () => world.Climate(args.Caller.Entity.Pos.AsBlockPos, (int)args[0], (int)args[1])))
                .EndSubCommand()

                .BeginSubCommand("chunks")
                    .WithDescription("Block counts, every fluid block and height maps of the chunk columns around you")
                    .RequiresPlayer()
                    .WithArgs(p.OptionalIntRange("chunkRadius", 0, 4, 0))
                    .HandleWith(args => Reply("chunks", () => world.Chunks(args.Caller.Entity.Pos.AsBlockPos, (int)args[0])))
                .EndSubCommand()

                .BeginSubCommand("region")
                    .WithDescription("Worldgen maps of the map region you are in")
                    .RequiresPlayer()
                    .HandleWith(args => Reply("region", () => world.Region(args.Caller.Entity.Pos.AsBlockPos)))
                .EndSubCommand()

                .BeginSubCommand("find")
                    .WithDescription("Full reflection dump of blocks/items matching a code, wildcards allowed (e.g. game:waterwheel-*)")
                    .WithArgs(p.Word("code"))
                    .HandleWith(args => Reply("find", () => Find((string)args[0])))
                .EndSubCommand()

                .BeginSubCommand("all")
                    .WithDescription("registries + logs, plus look, climate, chunks and region when run by a player")
                    .HandleWith(args =>
                    {
                        var parts = new System.Collections.Generic.List<string>
                        {
                            "registries: " + Safe("registries", () => registry.Run(true)),
                            "logs: " + Safe("logs", () => logs.Run())
                        };
                        if (args.Caller.Player is IServerPlayer player)
                        {
                            var pos = player.Entity.Pos.AsBlockPos;
                            parts.Add("climate: " + Safe("climate", () => world.Climate(pos, 128, 4)));
                            parts.Add("chunks: " + Safe("chunks", () => world.Chunks(pos, 0)));
                            parts.Add("region: " + Safe("region", () => world.Region(pos)));
                            if (player.CurrentBlockSelection != null || player.CurrentEntitySelection != null)
                                parts.Add("look: " + inspect.Look(player).StatusMessage);
                        }
                        return TextCommandResult.Success(ChatSafe(string.Join("\n", parts)));
                    })
                .EndSubCommand();
        }

        private string Find(string code)
        {
            var loc = new AssetLocation(code);
            var matches = sapi.World.SearchBlocks(loc).Cast<CollectibleObject>()
                .Concat(sapi.World.SearchItems(loc)).ToArray();
            if (matches.Length == 0) return "nothing matches " + code;

            var dumper = new Dumper { MaxDepth = 3, MaxItems = 200 };
            var arr = new JArray();
            foreach (var obj in matches.Take(200))
            {
                var o = new JObject { ["summary"] = registry.Describe(obj), ["reflection"] = dumper.Dump(obj) };
                arr.Add(o);
            }
            string safe = Regex.Replace(code, @"[^A-Za-z0-9_\-]+", "_");
            string name = "find/" + safe + "_" + ExportFiles.Stamp() + ".json";
            files.WriteJson(name, arr);
            return $"{matches.Length} matches" + (matches.Length > 200 ? " (first 200 written)" : "") + ", written to " + name;
        }
    }
}
