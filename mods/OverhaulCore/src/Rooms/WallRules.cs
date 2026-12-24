using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace OverhaulCore.Rooms
{
    /// <summary>
    /// Decides which block faces stop air. Everything that seals for the game seals here too. On top of that, closed or
    /// open doors the game ignores seal with a draft, and slabs, stairs and chiselled blocks seal wherever their shapes meet.
    /// </summary>
    internal class WallRules
    {
        private enum Kind : byte { Plain, DraftyDoor, OpenDoor, Shaped, Chiselled, DoorPart }

        /// <summary>Of the 256 pixels of a face, how many must be covered. The game allows chiselled blocks the same gap.</summary>
        private const int CoveredFrom = 224;

        private static readonly string[] seeThrough = { "bar", "window", "ruined" };
        private static readonly string[] shapedCodes = { "slab", "stair", "slantedroofing" };

        private readonly ICoreAPI api;
        private readonly Kind[] kinds;
        private readonly string[] features;
        private readonly bool openDoorsLeak;
        private readonly Dictionary<int, FaceMask[]> shapes = new();
        private readonly Dictionary<BlockPos, FaceMask[]> chiselled = new();

        public WallRules(ICoreAPI api)
        {
            this.api = api;
            openDoorsLeak = api.World.Config.GetBool("openDoorsNotSolid", false);
            kinds = new Kind[api.World.Blocks.Count];
            features = new string[kinds.Length];
            for (int id = 0; id < kinds.Length; id++)
            {
                Block block = api.World.Blocks[id];
                if (block?.Code == null) continue;
                kinds[id] = KindOf(block);
                features[id] = block.Attributes?["roomFeature"].AsString();
            }
        }

        /// <summary>Forget chiselled shapes; call before every search.</summary>
        public void Begin() => chiselled.Clear();

        public string FeatureOf(Block block) => block.Id < features.Length ? features[block.Id] : null;

        /// <summary>
        /// The wall between two neighbouring blocks. 0 lets air through, negative cools, positive doesn't: the game's own scale.
        /// </summary>
        public int Between(IBlockAccessor ba, Block from, BlockPos fromPos, Block to, BlockPos toPos, BlockFacing face, out bool drafty)
        {
            drafty = false;
            Kind fromKind = KindAt(from.Id), toKind = KindAt(to.Id);

            int wall = from.Id == 0 ? 0 : Own(ba, from, fromKind, fromPos, face, ref drafty);
            if (wall != 0) return wall;
            wall = to.Id == 0 ? 0 : Own(ba, to, toKind, toPos, face.Opposite, ref drafty);
            if (wall != 0) return wall;

            bool fromShaped = IsShaped(fromKind), toShaped = IsShaped(toKind);
            if (!fromShaped && !toShaped) return 0;

            FaceMask a = fromShaped ? Shape(ba, from, fromKind, fromPos)[face.Index] : default;
            FaceMask b = toShaped ? Shape(ba, to, toKind, toPos)[face.Opposite.Index] : default;
            if (FaceMask.Union(a, b).Count < CoveredFrom) return 0;
            return Material(a.Count >= b.Count ? from : to, a.Count >= b.Count ? fromPos : toPos);
        }

        private int Own(IBlockAccessor ba, Block block, Kind kind, BlockPos pos, BlockFacing face, ref bool drafty)
        {
            if (kind == Kind.DoorPart)
            {
                BlockPos main = pos.AddCopy(((BlockMultiblock)block).OffsetInv);
                Block door = ba.GetBlock(main);
                kind = KindAt(door.Id);
                if (kind is Kind.DraftyDoor) return Drafty(main, ref drafty);
                kind = Kind.Plain;
            }
            if (kind == Kind.DraftyDoor) return Drafty(pos, ref drafty);
            if (kind == Kind.OpenDoor) return 0;
            return block.GetRetention(pos, face, EnumRetentionType.Heat);
        }

        private int Drafty(BlockPos door, ref bool drafty)
        {
            if (openDoorsLeak)
            {
                BlockEntity be = api.World.BlockAccessor.GetBlockEntity(door);
                if (be?.GetBehavior<BEBehaviorDoor>()?.Opened ?? be?.GetBehavior<BEBehaviorTrapDoor>()?.Opened ?? false) return 0;
            }
            drafty = true;
            return 1;
        }

        /// <summary>For tooltips: does this door seal, and is it drafty? Null if the block isn't a door.</summary>
        public (bool Seals, bool Drafty)? Door(Block block, BlockPos pos)
        {
            if (block is BlockMultiblock part) block = api.World.BlockAccessor.GetBlock(pos.AddCopy(part.OffsetInv));
            Kind kind = KindAt(block.Id);
            if (kind == Kind.DraftyDoor) return (true, true);
            if (kind == Kind.OpenDoor) return (false, false);
            return IsDoor(block) ? (true, false) : null;
        }

        public bool IsShaped(Block block) => IsShaped(KindAt(block.Id));

        private static bool IsShaped(Kind kind) => kind is Kind.Shaped or Kind.Chiselled;

        private Kind KindAt(int id) => id < kinds.Length ? kinds[id] : Kind.Plain;

        private static Kind KindOf(Block block)
        {
            if (block is BlockMultiblock) return Kind.DoorPart;
            if (block is BlockMicroBlock) return Kind.Chiselled;
            if (IsDoor(block))
            {
                bool airtight = block.GetBehavior<BlockBehaviorDoor>()?.airtight ?? block.GetBehavior<BlockBehaviorTrapDoor>()?.airtight ?? true;
                if (airtight) return Kind.Plain;
                return Array.Exists(seeThrough, block.Code.Path.Contains) ? Kind.OpenDoor : Kind.DraftyDoor;
            }
            if (Array.Exists(shapedCodes, block.FirstCodePart().Contains)) return Kind.Shaped;
            return Kind.Plain;
        }

        private static bool IsDoor(Block block) =>
            block.HasBehavior<BlockBehaviorDoor>() || block.HasBehavior<BlockBehaviorTrapDoor>() || block is BlockDoor;

        private int Material(Block block, BlockPos pos)
        {
            EnumBlockMaterial material = block.GetBlockMaterial(api.World.BlockAccessor, pos);
            return material is EnumBlockMaterial.Ore or EnumBlockMaterial.Stone or EnumBlockMaterial.Soil or EnumBlockMaterial.Ceramic ? -1 : 1;
        }

        private FaceMask[] Shape(IBlockAccessor ba, Block block, Kind kind, BlockPos pos)
        {
            if (kind == Kind.Chiselled)
            {
                if (!chiselled.TryGetValue(pos, out FaceMask[] own))
                {
                    chiselled[pos.Copy()] = own = FaceMask.OfBoxes(block.GetCollisionBoxes(api.World.BlockAccessor, pos));
                }
                return own;
            }
            if (!shapes.TryGetValue(block.Id, out FaceMask[] masks)) shapes[block.Id] = masks = FaceMask.OfBoxes(block.CollisionBoxes);
            return masks;
        }
    }

    /// <summary>Which of the 16 by 16 pixels of a block face are covered.</summary>
    internal struct FaceMask
    {
        private ulong a, b, c, d;

        public readonly int Count => System.Numerics.BitOperations.PopCount(a) + System.Numerics.BitOperations.PopCount(b)
            + System.Numerics.BitOperations.PopCount(c) + System.Numerics.BitOperations.PopCount(d);

        public static FaceMask Union(FaceMask x, FaceMask y) => new() { a = x.a | y.a, b = x.b | y.b, c = x.c | y.c, d = x.d | y.d };

        /// <summary>One mask per face, by face index. Both sides of a boundary use the same axes, so masks of neighbours line up.</summary>
        public static FaceMask[] OfBoxes(Cuboidf[] boxes)
        {
            var masks = new FaceMask[6];
            if (boxes == null) return masks;
            const float edge = 0.5f / 16f;
            foreach (Cuboidf box in boxes)
            {
                if (box.Z1 <= edge) masks[BlockFacing.NORTH.Index].Fill(box.X1, box.X2, box.Y1, box.Y2);
                if (box.Z2 >= 1 - edge) masks[BlockFacing.SOUTH.Index].Fill(box.X1, box.X2, box.Y1, box.Y2);
                if (box.X1 <= edge) masks[BlockFacing.WEST.Index].Fill(box.Z1, box.Z2, box.Y1, box.Y2);
                if (box.X2 >= 1 - edge) masks[BlockFacing.EAST.Index].Fill(box.Z1, box.Z2, box.Y1, box.Y2);
                if (box.Y1 <= edge) masks[BlockFacing.DOWN.Index].Fill(box.X1, box.X2, box.Z1, box.Z2);
                if (box.Y2 >= 1 - edge) masks[BlockFacing.UP.Index].Fill(box.X1, box.X2, box.Z1, box.Z2);
            }
            return masks;
        }

        private void Fill(float u1, float u2, float v1, float v2)
        {
            int fromU = Pixel(u1), toU = Pixel(u2), fromV = Pixel(v1), toV = Pixel(v2);
            for (int v = fromV; v < toV; v++)
            for (int u = fromU; u < toU; u++)
            {
                int bit = v * 16 + u;
                ulong flag = 1UL << (bit & 63);
                switch (bit >> 6)
                {
                    case 0: a |= flag; break;
                    case 1: b |= flag; break;
                    case 2: c |= flag; break;
                    default: d |= flag; break;
                }
            }
        }

        private static int Pixel(float at) => GameMath.Clamp((int)Math.Round(at * 16), 0, 16);
    }
}
