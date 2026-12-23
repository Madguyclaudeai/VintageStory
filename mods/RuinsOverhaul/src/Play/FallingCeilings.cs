using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace RuinsOverhaul.Play
{
    /// <summary>Grit on the floor: what has already come down from a ceiling that won't hold much longer. Stepping on it sets the rest off.</summary>
    public class BlockGrit : Block
    {
        public override void OnEntityInside(IWorldAccessor world, Entity entity, BlockPos pos)
        {
            base.OnEntityInside(world, entity, pos);
            if (world.Side == EnumAppSide.Server && entity is EntityPlayer player && player.Player?.WorldData.CurrentGameMode != EnumGameMode.Spectator) CaveIn(world, pos);
        }

        /// <summary>Looks for a loose ceiling above. Anything solid in between, such as a support beam, holds it up.</summary>
        public static bool CaveIn(IWorldAccessor world, BlockPos floor)
        {
            var at = floor.Copy();
            for (int i = 0; i < 9; i++)
            {
                at.Up();
                var block = world.BlockAccessor.GetBlock(at);
                if (block is BlockLooseCeiling loose) { loose.GiveWay(world, at); return true; }
                if (block.Id != 0 && block.Replaceable < 6000) return false;
            }
            return false;
        }
    }

    /// <summary>Cracked ceiling that creaks for a moment and then comes down.</summary>
    public class BlockLooseCeiling : Block
    {
        const int WarningMs = 1300;

        Block Fallen(IWorldAccessor world) => world.GetBlock(new AssetLocation(Attributes["fallsAs"].AsString("game:drypackeddirt")));

        /// <summary>Warns, then drops this block and the loose ones right beside it.</summary>
        public void GiveWay(IWorldAccessor world, BlockPos pos)
        {
            var config = world.Api.ModLoader.GetModSystem<RuinsModSystem>().Config;
            if (!config.FallingCeilings) return;
            var ceilings = world.Api.ModLoader.GetModSystem<LooseCeilings>();
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    var at = pos.AddCopy(dx, 0, dz);
                    if (!(world.BlockAccessor.GetBlock(at) is BlockLooseCeiling) || !ceilings.Falling.Add(at)) continue;
                    Dust(world, at);
                    int delay = WarningMs + (dx == 0 && dz == 0 ? 0 : 150 + world.Rand.Next(300));
                    world.RegisterCallback(_ => { ceilings.Falling.Remove(at); Drop(world, at, config.FallingCeilingDamage); }, delay);
                }
            world.PlaySoundAt(new AssetLocation("game:sounds/effect/rockslide"), pos.X + 0.5, pos.Y, pos.Z + 0.5, null, true, 16, 0.6f);
        }

        void Drop(IWorldAccessor world, BlockPos pos, float damage)
        {
            // Someone may have put a beam under it, or mined it, in time.
            if (!(world.BlockAccessor.GetBlock(pos) is BlockLooseCeiling) || world.BlockAccessor.GetBlock(pos.DownCopy()).Replaceable < 6000) return;
            var fallen = Fallen(world);
            if (fallen == null) return;
            world.BlockAccessor.SetBlock(fallen.Id, pos);
            world.SpawnEntity(new EntityBlockFalling(fallen, null, pos, new AssetLocation("game:effect/rockslide"), damage, false, 1));
        }

        static void Dust(IWorldAccessor world, BlockPos pos)
        {
            var from = new Vec3d(pos.X, pos.Y - 0.05, pos.Z);
            world.SpawnParticles(18, ColorUtil.ToRgba(200, 120, 115, 105), from, from.AddCopy(1, 0, 1), new Vec3f(-0.1f, -0.6f, -0.1f), new Vec3f(0.1f, 0, 0.1f), 1.2f, 0.6f, 0.35f);
        }

        /// <summary>Taking away what holds it up from right below counts as stepping on the grit.</summary>
        public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neibpos)
        {
            base.OnNeighbourBlockChange(world, pos, neibpos);
            if (world.Side == EnumAppSide.Server && neibpos.Equals(pos.DownCopy()) && world.BlockAccessor.GetBlock(neibpos).Replaceable >= 6000 && !world.Api.ModLoader.GetModSystem<LooseCeilings>().Falling.Contains(pos))
                GiveWay(world, pos);
        }
    }

    /// <summary>Remembers which ceilings are already on their way down.</summary>
    public class LooseCeilings : ModSystem
    {
        public readonly System.Collections.Generic.HashSet<BlockPos> Falling = new System.Collections.Generic.HashSet<BlockPos>();
    }
}
