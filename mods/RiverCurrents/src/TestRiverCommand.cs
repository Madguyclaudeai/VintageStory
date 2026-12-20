using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RiverCurrents
{
    /// <summary>
    /// <c>/rivertest [calm|rapids] [length] [width]</c>: builds a straight, walled test river in front of the player,
    /// two blocks deep, flowing the way the player is looking, then pokes every water block so vanilla's
    /// spreading code runs on all of them (if the patch works, none of them goes still).
    /// </summary>
    public static class TestRiverCommand
    {
        public static void Register(ICoreServerAPI sapi)
        {
            var parsers = sapi.ChatCommands.Parsers;
            sapi.ChatCommands.Create("rivertest")
                .WithDescription("Build a test river in front of you, flowing the way you look")
                .RequiresPrivilege(Privilege.controlserver)
                .RequiresPlayer()
                .WithArgs(parsers.OptionalWordRange("speed", "calm", "rapids"), parsers.OptionalInt("length", 32), parsers.OptionalInt("width", 5))
                .HandleWith(args => Build(sapi, args));
        }

        private static TextCommandResult Build(ICoreServerAPI sapi, TextCommandCallingArgs args)
        {
            string speed = args[0] as string ?? "calm";
            int length = GameMath.Clamp((int)args[1], 4, 256);
            int width = GameMath.Clamp((int)args[2], 1, 31);

            IServerPlayer player = args.Caller.Player as IServerPlayer;
            Vec3f view = player.Entity.Pos.GetViewVector();
            Vec3i dir = Math.Abs(view.X) > Math.Abs(view.Z)
                ? new Vec3i(Math.Sign(view.X), 0, 0)
                : new Vec3i(0, 0, Math.Sign(view.Z) == 0 ? 1 : Math.Sign(view.Z));
            Vec3i side = new Vec3i(-dir.Z, 0, dir.X);
            string flow = Cardinal.FromNormali(dir).Initial;

            IWorldAccessor world = sapi.World;
            Block water = world.GetBlock(new AssetLocation("rivercurrents", (speed == "rapids" ? "riverrapids-" : "riverwater-") + flow + "-7"));
            Block rock = world.GetBlock(new AssetLocation("game", "rock-granite"));
            if (water == null || rock == null) return TextCommandResult.Error("River or rock block not found");

            IBlockAccessor ba = world.BlockAccessor;
            BlockPos feet = player.Entity.Pos.AsBlockPos;
            int surfaceY = feet.Y - 1;
            int half = width / 2;
            BlockPos start = feet.AddCopy(dir.X * 3, 0, dir.Z * 3);
            BlockPos pos = new BlockPos(feet.dimension);
            var waterPositions = new System.Collections.Generic.List<BlockPos>();

            for (int i = -1; i <= length; i++)
            {
                for (int j = -half - 1; j <= half + 1; j++)
                {
                    int x = start.X + dir.X * i + side.X * j;
                    int z = start.Z + dir.Z * i + side.Z * j;
                    bool wall = i < 0 || i == length || j < -half || j > half;

                    for (int y = surfaceY - 2; y <= surfaceY + 3; y++)
                    {
                        pos.Set(x, y, z);
                        ba.SetBlock(0, pos, BlockLayersAccess.Fluid);

                        if (y == surfaceY - 2 || (wall && y <= surfaceY))
                        {
                            ba.SetBlock(rock.BlockId, pos);
                        }
                        else if (y <= surfaceY)
                        {
                            ba.SetBlock(0, pos);
                            ba.SetBlock(water.BlockId, pos, BlockLayersAccess.Fluid);
                            waterPositions.Add(pos.Copy());
                        }
                        else
                        {
                            ba.SetBlock(0, pos);
                        }
                    }
                }
            }

            // Make vanilla's spreading code look at every river block, as a player editing nearby would.
            foreach (BlockPos wpos in waterPositions) ba.TriggerNeighbourBlockUpdate(wpos);

            return TextCommandResult.Success(string.Format(
                "Built a {0}-block {1} river ({2} wide, 2 deep) flowing {3}. If every block still shows a current after a few seconds, the patch works.",
                length, speed, width, flow.ToUpperInvariant()));
        }
    }
}
