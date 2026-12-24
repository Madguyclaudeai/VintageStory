using System;
using TerrainOverhaul.Valleys;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace TerrainOverhaul.Water
{
    /// <summary><c>/groundwater here|springs</c>, also from the server console, around the world spawn.</summary>
    public class WaterCommands : ModSystem
    {
        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            var gen = api.ModLoader.GetModSystem<ValleyWorldgen>();
            var parsers = api.ChatCommands.Parsers;
            api.ChatCommands.Create("groundwater")
                .WithDescription("Groundwater tools")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("here")
                    .WithDescription("How deep a well has to be here")
                    .HandleWith(args => gen.EnsureReady() ? Here(api, gen, Where(api, args)) : TextCommandResult.Error("World generator not ready"))
                .EndSubCommand()
                .BeginSubCommand("springs")
                    .WithDescription("The nearest springs, with teleport commands")
                    .WithArgs(parsers.OptionalInt("radius", 1500))
                    .HandleWith(args => gen.EnsureReady() ? Near(api, gen, Where(api, args), GameMath.Clamp((int)args[0], 64, 4000)) : TextCommandResult.Error("World generator not ready"))
                .EndSubCommand();
        }

        static BlockPos Where(ICoreServerAPI api, TextCommandCallingArgs args)
            => args.Caller.Player?.Entity?.Pos.AsBlockPos ?? api.World.DefaultSpawnPosition.AsBlockPos;

        static TextCommandResult Say(ICoreServerAPI api, string text)
        {
            api.Logger.Notification("[terrainoverhaul] " + text);
            return TextCommandResult.Success(text);
        }

        static TextCommandResult Here(ICoreServerAPI api, ValleyWorldgen gen, BlockPos p)
        {
            int ground = api.World.BlockAccessor.GetTerrainMapheightAt(p);
            if (ground <= 0) return TextCommandResult.Error("No land loaded here");
            int level = Math.Min((int)Math.Floor(gen.GroundwaterLevel(p.X, p.Z)), ground - 1);
            return Say(api, string.Format("Ground at y={0}, groundwater at y={1}: dig a narrow hole {2} blocks deep.", ground, level, ground - level + 1));
        }

        static TextCommandResult Near(ICoreServerAPI api, ValleyWorldgen gen, BlockPos p, int radius)
        {
            if (gen.Springs == null) return Say(api, "This world has no springs.");
            var springs = gen.Springs.Collect(p.X - radius, p.Z - radius, p.X + radius, p.Z + radius);
            springs.Sort((a, b) => Far(a, p).CompareTo(Far(b, p)));
            var text = new System.Text.StringBuilder(springs.Count + " springs within " + radius + " blocks.");
            for (int i = 0; i < Math.Min(6, springs.Count); i++)
            {
                var s = springs[i];
                text.AppendFormat("\n{0:0} blocks away, brook of {1:0} blocks{2}. /tp ={3} {4} ={5}", Math.Sqrt(Far(s, p)), s.Points.Count * 0.8, s.Joins ? " to a river or lake" : "", s.X, s.Points[0].Water + 3, s.Z);
            }
            return Say(api, text.ToString());
        }

        static double Far(Springs.Spring s, BlockPos p) => ((double)s.X - p.X) * (s.X - p.X) + ((double)s.Z - p.Z) * (s.Z - p.Z);
    }
}
