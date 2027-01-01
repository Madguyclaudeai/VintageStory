using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace RiverFishing
{
    /// <summary>/fishingtest: builds pools and channels high above spawn and checks spots, bites, runs and traps. Works from the server console.</summary>
    public class FishingTestCommand
    {
        private const int Half = 12, Depth = 5;

        private readonly ICoreServerAPI sapi;
        private readonly RiverFishingModSystem mod;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;
        private BlockPos centre;

        public FishingTestCommand(ICoreServerAPI sapi, RiverFishingModSystem mod)
        {
            this.sapi = sapi;
            this.mod = mod;
        }

        public void Register()
        {
            sapi.ChatCommands.Create("fishingtest").WithDescription("River Life: Fishing checks").RequiresPrivilege(Privilege.controlserver).HandleWith(_ => LoadAndRun())
                .BeginSubCommand("spot").WithDescription("Loads a place and logs what the fishing there is like")
                    .WithArgs(sapi.ChatCommands.Parsers.Int("x"), sapi.ChatCommands.Parsers.Int("z")).HandleWith(LogSpot).EndSubCommand();
        }

        private TextCommandResult LogSpot(TextCommandCallingArgs args)
        {
            int x = (int)args[0], z = (int)args[1], size = GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority(x / size - 1, z / size - 1, x / size + 1, z / size + 1, new ChunkLoadOptions
            {
                KeepLoaded = true,
                OnLoaded = () =>
                {
                    var pos = new BlockPos(x, 0, z, 0);
                    pos.Y = sapi.World.BlockAccessor.GetRainMapHeightAt(pos);
                    RiverSpot spot = RiverSpot.Read(sapi.World.BlockAccessor, pos);
                    string water = sapi.World.BlockAccessor.GetBlock(pos, BlockLayersAccess.Fluid).Code.ToShortString();
                    sapi.Logger.Notification("[fishingtest] spot " + pos + " " + water + ": " + (spot.Kinds.Count == 0 ? "plain" : string.Join("+", spot.Kinds))
                        + (spot.River ? ", river" : ", no river") + ", depth " + spot.Depth + ", bonus " + spot.Bonus.ToString("0.00"));
                }
            });
            return TextCommandResult.Success("Loading");
        }

        private Block Get(string code) => sapi.World.GetBlock(new AssetLocation(code));

        private void Check(string name, bool ok, string detail)
        {
            if (ok) passed++; else failed++;
            report.AppendLine((ok ? "PASS " : "FAIL ") + name + ": " + detail);
        }

        /// <summary>The basin can cross into chunks that aren't loaded, where placing blocks silently does nothing.</summary>
        private TextCommandResult LoadAndRun()
        {
            BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            int size = GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority((spawn.X - Half) / size, (spawn.Z - Half) / size, (spawn.X + Half) / size, (spawn.Z + Half) / size, new ChunkLoadOptions
            {
                KeepLoaded = true,
                OnLoaded = Run
            });
            return TextCommandResult.Success("Loading; results go to the server log");
        }

        private void Run()
        {
            report.Clear();
            passed = failed = 0;
            centre = sapi.World.DefaultSpawnPosition.AsBlockPos;
            centre.Y = sapi.World.SeaLevel + 90;
            try
            {
                CheckAssets();
                CheckSpots();
                CheckRuns();
                CheckBites();
                CheckTrap();
            }
            finally
            {
                Fill(_ => (0, 0));
            }
            report.Append(passed + " passed, " + failed + " failed");
            foreach (string line in report.ToString().Split('\n')) sapi.Logger.Notification("[fishingtest] " + line.TrimEnd());
        }

        private void CheckAssets()
        {
            Check("river fish", mod.Stock.RiverFish.Count == 3, string.Join(", ", mod.Stock.RiverFish.Select(t => t.Code.Path)));
            Check("runs", mod.Stock.Runs.Count >= 2, string.Join(", ", mod.Stock.Runs.Select(r => r.Code + " in " + r.Season)));
            foreach (string path in new[] { "fishtrap-north", "weir-we" })
            {
                Check(path + " recipe", sapi.World.GridRecipes.Any(r => r.Output?.ResolvedItemStack?.Block?.Code.Path == path), "craftable");
            }
            var raw = sapi.World.Items.Where(i => i.Code?.Domain == RiverFishingModSystem.Domain && i.Code.Path.StartsWith("riverfishraw-")).ToList();
            Check("raw fish cook", raw.Count == 6 && raw.All(i => i.CombustibleProps?.SmeltedStack?.ResolvedItemstack != null), raw.Count + " items");
        }

        /// <summary>Fills a basin with one block per column of water, chosen by its place relative to the centre: (solid, fluid) block ids.</summary>
        private void Fill(System.Func<Vec3i, (int, int)> what)
        {
            IBlockAccessor ba = sapi.World.BlockAccessor;
            var rel = new Vec3i();
            for (int x = -Half; x <= Half; x++)
            {
                for (int z = -Half; z <= Half; z++)
                {
                    for (int y = -Depth; y <= 1; y++)
                    {
                        rel.Set(x, y, z);
                        (int solid, int fluid) = what(rel);
                        BlockPos pos = centre.AddCopy(x, y, z);
                        ba.SetBlock(solid, pos);
                        ba.SetBlock(fluid, pos, BlockLayersAccess.Fluid);
                    }
                }
            }
        }

        /// <summary>A walled basin of the given depth; the fluid is chosen per column.</summary>
        private void Basin(int depth, System.Func<int, int, string> fluid, System.Func<int, int, bool> rock = null)
        {
            int wall = Get("rock-granite").Id;
            Fill(p =>
            {
                if (p.Y > 0) return (0, 0);
                bool solid = p.Y <= -depth || Math.Abs(p.X) == Half || Math.Abs(p.Z) == Half || rock?.Invoke(p.X, p.Z) == true;
                return solid ? (wall, 0) : (0, Get(fluid(p.X, p.Z)).Id);
            });
        }

        private RiverSpot Spot() => RiverSpot.Read(sapi.World.BlockAccessor, centre);

        private void CheckSpots()
        {
            const string still = "water-still-7", river = "water-e-7", rapids = "rapidwater-e-7";
            void Expect(string name, bool isRiver, string kinds)
            {
                RiverSpot spot = Spot();
                string found = string.Join("+", spot.Kinds);
                Check(name, spot.InWater && spot.River == isRiver && found == kinds, (found == "" ? "plain" : found) + (spot.River ? ", river" : ", no river") + ", bonus " + spot.Bonus.ToString("0.00"));
            }

            Basin(3, (_, _) => river);
            int missing = 0;
            sapi.World.BlockAccessor.WalkBlocks(centre.AddCopy(1 - Half, 0, 1 - Half), centre.AddCopy(Half - 1, 0, Half - 1), (_, x, y, z) =>
            {
                if (!RiverSpot.IsWater(sapi.World.BlockAccessor, new BlockPos(x, y, z, 0))) missing++;
            });
            Check("test basin", missing == 0, missing + " blocks missing");
            Basin(3, (_, _) => still);
            Expect("pond", false, "");
            Basin(3, (_, _) => river);
            Expect("straight river", true, "");
            Basin(3, (x, _) => x < -4 ? rapids : still);
            Expect("pool below rapids", true, "pool");
            Basin(3, (x, _) => x < -5 ? river : still);
            Expect("river mouth", true, "mouth");
            Basin(3, (_, _) => river, (x, z) => x == -2 && Math.Abs(z) <= 1);
            Expect("behind a rock", true, "shelter");
            Basin(3, (_, _) => river, (_, z) => z <= -1 || z >= 3);
            Expect("narrow channel", true, "");
            Basin(5, (_, _) => river);
            Expect("deep river", true, "deep");
            sapi.World.BlockAccessor.SetBlock(Get("saltwater-still-7").Id, centre, BlockLayersAccess.Fluid);
            Check("salt water", !Spot().Fresh, "no river fish");
        }

        private void CheckRuns()
        {
            foreach (EnumSeason season in new[] { EnumSeason.Spring, EnumSeason.Summer, EnumSeason.Fall, EnumSeason.Winter })
            {
                FishRun run = mod.Stock.RunAt(centre, season);
                float temp = Temperature();
                string expected = season == EnumSeason.Spring && temp >= 3 && temp <= 20 ? "shad" : season == EnumSeason.Fall && temp <= 8 ? "salmon" : "";
                Check("run in " + season, (run?.Code ?? "") == expected, (run?.Code ?? "none") + " at a yearly " + temp.ToString("0") + " degrees");
            }
        }

        private float Temperature()
        {
            return sapi.World.BlockAccessor.GetClimateAt(new BlockPos(centre.X, (int)(sapi.World.SeaLevel * 1.09), centre.Z, 0), EnumGetClimateMode.WorldGenValues).WorldGenTemperature;
        }

        private void CheckBites()
        {
            const int casts = 1000;
            var bait = new ItemStack(sapi.World.Items.First(i => i.Attributes?["baitTag"].AsString() == "bait-worm"));

            (int river, int run, int total, float abundance) Bite(EntityBobber bobber, bool pulling)
            {
                var ask = AccessTools.Method(typeof(EntityBobber), "getRandomFishEntityProperties");
                int fromRiver = 0, fromRun = 0, total = 0;
                float sum = 0;
                BobberFishPatch.Cast cast = BobberFishPatch.Look(bobber);
                BobberFishPatch.PullingIn = pulling;
                for (int i = 0; i < casts; i++)
                {
                    object[] args = { bait, 0f, false };
                    var fish = (EntityProperties)ask.Invoke(bobber, args);
                    if (fish == null) continue;
                    total++;
                    sum += (float)args[1];
                    if (fish == cast.Run?.Type) fromRun++;
                    else if (mod.Stock.RiverFish.Contains(fish)) fromRiver++;
                }
                BobberFishPatch.PullingIn = false;
                return (fromRiver, fromRun, total, total == 0 ? 0 : sum / total);
            }

            Basin(3, (_, _) => "water-still-7");
            EntityBobber pond = Bobber();
            var still = Bite(pond, false);
            Check("no river fish in ponds", still.river == 0 && still.run == 0, still.total + " bites, none of them river fish");

            Basin(3, (_, _) => "water-e-7");
            EntityBobber plain = Bobber();
            BobberFishPatch.Look(plain).Run = null;
            var river = Bite(plain, false);
            bool any = mod.Stock.RiverFishAt(centre).Count > 0;
            Check("river fish in rivers", any ? river.river > casts * 0.35 : river.river == 0, river.river + " of " + river.total + " bites, abundance " + river.abundance.ToString("0.00"));

            Basin(3, (x, _) => x < -4 ? "rapidwater-e-7" : "water-still-7");
            EntityBobber pool = Bobber();
            BobberFishPatch.Look(pool).Run = null;
            var better = Bite(pool, false);
            Check("fish bite sooner in a pool", better.abundance > river.abundance * 1.3, better.abundance.ToString("0.00") + " against " + river.abundance.ToString("0.00"));

            BobberFishPatch.Look(pool).Run = mod.Stock.Runs[0];
            var running = Bite(pool, false);
            Check("run", running.run > casts * 0.6 && running.abundance >= Math.Min(1, better.abundance * 1.5f), running.run + " of " + running.total + " bites, abundance " + running.abundance.ToString("0.00"));
            var landed = Bite(pool, true);
            Check("good spots don't give more young fish", landed.abundance < 0.5f, "chance " + landed.abundance.ToString("0.00"));

            foreach (EntityBobber bobber in new[] { pond, plain, pool }) bobber.Die(EnumDespawnReason.Removed);
        }

        private EntityBobber Bobber()
        {
            EntityProperties type = sapi.World.EntityTypes.First(t => t.Class == "EntityBobber");
            var bobber = (EntityBobber)sapi.World.ClassRegistry.CreateEntity(type);
            bobber.Pos.SetPos(centre.ToVec3d().Add(0.5, 0.5, 0.5));
            bobber.World = sapi.World;
            sapi.World.SpawnEntity(bobber);
            return bobber;
        }

        private void CheckTrap()
        {
            IBlockAccessor ba = sapi.World.BlockAccessor;
            BlockPos bottom = centre.AddCopy(0, -2, 0);
            BlockEntityFishTrap Trap(BlockPos pos)
            {
                ba.SetBlock(Get("riverfishing:fishtrap-east").Id, pos);
                return (BlockEntityFishTrap)ba.GetBlockEntity(pos);
            }

            Basin(3, (_, _) => "water-still-7");
            BlockEntityFishTrap trap = Trap(bottom);
            trap.Work(true);
            Check("trap keeps its water", ba.GetBlock(bottom, BlockLayersAccess.Fluid).IsLiquid(), "still under water");
            float pond = trap.FishPerDay;
            Basin(3, (_, _) => "water-e-7");
            trap = Trap(bottom);
            trap.Work(true);
            float river = trap.FishPerDay;
            Check("trap rate", pond == 0.5f && river >= 1, pond + " a day in a pond, " + river + " in a river");

            for (int z = 1; z <= 10; z++) ba.SetBlock(Get("riverfishing:weir-ns").Id, bottom.AddCopy(0, 0, z));
            trap.Work(true);
            Check("weir", trap.WeirPanels == 8 && Math.Abs(trap.FishPerDay - river * 1.8f) < 0.01, trap.WeirPanels + " panels, " + trap.FishPerDay.ToString("0.00") + " a day");
            Check("water runs through weirs", RiverSpot.Strength(RiverSpot.PushAt(ba, bottom.AddCopy(0, 0, 3))) > 0, "still flowing");

            BlockPos second = bottom.AddCopy(4, 0, 0);
            Trap(second);
            float alone = trap.FishPerDay;
            trap.Work(true);
            Check("traps share", trap.FishPerDay < alone, trap.FishPerDay.ToString("0.00") + " a day beside another trap");
            ba.SetBlock(0, second);

            trap.Work(true);
            Rewind(trap, 0.4);
            trap.Work();
            int day = trap.Count;
            Rewind(trap, 100);
            trap.Work();
            Check("trap fills up and stops", day <= 3 && trap.Count == RiverFishingModSystem.Config.TrapCapacity,
                day + " after ten hours, " + trap.Count + " after a hundred: " + string.Join(", ", trap.Inventory.Where(s => !s.Empty).Select(s => s.Itemstack.Collectible.Code.Path)));

            ItemSlot fish = trap.Inventory.FirstOrDefault(s => !s.Empty);
            float speed = trap.Inventory.GetTransitionSpeedMul(EnumTransitionType.Perish, fish?.Itemstack);
            Check("fish keep in the trap", speed == 0, "spoil speed " + speed);

            var tree = new TreeAttribute();
            trap.ToTreeAttributes(tree);
            int before = trap.Count;
            ba.SetBlock(0, bottom);
            ba.SetBlock(Get("riverfishing:fishtrap-east").Id, bottom);
            trap = (BlockEntityFishTrap)ba.GetBlockEntity(bottom);
            int fresh = trap.Count;
            trap.FromTreeAttributes(tree, sapi.World);
            Check("saved and loaded", fresh == 0 && trap.Count == before && trap.WeirPanels == 8, trap.Count + " fish");
            ba.SetBlock(0, bottom);
        }

        private void Rewind(BlockEntityFishTrap trap, double days)
        {
            var field = AccessTools.Field(typeof(BlockEntityFishTrap), "lastHours");
            field.SetValue(trap, (double)field.GetValue(trap) - days * sapi.World.Calendar.HoursPerDay);
        }
    }
}
