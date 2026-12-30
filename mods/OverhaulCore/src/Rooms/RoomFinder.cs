using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace OverhaulCore.Rooms
{
    /// <summary>
    /// The shared room check, on server and client. <see cref="Look"/> tells whether a position is in a room, sheltered
    /// or outdoors. It changes nothing in the game by itself.
    /// </summary>
    public class RoomFinder : ModSystem
    {
        /// <summary>Largest room, in blocks of air, and its largest extent on any axis.</summary>
        public const int MaxVolume = 20000;
        public const int MaxExtent = 96;

        private const int Reach = MaxExtent - 1;
        private const int Span = Reach * 2 + 1;
        private const int ChunkSize = GlobalConstants.ChunkSize;

        /// <summary>A space is searched again at most once per this many times the last search took, so big caves stay cheap.</summary>
        private const int RestFactor = 250;
        /// <summary>But never longer than this, or one hiccup during a search would keep a small room out of date for many seconds.</summary>
        private const int LongestRestMs = 3000;
        /// <summary>The game relights about one block per millisecond, so after a pasted building the light can lag for a minute. When to look again after a change.</summary>
        private static readonly int[] LightRechecksMs = { 10000, 60000 };
        private const int IncompleteRetryMs = 2000;
        private const int MaxSpacesPerChunk = 64;

        /// <summary>Of the 25 columns around a spot, how many need a roof for it to count as sheltered.</summary>
        private const int RoofedColumns = 13;

        private readonly object searchLock = new();
        private readonly Dictionary<long, List<AirSpace>> spacesByChunk = new();
        private readonly Dictionary<long, long> changedMs = new();
        private readonly ConcurrentDictionary<int, ICachingBlockAccessor> accessors = new();

        private ICoreAPI api;
        private WallRules walls;
        private int lightSettlesMs;

        // Working memory of a search. Only touched inside searchLock.
        private readonly ulong[] seen = new ulong[(Span * Span * Span + 63) / 64];
        private readonly short[] topOfColumn = new short[Span * Span];
        private readonly List<int> cells = new();
        private readonly List<int> parents = new();
        private readonly List<int> columns = new();
        private readonly HashSet<BlockPos> drafty = new();
        private readonly Dictionary<BlockPos, string> features = new();
        private readonly HashSet<long> chunks = new();

        /// <summary>How many searches were made and how long they took, for test commands.</summary>
        public int Searches { get; private set; }
        public double SearchMs { get; private set; }
        public double SlowestMs { get; private set; }

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            // Light is worked out a moment after a block changes; the client also waits for the server's.
            lightSettlesMs = api.Side == EnumAppSide.Server ? 1000 : 2500;
            api.Event.ChunkDirty += OnChunkDirty;
        }

        public override void Dispose()
        {
            foreach (ICachingBlockAccessor accessor in accessors.Values) accessor.Dispose();
            accessors.Clear();
        }

        /// <summary>What kind of place this is, or null if its chunk isn't loaded or it isn't in the normal world.</summary>
        public Place? Look(BlockPos pos)
        {
            if (pos.dimension != 0) return null;
            IBlockAccessor ba = api.World.BlockAccessor;
            if (!ba.IsValidPos(pos) || ba.GetChunkAtBlockPos(pos) == null) return null;

            // A solid block, such as a crate, is where the air around it is.
            Block block = ba.GetBlock(pos);
            if (block.Id != 0 && IsClosed(block, pos)) return LookBeside(ba, pos);
            return LookInAir(ba, block, pos);
        }

        private Place? LookBeside(IBlockAccessor ba, BlockPos pos)
        {
            Place? best = null;
            foreach (BlockFacing face in BlockFacing.ALLFACES)
            {
                BlockPos beside = pos.AddCopy(face);
                if (!ba.IsValidPos(beside) || ba.GetChunkAtBlockPos(beside) == null) continue;
                Block block = ba.GetBlock(beside);
                if (block.Id != 0 && IsClosed(block, beside)) continue;
                Place place = LookInAir(ba, block, beside);
                if (best == null || place.Kind > best.Value.Kind) best = place;
            }
            return best;
        }

        private static bool IsClosed(Block block, BlockPos pos)
        {
            foreach (BlockFacing face in BlockFacing.ALLFACES)
            {
                if (block.GetRetention(pos, face, EnumRetentionType.Heat) == 0) return false;
            }
            return true;
        }

        private Place LookInAir(IBlockAccessor ba, Block block, BlockPos pos)
        {
            if (IsUnderSky(ba, block, pos)) return new Place(PlaceKind.Outdoors, null);

            AirSpace space;
            lock (searchLock) space = SpaceAt(pos);
            if (space.Sealed) return new Place(PlaceKind.Room, space);
            return new Place(IsRoofed(ba, pos) ? PlaceKind.Sheltered : PlaceKind.Outdoors, space);
        }

        /// <summary>Searches from this spot for the nearest way out. Null if it is sealed, or if the space is too big to tell.</summary>
        public Leak? FindLeak(BlockPos pos)
        {
            if (pos.dimension != 0 || api.World.BlockAccessor.GetChunkAtBlockPos(pos) == null) return null;
            lock (searchLock)
            {
                Search(pos, out Leak? leak);
                return leak;
            }
        }

        /// <summary>Whether a door seals and lets a draft through. Null if this isn't a door.</summary>
        public (bool Seals, bool Drafty)? Door(BlockPos pos)
        {
            lock (searchLock) return Walls.Door(api.World.BlockAccessor.GetBlock(pos), pos);
        }

        /// <summary>Whether air stops at this face of a slab, stairs or chiselled block, counting the block it touches. Null for other blocks.</summary>
        public bool? SealsAt(BlockPos pos, BlockFacing face)
        {
            IBlockAccessor ba = api.World.BlockAccessor;
            Block block = ba.GetBlock(pos);
            lock (searchLock)
            {
                if (!Walls.IsShaped(block)) return null;
                Walls.Begin();
                BlockPos next = pos.AddCopy(face);
                return Walls.Between(ba, block, pos, ba.GetBlock(next), next, face, out _) != 0;
            }
        }

        // Blocks are only known after both sides finished loading.
        private WallRules Walls => walls ??= new WallRules(api);

        private AirSpace SpaceAt(BlockPos pos)
        {
            long now = api.World.ElapsedMilliseconds;
            AirSpace known = null;
            if (spacesByChunk.TryGetValue(ChunkKey(pos.X / ChunkSize, pos.Y / ChunkSize, pos.Z / ChunkSize), out List<AirSpace> here))
            {
                foreach (AirSpace space in here)
                {
                    if (!space.Contains(pos)) continue;
                    if (known == null || (known.Dirty && !space.Dirty)) known = space;
                }
            }

            if (known != null)
            {
                bool outdated = known.Dirty || (known.RecheckMs > 0 && now >= known.RecheckMs) || (known.Incomplete && now - known.SearchedMs > IncompleteRetryMs);
                if (!outdated || now - known.SearchedMs < Math.Min(known.CostMs * RestFactor, LongestRestMs)) return known;
                Forget(known);
            }

            AirSpace found = Search(pos, out _);
            found.SearchedMs = now;
            Remember(found, now);
            return found;
        }

        private void Remember(AirSpace space, long now)
        {
            foreach (long chunk in space.Chunks)
            {
                if (!spacesByChunk.TryGetValue(chunk, out List<AirSpace> list)) spacesByChunk[chunk] = list = new List<AirSpace>();
                list.RemoveAll(s => s.Dirty && now - s.SearchedMs > 60000);
                if (list.Count >= MaxSpacesPerChunk) Forget(list[0]);
                list.Add(space);

                // The light may not have caught up with the last change yet, so look again when it should have.
                if (!changedMs.TryGetValue(chunk, out long changed)) continue;
                long since = now - changed;
                int wait = since < lightSettlesMs ? lightSettlesMs : Array.Find(LightRechecksMs, ms => since < ms);
                if (wait > 0) space.RecheckMs = space.RecheckMs == 0 ? changed + wait : Math.Min(space.RecheckMs, changed + wait);
            }
        }

        private void Forget(AirSpace space)
        {
            foreach (long chunk in space.Chunks)
            {
                if (spacesByChunk.TryGetValue(chunk, out List<AirSpace> list)) list.Remove(space);
            }
        }

        private void OnChunkDirty(Vec3i coord, IWorldChunk chunk, EnumChunkDirtyReason reason)
        {
            long key = ChunkKey(coord.X, coord.Y, coord.Z);
            lock (searchLock)
            {
                long now = api.World.ElapsedMilliseconds;
                if (changedMs.Count > 4096)
                {
                    foreach (var old in new List<KeyValuePair<long, long>>(changedMs))
                    {
                        if (now > old.Value + LightRechecksMs[^1]) changedMs.Remove(old.Key);
                    }
                }
                changedMs[key] = now;
                if (!spacesByChunk.TryGetValue(key, out List<AirSpace> list)) return;
                foreach (AirSpace space in list) space.Dirty = true;
                if (list.Count == 0) spacesByChunk.Remove(key);
            }
        }

        private AirSpace Search(BlockPos start, out Leak? leak)
        {
            long began = Stopwatch.GetTimestamp();
            WallRules walls = Walls;
            walls.Begin();
            int thread = Environment.CurrentManagedThreadId;
            if (!accessors.TryGetValue(thread, out ICachingBlockAccessor ba)) accessors[thread] = ba = api.World.GetCachingBlockAccessor(false, false);
            ba.Begin();

            int baseX = start.X - Reach, baseY = start.Y - Reach, baseZ = start.Z - Reach;
            int minX = Reach, minY = Reach, minZ = Reach, maxX = Reach, maxY = Reach, maxZ = Reach;
            int cooling = 0, other = 0;
            bool incomplete = false, tooBig = false;
            int sky = -1;
            var pos = new BlockPos(0);
            var next = new BlockPos(0);

            Visit(Pack(Reach, Reach, Reach), -1);
            for (int i = 0; i < cells.Count && !tooBig; i++)
            {
                int cell = cells[i];
                int x = cell >> 16, y = (cell >> 8) & 0xff, z = cell & 0xff;
                pos.Set(baseX + x, baseY + y, baseZ + z);
                Block block = ba.GetBlock(pos);

                if (IsUnderSky(ba, block, pos))
                {
                    sky = i;
                    break;
                }
                chunks.Add(ChunkKey(pos.X / ChunkSize, pos.Y / ChunkSize, pos.Z / ChunkSize));
                if (block.Id != 0) NoteFeature(walls, block, pos);

                foreach (BlockFacing face in BlockFacing.ALLFACES)
                {
                    int nx = x + face.Normali.X, ny = y + face.Normali.Y, nz = z + face.Normali.Z;
                    next.Set(baseX + nx, baseY + ny, baseZ + nz);
                    if (!ba.IsValidPos(next))
                    {
                        other++;
                        continue;
                    }

                    Block neighbour = ba.GetBlock(next);
                    if (!ba.LastChunkLoaded)
                    {
                        incomplete = true;
                        chunks.Add(ChunkKey(next.X / ChunkSize, next.Y / ChunkSize, next.Z / ChunkSize));
                        continue;
                    }

                    int wall = walls.Between(ba, block, pos, neighbour, next, face, out bool draft);
                    if (wall != 0)
                    {
                        if (wall < 0) cooling -= wall;
                        else other += wall;
                        chunks.Add(ChunkKey(next.X / ChunkSize, next.Y / ChunkSize, next.Z / ChunkSize));
                        if (draft) drafty.Add(next.Copy());
                        if (neighbour.Id != 0) NoteFeature(walls, neighbour, next);
                        continue;
                    }

                    if (nx < 0 || ny < 0 || nz < 0 || nx >= Span || ny >= Span || nz >= Span)
                    {
                        tooBig = true;
                        break;
                    }
                    if (!Visit(Pack(nx, ny, nz), i)) continue;

                    minX = Math.Min(minX, nx); maxX = Math.Max(maxX, nx);
                    minY = Math.Min(minY, ny); maxY = Math.Max(maxY, ny);
                    minZ = Math.Min(minZ, nz); maxZ = Math.Max(maxZ, nz);
                    if (maxX - minX >= MaxExtent || maxY - minY >= MaxExtent || maxZ - minZ >= MaxExtent || cells.Count > MaxVolume)
                    {
                        tooBig = true;
                        break;
                    }
                }
            }

            leak = sky < 0 ? null : LeakTo(sky, ba, baseX, baseY, baseZ);
            var space = new AirSpace
            {
                Sealed = sky < 0 && !tooBig,
                Incomplete = incomplete && sky < 0 && !tooBig,
                Volume = cells.Count,
                CoolingFaces = cooling,
                OtherFaces = other,
                Box = new Cuboidi(baseX + minX, baseY + minY, baseZ + minZ, baseX + maxX, baseY + maxY, baseZ + maxZ),
                Chunks = new long[chunks.Count],
                DraftyDoors = new List<BlockPos>(drafty),
                Features = FeatureList()
            };
            chunks.CopyTo(space.Chunks);
            if (space.Chunks.Length == 0) space.Chunks = new[] { ChunkKey(start.X / ChunkSize, start.Y / ChunkSize, start.Z / ChunkSize) };
            FillCells(space, minX, minY, minZ);
            if (space.Sealed) CountDaylight(space, ba, baseX, baseY, baseZ);
            Clear();

            space.CostMs = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
            Searches++;
            SearchMs += space.CostMs;
            SlowestMs = Math.Max(SlowestMs, space.CostMs);
            return space;
        }

        private bool Visit(int cell, int parent)
        {
            int x = cell >> 16, y = (cell >> 8) & 0xff, z = cell & 0xff;
            int index = (x * Span + y) * Span + z;
            ulong flag = 1UL << (index & 63);
            if ((seen[index >> 6] & flag) != 0) return false;
            seen[index >> 6] |= flag;

            // Stored as height + 1, so 0 means the column hasn't been reached.
            int column = x * Span + z;
            if (topOfColumn[column] == 0) columns.Add(column);
            if (topOfColumn[column] < y + 1) topOfColumn[column] = (short)(y + 1);

            cells.Add(cell);
            parents.Add(parent);
            return true;
        }

        private void Clear()
        {
            foreach (int cell in cells)
            {
                int index = ((cell >> 16) * Span + ((cell >> 8) & 0xff)) * Span + (cell & 0xff);
                seen[index >> 6] = 0;
            }
            foreach (int column in columns) topOfColumn[column] = 0;
            cells.Clear();
            parents.Clear();
            columns.Clear();
            drafty.Clear();
            features.Clear();
            chunks.Clear();
        }

        private void NoteFeature(WallRules walls, Block block, BlockPos pos)
        {
            string code = walls.FeatureOf(block);
            if (code != null && !features.ContainsKey(pos)) features[pos.Copy()] = code;
        }

        private List<RoomFeature> FeatureList()
        {
            var list = new List<RoomFeature>(features.Count);
            foreach (var feature in features) list.Add(new RoomFeature(feature.Value, feature.Key));
            return list;
        }

        private void FillCells(AirSpace space, int minX, int minY, int minZ)
        {
            int sizeX = space.SizeX, sizeZ = space.SizeZ;
            space.Cells = new byte[(sizeX * space.SizeY * sizeZ + 7) / 8];
            foreach (int cell in cells)
            {
                int index = ((((cell >> 8) & 0xff) - minY) * sizeZ + (cell & 0xff) - minZ) * sizeX + (cell >> 16) - minX;
                space.Cells[index >> 3] |= (byte)(1 << (index & 7));
            }
        }

        private void CountDaylight(AirSpace space, IBlockAccessor ba, int baseX, int baseY, int baseZ)
        {
            var pos = new BlockPos(0);
            foreach (int column in columns)
            {
                pos.Set(baseX + column / Span, baseY + topOfColumn[column] - 1, baseZ + column % Span);
                if (ba.GetLightLevel(pos, EnumLightLevelType.OnlySunLight) >= api.World.SunBrightness - 1) space.SunnyColumns++;
                else space.DarkColumns++;
            }
        }

        /// <summary>The opening is the last spot on the way out that still has a roof over it.</summary>
        private Leak LeakTo(int sky, IBlockAccessor ba, int baseX, int baseY, int baseZ)
        {
            var path = new List<int>();
            for (int i = sky; i >= 0; i = parents[i]) path.Add(cells[i]);
            path.Reverse();
            BlockPos At(int step) => new(baseX + (path[step] >> 16), baseY + ((path[step] >> 8) & 0xff), baseZ + (path[step] & 0xff), 0);
            int last = path.Count - 1;
            return new Leak(At(Math.Max(0, last - 1)), At(Math.Min(3, last)), last);
        }

        private static bool IsUnderSky(IBlockAccessor ba, Block block, BlockPos pos)
        {
            int top = ba.GetRainMapHeightAt(pos);
            // A chest is the top block of its own column and still under the sky, but the space below a top slab isn't.
            return top < pos.Y || (top == pos.Y && !CoversTop(block, pos));
        }

        private static bool CoversTop(Block block, BlockPos pos) => block.SideSolid[BlockFacing.UP.Index] || block.GetRetention(pos, BlockFacing.UP, EnumRetentionType.Heat) != 0;

        private static bool IsRoofed(IBlockAccessor ba, BlockPos pos)
        {
            int roofed = 0;
            for (int dx = -2; dx <= 2; dx++)
            for (int dz = -2; dz <= 2; dz++)
            {
                if (ba.GetRainMapHeightAt(pos.X + dx, pos.Z + dz) > pos.Y) roofed++;
            }
            return roofed >= RoofedColumns;
        }

        private static int Pack(int x, int y, int z) => x << 16 | y << 8 | z;

        private static long ChunkKey(int x, int y, int z) => (long)x << 42 | (long)z << 21 | (uint)y;
    }
}
