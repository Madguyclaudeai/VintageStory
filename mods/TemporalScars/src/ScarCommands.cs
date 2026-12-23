using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace TemporalScars
{
    /// <summary>/scar: finds scars and season pockets, and tells how unstable a place is.</summary>
    public class ScarCommands
    {
        private readonly ICoreServerAPI sapi;
        private readonly ScarSystem scars;

        public ScarCommands(ICoreServerAPI sapi, ScarSystem scars)
        {
            this.sapi = sapi;
            this.scars = scars;
        }

        public void Register()
        {
            var parsers = sapi.ChatCommands.Parsers;
            sapi.ChatCommands.Create("scar")
                .WithDescription("Finds temporal scars and season pockets")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("near").WithDescription("Lists the nearest scars and season pockets").HandleWith(Near).EndSubCommand()
                .BeginSubCommand("here").WithDescription("Tells what is wrong with time where you stand").RequiresPlayer().HandleWith(Here).EndSubCommand()
                .BeginSubCommand("tp").WithDescription("Takes you to the nearest scar's edge or heart, or to a season pocket")
                    .WithArgs(parsers.WordRange("where", "edge", "heart", "fast", "still", "echo", "pocket")).RequiresPlayer().HandleWith(Teleport).EndSubCommand();
            new ScarSelfTest(sapi, scars).Register();
        }

        private Vec3d Position(TextCommandCallingArgs args) => args.Caller.Entity?.Pos.XYZ ?? new Vec3d(sapi.WorldManager.MapSizeX / 2, 0, sapi.WorldManager.MapSizeZ / 2);

        public List<Scar> NearestScars(double x, double z)
        {
            var planner = scars.Planner;
            int cx = planner.ScarCell(x), cz = planner.ScarCell(z);
            var found = new List<Scar>();
            for (int dx = -2; dx <= 2; dx++)
                for (int dz = -2; dz <= 2; dz++)
                {
                    var scar = planner.InCell(cx + dx, cz + dz);
                    if (scar != null) found.Add(scar);
                }
            return found.OrderBy(s => Square(s.X - x) + Square(s.Z - z)).ToList();
        }

        public List<SeasonPocket> NearestPockets(double x, double z)
        {
            var planner = scars.Planner;
            int cx = planner.PocketCell(x), cz = planner.PocketCell(z);
            var found = new List<SeasonPocket>();
            for (int dx = -2; dx <= 2; dx++)
                for (int dz = -2; dz <= 2; dz++)
                {
                    var pocket = planner.PocketInCell(cx + dx, cz + dz);
                    if (pocket != null && scars.ScarAt(pocket.X, pocket.Z) == null) found.Add(pocket);
                }
            return found.OrderBy(p => Square(p.X - x) + Square(p.Z - z)).ToList();
        }

        private static double Square(double v) => v * v;

        /// <summary>As the map shows it: from the middle of the world.</summary>
        private string Coordinates(double x, double z) => (int)(x - sapi.World.DefaultSpawnPosition.X) + ", " + (int)(z - sapi.World.DefaultSpawnPosition.Z);

        private TextCommandResult Near(TextCommandCallingArgs args)
        {
            var pos = Position(args);
            var text = new StringBuilder();
            foreach (var scar in NearestScars(pos.X, pos.Z).Take(4))
                text.AppendLine($"Scar ({scar.Origin.ToString().ToLowerInvariant()}, stuck in {ScarSystem.SeasonName(scar.LockedSeason)}{(scar.Contained ? ", contained" : "")}) at {Coordinates(scar.X, scar.Z)}, radius {(int)scar.Radius}, {(int)Math.Sqrt(Square(scar.X - pos.X) + Square(scar.Z - pos.Z))} blocks away");
            foreach (var pocket in NearestPockets(pos.X, pos.Z).Take(4))
                text.AppendLine($"Season pocket ({ScarSystem.SeasonName(pocket.LockedSeason)}) at {Coordinates(pocket.X, pocket.Z)}, radius {(int)pocket.Radius}, {(int)Math.Sqrt(Square(pocket.X - pos.X) + Square(pocket.Z - pos.Z))} blocks away");
            return TextCommandResult.Success(text.Length == 0 ? "Nothing near" : text.ToString().TrimEnd());
        }

        private TextCommandResult Here(TextCommandCallingArgs args)
        {
            var pos = Position(args);
            var scar = scars.ScarAt(pos.X, pos.Z);
            var pocket = scars.PocketAt(pos.X, pos.Z);
            float stability = sapi.ModLoader.GetModSystem<Vintagestory.GameContent.SystemTemporalStability>().GetTemporalStability(pos);
            string where = scar != null ? $"Scar, depth {scar.Depth(pos.X, pos.Z):0.00}, anomaly {scars.AnomalyAt(pos.X, pos.Y, pos.Z)?.ToString() ?? "none"}"
                : pocket != null ? $"Season pocket stuck in {ScarSystem.SeasonName(pocket.LockedSeason)}" : "Ordinary land";
            return TextCommandResult.Success($"{where}. Stability here {stability:0.00}, taken away {scars.Drain(pos.X, pos.Z):0.00}, anchored {scars.AnchorStrength(pos.X, pos.Y, pos.Z):0.00}");
        }

        private TextCommandResult Teleport(TextCommandCallingArgs args)
        {
            var pos = Position(args);
            string where = (string)args[0];
            double x, z;
            if (where == "pocket")
            {
                var pocket = NearestPockets(pos.X, pos.Z).FirstOrDefault();
                if (pocket == null) return TextCommandResult.Error("No season pocket near");
                (x, z) = (pocket.X, pocket.Z);
            }
            else
            {
                var scar = NearestScars(pos.X, pos.Z).FirstOrDefault();
                if (scar == null) return TextCommandResult.Error("No scar near");
                if (where == "edge") (x, z) = (scar.X + scar.Reach, scar.Z);
                else if (where == "heart") (x, z) = (scar.X + 12, scar.Z);
                else
                {
                    var anomaly = scar.Anomalies.First(a => a.Kind.ToString().Equals(where, StringComparison.OrdinalIgnoreCase));
                    (x, z) = (anomaly.X, anomaly.Z);
                }
            }
            int cx = (int)x / GlobalConstants.ChunkSize, cz = (int)z / GlobalConstants.ChunkSize;
            var entity = args.Caller.Entity;
            sapi.WorldManager.LoadChunkColumnPriority(cx, cz, new ChunkLoadOptions
            {
                OnLoaded = () => entity.TeleportToDouble(x, sapi.World.BlockAccessor.GetRainMapHeightAt((int)x, (int)z) + 1.5, z)
            });
            return TextCommandResult.Success("Taking you to " + Coordinates(x, z));
        }
    }
}
