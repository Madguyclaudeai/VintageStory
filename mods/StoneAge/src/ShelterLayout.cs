using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace StoneAge
{
    /// <summary>
    /// The cells a shelter takes up, read from config/shelters. Written there with the entrance facing north and the origin at
    /// the bottom front middle; <see cref="Rotated"/> gives them for the way a placed shelter faces.
    /// </summary>
    [JsonObject(MemberSerialization.OptIn)]
    public class ShelterLayout
    {
        [JsonProperty("controller")] int[] controller = { 0, 0, 0 };
        [JsonProperty("enclosed")] public bool Enclosed;
        [JsonProperty("ventsSmoke")] public bool VentsSmoke;
        [JsonProperty("support")] int[] support = null;
        [JsonProperty("cells")] ShelterCell[] cells = Array.Empty<ShelterCell>();

        /// <summary>From the origin to the main block, turned to the shelter's direction.</summary>
        public Vec3i Controller { get; private set; }
        /// <summary>From the origin to the block that has to hold the shelter up, or null if it stands by itself.</summary>
        public Vec3i Support { get; private set; }
        public ShelterCell[] Cells => cells;

        readonly Dictionary<Vec3i, ShelterCell> byOffset = new Dictionary<Vec3i, ShelterCell>();

        public static ShelterLayout Load(ICoreAPI api, AssetLocation block, string name, BlockFacing side)
        {
            var path = new AssetLocation(block.Domain, "config/shelters/" + name + ".json");
            IAsset asset = api.Assets.TryGet(path);
            if (asset == null)
            {
                api.Logger.Error("[stoneage] {0}: no shelter layout {1}", block, path);
                return new ShelterLayout { Controller = new Vec3i() };
            }
            return asset.ToObject<ShelterLayout>().Rotated(side);
        }

        ShelterLayout Rotated(BlockFacing side)
        {
            int degrees = side == BlockFacing.WEST ? 90 : side == BlockFacing.SOUTH ? 180 : side == BlockFacing.EAST ? 270 : 0;
            var center = new Vec3d(0.5, 0.5, 0.5);
            var turned = new ShelterCell[cells.Length];
            for (int i = 0; i < cells.Length; i++)
            {
                ShelterCell cell = cells[i];
                Vec3i at = Turn(cell.X, cell.Y, cell.Z, degrees);
                var boxes = new Cuboidf[cell.RawBoxes.Length];
                for (int b = 0; b < boxes.Length; b++)
                {
                    float[] r = cell.RawBoxes[b];
                    boxes[b] = new Cuboidf(r[0], r[1], r[2], r[3], r[4], r[5]).RotatedCopy(0, degrees, 0, center);
                }
                turned[i] = new ShelterCell { X = at.X, Y = at.Y, Z = at.Z, Type = cell.Type, Boxes = boxes };
            }
            var result = new ShelterLayout
            {
                controller = controller, Enclosed = Enclosed, VentsSmoke = VentsSmoke, cells = turned,
                Controller = Turn(controller[0], controller[1], controller[2], degrees),
                Support = support == null ? null : Turn(support[0], support[1], support[2], degrees)
            };
            foreach (ShelterCell cell in turned)
            {
                result.byOffset[new Vec3i(cell.X - result.Controller.X, cell.Y - result.Controller.Y, cell.Z - result.Controller.Z)] = cell;
            }
            return result;
        }

        // The same turn as rotateY in a block's shape
        static Vec3i Turn(int x, int y, int z, int degrees) => degrees switch
        {
            90 => new Vec3i(z, y, -x),
            180 => new Vec3i(-x, y, -z),
            270 => new Vec3i(-z, y, x),
            _ => new Vec3i(x, y, z)
        };

        /// <summary>The cell at an offset from the main block, or null.</summary>
        public ShelterCell CellAt(Vec3i fromController) => byOffset.TryGetValue(fromController, out ShelterCell cell) ? cell : null;
    }

    [JsonObject(MemberSerialization.OptIn)]
    public class ShelterCell
    {
        [JsonProperty("x")] public int X;
        [JsonProperty("y")] public int Y;
        [JsonProperty("z")] public int Z;
        /// <summary>wall, door (walk through, but it closes the room) or inside (left free)</summary>
        [JsonProperty("type")] public string Type = "wall";
        [JsonProperty("boxes")] public float[][] RawBoxes = Array.Empty<float[]>();

        public Cuboidf[] Boxes = Array.Empty<Cuboidf>();
        public bool IsInside => Type == "inside";
        public bool IsWall => Type == "wall";
    }
}
