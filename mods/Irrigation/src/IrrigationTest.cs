using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Irrigation
{
    /// <summary>
    /// <c>/irrigationtest</c>: builds a floating test field 200 blocks up beside the world spawn, runs every part of the mod on
    /// it and logs PASS or FAIL lines ([irrigationtest] in server-main.log). Works from the server console, without a player.
    /// </summary>
    static class IrrigationTest
    {
        static ICoreServerAPI sapi;
        static IBlockAccessor ba;
        static BlockPos o;
        static int passed, failed;
        static bool running;
        const int SizeX = 100, SizeZ = 40;

        public static void Register(ICoreServerAPI api)
        {
            sapi = api;
            ba = api.World.BlockAccessor;
            api.ChatCommands.Create("irrigationtest")
                .WithDescription("Build the Irrigation test field in the sky beside the world spawn and check every part of the mod")
                .RequiresPrivilege(Privilege.controlserver)
                .HandleWith(_ =>
                {
                    if (running) return TextCommandResult.Error("Already running");
                    running = true;
                    passed = failed = 0;
                    BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
                    o = new BlockPos(spawn.X - SizeX - 64, Math.Min(200, ba.MapSizeY - 20), spawn.Z, 0);
                    sapi.WorldManager.LoadChunkColumnPriority(o.X / 32 - 1, o.Z / 32 - 1, (o.X + SizeX) / 32 + 1, (o.Z + SizeZ) / 32 + 1,
                        new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => Then(20000, Build) });
                    return TextCommandResult.Success("Irrigation test started, about a minute. Results go to the server log.");
                });
        }

        static void Guard(Action step)
        {
            try { step(); }
            catch (Exception e) { Check("no exception in " + step.Method.Name, false, e.ToString()); Finish(); }
        }

        // Building waits 20 s after the chunks load, so mods that catch up new chunks (River Currents freezes and thaws
        // their water) are done before the test's own water stands there.
        static void Then(int ms, Action step) => sapi.Event.RegisterCallback(_ => Guard(step), ms);

        static void Log(string text) => sapi.Logger.Notification("[irrigationtest] " + text);

        static void Check(string what, bool ok, object detail = null)
        {
            if (ok) passed++; else failed++;
            Log((ok ? "PASS " : "FAIL ") + what + (detail == null ? "" : " (" + detail + ")"));
        }

        static void Finish()
        {
            BlockEntityWaterScrew.TestSpeed = -1;
            running = false;
            Log(string.Format("DONE: {0} passed, {1} failed", passed, failed));
        }

        static BlockPos P(int x, int z, int y = 0) => new BlockPos(o.X + x, o.Y + y, o.Z + z, 0);

        static void Set(string code, BlockPos pos, int layer = BlockLayersAccess.Default)
        {
            Block b = code == "air" ? sapi.World.GetBlock(0) : sapi.World.GetBlock(new AssetLocation(code));
            if (b == null) throw new Exception("No block " + code);
            if (layer == BlockLayersAccess.Fluid) ba.SetBlock(b.Id, pos, layer); else ba.SetBlock(b.Id, pos);
            ba.TriggerNeighbourBlockUpdate(pos);
        }

        static void Water(string code, BlockPos pos)
        {
            Set("air", pos);
            Set(code, pos, BlockLayersAccess.Fluid);
        }

        static void Farm(BlockPos pos)
        {
            Set("game:farmland-dry-medium", pos);
            (ba.GetBlockEntity(pos) as BlockEntityFarmland).OnCreatedFromSoil(sapi.World.GetBlock(new AssetLocation("game:soil-medium-none")));
        }

        static BlockChannel Channel(BlockPos pos) => ba.GetBlock(pos, BlockLayersAccess.Solid) as BlockChannel;
        static bool Wet(BlockPos pos) => Channel(pos)?.Wet == true;
        static string Code(BlockPos pos) => ba.GetBlock(pos).Code.ToString();

        /// <summary>
        /// The moisture that nearby water alone gives this farmland. New farmland counts all rain since the world began and
        /// starts out soaked, so dry it out completely first, then let it look for water with no time passing.
        /// </summary>
        static float Moisture(BlockPos pos)
        {
            if (!(ba.GetBlockEntity(pos) is BlockEntityFarmland be)) return -1;
            double now = sapi.World.Calendar.TotalDays;
            AccessTools.Field(typeof(BlockEntitySoilNutrition), "moistureLevel").SetValue(be, 0f);
            AccessTools.Field(typeof(BlockEntitySoilNutrition), "lastMoistureLevelUpdateTotalDays").SetValue(be, now);
            FarmlandPatches.MoistureUpdater()(be, now);
            return be.MoistureLevel;
        }

        static string Fluid(BlockPos pos) => ba.GetBlock(pos, BlockLayersAccess.Fluid).Code.ToString();
        static bool Near(float a, float b) => Math.Abs(a - b) < 0.02f;

        static void Build()
        {
            int soil = sapi.World.GetBlock(new AssetLocation("game:soil-medium-none")).Id;
            for (int x = 0; x < SizeX; x++)
                for (int z = 0; z < SizeZ; z++)
                {
                    for (int y = 1; y < 8; y++) { ba.SetBlock(0, P(x, z, y)); ba.SetBlock(0, P(x, z, y), BlockLayersAccess.Fluid); }
                    for (int y = -3; y <= 0; y++) { ba.SetBlock(0, P(x, z, y), BlockLayersAccess.Fluid); ba.SetBlock(soil, P(x, z, y)); }
                }

            // A: a 60-long ditch along row 5 from one water source, a gate at 30, farmland beside both halves.
            Water("game:water-still-7", P(2, 5));
            Check("shovel turns soil into a ditch", BehaviorDigDitch.Dig(sapi.World, P(3, 5)) && Channel(P(3, 5)) != null, Code(P(3, 5)));
            for (int x = 4; x < 63; x++) if (x != 30) BehaviorDigDitch.Dig(sapi.World, P(x, 5));
            Set("irrigation:ditchgate-ew-open-dry", P(30, 5));
            for (int z = 6; z <= 10; z++) { Farm(P(20, z)); Farm(P(45, z)); }
            // Farmland by a plain pond, for comparison.
            Water("game:water-still-7", P(80, 5));
            for (int z = 6; z <= 9; z++) Farm(P(80, z));
            Set("game:rock-granite", P(5, 12, 1), BlockLayersAccess.Default);
            Check("covered soil can't be dug", !BehaviorDigDitch.Dig(sapi.World, P(5, 12)));
            Set("air", P(5, 12, 1));

            // B: downhill. High ditch at y 0, edge at x 12, low ditch at y -1.
            Water("game:water-still-7", P(2, 15));
            for (int x = 3; x <= 11; x++) BehaviorDigDitch.Dig(sapi.World, P(x, 15));
            for (int x = 12; x <= 20; x++) { Set("air", P(x, 15)); BehaviorDigDitch.Dig(sapi.World, P(x, 15, -1)); }
            // Uphill: water at the low end only.
            for (int x = 30; x <= 34; x++) BehaviorDigDitch.Dig(sapi.World, P(x, 15));
            for (int x = 35; x <= 39; x++) { Set("air", P(x, 15)); BehaviorDigDitch.Dig(sapi.World, P(x, 15, -1)); }
            Water("game:water-still-7", P(40, 15, -1));

            // C: rice paddy, and the same rice by a pond.
            Water("game:water-still-7", P(50, 15));
            for (int x = 51; x <= 55; x++) BehaviorDigDitch.Dig(sapi.World, P(x, 15));
            Farm(P(53, 16));
            Farm(P(53, 17));
            Farm(P(53, 18));
            foreach (int z in new[] { 16, 17, 18 }) Set("game:crop-rice-3", P(53, z, 1));

            // D: noria over a stream flowing east (3 long gap in the soil), axle north-south, aqueduct beside its top.
            for (int x = 68; x <= 76; x++)
            {
                for (int y = -1; y <= 0; y++) Set("air", P(x, 25, y));
            }
            for (int x = 68; x <= 76; x++) Set(x == 68 ? "game:water-still-7" : "game:water-e-6", P(x, 25, -1), BlockLayersAccess.Fluid);
            Set("irrigation:noria-ns", P(71, 25, 1));
            for (int z = 26; z <= 32; z++) Set("irrigation:aqueduct-dry-ns", P(71, z, 2));

            // E: water screw, 4 segments, foot in water, outlet north.
            Set("air", P(20, 28));
            Water("game:water-still-7", P(21, 28));
            Water("game:water-still-7", P(20, 29));
            for (int y = 0; y <= 2; y++) Set("irrigation:waterscrew-straight", P(20, 28, y));
            Set("irrigation:waterscrew-ported-north", P(20, 28, 3));
            for (int z = 27; z >= 22; z--) Set("irrigation:aqueduct-dry-ns", P(20, z, 3));

            // F: River Currents water, if that mod is there.
            if (sapi.ModLoader.IsModEnabled("rivercurrents"))
            {
                // River water drains unless something feeds it: a lake cell behind it.
                Water("game:water-still-7", P(89, 5));
                Water("rivercurrents:riverwater-e-7", P(90, 5));
                BehaviorDigDitch.Dig(sapi.World, P(90, 6));
                BehaviorDigDitch.Dig(sapi.World, P(90, 7));
            }
            Then(7000, AfterFill);
        }

        static void AfterFill()
        {
            int wet = Enumerable.Range(3, 60).Count(x => Wet(P(x, 5)));
            Check("one source fills a 60-long ditch", wet == 60, wet + " wet, source: " + Fluid(P(2, 5)));
            Check("ditch pieces join up", Code(P(10, 5)) == "irrigation:ditch-medium-wet-ew" && Code(P(62, 5)) == "irrigation:ditch-medium-wet-w", Code(P(10, 5)) + ", " + Code(P(62, 5)));
            float[] want = { 0.9f, 0.75f, 0.6f, 0.45f, 0f };
            float[] got = Enumerable.Range(6, 5).Select(z => Moisture(P(20, z))).ToArray();
            Check("ditch moisture at 1 to 4 blocks", Enumerable.Range(0, 5).All(i => Near(got[i], want[i])), string.Join(" ", got.Select(m => m.ToString("0.00"))));
            float[] pond = Enumerable.Range(6, 4).Select(z => Moisture(P(80, z))).ToArray();
            Check("a pond keeps its vanilla moisture", Near(pond[0], 0.75f) && Near(pond[1], 0.5f) && Near(pond[2], 0.25f) && Near(pond[3], 0), string.Join(" ", pond.Select(m => m.ToString("0.00"))));

            Check("water runs downhill over a step", Wet(P(11, 15)) && Wet(P(12, 15, -1)) && Wet(P(20, 15, -1)), "source: " + Fluid(P(2, 15)));
            Check("water does not run uphill", Wet(P(39, 15, -1)) && Wet(P(35, 15, -1)) && !Wet(P(34, 15)) && !Wet(P(30, 15)));

            Check("rice within 2 blocks of a ditch is a paddy", FarmlandPatches.IsPaddy(ba, P(53, 16)) && FarmlandPatches.IsPaddy(ba, P(53, 17)) && !FarmlandPatches.IsPaddy(ba, P(53, 18)));
            Check("paddies are fully wet", Moisture(P(53, 17)) > 0.99f, Moisture(P(53, 17)));
            Paddy();
            Drying();

            var noria = ba.GetBlockEntity(P(71, 25, 1)) as BlockEntityNoria;
            Check("noria turns in flowing water", noria != null && noria.Turning != 0, noria?.Turning + ", water under it: " + ba.GetBlock(P(71, 25, -1), BlockLayersAccess.Fluid).Code);
            Check("noria fills the aqueduct beside its top", Wet(P(71, 26, 2)) && Wet(P(71, 32, 2)), Code(P(71, 26, 2)));

            var screw = ba.GetBlockEntity(P(20, 28, 3)) as BlockEntityWaterScrew;
            Check("water screw stands still without power", screw != null && !screw.Running && !Wet(P(20, 27, 3)));
            if (sapi.ModLoader.IsModEnabled("rivercurrents")) Check("River Currents water fills a ditch", Wet(P(90, 6)) && Wet(P(90, 7)), Code(P(90, 6)));
            else Log("SKIP River Currents water (mod not installed)");

            // Next: shut the gate, power the screw, block the noria, take the farmland's water away.
            (ba.GetBlock(P(30, 5)) as BlockDitchGate).Toggle(sapi.World, P(30, 5));
            BlockEntityWaterScrew.TestSpeed = 0.5f;
            Set("game:soil-medium-none", P(73, 25, 1));
            Then(5000, AfterGate);
        }

        /// <summary>Compares the paddy with the same crop on farmland of the same moisture and nutrients, averaged over the random part.</summary>
        static void Paddy()
        {
            var be = ba.GetBlockEntity(P(53, 16)) as BlockEntityFarmland;
            double flooded = Enumerable.Range(0, 400).Average(_ => be.GetHoursForNextStage());
            int reach = IrrigationModSystem.Config.PaddyReach;
            IrrigationModSystem.Config.PaddyReach = 0;
            double plain = Enumerable.Range(0, 400).Average(_ => be.GetHoursForNextStage());
            IrrigationModSystem.Config.PaddyReach = reach;
            Check("flooded rice grows 25% faster", Math.Abs(plain / flooded - 1.25) < 0.03, (plain / flooded).ToString("0.000"));
        }

        /// <summary>Runs the farmland's real moisture step for 12 dry hours in made-up climates.</summary>
        static void Drying()
        {
            BlockPos pos = P(60, 30);
            Farm(pos);
            var be = ba.GetBlockEntity(pos) as BlockEntityFarmland;
            var step = AccessTools.Method(typeof(BlockEntitySoilNutrition), "updateMoistureLevel", new[] { typeof(double), typeof(float), typeof(bool), typeof(ClimateCondition) });
            var moisture = AccessTools.Field(typeof(BlockEntitySoilNutrition), "moistureLevel");
            var last = AccessTools.Field(typeof(BlockEntitySoilNutrition), "lastMoistureLevelUpdateTotalDays");
            float Loss(float temperature, float rain)
            {
                double now = sapi.World.Calendar.TotalDays;
                moisture.SetValue(be, 1f);
                last.SetValue(be, now - 0.5);
                step.Invoke(be, new object[] { now, 99f, false, new ClimateCondition { Temperature = temperature, WorldgenRainfall = rain, Rainfall = rain } });
                return 1 - (float)moisture.GetValue(be);
            }
            float cool = Loss(12, 0.1f), wet = Loss(35, 0.8f), desert = Loss(35, 0.1f), half = Loss(23.5f, 0.1f);
            string all = string.Format("lost in 12 h: cool {0:0.000}, hot and rainy {1:0.000}, hot and dry {2:0.000}, warm and dry {3:0.000}", cool, wet, desert, half);
            Check("cool or rainy climates dry at the vanilla rate", Near(cool, 0.125f) && Near(wet, 0.125f), all);
            Check("hot, dry climates dry 3x as fast, warm ones 2x", Near(desert, 0.375f) && Near(half, 0.25f), all);
        }

        static void AfterGate()
        {
            Check("a closed gate dries everything behind it", Wet(P(29, 5)) && !Wet(P(30, 5)) && !Wet(P(31, 5)) && !Wet(P(62, 5)));
            var screw = ba.GetBlockEntity(P(20, 28, 3)) as BlockEntityWaterScrew;
            Check("a turning water screw fills its aqueduct", screw.Running && Wet(P(20, 27, 3)) && Wet(P(20, 22, 3)), Code(P(20, 27, 3)));
            Check("farmland behind the gate loses its water, before it keeps it", Near(Moisture(P(20, 6)), 0.9f) && Near(Moisture(P(45, 6)), 0), Moisture(P(20, 6)) + ", " + Moisture(P(45, 6)));
            var noria = ba.GetBlockEntity(P(71, 25, 1)) as BlockEntityNoria;
            Check("a blocked noria stops and its aqueduct dries", noria.Turning == 0 && !Wet(P(71, 26, 2)));

            (ba.GetBlock(P(30, 5)) as BlockDitchGate).Toggle(sapi.World, P(30, 5));
            Set("air", P(73, 25, 1));
            // Take a water segment out from under the screw stack.
            Water("air", P(21, 28));
            Water("air", P(20, 29));
            Then(5000, AfterReopen);
        }

        static void AfterReopen()
        {
            Check("reopening the gate fills the ditch again", Wet(P(30, 5)) && Wet(P(62, 5)));
            Check("a freed noria runs again", Wet(P(71, 32, 2)));
            Check("a screw out of water stops", !Wet(P(20, 27, 3)), ba.GetBlock(P(20, 28), BlockLayersAccess.Fluid).Code);

            // Break one piece: the far side dries and both ends close up. Then remove the source quietly, as draining water does.
            ba.BreakBlock(P(40, 5), null);
            ba.SetBlock(0, P(50, 15), BlockLayersAccess.Fluid);
            Set("game:lakeice", P(2, 15), BlockLayersAccess.Fluid);
            Then(3000, AfterBreak);
        }

        static void AfterBreak()
        {
            Check("breaking a piece cuts the ditch", Wet(P(39, 5)) && !Wet(P(41, 5)) && Code(P(39, 5)) == "irrigation:ditch-medium-wet-w", Code(P(39, 5)));
            Check("a frozen source stops the ditch", Fluid(P(2, 15)) == "game:lakeice" && !Wet(P(3, 15)), Fluid(P(2, 15)));
            Set("game:water-still-7", P(2, 15), BlockLayersAccess.Fluid);
            Block[] ditches = sapi.World.Blocks.Where(b => b is BlockDitch).ToArray();
            ItemStack[] drops = ditches[0].GetDrops(sapi.World, P(39, 5), null);
            Check("ditches drop their soil", drops?.Length == 1 && drops[0].Collectible.Code.Path.StartsWith("soil-"), drops?.FirstOrDefault()?.Collectible.Code);
            Log("ditch after its water vanished without a block update: " + (Wet(P(51, 15)) ? "still wet (dries at the next re-check)" : "dry already"));
            sapi.ModLoader.GetModSystem<ChannelNetwork>().Recheck(P(53, 15));
            Speed();
            Recipes();
            Then(13000, AfterRecheck);
        }

        static void Speed()
        {
            var net = sapi.ModLoader.GetModSystem<ChannelNetwork>();
            // A field of ditches: 1500 pieces in one network.
            int ditch = sapi.World.GetBlock(new AssetLocation("irrigation:ditch-medium-dry-none")).Id;
            for (int x = 40; x < 100; x++) for (int y = 5; y < 6; y++) for (int z = 12; z < 37; z++) ba.SetBlock(ditch, P(x, z, y));
            net.ProcessChanges();
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < 10; i++) { net.Changed(P(70, 20, 5)); net.ProcessChanges(); }
            double ms = watch.Elapsed.TotalMilliseconds / 10;
            Check("re-solving 1500 joined ditches is quick", ms < 50, ms.ToString("0.0") + " ms");
            for (int x = 40; x < 100; x++) for (int z = 12; z < 37; z++) ba.SetBlock(0, P(x, z, 5));
        }

        static void Recipes()
        {
            var made = new HashSet<string>(sapi.World.GridRecipes.Where(r => r.Output?.ResolvedItemStack != null).Select(r => r.Output.ResolvedItemStack.Collectible.Code.ToString()));
            string[] want = { "irrigation:aqueduct-dry-ns", "irrigation:ditchgate-ns-open-dry", "irrigation:noria-ew", "irrigation:waterscrew-straight", "irrigation:waterscrew-ported-north" };
            string[] missing = want.Where(w => !made.Contains(w)).ToArray();
            Check("everything can be crafted", missing.Length == 0, string.Join(", ", missing));
            int shovels = sapi.World.Items.Count(i => i.Code?.Domain == "game" && i.Code.Path.StartsWith("shovel-"));
            int digging = sapi.World.Items.Count(i => i.Code?.Domain == "game" && i.Code.Path.StartsWith("shovel-") && i.HasBehavior<BehaviorDigDitch>());
            Check("every shovel digs ditches", shovels > 0 && shovels == digging, digging + " of " + shovels);
            string key = "irrigation:block-ditch-medium-wet-ew";
            Check("names are translated", Lang.GetMatching(key) != key, Lang.GetMatching(key));
        }

        static void AfterRecheck()
        {
            Check("a ditch whose water quietly vanished dries out", !Wet(P(51, 15)));
            Check("a thawed source fills it again", Wet(P(3, 15)) && Wet(P(20, 15, -1)), Fluid(P(2, 15)));
            Finish();
        }
    }
}
