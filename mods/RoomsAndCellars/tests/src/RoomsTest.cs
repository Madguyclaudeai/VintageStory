using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using OverhaulCore.Rooms;
using RoomsAndCellars;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace RoomsTest
{
    /// <summary>"/roomstest" builds small rooms high above spawn, checks them and writes "[roomstest]" lines to server-main.log.</summary>
    public class RoomsTestSystem : ModSystem
    {
        private const float Close = 0.011f;
        private const int Wide = 11, Deep = 8;

        private ICoreServerAPI api;
        private RoomsSystem rooms;
        private RoomRegistry registry;
        private int baseX, baseY, baseZ, passed, failed;
        private IBulkBlockAccessor blocks;
        private int stone, planks, glass, slabUp, slabDown;

        public override void StartServerSide(ICoreServerAPI api)
        {
            this.api = api;
            rooms = api.ModLoader.GetModSystem<RoomsSystem>();
            registry = api.ModLoader.GetModSystem<RoomRegistry>();
            api.ChatCommands.Create("roomstest").RequiresPrivilege(Privilege.controlserver).HandleWith(_ =>
            {
                Load();
                return TextCommandResult.Success("started");
            });
        }

        private void Log(string text) => api.Logger.Notification("[roomstest] " + text);

        private void Check(string name, bool ok, string details = "")
        {
            if (ok) passed++;
            else failed++;
            Log((ok ? "ok    " : "FAIL  ") + name + (details == "" ? "" : ": " + details));
        }

        private void CheckNear(string name, float value, float expected) => Check(name, Math.Abs(value - expected) <= Close, $"{value:0.000}, expected {expected:0.00}");

        private void After(int ms, Action action) => api.Event.RegisterCallback(_ =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                Check("no exception", false, e.ToString());
            }
        }, ms);

        private int Id(string code) => api.World.GetBlock(new AssetLocation(code))?.Id ?? throw new InvalidOperationException("No block " + code);

        private BlockPos At(int x, int y, int z) => new(baseX + x, baseY + y, baseZ + z, 0);

        /// <summary>Staged until the next Commit.</summary>
        private void Set(int id, int x, int y, int z) => blocks.SetBlock(id, At(x, y, z));

        /// <summary>A hollow box; x, y, z is its lowest inside corner.</summary>
        private void Box(int x, int y, int z, int sizeX, int sizeY, int sizeZ, int wall, int roof = -1)
        {
            for (int i = -1; i <= sizeX; i++)
            for (int j = -1; j <= sizeY; j++)
            for (int k = -1; k <= sizeZ; k++)
            {
                bool inside = i >= 0 && j >= 0 && k >= 0 && i < sizeX && j < sizeY && k < sizeZ;
                if (!inside) Set(j == sizeY && roof >= 0 ? roof : wall, x + i, y + j, z + k);
            }
        }

        private void Fill(int id, int x1, int y1, int z1, int x2, int y2, int z2)
        {
            for (int x = x1; x <= x2; x++)
            for (int y = y1; y <= y2; y++)
            for (int z = z1; z <= z2; z++) Set(id, x, y, z);
        }

        private Place Look(int x, int y, int z) => rooms.Finder.Look(At(x, y, z)) ?? throw new InvalidOperationException($"no place at {x}, {y}, {z}: {(api.World.BlockAccessor.GetChunkAtBlockPos(At(x, y, z)) == null ? "not loaded" : api.World.BlockAccessor.GetBlock(At(x, y, z)).Code)}");

        private float RateAt25(int x, int y, int z) => rooms.CellarOf(Look(x, y, z).Space).PerishRate(25, api.World.BlockAccessor.GetLightLevel(At(x, y, z), EnumLightLevelType.OnlySunLight));

        private void CheckKind(string name, PlaceKind expected, int x, int y, int z)
        {
            Place place = Look(x, y, z);
            Check(name, place.Kind == expected, $"{place.Kind}, {place.Space?.Volume ?? 0} blocks");
        }

        private void Load()
        {
            BlockPos spawn = api.World.DefaultSpawnPosition.AsBlockPos;
            baseX = spawn.X / 32 * 32;
            baseZ = spawn.Z / 32 * 32;
            // In the topmost layer of chunks, because mountains reach into the ones below.
            baseY = api.World.BlockAccessor.MapSizeY - 32;
            // The game relights one placed block per millisecond, which would take half a minute here, so Build does it in one go.
            blocks = api.World.GetBlockAccessorBulkUpdate(true, false);
            stone = Id("game:rock-granite");
            planks = Id("game:planks-oak-ud");
            glass = Id("game:glass-plain");
            slabUp = Id("game:plankslab-oak-up-free");
            slabDown = Id("game:plankslab-oak-down-free");

            int cx = baseX / 32, cz = baseZ / 32;
            api.WorldManager.LoadChunkColumnPriority(cx - 1, cz - 1, cx + Wide - 2, cz + Deep - 2, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => After(1500, Build) });
        }

        private void Build()
        {
            // Sizes
            Box(8, 4, 8, 7, 7, 7, stone);
            Box(40, 4, 8, 8, 7, 7, stone);
            Box(72, 4, 8, 10, 5, 10, stone);
            Box(104, 4, 8, 10, 10, 10, stone);
            Box(136, 4, 8, 5, 4, 5, planks);
            Box(168, 4, 8, 5, 4, 5, stone, glass);
            // A shaft of 6 with its hatch at the top, on a 5x4x5 cellar
            Box(200, 4, 8, 5, 4, 5, stone);
            Fill(stone, 201, 8, 9, 203, 14, 11);
            Fill(0, 202, 8, 10, 202, 13, 10);

            // Slab roofs. The first rests on the walls with its lower half open all round.
            Box(8, 4, 40, 5, 4, 5, stone, slabUp);
            Box(40, 4, 40, 5, 4, 5, stone, slabDown);
            Box(72, 4, 40, 5, 4, 5, stone);
            for (int i = 0; i < 25; i++) Set(i % 2 == 0 ? slabUp : slabDown, 72 + i % 5, 8, 40 + i / 5);
            // One wall of upright slabs that alternate between the inner and the outer half
            Box(104, 4, 40, 5, 4, 5, stone);
            int north = Id("game:plankslab-oak-north-free"), south = Id("game:plankslab-oak-south-free");
            for (int i = 0; i < 20; i++) Set((i + i / 5) % 2 == 0 ? north : south, 104 + i % 5, 4 + i / 5, 39);
            // Stairs as the edge of a roof
            Box(136, 4, 40, 5, 4, 5, stone);
            Fill(Id("game:plankstairs-oak-up-north-free"), 136, 8, 42, 140, 8, 42);

            // Chiselled walls: thick, a thin sheet in the middle, and one with a real hole
            Box(168, 4, 40, 5, 4, 5, stone);
            Chisel(170, 5, 39, (x, y, z) => z < 10);
            Box(200, 4, 40, 5, 4, 5, stone);
            Chisel(202, 5, 39, (x, y, z) => z < 2);
            Box(232, 4, 40, 5, 4, 5, stone);
            Chisel(234, 5, 39, (x, y, z) => x < 9);

            // Doors
            PlaceDoor("game:door-crude", 8, 72);
            PlaceDoor("game:door-solid-oak", 40, 72);
            PlaceDoor("game:door-ruined-windowed1", 72, 72);
            Box(104, 4, 72, 5, 4, 5, stone);
            Fill(0, 106, 4, 71, 106, 5, 71);
            Fill(Id("roomsandcellars:curtain-north"), 106, 4, 71, 106, 5, 71);

            // Shelter: a roof on posts, a cold frame of glass on posts, one block over your head
            Fill(stone, 136, 3, 72, 144, 3, 80);
            Fill(stone, 136, 8, 72, 144, 8, 80);
            Fill(stone, 168, 3, 72, 176, 3, 80);
            Fill(glass, 168, 8, 72, 176, 8, 80);
            Fill(stone, 200, 3, 72, 208, 3, 80);
            Set(stone, 204, 8, 76);
            // A dark tunnel, open at one end
            Box(232, 4, 72, 3, 3, 30, stone);
            Fill(0, 232, 4, 102, 234, 6, 102);

            // Halls
            Box(8, 4, 136, 40, 8, 40, stone);
            Box(72, 4, 136, 60, 8, 60, stone);

            // Greenhouses
            Box(168, 4, 136, 10, 5, 10, glass);
            Box(200, 4, 136, 10, 5, 10, glass);
            Set(Id("roomsandcellars:waterjars-north"), 200, 4, 136);
            foreach (int x in new[] { 170, 202 }) Set(Id("game:farmland-dry-medium"), x, 4, 140);
            Set(Id("game:farmland-dry-medium"), 172, 4, 76);

            // Upgrades
            int vent = Id("roomsandcellars:ventpipe");
            Box(232, 4, 136, 5, 5, 5, stone);
            Set(vent, 231, 4, 138);
            Set(vent, 231, 8, 138);
            Box(264, 4, 136, 5, 5, 5, stone);
            Set(vent, 263, 4, 138);
            // Two stubs with stone behind them, one of which has a pipe that climbs out
            Box(232, 4, 168, 5, 5, 5, stone);
            Fill(stone, 228, 3, 168, 230, 10, 172);
            Set(vent, 231, 4, 170);
            Set(vent, 231, 8, 170);
            Fill(vent, 230, 4, 170, 230, 4, 170);
            Box(264, 4, 168, 5, 5, 5, stone);
            Set(Id("roomsandcellars:icepit-empty"), 265, 4, 169);
            Box(8, 14, 40, 10, 6, 10, stone);
            Box(40, 14, 40, 10, 6, 10, stone);
            Fill(Id("roomsandcellars:strawceiling"), 40, 19, 40, 49, 19, 44);

            // Across a chunk border, and the case where the roof closes and is looked at in the same moment
            Box(28, 4, 104, 7, 4, 5, stone);
            Box(72, 4, 104, 5, 4, 5, stone);
            Fill(0, 72, 8, 104, 76, 8, 108);
            // One whose far half will be unloaded: its far side lies in the last row of loaded chunks
            Box(28, 4, 200, 7, 4, 5, stone);

            blocks.Commit();
            api.WorldManager.FullRelight(At(0, 0, 0), At((Wide - 2) * 32 - 1, 31, (Deep - 2) * 32 - 1));
            blocks = api.World.GetBlockAccessorBulkUpdate(true, true);
            After(3000, CheckAll);
        }

        private void Chisel(int x, int y, int z, System.Func<int, int, int, bool> keep)
        {
            blocks.Commit();
            BlockPos pos = At(x, y, z);
            api.World.BlockAccessor.SetBlock(Id("game:chiseledblock"), pos);
            var be = (BlockEntityMicroBlock)api.World.BlockAccessor.GetBlockEntity(pos);
            be.WasPlaced(api.World.GetBlock(stone), "test");
            var voxels = new BoolArray16x16x16();
            for (int i = 0; i < 16; i++)
            for (int j = 0; j < 16; j++)
            for (int k = 0; k < 16; k++) voxels[i, j, k] = keep(i, j, k);
            be.SetData(voxels, new byte[16, 16, 16]);
        }

        private void PlaceDoor(string code, int x, int z)
        {
            Box(x, 4, z, 5, 4, 5, stone);
            Fill(0, x + 2, 4, z - 1, x + 2, 5, z - 1);
            blocks.Commit();
            Block door = api.World.GetBlock(Id(code));
            BlockPos pos = At(x + 2, 4, z - 1);
            api.World.BlockAccessor.SetBlock(door.Id, pos);
            door.GetBehavior<BlockBehaviorDoor>().placeMultiblockParts(api.World, pos);
        }

        private void CheckAll()
        {
            CheckKind("7x7x7 is a room", PlaceKind.Room, 9, 5, 9);
            CheckNear("7x7x7 cellar", RateAt25(9, 5, 9), 0.26f);
            CheckNear("8x7x7 cellar", RateAt25(41, 5, 9), 0.28f);
            CheckNear("10x5x10 cellar", RateAt25(73, 5, 9), 0.33f);
            CheckNear("10x10x10 cellar", RateAt25(105, 5, 9), 0.65f);
            CheckNear("plank cellar, as the game has it", RateAt25(137, 5, 9), 0.54f);
            CheckNear("glass roof, as the game has it", RateAt25(169, 5, 9), 0.92f);
            CheckNear("cellar with a shaft of 6", RateAt25(201, 5, 9), 0.26f);

            CheckKind("raised slab roof leaks round the rim", PlaceKind.Sheltered, 10, 5, 42);
            CheckKind("low slab roof seals", PlaceKind.Room, 42, 5, 42);
            CheckKind("mixed slab roof seals", PlaceKind.Room, 74, 5, 42);
            CheckKind("mixed upright slabs seal", PlaceKind.Room, 106, 5, 42);
            CheckKind("stairs in a roof seal", PlaceKind.Room, 138, 5, 42);
            CheckKind("thick chiselled wall seals", PlaceKind.Room, 170, 5, 42);
            CheckKind("thin chiselled sheet seals", PlaceKind.Room, 202, 5, 42);
            CheckKind("chiselled hole leaks", PlaceKind.Sheltered, 234, 5, 42);

            CheckKind("crude door seals", PlaceKind.Room, 10, 5, 74);
            Check("crude door is drafty", Look(10, 5, 74).Space?.DraftyDoors.Count > 0);
            CheckNear("cellar behind a crude door", rooms.CellarOf(Look(10, 5, 74).Space).Cooling, 0.9f);
            CheckKind("plank door seals", PlaceKind.Room, 42, 5, 74);
            Check("plank door isn't drafty", Look(42, 5, 74).Space?.DraftyDoors.Count == 0);
            ToggleDoor(10, 71);
            ToggleDoor(42, 71);
            CheckKind("ruined windowed door leaks", PlaceKind.Sheltered, 74, 5, 74);
            CheckKind("curtain seals", PlaceKind.Room, 106, 5, 74);

            CheckKind("roof on posts is shelter", PlaceKind.Sheltered, 140, 5, 76);
            CheckKind("one block overhead isn't shelter", PlaceKind.Outdoors, 204, 5, 76);
            CheckKind("open sky is outdoors", PlaceKind.Outdoors, 156, 5, 76);
            CheckKind("dark tunnel is shelter", PlaceKind.Sheltered, 233, 5, 75);
            Check("dark tunnel is no room for the game either, so blue cheese stays", registry.GetRoomForPosition(At(233, 5, 75)).ExitCount > 0);
            Leak? leak = rooms.Finder.FindLeak(At(233, 5, 75));
            Check("leak found at the tunnel's mouth", leak != null && Math.Abs(leak.Value.Pos.Z - baseZ - 102) <= 1, leak == null ? "none" : $"{leak.Value.Pos.Z - baseZ}, {leak.Value.Distance} steps");
            Check("no leak in a sealed room", rooms.Finder.FindLeak(At(9, 5, 9)) == null);

            CheckKind("40x8x40 hall is a room", PlaceKind.Room, 9, 5, 137);
            Room hall = registry.GetRoomForPosition(At(30, 5, 150));
            Check("the game sees the hall as a room", hall.ExitCount == 0 && hall.Contains(At(47, 11, 175)) && !hall.IsSmallRoom);
            CheckKind("60x8x60 hall is over the limit", PlaceKind.Sheltered, 80, 5, 150);

            CheckNear("greenhouse", rooms.GreenhouseBonus(At(170, 5, 140)), 5);
            CheckNear("greenhouse with water jars", rooms.GreenhouseBonus(At(202, 5, 140)), 7);
            CheckNear("glass on posts", rooms.GreenhouseBonus(At(172, 5, 76)), 2);
            CheckNear("stone on posts", rooms.GreenhouseBonus(At(140, 5, 76)), 0);
            CheckFarmland("greenhouse farmland", 170, 140);
            CheckFarmland("farmland under glass on posts", 172, 76);

            RoomUpgrades Upgrades(int x, int y, int z) => rooms.UpgradesOf(Look(x, y, z).Space);
            Check("two vents work", Upgrades(233, 5, 137).Vented);
            CheckNear("vented cellar", RateAt25(233, 5, 137), 0.22f);
            Check("one vent doesn't", !Upgrades(265, 5, 137).Vented);
            Check("blocked vents don't", !Upgrades(233, 5, 169).Vented);
            Set(Id("roomsandcellars:ventpipe"), 230, 8, 170);
            Fill(Id("roomsandcellars:ventpipe"), 229, 4, 170, 229, 10, 170);
            blocks.Commit();

            CheckNear("straw misses", RateAt25(9, 15, 41), 0.38f);
            Check("half a straw ceiling counts", Upgrades(41, 15, 41).StrawCeiling);
            CheckNear("600 blocks under straw", RateAt25(41, 15, 41), 0.26f);

            var pit = (BlockEntityIcePit)api.World.BlockAccessor.GetBlockEntity(At(265, 4, 169));
            Check("empty ice pit does nothing", !Upgrades(266, 5, 170).Iced);
            pit.Fill(2);
            Check("filled ice pit cools", Upgrades(266, 5, 170).Iced);
            CheckNear("iced cellar", RateAt25(266, 5, 170), 0.18f);
            Check("ice pit looks full", api.World.BlockAccessor.GetBlock(At(265, 4, 169)).Variant["fill"] == "full");

            foreach (string block in new[] { "ventpipe", "icepit-empty", "strawceiling", "waterjars-north", "curtain-north" })
            {
                Check("recipe for " + block, api.World.GridRecipes.Any(r => r.Output?.ResolvedItemStack?.Collectible.Code.ToString() == "roomsandcellars:" + block));
            }

            foreach (Block block in api.World.Blocks.Where(b => b.Code?.Domain == "roomsandcellars"))
            {
                string name = new ItemStack(block).GetName(), description = Lang.GetMatchingIfExists("roomsandcellars:blockdesc-" + block.Code.Path);
                Check($"{block.Code.Path} has a name and a description", !name.Contains("block-") && description != null, name);
            }

            CheckContainer();

            Room near = registry.GetRoomForPosition(At(30, 5, 105));
            Check("border cellar is sealed", near.ExitCount == 0 && near.AnyChunkUnloaded == 0);
            Set(0, 35, 6, 106);
            Fill(stone, 72, 8, 104, 76, 8, 108);
            blocks.Commit();
            Place justClosed = Look(73, 5, 105);
            Log($"roof just closed: {justClosed.Kind}, sunny {justClosed.Space?.SunnyColumns}");
            After(4000, CheckChanges);
        }

        private void ToggleDoor(int x, int z)
        {
            var door = api.World.BlockAccessor.GetBlockEntity(At(x, 4, z)).GetBehavior<BEBehaviorDoor>();
            typeof(BEBehaviorDoor).GetField("opened", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(door, true);
            api.World.BlockAccessor.MarkBlockDirty(door.Pos);
            api.World.BlockAccessor.ExchangeBlock(door.Block.Id, door.Pos);
        }

        private void CheckFarmland(string name, int x, int z)
        {
            var farmland = (BlockEntityFastForwardGrowth)api.World.BlockAccessor.GetBlockEntity(At(x, 4, z));
            Type type = typeof(BlockEntityFastForwardGrowth);
            const BindingFlags hidden = BindingFlags.NonPublic | BindingFlags.Instance;
            type.GetField("totalHoursLastUpdate", hidden).SetValue(farmland, api.World.Calendar.TotalHours - 48);
            type.GetMethod("Update", hidden).Invoke(farmland, new object[] { 1f });
            Check(name + " gets its bonus", (int)type.GetField("roomness", hidden).GetValue(farmland) == 1);
        }

        private class Shelf : InWorldContainer
        {
            public Shelf(InventorySupplierDelegate inventory) : base(inventory, "test") { }
        }

        private void CheckContainer()
        {
            var inventory = new DummyInventory(api);
            float Spoiling(BlockPos pos)
            {
                var shelf = new Shelf(() => inventory);
                shelf.Init(api, () => pos, () => { });
                return shelf.GetPerishRate();
            }
            float cellar = Spoiling(At(41, 5, 9)), outdoors = Spoiling(At(156, 5, 76));
            Check("the game's containers use it", cellar < outdoors, $"8x7x7 cellar {cellar:0.00}, outdoors {outdoors:0.00}");
            Log("text: " + RoomText.Describe(api, At(105, 5, 9), "en"));
            Log("text: " + RoomText.Describe(api, At(10, 5, 74), "en"));
            Log("text: " + RoomText.Describe(api, At(140, 5, 76), "en"));
        }

        private void CheckChanges()
        {
            bool holed = registry.GetRoomForPosition(At(30, 5, 105)).ExitCount > 0;
            AirSpace border = Look(30, 5, 105).Space;
            object Hidden(string field) => typeof(AirSpace).GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(border);
            Check("hole across the border noticed", holed, $"last search {api.World.ElapsedMilliseconds - (long)Hidden("SearchedMs")} ms ago took {Hidden("CostMs"):0.0} ms, slowest {rooms.Finder.SlowestMs:0.0} ms");
            Set(stone, 35, 6, 106);
            blocks.Commit();
            CheckKind("open crude door still seals", PlaceKind.Room, 10, 5, 74);
            CheckKind("open plank door still seals", PlaceKind.Room, 42, 5, 74);
            Place closed = Look(73, 5, 105);
            Check("closed roof is dark", closed.Kind == PlaceKind.Room && closed.Space.SunnyColumns == 0, $"{closed.Kind}, sunny {closed.Space?.SunnyColumns}, light {api.World.BlockAccessor.GetLightLevel(At(73, 5, 105), EnumLightLevelType.OnlySunLight)}");
            Check("pipe through the ground vents", rooms.UpgradesOf(Look(233, 5, 169).Space).Vented);
            After(2000, () =>
            {
                Check("repair across the border noticed", registry.GetRoomForPosition(At(30, 5, 105)).ExitCount == 0);
                CheckLoading();
            });
        }

        /// <summary>At the edge of the loaded world the game must wait before it lets food catch up on spoiling.</summary>
        private void CheckLoading()
        {
            Check("edge cellar is sealed", registry.GetRoomForPosition(At(30, 5, 201)) is { ExitCount: 0, AnyChunkUnloaded: 0 });
            int cx = baseX / 32 + 1, cz = baseZ / 32 + 6;
            // Unloading a column by hand throws away what wasn't saved.
            api.ChatCommands.ExecuteUnparsed("/autosavenow", new TextCommandCallingArgs { Caller = new Caller { Type = EnumCallerType.Console, CallerPrivileges = new[] { "*" }, CallerRole = "admin", FromChatGroupId = GlobalConstants.ConsoleGroup } });
            After(3000, () => Unload(cx, cz));
        }

        private void Unload(int cx, int cz)
        {
            api.WorldManager.UnloadChunkColumn(cx, cz);
            After(4000, () =>
            {
                Check("far half is unloaded", api.World.BlockAccessor.GetChunk(cx, baseY / 32, cz) == null);
                // As when the near half has just been loaded: what is remembered about it is out of date.
                Set(stone, 20, 4, 200);
                blocks.Commit();
                After(1500, () =>
                {
                    Check("half loaded cellar makes food wait", registry.GetRoomForPosition(At(30, 5, 201)).AnyChunkUnloaded > 0);
                    api.WorldManager.LoadChunkColumnPriority(cx, cz, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => After(3000, () =>
                    {
                        Room whole = registry.GetRoomForPosition(At(30, 5, 201));
                        Check("cellar is whole again", whole.ExitCount == 0 && whole.AnyChunkUnloaded == 0, $"exits {whole.ExitCount}, unloaded {whole.AnyChunkUnloaded}, wall {api.World.BlockAccessor.GetBlock(At(35, 6, 202)).Code}");
                        CheckMelting();
                    }) });
                });
            });
        }

        private void CheckMelting()
        {
            api.World.Calendar.Add(api.World.Calendar.DaysPerYear * api.World.Calendar.HoursPerDay + 1);
            Check("ice is gone after a year", !rooms.UpgradesOf(Look(266, 5, 170).Space).Iced);
            Time();
        }

        private void Time()
        {
            foreach ((string name, BlockPos pos) in new[] { ("7x7x7", At(9, 5, 9)), ("40x8x40", At(9, 5, 137)), ("over the limit", At(80, 5, 150)) })
            {
                double before = rooms.Finder.SearchMs;
                for (int i = 0; i < 20; i++) rooms.Finder.FindLeak(pos);
                Log($"time {name}: {(rooms.Finder.SearchMs - before) / 20:0.00} ms");
            }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 10000; i++) rooms.Finder.Look(At(9, 5, 137));
            Log($"time remembered answer: {watch.Elapsed.TotalMilliseconds / 10:0.00} microseconds");
            Log($"TESTS DONE, {passed} passed, {failed} failed");
        }
    }
}
