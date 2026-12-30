using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace ModularGear
{
    /// <summary>Cuts single pieces out of the vanilla suits, so every construction and metal has its look without shapes of its own.</summary>
    public static class ArmorShapes
    {
        /// <summary>In 1/16 blocks. Keeps a piece clear of the garment and the clothes under it.</summary>
        private const double Margin = 0.12;

        private static readonly Shape empty = new Shape();

        /// <summary>A new shape on every call, for the caller to change. Without elements if the vanilla suit has none for this piece.</summary>
        public static Shape Build(ICoreAPI api, ItemArmorPiece piece, EnumBodySide side)
        {
            CompositeShape suit = piece.Source?.Shape;
            Shape shape = suit?.Base == null ? null : Shape.TryGet(api, suit.Base.CopyWithPathPrefixAndAppendixOnce("shapes/", ".json"));
            if (shape == null) return new Shape { Elements = Array.Empty<ShapeElement>(), Textures = new Dictionary<string, AssetLocation>() };

            string letter = side == EnumBodySide.Left ? "L" : "R";
            string[] take = piece.Stats.Elements.Select(e => e.Replace("{side}", letter)).ToArray();
            string[] skip = piece.Stats.SkipElements.Select(e => e.Replace("{side}", letter)).ToArray();
            shape.Elements = Filter(shape.Elements, take, skip, piece.Stats);
            return shape;
        }

        /// <summary>Elements that don't belong to the piece stay as empty holders when a child of theirs does.</summary>
        private static ShapeElement[] Filter(ShapeElement[] elements, string[] take, string[] skip, PieceStats stats)
        {
            List<ShapeElement> kept = new List<ShapeElement>();
            foreach (ShapeElement element in elements)
            {
                bool wanted = take.Any(t => WildcardUtil.Match(t, element.Name)) && !skip.Any(s => WildcardUtil.Match(s, element.Name));
                element.Children = element.Children == null ? null : Filter(element.Children, take, skip, stats);

                if (wanted) Fit(element, stats);
                else if (element.Children?.Length > 0) element.FacesResolved = new ShapeElementFace[6];
                else continue;

                kept.Add(element);
            }
            return kept.ToArray();
        }

        private static void Fit(ShapeElement element, PieceStats stats)
        {
            double[] start = (double[])element.From.Clone();

            if (stats.ClipAxis != null)
            {
                int axis = stats.ClipAxis == "x" ? 0 : 1;
                double size = element.To[axis] - element.From[axis];
                element.To[axis] = element.From[axis] + size * stats.ClipTo;
                element.From[axis] += size * stats.ClipFrom;
                ClipTextures(element, axis, stats.ClipFrom, stats.ClipTo);
            }

            for (int i = 0; i < 3; i++)
            {
                element.From[i] -= Margin;
                element.To[i] += Margin;
            }

            // Children are placed relative to where the parent starts
            foreach (ShapeElement child in element.Children ?? Array.Empty<ShapeElement>())
            {
                for (int i = 0; i < 3; i++)
                {
                    double moved = start[i] - element.From[i];
                    child.From[i] += moved;
                    child.To[i] += moved;
                    if (child.RotationOrigin != null) child.RotationOrigin[i] += moved;
                }
            }
        }

        private static void ClipTextures(ShapeElement element, int axis, float from, float to)
        {
            for (int i = 0; i < element.FacesResolved.Length; i++)
            {
                ShapeElementFace face = element.FacesResolved[i];
                BlockFacing facing = BlockFacing.ALLFACES[i];
                if (face?.Uv == null || face.Rotation != 0) continue;

                if (axis == 1 && facing.IsHorizontal)
                {
                    // The top of the face is the start of v
                    Clip(face.Uv, 1, 1 - to, 1 - from);
                }
                else if (axis == 0 && facing == BlockFacing.NORTH) Clip(face.Uv, 0, 1 - to, 1 - from);
                else if (axis == 0 && (facing == BlockFacing.SOUTH || facing.IsVertical)) Clip(face.Uv, 0, from, to);
            }
        }

        private static void Clip(float[] uv, int first, float from, float to)
        {
            float start = uv[first];
            float size = uv[first + 2] - start;
            uv[first] = start + size * from;
            uv[first + 2] = start + size * to;
        }

        /// <summary>The piece by itself, centred and scaled to fill a block.</summary>
        public static MeshData BuildItemMesh(ICoreClientAPI capi, ItemArmorPiece piece)
        {
            EntityProperties wearer = capi.World.GetEntityType(new AssetLocation("player"));
            Shape body = wearer?.Client?.LoadedShape;
            Shape shape = piece.Stats == null ? empty : Build(capi, piece, EnumBodySide.Right);
            if (body == null || !(shape.Elements?.Length > 0)) return null;

            // The body only gives the elements their places, so it loses all its faces
            Shape posed = new Shape
            {
                Elements = body.CloneElements(),
                TextureWidth = shape.TextureWidth,
                TextureHeight = shape.TextureHeight
            };
            foreach (ShapeElement root in posed.Elements) root.WalkRecursive(e => e.FacesResolved = new ShapeElementFace[6]);
            Dictionary<string, AssetLocation> textures = new Dictionary<string, AssetLocation>(shape.Textures ?? new Dictionary<string, AssetLocation>());
            foreach (string own in piece.Textures.Keys) textures.Remove(own);
            posed.StepParentShape(shape, piece.Code.ToString(), "player", capi.Logger, (_, _) => { });

            capi.Tesselator.TesselateShape(piece.Code.ToString(), posed, out MeshData mesh, new PartTextureSource(capi, capi.ItemTextureAtlas, piece, textures));
            if (mesh == null || mesh.VerticesCount == 0) return null;

            Centre(mesh);
            mesh.RenderPassesAndExtraBits?.Fill((short)EnumChunkRenderPass.OpaqueNoCull);
            return mesh;
        }

        private static void Centre(MeshData mesh)
        {
            Vec3f min = new Vec3f(float.MaxValue, float.MaxValue, float.MaxValue);
            Vec3f max = new Vec3f(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < mesh.VerticesCount; i++)
            {
                for (int axis = 0; axis < 3; axis++)
                {
                    min[axis] = Math.Min(min[axis], mesh.xyz[i * 3 + axis]);
                    max[axis] = Math.Max(max[axis], mesh.xyz[i * 3 + axis]);
                }
            }

            mesh.Translate(0.5f - (min.X + max.X) / 2, 0.5f - (min.Y + max.Y) / 2, 0.5f - (min.Z + max.Z) / 2);
            float size = Math.Max(max.X - min.X, Math.Max(max.Y - min.Y, max.Z - min.Z));
            float scale = 0.9f / Math.Max(size, 0.01f);
            mesh.Scale(new Vec3f(0.5f, 0.5f, 0.5f), scale, scale, scale);
        }
    }
}
