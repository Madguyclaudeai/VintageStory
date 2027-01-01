using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace OverhaulCore.Planet
{
    /// <summary><c>/planet map|here|continents</c>. All work from the server console too, around the world spawn.</summary>
    static class PlanetCommands
    {
        static readonly string[] Modes = Enum.GetNames<PlanetMapMode>().Select(n => n.ToLowerInvariant()).ToArray();

        public static void Register(ICoreServerAPI sapi, PlanetSystem system)
        {
            var parsers = sapi.ChatCommands.Parsers;
            sapi.ChatCommands.Create("planet")
                .WithDescription("The world as a whole, before any of it is generated")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("map")
                    .WithDescription("Draw the whole world to a PNG in the game's data folder. A radius draws only the area around you. The red mark is the world's starting point, the yellow one is you")
                    .WithArgs(parsers.OptionalWordRange("mode", Modes), parsers.OptionalInt("radius", 0))
                    .HandleWith(args => With(system, planet => Map(sapi, planet, args)))
                .EndSubCommand()
                .BeginSubCommand("here")
                    .WithDescription("What the world plan says about this spot")
                    .HandleWith(args => With(system, planet => Here(sapi, planet, Where(sapi, args))))
                .EndSubCommand()
                .BeginSubCommand("continents")
                    .WithDescription("List the continents and larger islands of the plan")
                    .HandleWith(args => With(system, planet => Continents(sapi, planet)))
                .EndSubCommand();
        }

        static TextCommandResult With(PlanetSystem system, System.Func<IPlanet, TextCommandResult> run)
            => system.Planet is IPlanet planet ? run(planet) : TextCommandResult.Error("The world generator isn't ready yet.");

        static BlockPos Where(ICoreServerAPI sapi, TextCommandCallingArgs args)
            => args.Caller.Player?.Entity?.Pos.AsBlockPos ?? sapi.World.DefaultSpawnPosition.AsBlockPos;

        static TextCommandResult Say(ICoreServerAPI sapi, string text)
        {
            sapi.Logger.Notification("[overhaulcore] " + text);
            return TextCommandResult.Success(text);
        }

        static TextCommandResult Map(ICoreServerAPI sapi, IPlanet planet, TextCommandCallingArgs args)
        {
            var mode = Enum.Parse<PlanetMapMode>(args.Parsers[0].IsMissing ? "land" : (string)args[0], true);
            int radius = (int)args[1];
            var here = Where(sapi, args);
            var spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            double x0 = 0, z0 = 0, x1 = planet.SizeX, z1 = planet.SizeZ;
            if (radius > 0)
            {
                radius = Math.Max(radius, 256);
                x0 = here.X - radius; x1 = here.X + radius; z0 = here.Z - radius; z1 = here.Z + radius;
            }
            // The game's own maps are much slower to ask than a plan.
            int longest = planet.IsPlanned ? 1600 : 160;
            double scale = longest / Math.Max(x1 - x0, z1 - z0);
            int w = Math.Max(1, (int)((x1 - x0) * scale)), h = Math.Max(1, (int)((z1 - z0) * scale));

            var watch = Stopwatch.StartNew();
            var rgb = PlanetRenderer.Draw(planet, w, h, mode, x0, z0, x1, z1, radius <= 0);
            PlanetRenderer.Mark(rgb, w, h, (spawn.X - x0) * scale, (spawn.Z - z0) * scale, 0xD02020);
            if (args.Caller.Player != null) PlanetRenderer.Mark(rgb, w, h, (here.X - x0) * scale, (here.Z - z0) * scale, 0xFFD820);
            string file = Path.Combine(sapi.GetOrCreateDataPath("PlanetMaps"), string.Format("{0}-{1}{2}.png", sapi.World.SeedWorldgen, mode.ToString().ToLowerInvariant(),
                radius > 0 ? string.Format("-{0}-{1}-r{2}", here.X, here.Z, radius) : ""));
            File.WriteAllBytes(file, PngWriter.Encode(w, h, rgb));
            return Say(sapi, string.Format("Map drawn in {0} ms: {1}{2}", watch.ElapsedMilliseconds, file,
                planet.IsPlanned ? "" : " (the game's own world, no planned planet)"));
        }

        static TextCommandResult Here(ICoreServerAPI sapi, IPlanet planet, BlockPos pos)
        {
            var p = planet.At(pos.X, pos.Z);
            var text = new StringBuilder();
            text.AppendFormat("At {0}, {1}: ", pos.X, pos.Z);
            text.Append(p.IsLand ? "land" : string.Format("sea (depth value {0:0})", p.Ocean));
            text.AppendFormat(", {0:0.0} degrees {1}, yearly average {2:0.0} C, rain {3:P0}", Math.Abs(p.Latitude) * 90, p.Latitude >= 0 ? "north" : "south", p.Temperature, p.Rain);
            if (planet.IsPlanned)
            {
                text.AppendFormat(", {0:N0} blocks {1}", Math.Abs(p.Shore), p.IsLand ? "from the coast" : "offshore");
                if (p.IsLand) text.AppendFormat(", mountains {0:0.00}, inland {1:0.00}", p.Mountain, p.Inland);
                if (p.Rift > 0.05f) text.AppendFormat(", rift {0:0.00}", p.Rift);
                if (p.Landmass > 0 && p.Landmass <= planet.Landmasses.Length) text.AppendFormat(", landmass {0} ({1})", p.Landmass, Name(planet.Landmasses[p.Landmass - 1].Type));
            }
            return Say(sapi, text.ToString());
        }

        static TextCommandResult Continents(ICoreServerAPI sapi, IPlanet planet)
        {
            if (!planet.IsPlanned) return Say(sapi, "This world has no planned continents.");
            var text = new StringBuilder(string.Format("{0:N0} by {1:N0} blocks:", planet.SizeX, planet.SizeZ));
            foreach (var l in planet.Landmasses)
                if (l.Area > 0 && l.Type != LandType.OceanIsland)
                    text.AppendFormat("\n{0}. {1} around {2}, {3}: {4:0.0}% of the world, {5} pieces, {6:P0} mountains",
                        l.Id, Name(l.Type), l.X, l.Z, 100 * l.Area / ((double)planet.SizeX * planet.SizeZ), l.Pieces, l.MountainShare);
            return Say(sapi, text.ToString());
        }

        static string Name(LandType type) => type switch
        {
            LandType.Compact => "compact continent",
            LandType.Broken => "broken continent",
            LandType.Island => "island continent",
            LandType.Archipelago => "archipelago",
            LandType.Polar => "polar continent",
            LandType.Subcontinent => "subcontinent",
            _ => "ocean islands"
        };
    }
}
