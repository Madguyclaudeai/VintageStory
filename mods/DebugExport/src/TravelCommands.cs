using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace DebugExport
{
    /// <summary>
    /// Getting around and staying alive while testing: safe teleports to the ground anywhere (the
    /// chunk is loaded or generated first), a "back" history, steps along the view direction, and a
    /// heal. Coordinates follow the game's own rules: plain X/Z are relative to the world spawn as the
    /// game shows them, =X is absolute (as in the exports), ~ is relative to the player.
    /// </summary>
    public class TravelCommands
    {
        private const int HistorySize = 30;

        private readonly ICoreServerAPI sapi;
        private readonly Dictionary<string, List<Vec3d>> history = new Dictionary<string, List<Vec3d>>();

        public TravelCommands(ICoreServerAPI sapi)
        {
            this.sapi = sapi;
        }

        private void Remember(IServerPlayer player)
        {
            if (!history.TryGetValue(player.PlayerUID, out var list)) history[player.PlayerUID] = list = new List<Vec3d>();
            list.Add(player.Entity.Pos.XYZ);
            if (list.Count > HistorySize) list.RemoveAt(0);
        }

        /// <summary>Exact position, like /tp, but remembered for /dbx back.</summary>
        public TextCommandResult GoExact(IServerPlayer player, Vec3d target)
        {
            Remember(player);
            player.Entity.TeleportToDouble(target.X, target.Y, target.Z, null);
            return TextCommandResult.Success($"Teleported to {Shown(target)}");
        }

        /// <summary>Stand on the ground (or water) at a column, loading or generating it first.</summary>
        public TextCommandResult GoSurface(IServerPlayer player, double x, double z, string label = null)
        {
            int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
            if (ix < 0 || iz < 0 || ix >= sapi.World.BlockAccessor.MapSizeX || iz >= sapi.World.BlockAccessor.MapSizeZ)
                return TextCommandResult.Error("That is outside the world");

            Remember(player);
            int cx = ix / GlobalConstants.ChunkSize, cz = iz / GlobalConstants.ChunkSize;
            string what = label ?? "the ground";

            void Land()
            {
                try
                {
                    IBlockAccessor ba = sapi.World.BlockAccessor;
                    int y = ba.GetRainMapHeightAt(ix, iz);
                    if (y <= 0) y = sapi.World.SeaLevel;
                    // Step up out of anything solid at head height (trees, overhangs).
                    var pos = new BlockPos(ix, y + 1, iz, player.Entity.Pos.Dimension);
                    for (int i = 0; i < 40 && pos.Y < ba.MapSizeY - 2; i++)
                    {
                        if (ba.GetBlock(pos, BlockLayersAccess.Solid).CollisionBoxes == null && ba.GetBlock(pos.UpCopy(), BlockLayersAccess.Solid).CollisionBoxes == null) break;
                        pos.Y++;
                    }
                    player.Entity.TeleportToDouble(ix + 0.5, pos.Y + 0.05, iz + 0.5, null);
                    player.SendMessage(GlobalConstants.GeneralChatGroup, $"Arrived at {what}: {Shown(new Vec3d(ix + 0.5, pos.Y, iz + 0.5))}", EnumChatType.CommandSuccess);
                }
                catch (Exception e)
                {
                    sapi.Logger.Error("Debug Export travel: " + e);
                    player.SendMessage(GlobalConstants.GeneralChatGroup, DebugExportModSystem.ChatSafe("Teleport failed: " + e.Message), EnumChatType.CommandError);
                }
            }

            if (sapi.WorldManager.GetMapChunk(cx, cz) != null && sapi.World.BlockAccessor.GetChunk(cx, 0, cz) != null)
            {
                Land();
                return TextCommandResult.Success();
            }

            sapi.WorldManager.LoadChunkColumnPriority(cx, cz, new ChunkLoadOptions
            {
                OnLoaded = () => sapi.Event.EnqueueMainThreadTask(Land, "debugexport-land")
            });
            return TextCommandResult.Success("Loading the destination, one moment...");
        }

        public TextCommandResult Back(IServerPlayer player)
        {
            if (!history.TryGetValue(player.PlayerUID, out var list) || list.Count == 0) return TextCommandResult.Error("No earlier position");
            Vec3d to = list[list.Count - 1];
            list.RemoveAt(list.Count - 1);
            player.Entity.TeleportToDouble(to.X, to.Y, to.Z, null);
            return TextCommandResult.Success($"Back at {Shown(to)}");
        }

        public TextCommandResult Forward(IServerPlayer player, int blocks)
        {
            EntityPos p = player.Entity.Pos;
            double dx = -Math.Sin(p.Yaw), dz = -Math.Cos(p.Yaw);
            // The game's yaw points along -Z at 0; use the view vector to be safe.
            Vec3f view = p.GetViewVector();
            double len = Math.Sqrt(view.X * view.X + view.Z * view.Z);
            if (len > 0.01) { dx = view.X / len; dz = view.Z / len; }
            return GoSurface(player, p.X + dx * blocks, p.Z + dz * blocks, $"{blocks} blocks ahead");
        }

        public TextCommandResult Up(IServerPlayer player) => GoSurface(player, player.Entity.Pos.X, player.Entity.Pos.Z, "the surface");

        public TextCommandResult Heal(IServerPlayer player)
        {
            Entity e = player.Entity;
            var parts = new List<string>();
            var health = e.GetBehavior<EntityBehaviorHealth>();
            if (health != null) { health.Health = health.MaxHealth; parts.Add("health"); }
            var hunger = e.GetBehavior<EntityBehaviorHunger>();
            if (hunger != null) { hunger.Saturation = hunger.MaxSaturation; parts.Add("food"); }
            var temp = e.GetBehavior<EntityBehaviorBodyTemperature>();
            if (temp != null) { temp.CurBodyTemperature = 37; parts.Add("body temperature"); }
            var stab = e.GetBehavior<EntityBehaviorTemporalStabilityAffected>();
            if (stab != null) { stab.OwnStability = 1; parts.Add("temporal stability"); }
            if (e.IsOnFire) { e.IsOnFire = false; parts.Add("fire"); }
            return TextCommandResult.Success("Restored " + (parts.Count == 0 ? "nothing" : string.Join(", ", parts)));
        }

        /// <summary>Position as the game shows it: X and Z relative to the world spawn.</summary>
        public string Shown(Vec3d pos)
        {
            EntityPos spawn = sapi.World.DefaultSpawnPosition;
            return $"{(int)Math.Floor(pos.X - spawn.X)}, {(int)Math.Floor(pos.Y)}, {(int)Math.Floor(pos.Z - spawn.Z)} (absolute ={(int)pos.X} {(int)pos.Y} ={(int)pos.Z})";
        }
    }
}
