using System;
using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace ModularGear
{
    /// <summary>The item's own textures, with those of the fitted parts swapped in.</summary>
    public class PartTextureSource : ITexPositionSource
    {
        private readonly ICoreClientAPI capi;
        private readonly ITextureAtlasAPI atlas;
        private readonly Item item;
        private readonly Dictionary<string, AssetLocation> replaced;
        private readonly Dictionary<string, AssetLocation> shapeTextures;

        public PartTextureSource(ICoreClientAPI capi, ITextureAtlasAPI atlas, Item item, Dictionary<string, AssetLocation> replaced)
        {
            this.capi = capi;
            this.atlas = atlas;
            this.item = item;
            this.replaced = replaced;
            shapeTextures = item.Shape?.Base == null ? null : capi.TesselatorManager.GetCachedShape(item.Shape.Base)?.Textures;
        }

        public Size2i AtlasSize => atlas.Size;

        public TextureAtlasPosition this[string textureCode]
        {
            get
            {
                if (!replaced.TryGetValue(textureCode, out AssetLocation path))
                {
                    if (item.Textures.TryGetValue(textureCode, out CompositeTexture texture)) path = texture.Baked?.BakedName ?? texture.Base;
                    else shapeTextures?.TryGetValue(textureCode, out path);
                }
                if (path == null) return atlas.UnknownTexturePosition;

                TextureAtlasPosition position = atlas[path];
                if (position != null) return position;

                // Vanilla draws "null" faces with a missing texture on purpose, so don't log it
                IAsset asset = capi.Assets.TryGet(path.Clone().WithPathPrefixOnce("textures/").WithPathAppendixOnce(".png"));
                if (asset != null) atlas.GetOrInsertTexture(path, out _, out position, () => asset.ToBitmap(capi));
                return position ?? atlas.UnknownTexturePosition;
            }
        }
    }

    /// <summary>Uploaded meshes of tools with non-default parts, one per combination.</summary>
    public class PartMeshCache : IDisposable
    {
        private readonly ICoreClientAPI capi;
        private readonly Dictionary<string, MultiTextureMeshRef> meshes = new Dictionary<string, MultiTextureMeshRef>();

        public PartMeshCache(ICoreClientAPI capi)
        {
            this.capi = capi;
        }

        public MultiTextureMeshRef GetOrCreate(string key, Func<MeshData> build)
        {
            if (!meshes.TryGetValue(key, out MultiTextureMeshRef mesh))
            {
                MeshData data = build();
                meshes[key] = mesh = data == null ? null : capi.Render.UploadMultiTextureMesh(data);
            }
            return mesh;
        }

        public void Dispose()
        {
            foreach (MultiTextureMeshRef mesh in meshes.Values) mesh?.Dispose();
            meshes.Clear();
        }
    }
}
