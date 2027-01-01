using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace CavesOverhaul.Worldgen
{
    /// <summary>/caves near [kind] and /caves stats.</summary>
    public class CaveCommands : ModSystem
    {
        ICoreServerAPI sapi;
        CaveWorldgen gen;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            gen = api.ModLoader.GetModSystem<CaveWorldgen>();
            var p = api.ChatCommands.Parsers;
            api.ChatCommands.Create("caves").WithDescription("Caves Overhaul").RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("near").WithDescription("Lists the nearest planned caves, explored or not")
                    .WithArgs(p.OptionalWord("kind"), p.OptionalInt("radius", 1500)).HandleWith(Near).EndSubCommand()
                .BeginSubCommand("stats").WithDescription("What cave generation has done since the server started").HandleWith(Stats).EndSubCommand();
        }

        TextCommandResult Near(TextCommandCallingArgs args)
        {
            if (!gen.EnsureReady()) return TextCommandResult.Error("The world generator isn't ready yet.");
            string kind = args[0] as string;
            CaveKind wanted = default;
            bool any = string.IsNullOrEmpty(kind) || kind == "any";
            if (!any && !Enum.TryParse(kind, true, out wanted))
                return TextCommandResult.Error("Kinds: any, " + string.Join(", ", Enum.GetNames<CaveKind>()).ToLowerInvariant());
            var from = args.Caller.Pos ?? sapi.World.DefaultSpawnPosition.XYZ;
            int r = GameMath.Clamp((int)args[1], 100, 5000), x = (int)from.X, z = (int)from.Z;
            var spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            var found = new SortedList<double, CaveSystem>();
            foreach (var s in gen.Planner.Near(x - r, z - r, x + r, z + r))
            {
                if (!any && s.Kind != wanted) continue;
                double d = Math.Sqrt(Math.Pow(s.X - x, 2) + Math.Pow(s.Z - z, 2));
                if (d <= r) found[d + found.Count * 1e-6] = s;
            }
            if (found.Count == 0) return TextCommandResult.Success("None within " + r + " blocks.");
            var text = new StringBuilder();
            text.AppendLine(string.Join(", ", found.Values.GroupBy(s => s.Kind).Select(g => g.Key + " " + g.Count())) + " within " + r + " blocks. Nearest:");
            foreach (var kv in found.Take(8))
            {
                var s = kv.Value;
                text.Append($"{s.Kind} at {s.X - spawn.X} {s.Y} {s.Z - spawn.Z}, {(int)kv.Key} blocks away");
                if (s.Crystal != null) text.Append(", " + s.Crystal);
                if (s.WaterY > 0) text.Append(", water at " + s.WaterY);
                foreach (var e in s.Entrances) text.Append($"; {e.What} {e.X - spawn.X} {e.Y} {e.Z - spawn.Z}");
                text.AppendLine();
            }
            return TextCommandResult.Success(text.ToString());
        }

        TextCommandResult Stats(TextCommandCallingArgs args)
        {
            var decor = sapi.ModLoader.GetModSystem<CaveDressing>();
            return TextCommandResult.Success(
                $"Chunks {gen.StatChunks}, with caves {gen.StatCarved}, blocks opened {gen.StatBlocks} ({gen.StatWater} water), holes sealed {gen.StatSealed}, " +
                $"carving {gen.MsPerChunk:0.00} ms per chunk, dressing {decor.MsPerChunk:0.00} ms per chunk ({decor.Counts()}), " +
                $"flowing rivers {(gen.FlowingRivers ? "on" : "off")}, not ready {gen.StatNotReady}, errors {gen.StatErrors + decor.StatErrors}" +
                (gen.LastError ?? decor.LastError ?? ""));
        }
    }
}
