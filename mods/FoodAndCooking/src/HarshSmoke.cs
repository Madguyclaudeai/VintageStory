using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace FoodAndCooking
{
    /// <summary>
    /// Asks the Harsh Seasons mod about smoke, so its fireplaces also smoke food and its flues let smoke out.
    /// Found by name: neither mod needs the other.
    /// </summary>
    public class HarshSmoke
    {
        /// <summary>From 0 to 1, where 0.5 starts to hurt and 1 puts fires out.</summary>
        private const float SmokyFrom = 0.25f;

        private readonly System.Func<BlockPos, float> level;
        private readonly System.Func<IBlockAccessor, BlockPos, bool> vented;
        private readonly IBlockAccessor blocks;

        private HarshSmoke(System.Func<BlockPos, float> level, System.Func<IBlockAccessor, BlockPos, bool> vented, IBlockAccessor blocks)
        {
            this.level = level;
            this.vented = vented;
            this.blocks = blocks;
        }

        public bool IsSmoky(BlockPos pos) => level(pos) >= SmokyFrom;
        public bool IsVented(BlockPos fire) => vented(blocks, fire);

        /// <summary>Null if Harsh Seasons isn't there, or a version of it that works differently.</summary>
        public static HarshSmoke Find(ICoreAPI api, ILogger logger)
        {
            if (!api.ModLoader.IsModEnabled("harshseasons")) return null;
            try
            {
                ModSystem rooms = api.ModLoader.GetModSystem("HarshSeasons.RoomHeatSystem");
                var level = rooms.GetType().GetMethod("GetSmokeLevel", new[] { typeof(BlockPos) }).CreateDelegate<System.Func<BlockPos, float>>(rooms);
                var vented = rooms.GetType().Assembly.GetType("HarshSeasons.Chimney", true)
                    .GetMethod("IsVented", new[] { typeof(IBlockAccessor), typeof(BlockPos) }).CreateDelegate<System.Func<IBlockAccessor, BlockPos, bool>>();
                logger.Notification("Hanging racks use the smoke of Harsh Seasons");
                return new HarshSmoke(level, vented, api.World.BlockAccessor);
            }
            catch (Exception e)
            {
                logger.Warning("Harsh Seasons is there, but its smoke can't be read. Hanging racks look for fires themselves. {0}", e.Message);
                return null;
            }
        }
    }
}
