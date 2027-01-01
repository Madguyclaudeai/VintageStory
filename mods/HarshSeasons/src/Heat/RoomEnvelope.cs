using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace HarshSeasons
{
    /// <summary>Everything about a room's walls that decides how it holds heat, measured from the blocks themselves.</summary>
    public class RoomEnvelope
    {
        private const int MaxThickness = 3;
        private const float OpenDoorConductance = 12f;
        private const float AirMass = 0.05f;

        /// <summary>Conductance to the open air, to the ground, and to each neighbouring room.</summary>
        public float ToOutside, ToGround;
        public readonly List<(Room Room, BlockPos Pos, float Conductance)> ToRooms = new List<(Room, BlockPos, float)>();

        /// <summary>Heat stored in walls and air per degree.</summary>
        public float HeatCapacity;
        public int Volume, WallFaces, OpenDoorFaces;

        public float Total
        {
            get
            {
                float sum = ToOutside + ToGround;
                foreach (var link in ToRooms) sum += link.Conductance;
                return sum;
            }
        }

        /// <summary>Hours until about two thirds of the warmth is gone once the fire is out.</summary>
        public float HoldHours => Total <= 0 ? 0 : HeatCapacity / Total;

        public static RoomEnvelope Measure(ICoreAPI api, RoomRegistry registry, Insulation insulation, Room room)
        {
            var env = new RoomEnvelope();
            IBlockAccessor ba = api.World.BlockAccessor;
            var spaces = new List<(Room Room, int Link)>();
            var conductance = new List<float>();
            var links = new List<(Room Room, BlockPos Pos)>();
            Cuboidi box = room.Location;
            var cell = new BlockPos(0);

            for (int x = box.X1; x <= box.X2; x++)
            for (int y = box.Y1; y <= box.Y2; y++)
            for (int z = box.Z1; z <= box.Z2; z++)
            {
                cell.Set(x, y, z);
                if (!room.Contains(cell)) continue;
                env.Volume++;

                Block inside = ba.GetBlock(cell);
                foreach (BlockFacing face in BlockFacing.ALLFACES)
                {
                    BlockPos next = cell.AddCopy(face);
                    // A door or thin wall can stand inside the room's own cell and still be the wall.
                    bool wallInCell = inside.Id != 0 && inside.GetRetention(cell, face, EnumRetentionType.Heat) != 0;
                    if (!wallInCell && room.Location.ContainsOrTouches(next) && InBox(box, next) && room.Contains(next)) continue;

                    BlockPos wall = wallInCell ? cell : next;
                    env.AddFace(api, registry, insulation, room, wall.Copy(), face, spaces, links, conductance);
                }
            }

            for (int i = 0; i < links.Count; i++) env.ToRooms.Add((links[i].Room, links[i].Pos, conductance[i]));
            env.HeatCapacity += env.Volume * AirMass;
            return env;
        }

        private void AddFace(ICoreAPI api, RoomRegistry registry, Insulation insulation, Room room, BlockPos pos, BlockFacing face,
            List<(Room Room, int Link)> spaces, List<(Room Room, BlockPos Pos)> links, List<float> conductance)
        {
            IBlockAccessor ba = api.World.BlockAccessor;
            WallFaces++;

            float g;
            bool ground = false;
            if (IsOpenDoor(ba, pos))
            {
                OpenDoorFaces++;
                g = OpenDoorConductance;
                pos.Add(face);
            }
            else
            {
                float resistance = 0;
                int thickness = 0;
                for (; thickness < MaxThickness; thickness++)
                {
                    Block block = ba.GetBlock(pos);
                    if (thickness > 0 && !block.SideSolid[face.Index]) break;
                    Insulation.Value value = insulation.Of(block);
                    resistance += value.Resistance;
                    if (thickness == 0) HeatCapacity += value.Mass;
                    pos.Add(face);
                }
                ground = thickness == MaxThickness && ba.GetLightLevel(pos, EnumLightLevelType.OnlySunLight) == 0 && ba.GetBlock(pos).SideSolid[face.Index];
                g = 1f / System.Math.Max(0.1f, resistance);
            }

            if (ground)
            {
                ToGround += g;
                return;
            }

            int link = SpaceBehind(registry, ba, room, pos, spaces, links, conductance);
            if (link >= 0) conductance[link] += g;
            else ToOutside += g;
        }

        /// <summary>Index of the enclosed room at this position, or -1 for the open air.</summary>
        private static int SpaceBehind(RoomRegistry registry, IBlockAccessor ba, Room self, BlockPos pos,
            List<(Room Room, int Link)> spaces, List<(Room Room, BlockPos Pos)> links, List<float> conductance)
        {
            if (ba.GetRainMapHeightAt(pos) <= pos.Y) return -1;
            foreach (var space in spaces)
            {
                if (InBox(space.Room.Location, pos) && space.Room.Contains(pos)) return space.Link;
            }

            Room other = registry.GetRoomForPosition(pos);
            if (other == self) return -1;
            int link = -1;
            if (other.ExitCount == 0 && other.AnyChunkUnloaded == 0 && other.Location.SizeXYZ > 1)
            {
                link = links.Count;
                links.Add((other, pos.Copy()));
                conductance.Add(0);
            }
            spaces.Add((other, link));
            return link;
        }

        private static bool IsOpenDoor(IBlockAccessor ba, BlockPos pos)
        {
            Block block = ba.GetBlock(pos);
            BlockPos main = block is BlockMultiblock part ? pos.AddCopy(part.OffsetInv) : pos;
            BlockEntity be = ba.GetBlockEntity(main);
            if (be == null) return false;
            return be.GetBehavior<BEBehaviorDoor>()?.Opened ?? be.GetBehavior<BEBehaviorTrapDoor>()?.Opened ?? false;
        }

        private static bool InBox(Cuboidi box, BlockPos pos)
        {
            return pos.X >= box.X1 && pos.X <= box.X2 && pos.Y >= box.Y1 && pos.Y <= box.Y2 && pos.Z >= box.Z1 && pos.Z <= box.Z2;
        }
    }
}
