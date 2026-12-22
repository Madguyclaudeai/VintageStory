using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace HarshSeasons
{
    /// <summary>
    /// /harshtest: floats test rooms above spawn, pins the weather, and says whether rooms and snow behave.
    /// Runs from the server console, so no player is needed. tools/headless has a script that uses it.
    /// </summary>
    public class HarshSeasonsTestCommand
    {
        private const int Height = 40;
        private const int Spacing = 14;
        private const string SaveKey = "harshseasons:testrooms";

        private readonly ICoreServerAPI sapi;
        private readonly List<Rig> rigs = new List<Rig>();
        private float? temperature;
        private float rainfall;

        [ProtoContract(ImplicitFields = ImplicitFields.AllPublic)]
        private class Rig
        {
            public string Name;

            /// <summary>The low north-west corner of the air inside.</summary>
            public BlockPos Inside;
            public BlockPos Fire;
            public BlockPos Door;
        }

        public HarshSeasonsTestCommand(ICoreServerAPI sapi)
        {
            this.sapi = sapi;
        }

        public void Register()
        {
            CommandArgumentParsers parsers = sapi.ChatCommands.Parsers;
            sapi.ChatCommands.Create("harshtest")
                .WithDescription("Harsh Seasons test rooms and snow near spawn")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("climate").HandleWith(_ => Climate()).EndSubCommand()
                .BeginSubCommand("weather").WithArgs(parsers.Float("temperature"), parsers.Float("rainfall")).HandleWith(PinWeather).EndSubCommand()
                .BeginSubCommand("build").HandleWith(_ => Build()).EndSubCommand()
                .BeginSubCommand("light").HandleWith(_ => Light()).EndSubCommand()
                .BeginSubCommand("putout").HandleWith(_ => PutOut()).EndSubCommand()
                .BeginSubCommand("door").HandleWith(_ => ToggleDoor()).EndSubCommand()
                .BeginSubCommand("report").HandleWith(_ => Report()).EndSubCommand()
                .BeginSubCommand("clear").HandleWith(_ => Clear()).EndSubCommand()
                .BeginSubCommand("snow").HandleWith(_ => Snow()).EndSubCommand()
                .BeginSubCommand("recipes").HandleWith(_ => Recipes()).EndSubCommand();
        }

        /// <summary>How cold midwinter is, and how deep snow gets, going from spawn towards both poles.</summary>
        private TextCommandResult Climate()
        {
            BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            int cx = spawn.X / GlobalConstants.ChunkSize;
            for (int dz = -30000; dz <= 30000; dz += 5000)
            {
                int cz = (spawn.Z + dz) / GlobalConstants.ChunkSize, offset = dz;
                // The climate is only known where the map region is loaded.
                sapi.WorldManager.LoadChunkColumnPriority(cx, cz, new ChunkLoadOptions
                {
                    OnLoaded = () =>
                    {
                        var depth = SnowDepthSystem.Instance;
                        if (depth == null) return; // Shutting down.
                        int sea = sapi.World.SeaLevel;
                        sapi.Logger.Notification($"Climate at z {offset}: midwinter {depth.MidwinterTemperature(cx, sea, cz):0.0} C = {depth.MaxLayersAt(cx, sea, cz)} layers, "
                            + $"40 blocks up {depth.MidwinterTemperature(cx, sea + 40, cz):0.0} C = {depth.MaxLayersAt(cx, sea + 40, cz)} layers");
                    }
                });
            }
            return TextCommandResult.Success("Loading land to look at; the answers go to the server log");
        }

        private TextCommandResult PinWeather(TextCommandCallingArgs args)
        {
            if (temperature == null) sapi.Event.OnGetClimate += Override;
            temperature = (float)args[0];
            rainfall = (float)args[1];
            SnowDepthSystem.Instance.ForgetClimate();
            KeepLoaded();
            return TextCommandResult.Success($"Weather is now {temperature} C with rainfall {rainfall} everywhere, until the server restarts");
        }

        private void Override(ref ClimateCondition climate, BlockPos pos, EnumGetClimateMode mode, double totalDays)
        {
            if (mode == EnumGetClimateMode.WorldGenValues) return;
            climate.Temperature = temperature.Value;
            climate.Rainfall = rainfall;
        }

        private TextCommandResult Build()
        {
            Clear();
            KeepLoaded();
            AddRoom("stone", "rock-granite");
            AddRoom("stone-two-thick", "rock-granite", thickness: 2);
            AddRoom("cob", "cob-none");
            AddRoom("planks", "planks-oak-ud");
            AddRoom("glass", "glass-plain");
            AddRoom("no-chimney", "cob-none", chimney: false);
            AddRoom("firepit-no-chimney", "cob-none", chimney: false, firepit: true);

            Rig hole = AddRoom("hole-in-roof", "cob-none");
            Set("air", hole.Inside.AddCopy(4, 3, 4));

            Rig main = AddRoom("with-neighbour", "cob-none");
            Shell(main.Inside.AddCopy(6, 0, 0), "cob-none", 1);
            rigs.Add(new Rig { Name = "neighbour", Inside = main.Inside.AddCopy(6, 0, 0) });

            Rig door = AddRoom("open-door", "cob-none");
            door.Door = door.Inside.AddCopy(2, 0, 5);
            Set("air", door.Door);
            Set("air", door.Door.UpCopy());
            Block block = Set("door-solid-aged", door.Door);
            block?.GetBehavior<BlockBehaviorDoor>()?.placeMultiblockParts(sapi.World, door.Door);
            sapi.WorldManager.SaveGame.StoreData(SaveKey, rigs);
            return TextCommandResult.Success(rigs.Count + " rooms built, the first at " + rigs[0].Inside);
        }

        private Rig AddRoom(string name, string wall, int thickness = 1, bool chimney = true, bool firepit = false)
        {
            BlockPos at = sapi.World.DefaultSpawnPosition.AsBlockPos;
            at.Y = rigs.Count > 0 ? rigs[0].Inside.Y : sapi.World.BlockAccessor.GetRainMapHeightAt(at.X, at.Z) + Height;
            if (rigs.Count > 0) at.Set(rigs[0].Inside);
            at.Add(rigs.Count % 4 * Spacing, 0, rigs.Count / 4 * Spacing);

            var rig = new Rig { Name = name, Inside = at, Fire = at.AddCopy(2, 0, 0) };
            rigs.Add(rig);
            Shell(at, wall, thickness);
            Set(firepit ? "firepit-cold" : "harshseasons:fireplace-granite-unlit-north", rig.Fire);
            for (int y = 1; chimney && y <= 3 + thickness; y++) Set("harshseasons:flue-granite", rig.Fire.UpCopy(y));

            var firewood = new ItemStack(sapi.World.GetItem(new AssetLocation("firewood")), 8);
            Set("chest-east", ChestOf(rig));
            BlockEntity be = sapi.World.BlockAccessor.GetBlockEntity(rig.Fire);
            if (be is BlockEntityFireplace fireplace) fireplace.Fuel.Itemstack = firewood;
            if (be is BlockEntityFirepit pit) pit.fuelStack = new ItemStack(firewood.Collectible, 32);
            return rig;
        }

        private static BlockPos ChestOf(Rig rig) => rig.Inside.AddCopy(4, 0, 2);

        /// <summary>A closed box around 5 x 3 x 5 blocks of air.</summary>
        private void Shell(BlockPos inside, string wall, int thickness)
        {
            for (int x = -thickness; x < 5 + thickness; x++)
            for (int y = -thickness; y < 3 + thickness; y++)
            for (int z = -thickness; z < 5 + thickness; z++)
            {
                bool air = x >= 0 && x < 5 && y >= 0 && y < 3 && z >= 0 && z < 5;
                Set(air ? "air" : wall, inside.AddCopy(x, y, z));
            }
        }

        private TextCommandResult Light()
        {
            foreach (Rig rig in rigs.Where(r => r.Fire != null))
            {
                BlockEntity be = sapi.World.BlockAccessor.GetBlockEntity(rig.Fire);
                (be as BlockEntityFireplace)?.Ignite();
                (be as BlockEntityFirepit)?.igniteFuel();
            }
            return TextCommandResult.Success("Lit");
        }

        private TextCommandResult PutOut()
        {
            foreach (Rig rig in rigs.Where(r => r.Fire != null))
            {
                (sapi.World.BlockAccessor.GetBlockEntity(rig.Fire) as BlockEntityFireplace)?.PutOut();
            }
            return TextCommandResult.Success("Put out");
        }

        private TextCommandResult ToggleDoor()
        {
            Rig rig = rigs.Find(r => r.Door != null);
            BEBehaviorDoor door = rig == null ? null : sapi.World.BlockAccessor.GetBlockEntity(rig.Door)?.GetBehavior<BEBehaviorDoor>();
            if (door == null) return TextCommandResult.Error("No door");
            door.ToggleDoorState(null, !door.Opened);
            return TextCommandResult.Success("Door is " + (door.Opened ? "open" : "closed"));
        }

        private TextCommandResult Report()
        {
            RoomHeatSystem heat = sapi.ModLoader.GetModSystem<RoomHeatSystem>();
            // After a restart, look at the rooms built before it.
            if (rigs.Count == 0) rigs.AddRange(sapi.WorldManager.SaveGame.GetData<List<Rig>>(SaveKey) ?? new List<Rig>());
            var sb = new StringBuilder($"Hour {sapi.World.Calendar.TotalHours:0.0}, slowest room update {heat.SlowestTickMs:0.0} ms\n");
            foreach (Rig rig in rigs)
            {
                HeatedRoom room = heat.FindRoom(rig.Inside);
                RoomEnvelope env = room?.Envelope;
                string fire = "none";
                if (rig.Fire != null)
                {
                    BlockEntity be = sapi.World.BlockAccessor.GetBlockEntity(rig.Fire);
                    if (be is BlockEntityFireplace f) fire = (f.Burning ? "burning" : "out") + ", " + f.Fuel.StackSize + " firewood";
                    if (be is BlockEntityFirepit p) fire = p.IsBurning ? "firepit burning" : "firepit out";
                    if (Chimney.IsVented(sapi.World.BlockAccessor, rig.Fire)) fire += ", vented";
                    if (sapi.World.BlockAccessor.GetBlockEntity(ChestOf(rig)) is BlockEntityContainer chest)
                    {
                        fire += $", food spoils x{Traverse.Create(chest).Field("container").GetValue<InWorldContainer>().GetPerishRate():0.00}";
                    }
                }
                sb.AppendLine(room == null ? $"{rig.Name}: no heated room at {rig.Inside}, floor {sapi.World.BlockAccessor.GetBlock(rig.Inside.DownCopy()).Code}, dim {rig.Inside.dimension}, loaded {sapi.World.BlockAccessor.GetChunkAtBlockPos(rig.Inside) != null}, rain height {sapi.World.BlockAccessor.GetRainMapHeightAt(rig.Inside)}; fire {fire}"
                    : $"{rig.Name}: {room.Temperature:0.0} C, smoke {room.Smoke:0.00}, holds {env?.HoldHours:0.0} h, conductance {env?.Total:0.0}, "
                      + $"volume {env?.Volume}, open door faces {env?.OpenDoorFaces}, links {env?.ToRooms.Count}; fire {fire}");
            }
            return TextCommandResult.Success(sb.ToString());
        }

        private TextCommandResult Clear()
        {
            foreach (Rig rig in rigs) Shell(rig.Inside, "air", 2);
            rigs.Clear();
            return TextCommandResult.Success("Cleared");
        }

        /// <summary>How deep the snow lies on the chunks around spawn, and what became of the plants under it.</summary>
        private TextCommandResult Snow()
        {
            IBlockAccessor ba = sapi.World.BlockAccessor;
            BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            int cx = spawn.X / GlobalConstants.ChunkSize, cz = spawn.Z / GlobalConstants.ChunkSize;
            var depths = new SortedDictionary<int, int>();
            var bare = new Dictionary<string, int>();
            string lastSnowy = "none";
            int plants = 0, buried = 0;
            var pos = new BlockPos(0);

            for (int x = cx - 1; x <= cx + 1; x++)
            for (int z = cz - 1; z <= cz + 1; z++)
            {
                IMapChunk mapChunk = ba.GetMapChunk(x, z);
                if (mapChunk == null) return TextCommandResult.Error("Chunks not loaded yet");
                byte[] data = mapChunk.GetModdata(DeepSnowUpdate.BuriedKey);
                if (data is { Length: > 0 }) buried += Vintagestory.API.Util.SerializerUtil.Deserialize<Dictionary<int, int>>(data).Count;

                for (int i = 0; i < 1024; i++)
                {
                    pos.Set(x * 32 + i % 32, mapChunk.RainHeightMap[i] + 3, z * 32 + i / 32);
                    int layers = 0;
                    int covered = 0;
                    for (int step = 0; step < 8; step++, pos.Down())
                    {
                        Block block = ba.GetBlock(pos);
                        int level = (int)block.GetSnowLevel(pos);
                        if (block is BlockSnowLayer || block is BlockSnow) layers += level;
                        else covered = Math.Max(covered, level);
                        if (DeepSnowUpdate.IsBuryable(block)) plants++;
                    }
                    if (layers == 0) layers = covered; // Grass, stairs and such carry their own snow.
                    if (layers == 0)
                    {
                        pos.Y = mapChunk.RainHeightMap[i];
                        string what = ba.GetBlock(pos, BlockLayersAccess.MostSolid).FirstCodePart();
                        bare[what] = bare.TryGetValue(what, out int seen) ? seen + 1 : 1;
                    }
                    else
                    {
                        pos.Y = mapChunk.RainHeightMap[i];
                        lastSnowy = $"{pos}: {ba.GetBlock(pos).Code}, above {ba.GetBlock(pos.UpCopy()).Code}, chunk snow {mapChunk.SnowAccum[i]:0.0}";
                    }
                    depths[layers] = depths.TryGetValue(layers, out int n) ? n + 1 : 1;
                }
            }
            return TextCommandResult.Success($"Hour {sapi.World.Calendar.TotalHours:0}. Columns by snow layers: "
                + string.Join(", ", depths.Select(d => d.Key + ": " + d.Value)) + $". Plants: {plants} showing + {buried} buried = {plants + buried}. "
                + "Bare: " + string.Join(", ", bare.OrderByDescending(b => b.Value).Take(8).Select(b => b.Key + " " + b.Value)) + ". Last snowy column " + lastSnowy);
        }

        private TextCommandResult Recipes()
        {
            int fireplaces = sapi.World.GridRecipes.Count(r => r.Output?.ResolvedItemStack?.Collectible is BlockFireplace);
            int flues = sapi.World.GridRecipes.Count(r => r.Output?.ResolvedItemStack?.Collectible is BlockFlue);
            return TextCommandResult.Success($"{fireplaces} fireplace recipes, {flues} flue recipes");
        }

        /// <summary>With no player online the chunks around spawn unload within seconds.</summary>
        private void KeepLoaded()
        {
            BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            int cx = spawn.X / GlobalConstants.ChunkSize, cz = spawn.Z / GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority(cx - 1, cz - 1, cx + 2, cz + 2, new ChunkLoadOptions { KeepLoaded = true });
        }

        private Block Set(string code, BlockPos pos)
        {
            Block block = sapi.World.GetBlock(new AssetLocation(code));
            if (block == null) sapi.Logger.Error("Harsh Seasons test block not found: " + code);
            else sapi.World.BlockAccessor.SetBlock(block.Id, pos);
            return block;
        }
    }
}
