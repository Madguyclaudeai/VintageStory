using System.Collections.Generic;
using OverhaulCore.Rooms;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RoomsAndCellars
{
    /// <summary>Which of this mod's upgrades work in a room.</summary>
    public readonly struct RoomUpgrades
    {
        public const string Vent = "roomsandcellars:vent";
        public const string Ice = "roomsandcellars:icepit";
        public const string Straw = "roomsandcellars:straw";
        public const string Jars = "roomsandcellars:waterjars";

        private const string MemoKey = "roomsandcellars:layout";
        private const int VentHeightDifference = 2;
        private const int MaxPipeBlocks = 128;

        public readonly bool Vented, Iced, StrawCeiling, WaterJars;

        /// <summary>What only changes when blocks do. Ice melts, so pits are asked each time.</summary>
        private sealed record Layout(bool Vented, bool StrawCeiling, bool WaterJars, List<BlockPos> IcePits);

        public RoomUpgrades(ICoreAPI api, RoomFinder finder, AirSpace space)
        {
            Vented = Iced = StrawCeiling = WaterJars = false;
            if (space.Features.Count == 0) return;

            if (!space.Memo.TryGetValue(MemoKey, out object memo)) space.Memo[MemoKey] = memo = LayOut(api, finder, space);
            var layout = (Layout)memo;
            Vented = layout.Vented;
            StrawCeiling = layout.StrawCeiling;
            WaterJars = layout.WaterJars;
            foreach (BlockPos pit in layout.IcePits)
            {
                if (api.World.BlockAccessor.GetBlockEntity(pit) is BlockEntityIcePit { HasIce: true }) Iced = true;
            }
        }

        private static Layout LayOut(ICoreAPI api, RoomFinder finder, AirSpace space)
        {
            var pits = new List<BlockPos>();
            var vents = new List<BlockPos>();
            int straw = 0;
            bool jars = false;
            foreach (RoomFeature feature in space.Features)
            {
                if (feature.Code == Vent) vents.Add(feature.Pos);
                else if (feature.Code == Ice) pits.Add(feature.Pos);
                else if (feature.Code == Straw) straw++;
                else if (feature.Code == Jars) jars = true;
            }
            bool strawCeiling = straw * 2 >= space.SunnyColumns + space.DarkColumns;
            return new Layout(IsVented(api, finder, space, vents), strawCeiling, jars, pits);
        }

        /// <summary>Cold air sinks in low and warm air leaves high, so it takes two pipes at different heights that both reach outside.</summary>
        private static bool IsVented(ICoreAPI api, RoomFinder finder, AirSpace space, List<BlockPos> vents)
        {
            if (vents.Count < 2) return false;
            int lowest = int.MaxValue, highest = int.MinValue;
            var checkedPipes = new Dictionary<BlockPos, bool>();
            foreach (BlockPos vent in vents)
            {
                if (!checkedPipes.TryGetValue(vent, out bool open))
                {
                    HashSet<BlockPos> pipe = FollowPipe(api, finder, space, vent, out open);
                    foreach (BlockPos part in pipe) checkedPipes[part] = open;
                }
                if (!open) continue;
                if (vent.Y < lowest) lowest = vent.Y;
                if (vent.Y > highest) highest = vent.Y;
            }
            return highest - lowest >= VentHeightDifference;
        }

        private static HashSet<BlockPos> FollowPipe(ICoreAPI api, RoomFinder finder, AirSpace space, BlockPos from, out bool reachesOutside)
        {
            IBlockAccessor ba = api.World.BlockAccessor;
            var pipe = new HashSet<BlockPos> { from };
            var open = new Queue<BlockPos>();
            open.Enqueue(from);
            reachesOutside = false;
            while (open.Count > 0 && pipe.Count < MaxPipeBlocks)
            {
                BlockPos part = open.Dequeue();
                foreach (BlockFacing face in BlockFacing.ALLFACES)
                {
                    BlockPos next = part.AddCopy(face);
                    Block block = ba.GetBlock(next);
                    if (block.Attributes?["roomFeature"].AsString() == Vent)
                    {
                        if (pipe.Add(next)) open.Enqueue(next);
                    }
                    else if (!reachesOutside && block.GetRetention(next, face.Opposite, EnumRetentionType.Heat) == 0 && !space.Contains(next))
                    {
                        reachesOutside = finder.Look(next) is { Kind: not PlaceKind.Room };
                    }
                }
            }
            return pipe;
        }
    }
}
