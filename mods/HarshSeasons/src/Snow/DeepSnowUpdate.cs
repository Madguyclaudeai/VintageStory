using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace HarshSeasons
{
    /// <summary>A snow update worked out by us. Its vanilla SetBlocks stays empty; the patch applies Changes instead.</summary>
    public class DeepSnowChunk : UpdateSnowLayerChunk
    {
        public readonly List<BlockChange> Changes = new List<BlockChange>();

        /// <summary>Plants under the snow, by position in the column, or null if nothing about them changed.</summary>
        public Dictionary<int, int> Buried;

        public readonly struct BlockChange
        {
            public readonly BlockPos Pos;
            public readonly int OldId, NewId;

            public BlockChange(BlockPos pos, int oldId, int newId)
            {
                Pos = pos;
                OldId = oldId;
                NewId = newId;
            }
        }
    }

    /// <summary>
    /// Works out new snow for one chunk column where snow can get deeper than three layers. Snow stacks as full
    /// snow blocks with loose layers on top. Grass and flowers it covers are remembered and come back in the thaw.
    /// </summary>
    public class DeepSnowUpdate
    {
        public const string BuriedKey = "harshseasons:buriedplants";
        private const int Size = GlobalConstants.ChunkSize;
        private const int BlockLayers = 8;

        private readonly ICoreServerAPI api;
        private readonly SnowDepthSystem depth;
        private readonly IServerMapChunk mapChunk;
        private readonly int chunkX, chunkZ, mapHeight;
        private readonly Dictionary<int, IWorldChunk> chunks = new Dictionary<int, IWorldChunk>();
        private readonly Block[] snow = new Block[BlockLayers + 1];
        private readonly DeepSnowChunk result = new DeepSnowChunk();
        private Dictionary<int, int> buried;
        private bool missingChunk, buriedChanged;

        public DeepSnowUpdate(SnowDepthSystem depth, IServerMapChunk mapChunk, Vec2i chunkPos)
        {
            this.depth = depth;
            this.mapChunk = mapChunk;
            api = depth.Api;
            chunkX = chunkPos.X;
            chunkZ = chunkPos.Y;
            mapHeight = api.World.BlockAccessor.MapSizeY;
            for (int i = 1; i < BlockLayers; i++) snow[i] = api.World.GetBlock(new AssetLocation("snowlayer-" + i));
            snow[0] = api.World.GetBlock(0);
            snow[BlockLayers] = api.World.GetBlock(new AssetLocation("meltablesnowblock"));
        }

        /// <summary>Whether this column has, or could get, more snow than vanilla handles.</summary>
        public static bool AppliesTo(SnowDepthSystem depth, IServerMapChunk mapChunk, Vec2i chunkPos)
        {
            if (mapChunk.GetModdata(BuriedKey) is { Length: > 0 }) return true;
            ushort[] heights = mapChunk.RainHeightMap;
            int highest = 0;
            for (int i = 0; i < heights.Length; i += 33) highest = Math.Max(highest, heights[i]);
            return depth.MaxLayersAt(chunkPos.X, highest, chunkPos.Y) > SnowDepthSystem.VanillaLayers;
        }

        /// <param name="deltaAt">Layers of snow gained or lost since the last update at a world position.</param>
        /// <returns>Null if part of the column isn't loaded.</returns>
        public DeepSnowChunk Run(System.Func<int, int, int, float> deltaAt)
        {
            byte[] saved = mapChunk.GetModdata(BuriedKey);
            buried = saved is { Length: > 0 } ? SerializerUtil.Deserialize<Dictionary<int, int>>(saved) : new Dictionary<int, int>();

            for (int i = 0; i < Size * Size; i++)
            {
                UpdateColumn(chunkX * Size + i % Size, chunkZ * Size + i / Size, i, deltaAt);
                if (missingChunk) return null;
            }
            UncoverPlants();
            if (missingChunk) return null;

            if (buriedChanged) result.Buried = buried;
            return result;
        }

        private void UpdateColumn(int x, int z, int index, System.Func<int, int, int, float> deltaAt)
        {
            int y = GameMath.Clamp(mapChunk.RainHeightMap[index], 1, mapHeight - 4);

            // Loose layers and plants may not count for the rain map, so look a little above it.
            while (y < mapHeight - 4 && (IsSnow(SolidAt(x, y + 1, z)) || IsBuryable(SolidAt(x, y + 1, z)))) y++;

            int layers = 0;
            int top = y;
            Block ground = SolidAt(x, y, z);
            while (IsSnow(ground) && y > 1)
            {
                layers += (int)ground.GetSnowLevel(new BlockPos(x, y, z, 0));
                ground = SolidAt(x, --y, z);
            }
            if (missingChunk) return;
            if (ground is BlockSnow) return; // Built by a player, so it stays

            var groundPos = new BlockPos(x, y, z, 0);
            bool onPlant = layers == 0 && IsBuryable(ground);
            if (layers == 0 && LiquidAt(x, y, z).IsLiquid() && ground.GetSnowLevel(groundPos) == 0) return;

            bool coveredShape = !onPlant && layers == 0 && ground.GetSnowCoveredVariant(groundPos, 1) != null;
            if (onPlant || coveredShape) layers = (int)ground.GetSnowLevel(groundPos);

            float jitter = GameMath.MurmurHash3Mod(x, 0, z, 150) / 300f + 0.1f;
            float amount = mapChunk.SnowAccum[index];
            if (LayersOf(amount, jitter) != layers) amount = layers == 0 ? Math.Min(amount, 0) : layers + jitter + 0.5f;

            int max = depth.MaxLayersAt(chunkX, y, chunkZ);
            float delta = deltaAt(x, y, z);
            if (delta > 0)
            {
                if (max > SnowDepthSystem.VanillaLayers) delta *= depth.Config.SnowfallMultiplier;
                // Never takes snow away, or a player's snow wall would shrink when it snows.
                amount = Math.Max(amount, Math.Min(amount + delta, max + 0.6f));
            }
            else amount = Math.Max(-1f, amount + delta);
            mapChunk.SnowAccum[index] = amount;

            int wanted = LayersOf(amount, jitter);
            if (wanted == layers) return;

            if (coveredShape)
            {
                if (SolidAt(x, y + 1, z).Replaceable < 6000) return;
                Block variant = ground.GetSnowCoveredVariant(groundPos, Math.Min(SnowDepthSystem.VanillaLayers, wanted));
                if (variant != null) Change(groundPos, ground, variant);
                return;
            }

            if (onPlant)
            {
                if (wanted <= SnowDepthSystem.VanillaLayers)
                {
                    Change(groundPos, ground, ground.GetSnowCoveredVariant(groundPos, wanted));
                    return;
                }
                buried[ColumnKey(x, y, z)] = ground.Id;
                buriedChanged = true;
                Stack(x, y, z, wanted, top);
                return;
            }

            if (layers == 0 && !ground.AllowSnowCoverage(api.World, groundPos)) return;

            if (wanted <= SnowDepthSystem.VanillaLayers && buried.TryGetValue(ColumnKey(x, y + 1, z), out int plantId))
            {
                Stack(x, y + 2, z, 0, top);
                RestorePlant(x, y + 1, z, plantId, wanted);
                return;
            }
            Stack(x, y + 1, z, wanted, top);
        }

        /// <summary>Makes the snow from this height up exactly this deep, as far as there is room for it.</summary>
        private void Stack(int x, int fromY, int z, int layers, int oldTop)
        {
            for (int y = fromY; (layers > 0 || y <= oldTop) && y < mapHeight - 1; y++)
            {
                Block old = SolidAt(x, y, z);
                bool free = old.Id == 0 && LiquidAt(x, y, z).Id == 0;
                if (!free && !IsSnow(old) && !IsBuryable(old)) return;

                int here = GameMath.Clamp(layers, 0, BlockLayers);
                Change(new BlockPos(x, y, z, 0), old, snow[here]);
                layers -= here;
            }
        }

        /// <summary>Brings back plants whose snow was dug or melted away between updates.</summary>
        private void UncoverPlants()
        {
            if (buried.Count == 0) return;
            foreach (KeyValuePair<int, int> plant in new List<KeyValuePair<int, int>>(buried))
            {
                int x = chunkX * Size + plant.Key % Size;
                int z = chunkZ * Size + plant.Key / Size % Size;
                int y = plant.Key / (Size * Size);
                var pos = new BlockPos(x, y, z, 0);
                if (result.Changes.Exists(c => c.Pos.Equals(pos))) continue;

                Block now = SolidAt(x, y, z);
                if (IsSnow(now) && now.GetSnowLevel(pos) > SnowDepthSystem.VanillaLayers) continue;
                if (IsBuryable(now)) Forget(plant.Key);
                else if ((now.Id == 0 || IsSnow(now)) && SolidAt(x, y - 1, z).Fertility > 0)
                {
                    RestorePlant(x, y, z, plant.Value, (int)now.GetSnowLevel(pos));
                }
                else Forget(plant.Key);
            }
        }

        private void Forget(int key)
        {
            buried.Remove(key);
            buriedChanged = true;
        }

        private void RestorePlant(int x, int y, int z, int plantId, int layers)
        {
            var pos = new BlockPos(x, y, z, 0);
            Block plant = api.World.GetBlock(plantId);
            if (plant != null && plant.Id != 0) Change(pos, SolidAt(x, y, z), plant.GetSnowCoveredVariant(pos, layers) ?? plant);
            Forget(ColumnKey(x, y, z));
        }

        private void Change(BlockPos pos, Block old, Block now)
        {
            if (now == null || old.Id == now.Id) return;
            result.Changes.Add(new DeepSnowChunk.BlockChange(pos, old.Id, now.Id));
        }

        private static int LayersOf(float amount, float jitter) => Math.Max(0, (int)Math.Floor(amount - jitter));

        private static int ColumnKey(int x, int y, int z) => (y * Size + z % Size) * Size + x % Size;

        /// <summary>Snow that fell. The game's other snow block, which players build with, stays.</summary>
        private static bool IsSnow(Block block) => block is BlockSnowLayer || block is BlockSnow { SnowAccumAffected: true };

        /// <summary>One block tall plants without anything stored in them, which can safely be put back later.</summary>
        public static bool IsBuryable(Block block)
        {
            return block is BlockPlant && block.EntityClass == null && block.snowCovered3 != null
                && !(block is BlockBerryBush) && !(block is BlockReeds) && !(block is BlockWaterPlant);
        }

        private Block SolidAt(int x, int y, int z) => BlockAt(x, y, z, Vintagestory.API.Common.BlockLayersAccess.Default);

        private Block LiquidAt(int x, int y, int z) => BlockAt(x, y, z, Vintagestory.API.Common.BlockLayersAccess.Fluid);

        private Block BlockAt(int x, int y, int z, int layer)
        {
            int cy = y / Size;
            if (!chunks.TryGetValue(cy, out IWorldChunk chunk))
            {
                chunk = api.WorldManager.GetChunk(chunkX, cy, chunkZ);
                chunks[cy] = chunk;
            }
            if (chunk == null)
            {
                missingChunk = true;
                return snow[0];
            }
            return chunk.GetLocalBlockAtBlockPos(api.World, x, y, z, layer);
        }
    }
}
