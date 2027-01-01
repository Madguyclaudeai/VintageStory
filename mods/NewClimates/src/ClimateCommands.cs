using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using NewClimates.Features;
using NewClimates.Regions;
using NewClimates.Terrain;
using OverhaulCore;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace NewClimates
{
    static class ClimateCommands
    {
        public static void Register(ICoreServerAPI api, ClimateWorldgen gen)
        {
            var p = api.ChatCommands.Parsers;
            api.ChatCommands.Create("climates")
                .WithDescription("New Climates: look up, find and check regions")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSub("here").WithDescription("Which climate is here, or at x z")
                    .WithArgs(p.OptionalInt("x"), p.OptionalInt("z")).HandleWith(a => Ready(gen) ?? Here(api, gen, a)).EndSub()
                .BeginSub("list").WithDescription("All climates and how common they are around here").HandleWith(a => Ready(gen) ?? List(api, gen, a)).EndSub()
                .BeginSub("find").WithDescription("The nearest region of a climate, or the nearest volcano, crater or gianttree")
                    .WithArgs(p.Word("climate")).HandleWith(a => Ready(gen) ?? Find(api, gen, a, false)).EndSub()
                .BeginSub("go").WithDescription("Travel to the nearest region of a climate")
                    .WithArgs(p.Word("climate")).HandleWith(a => Ready(gen) ?? Find(api, gen, a, true)).EndSub()
                .BeginSub("map").WithDescription("Write a map of the regions around here as a picture")
                    .WithArgs(p.OptionalInt("radius", 12000)).HandleWith(a => Ready(gen) ?? Map(api, gen, a)).EndSub()
                .BeginSub("stats").WithDescription("Generation time, errors and what was placed").HandleWith(a => Stats(api, gen)).EndSub()
                .BeginSub("test").WithDescription("Generate the nearest region of each climate and check it (slow)")
                    .WithArgs(p.OptionalWord("climate, lone, creatures or x,z")).HandleWith(a => Ready(gen) ?? Test(api, gen, a)).EndSub();
        }

        static IChatCommand BeginSub(this IChatCommand c, string name) => c.BeginSubCommand(name);
        static IChatCommand EndSub(this IChatCommand c) => c.EndSubCommand();
        static TextCommandResult Ready(ClimateWorldgen gen) => gen.EnsureReady() ? null : TextCommandResult.Error("The world generator isn't ready yet.");

        static (double x, double z) Origin(ICoreServerAPI api, TextCommandCallingArgs a)
        {
            var e = a.Caller.Entity;
            return e != null ? (e.Pos.X, e.Pos.Z) : (api.WorldManager.MapSizeX / 2.0, api.WorldManager.MapSizeZ / 2.0);
        }

        static string Show(ICoreServerAPI api, double x, double z)
            => $"{(int)x - api.WorldManager.MapSizeX / 2}, {(int)z - api.WorldManager.MapSizeZ / 2}";

        static TextCommandResult Here(ICoreServerAPI api, ClimateWorldgen gen, TextCommandCallingArgs a)
        {
            var (x, z) = Origin(api, a);
            if (!a.Parsers[0].IsMissing && !a.Parsers[1].IsMissing) { x = (int)a[0] + api.WorldManager.MapSizeX / 2.0; z = (int)a[1] + api.WorldManager.MapSizeZ / 2.0; }
            var hit = gen.Regions.At(x, z);
            var c = hit.Cell;
            string text = hit.Def == null ? "The game's own land" : $"{Lang.Get("newclimates:climate-" + hit.Def.Code)} ({hit.Def.Code}), strength {hit.Strength:0.00}";
            return TextCommandResult.Success($"{text}. The land's middle: {c.Base - gen.SeaLevel:0} above sea, relief {c.Relief:0}, {c.Temperature:0} C, rain {c.Rain:0.00}, sea {c.SeaShare:0.00}.");
        }

        static TextCommandResult List(ICoreServerAPI api, ClimateWorldgen gen, TextCommandCallingArgs a)
        {
            var (x, z) = Origin(api, a);
            int ci = (int)(x / gen.Regions.Size), cj = (int)(z / gen.Regions.Size), land = 0;
            var count = gen.Regions.Climates.ToDictionary(d => d.Code, d => 0);
            var fits = gen.Regions.Climates.ToDictionary(d => d.Code, d => 0);
            for (int i = ci - 16; i <= ci + 16; i++)
                for (int j = cj - 16; j <= cj + 16; j++)
                {
                    var c = gen.Regions.CellAt(i, j);
                    if (c.SeaShare < 0.5f) land++;
                    if (c.Def != null) count[c.Def.Code]++;
                    foreach (var d in gen.Regions.Climates) if (gen.Regions.Fits(d, c)) fits[d.Code]++;
                }
            var sb = new StringBuilder($"Regions within {16 * gen.Regions.Size} blocks, of 1089 cells ({land} mostly land), and how many cells would suit each:\n");
            foreach (var d in gen.Regions.Climates.OrderBy(d => d.Group)) sb.AppendLine($"{d.Group} {d.Code}: {count[d.Code]} ({fits[d.Code]} suit)");
            return TextCommandResult.Success(sb.ToString());
        }

        static TextCommandResult Find(ICoreServerAPI api, ClimateWorldgen gen, TextCommandCallingArgs a, bool go)
        {
            var (x, z) = Origin(api, a);
            string code = (string)a[0];
            double tx, tz;
            if (Enum.TryParse(code, true, out LandmarkKind kind))
            {
                var l = gen.Landmarks.FindLone(kind, x, z);
                if (l == null) return TextCommandResult.Error("None within 16000 blocks.");
                tx = l.X; tz = l.Z;
            }
            else
            {
                if (gen.Regions.Climates.All(d => d.Code != code)) return TextCommandResult.Error("Unknown climate. Try: " + string.Join(", ", gen.Regions.Climates.Select(d => d.Code)));
                var c = gen.Regions.Find(code, x, z);
                if (c == null) return TextCommandResult.Error("No such region within " + 40 * gen.Regions.Size + " blocks.");
                tx = c.X; tz = c.Z;
            }
            if (go && a.Caller.Entity != null) a.Caller.Entity.TeleportToDouble(tx, Math.Min(api.WorldManager.MapSizeY - 5, gen.SeaLevel + 90), tz);
            return TextCommandResult.Success($"The nearest {code} is at {Show(api, tx, tz)}.");
        }

        static TextCommandResult Map(ICoreServerAPI api, ClimateWorldgen gen, TextCommandCallingArgs a)
        {
            var (x, z) = Origin(api, a);
            int radius = GameMath.Clamp((int)a[0], 500, 60000);
            const int size = 800;
            var pixels = new byte[size * size * 3];
            for (int j = 0; j < size; j++)
                for (int i = 0; i < size; i++)
                {
                    double px = x + (i / (double)size * 2 - 1) * radius, pz = z + (j / (double)size * 2 - 1) * radius;
                    var hit = gen.Regions.At(px, pz);
                    int rgb = hit.Cell.SeaShare > 0.5f ? 0x3a5a80 : 0x8c9a78;
                    if (hit.Def != null)
                    {
                        int h = hit.Def.Code.GetHashCodeStable();
                        rgb = ColorUtil.HsvToRgb(h % 256, 150 + h / 256 % 100, 150 + h / 65536 % 100);
                    }
                    int at = (j * size + i) * 3;
                    pixels[at] = (byte)(rgb >> 16); pixels[at + 1] = (byte)(rgb >> 8); pixels[at + 2] = (byte)rgb;
                }
            string dir = Path.Combine(GamePaths.DataPath, "newclimates");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, $"regions-{radius}.png");
            File.WriteAllBytes(file, PngWriter.Encode(size, size, pixels));
            return TextCommandResult.Success("Wrote " + file);
        }

        static TextCommandResult Stats(ICoreServerAPI api, ClimateWorldgen gen)
        {
            var f = api.ModLoader.GetModSystem<FeatureWorldgen>();
            var sb = new StringBuilder($"{gen.StatChunks} chunks, {gen.StatChanged} reshaped, {gen.StatErrors} errors, {gen.MsPerChunk:0.0} ms land and {f.MsPerChunk:0.0} ms features per chunk\n");
            foreach (var kv in f.StatPlaced.OrderBy(k => k.Key)) sb.AppendLine($"{kv.Key}: {kv.Value}");
            if (gen.LastError != null) sb.AppendLine(gen.LastError);
            return TextCommandResult.Success(sb.ToString());
        }

        /// <summary>Loads chunks at the middle of the nearest region of each climate and writes what the ground is made of to the log.</summary>
        static TextCommandResult Test(ICoreServerAPI api, ClimateWorldgen gen, TextCommandCallingArgs a)
        {
            string only = a.Parsers[0].IsMissing ? null : (string)a[0];
            if (only == "creatures") return TestCreatures(api, gen);
            var (x, z) = Origin(api, a);
            var jobs = gen.Regions.Climates.Where(d => only == null || d.Code == only).Select(d => (d.Code, Cell: gen.Regions.Find(d.Code, x, z))).ToList();
            if (only == null || only == "lone") foreach (var kind in new[] { LandmarkKind.Volcano, LandmarkKind.Crater, LandmarkKind.GiantTree })
            {
                var l = gen.Landmarks.FindLone(kind, x, z);
                if (l != null) jobs.Add(("lone-" + kind.ToString().ToLowerInvariant() + (kind == LandmarkKind.Volcano ? "-" + l.Top : ""), new RegionMap.Cell { X = l.X, Z = l.Z, Base = l.Ground }));
            }
            // A place such as 1200,-300, to compare the same land with other settings.
            var place = only?.Split(',');
            if (place?.Length == 2 && int.TryParse(place[0], out int px) && int.TryParse(place[1], out int pz))
                jobs.Add(("at" + only.Replace(',', '_'), new RegionMap.Cell { X = px + api.WorldManager.MapSizeX / 2, Z = pz + api.WorldManager.MapSizeZ / 2 }));
            int next = 0;
            void Step()
            {
                if (next >= jobs.Count) { api.Logger.Notification("[newclimates] TEST DONE, {0} errors", gen.StatErrors); return; }
                var (code, cell) = jobs[next++];
                if (cell == null) { api.Logger.Notification("[newclimates] TEST {0}: none found", code); Step(); return; }
                int cx = (int)cell.X / 32, cz = (int)cell.Z / 32, r = code.StartsWith("lone") ? 9 : 5;
                api.WorldManager.LoadChunkColumnPriority(cx - r, cz - r, cx + r, cz + r, new ChunkLoadOptions
                {
                    KeepLoaded = false,
                    OnLoaded = () => api.Event.EnqueueMainThreadTask(() =>
                    {
                        try { Survey.Write(api, gen, code, cell, cx, cz, r); }
                        catch (Exception e) { api.Logger.Error("[newclimates] TEST {0} failed: {1}", code, e); }
                        Step();
                    }, "newclimates-test")
                });
            }
            Step();
            return TextCommandResult.Success($"Testing {jobs.Count} places, see the log.");
        }

        /// <summary>Puts a gator, a hare and frogs in the nearest swamp and writes down what they do, without needing a player.</summary>
        static TextCommandResult TestCreatures(ICoreServerAPI api, ClimateWorldgen gen)
        {
            var (x, z) = (api.WorldManager.MapSizeX / 2.0, api.WorldManager.MapSizeZ / 2.0);
            var cell = gen.Regions.Find("swamp", x, z) ?? gen.Regions.Find("marsh", x, z);
            if (cell == null) return TextCommandResult.Error("No swamp or marsh near.");
            int cx = (int)cell.X / 32, cz = (int)cell.Z / 32;
            api.WorldManager.LoadChunkColumnPriority(cx - 1, cz - 1, cx + 1, cz + 1, new ChunkLoadOptions
            {
                KeepLoaded = true,
                OnLoaded = () => api.Event.EnqueueMainThreadTask(() =>
                {
                    Entity Spawn(string code, double dx)
                    {
                        var type = api.World.GetEntityType(new AssetLocation(code));
                        if (type == null) { api.Logger.Error("[newclimates] TEST no entity {0}", code); return null; }
                        var e = api.World.ClassRegistry.CreateEntity(type);
                        var at = new BlockPos((int)(cell.X + dx), 0, (int)cell.Z);
                        at.Y = api.World.BlockAccessor.GetTerrainMapheightAt(at) + 1;
                        e.Pos.SetPos(at.X + 0.5, at.Y + 0.1, at.Z + 0.5);
                        e.AlwaysActive = true;
                        api.World.SpawnEntity(e);
                        return e;
                    }
                    var all = new List<Entity> { Spawn("newclimates:gator", 0), Spawn("newclimates:frog-green", -9), Spawn("newclimates:frog-golden", -11) };
                    all.RemoveAll(e => e == null);
                    // The server only moves creatures that a player can see, so move these by hand.
                    long moving = api.Event.RegisterGameTickListener(dt =>
                    {
                        foreach (var e in all)
                            foreach (var b in e.SidedProperties.Behaviors)
                                if (b is IPhysicsTickable p) { p.OnPhysicsTick(1 / 30f); p.AfterPhysicsTick(1 / 30f); }
                    }, 33);
                    int ticks = 0;
                    long id = 0;
                    id = api.Event.RegisterGameTickListener(_ =>
                    {
                        ticks++;
                        foreach (var e in all)
                        {
                            var health = e.WatchedAttributes.GetTreeAttribute("health")?.GetFloat("currenthealth");
                            api.Logger.Notification("[newclimates] TEST {0}s {1} '{2}' at {3:0.0},{4:0.0},{5:0.0} health {6} {7}{8}: {9}", ticks * 4, e.Code.Path, e.GetName(), e.Pos.X - x, e.Pos.Y, e.Pos.Z - z, health,
                                e.Alive ? "alive" : "dead", e.FeetInLiquid ? " in water" : "", string.Join(",", e.AnimManager.ActiveAnimationsByAnimCode.Keys));
                        }
                        if (ticks == 8) { var hare = Spawn("game:hare-european-adult-male", 3); if (hare != null) all.Add(hare); }
                        if (ticks < 20) return;
                        api.Event.UnregisterGameTickListener(id);
                        api.Event.UnregisterGameTickListener(moving);
                        foreach (var e in all) e.Die(EnumDespawnReason.Removed);
                        api.Logger.Notification("[newclimates] TEST DONE, creatures");
                    }, 4000);
                }, "newclimates-test")
            });
            return TextCommandResult.Success("Watching creatures for 80 seconds, see the log.");
        }
    }
}
