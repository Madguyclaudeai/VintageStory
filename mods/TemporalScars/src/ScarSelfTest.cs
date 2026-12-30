using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace TemporalScars
{
    /// <summary>
    /// /scartest: checks the mod from the server console, without a player. Use a throwaway world: it builds a cage around
    /// the nearest heart. "load" generates the scar and "run" checks it; results are the [scartest] lines in the log.
    /// </summary>
    public class ScarSelfTest
    {
        private const int Cs = GlobalConstants.ChunkSize;

        private readonly ICoreServerAPI sapi;
        private readonly ScarSystem scars;
        private Scar scar;
        private SeasonPocket pocket;
        private int passed, failed;

        public ScarSelfTest(ICoreServerAPI sapi, ScarSystem scars)
        {
            this.sapi = sapi;
            this.scars = scars;
        }

        public void Register()
        {
            sapi.ChatCommands.Create("scartest")
                .WithDescription("Tests Temporal Scars in a throwaway world")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("load").HandleWith(_ => Load()).EndSubCommand()
                .BeginSubCommand("run").HandleWith(_ => Run()).EndSubCommand()
                .BeginSubCommand("later").HandleWith(_ => Later()).EndSubCommand()
                .BeginSubCommand("saved").HandleWith(_ => Saved()).EndSubCommand();
        }

        private void Pick()
        {
            var commands = new ScarCommands(sapi, scars);
            double x = sapi.WorldManager.MapSizeX / 2, z = sapi.WorldManager.MapSizeZ / 2;
            scar = commands.NearestScars(x, z).OrderBy(s => s.Radius).First();
            pocket = commands.NearestPockets(x, z).First();
        }

        private TextCommandResult Load()
        {
            Pick();
            int columns = 0, areas = 0;
            void Area(double x, double z, double reach)
            {
                int x1 = (int)(x - reach) / Cs, z1 = (int)(z - reach) / Cs, x2 = (int)(x + reach) / Cs, z2 = (int)(z + reach) / Cs;
                columns += (x2 - x1 + 1) * (z2 - z1 + 1);
                areas++;
                sapi.WorldManager.LoadChunkColumnPriority(x1, z1, x2, z2, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => { if (--areas == 0) sapi.Logger.Notification("[scartest] everything is generated"); } });
            }
            Area(scar.X, scar.Z, scar.Reach + 40);
            Area(pocket.X, pocket.Z, pocket.Radius);
            return TextCommandResult.Success($"[scartest] generating {columns} columns for a {scar.Origin} scar of radius {(int)scar.Radius}");
        }

        private void Check(string what, bool ok, object details = null)
        {
            if (ok) passed++; else failed++;
            sapi.Logger.Notification("[scartest] {0} {1}{2}", ok ? "ok  " : "FAIL", what, details == null ? "" : ": " + details);
        }

        private TextCommandResult Run()
        {
            passed = failed = 0;
            if (scar == null) return TextCommandResult.Error("Run /scartest load first");
            foreach (var test in new Action[] { Layout, Stability, Ground, Anomalies, Seasons, Creatures, Currents, Recipes, Containment })
            {
                try { test(); }
                catch (Exception e) { Check(test.Method.Name, false, e); }
            }
            return Done();
        }

        private TextCommandResult Done()
        {
            sapi.Logger.Notification("[scartest] {0} passed, {1} failed", passed, failed);
            return TextCommandResult.Success($"[scartest] {passed} passed, {failed} failed");
        }

        private float StabilityAt(double x, double y, double z) => sapi.ModLoader.GetModSystem<SystemTemporalStability>().GetTemporalStability(x, y, z);

        private int Surface(double x, double z) => sapi.World.BlockAccessor.GetRainMapHeightAt((int)x, (int)z);

        private void Layout()
        {
            var again = new ScarPlanner(sapi.WorldManager.SaveGame.Seed, scars.Config, sapi.WorldManager.MapSizeX, sapi.WorldManager.MapSizeZ);
            int count = 0, cells = 0, differ = 0, outside = 0, close = 0, pockets = 0, missingKind = 0;
            int middle = again.ScarCell(sapi.WorldManager.MapSizeX / 2);
            var origins = new int[3];
            for (int cx = middle - 20; cx < middle + 20; cx++)
                for (int cz = middle - 20; cz < middle + 20; cz++)
                {
                    cells++;
                    if (again.PocketInCell(cx, cz) != null) pockets++;
                    var s = again.InCell(cx, cz);
                    var t = scars.Planner.InCell(cx, cz);
                    if ((s == null) != (t == null) || s != null && (s.X != t.X || s.Z != t.Z || s.Seed != t.Seed)) differ++;
                    if (s == null) continue;
                    count++;
                    origins[(int)s.Origin]++;
                    if (s.Anomalies.Select(a => a.Kind).Distinct().Count() < 3) missingKind++;
                    if (again.ScarCell(s.X - s.Reach) != cx || again.ScarCell(s.X + s.Reach) != cx || again.ScarCell(s.Z - s.Reach) != cz || again.ScarCell(s.Z + s.Reach) != cz) outside++;
                    double dx = s.X - sapi.WorldManager.MapSizeX / 2, dz = s.Z - sapi.WorldManager.MapSizeZ / 2;
                    if (Math.Sqrt(dx * dx + dz * dz) < scars.Config.DistanceFromSpawn) close++;
                }
            Check("the same seed gives the same scars", differ == 0, differ);
            Check("scars stay in their square and away from spawn", outside == 0 && close == 0, $"{outside} outside, {close} close");
            Check("about the configured share of squares has a scar", Math.Abs(count / (double)cells - scars.Config.ScarChance) < 0.06, $"{count} of {cells}; device, battle, wound: {string.Join(", ", origins)}; pockets {pockets}");
            Check("every scar has every kind of anomaly", missingKind == 0, missingKind);
        }

        private void Stability()
        {
            double Mean(double share)
            {
                double sum = 0;
                for (int i = 0; i < 16; i++)
                {
                    double a = i * GameMath.TWOPI / 16, r = share * scar.Radius, x = scar.X + Math.Cos(a) * r, z = scar.Z + Math.Sin(a) * r;
                    sum += StabilityAt(x, sapi.World.SeaLevel + 5, z);
                }
                return sum / 16;
            }
            double outside = Mean(1.5), edge = Mean(0.85), middle = Mean(0.5), heart = Mean(0.03);
            Check("stability falls towards the heart", outside > edge && edge > middle && middle > heart, $"outside {outside:0.00}, edge {edge:0.00}, half way {middle:0.00}, heart {heart:0.00}");
            Check("the edge can be survived", outside - edge < 0.5 && edge > 0.7, $"empties a player in {(edge >= 1 ? 9999 : 800 / (1 - edge) / 60):0} minutes");
            Check("the heart can't, for long", heart < -0.5, $"{heart:0.00}, empties a player in {800 / (1 - heart) / 60:0.0} minutes");
        }

        private void Ground()
        {
            var blocks = sapi.World.BlockAccessor;
            var gen = sapi.ModLoader.GetModSystem<Worldgen.ScarWorldgen>();
            Check("world generation had no errors", gen.StatErrors == 0, gen.LastError);
            Dictionary<string, int> counts = new Dictionary<string, int>(), left = new Dictionary<string, int>();
            string wrongAt = "", leafAt = "";
            int columnsInside = 0, columnsOutside = 0, wrongOutside = 0, inside = 0, rusted = 0, soilLeft = 0, leaves = 0, wrongRain = 0, outsideRusted = 0;
            var pos = new BlockPos(0);
            for (int x = (int)(scar.X - scar.Reach); x < scar.X + scar.Reach; x++)
                for (int z = (int)(scar.Z - scar.Reach); z < scar.Z + scar.Reach; z++)
                {
                    double depth = scar.Depth(x, z);
                    int rain = blocks.GetRainMapHeightAt(x, z);
                    bool foundGround = false;
                    int top = -1;
                    for (int y = Math.Min(blocks.MapSizeY - 1, rain + 40); y > rain - 12 && y > 0; y--)
                    {
                        pos.Set(x, y, z);
                        var block = blocks.GetBlock(pos, BlockLayersAccess.Solid);
                        if (top < 0 && (!block.RainPermeable || !blocks.GetBlock(pos, BlockLayersAccess.Fluid).RainPermeable)) top = y;
                        if (block.Id == 0) continue;
                        if (block.Code.Domain == "temporalscars")
                        {
                            counts[block.Code.Path] = counts.TryGetValue(block.Code.Path, out int n) ? n + 1 : 1;
                            if (depth <= 0) outsideRusted++;
                        }
                        if (depth > 0.2 && block.BlockMaterial == EnumBlockMaterial.Leaves) { leaves++; leafAt = $"{block.Code} at {pos}, {pos.X - scar.X}, {pos.Z - scar.Z} from the heart, rain {rain}, over {blocks.GetBlock(pos.DownCopy(), BlockLayersAccess.MostSolid).Code}"; }
                        if (foundGround || block.BlockMaterial == EnumBlockMaterial.Wood || !block.SideSolid[BlockFacing.UP.Index]) continue;
                        foundGround = true;
                        // Lake beds stay as they are.
                        if (block.BlockMaterial == EnumBlockMaterial.Soil && blocks.GetBlock(pos.UpCopy(), BlockLayersAccess.Fluid).Id == 0)
                        {
                            if (depth > 0.2) { inside++; if (block.Code.Domain == "temporalscars") rusted++; else if (block.Fertility > 0) { soilLeft++; string above = block.Code.Path + " under " + blocks.GetBlock(pos.UpCopy(), BlockLayersAccess.MostSolid).Code; left[above] = left.TryGetValue(above, out int m) ? m + 1 : 1; } }
                        }
                    }
                    if (depth <= 0) { columnsOutside++; if (top != rain) wrongOutside++; }
                    else columnsInside++;
                    if (depth > 0 && top != rain) { wrongRain++; wrongAt = $"{rain} but should be {top} at {x}, {z}: {blocks.GetBlock(new BlockPos(x, top, z, 0), BlockLayersAccess.MostSolid).Code}, not {blocks.GetBlock(new BlockPos(x, rain, z, 0), BlockLayersAccess.MostSolid).Code}, depth {depth:0.00}"; }
                }
            sapi.Logger.Notification("[scartest] blocks: {0}", string.Join(", ", counts.OrderByDescending(c => c.Value).Select(c => c.Key + " " + c.Value)));
            Check("the ground is rusted", inside > 0 && rusted > 0.97 * inside, $"{rusted} of {inside} columns, {soilLeft} still soil: {string.Join(", ", left.OrderByDescending(l => l.Value).Take(5).Select(l => l.Key + " " + l.Value))}");
            Check("the trees are bare", leaves < 50, leaves + " leaves left " + leafAt);
            Check("nothing outside is changed", outsideRusted == 0, outsideRusted);
            Check("the rain map is as right as the game's own", wrongRain / (double)columnsInside <= 0.001 + wrongOutside / (double)columnsOutside, $"{wrongRain} of {columnsInside} columns wrong inside, {wrongOutside} of {columnsOutside} in the game's own land; {wrongAt}");
            Check("materials grow there", new[] { "shardcluster-small", "shardcluster-medium", "frozencrystals", "stilldrops", "relic" }.All(counts.ContainsKey));
            Check("there is one heart", counts.TryGetValue("heart", out int hearts) && hearts == 1 && blocks.GetBlockEntity(scar.HeartPos) is BlockEntityHeart, scar.HeartPos);
            int clear = Cage.Shell.Count(p => blocks.GetBlock(new BlockPos(scar.X + p.Offset.X, scar.HeartY + p.Offset.Y, scar.Z + p.Offset.Z, 0)).Id == 0);
            Check("a cage fits around it", clear == Cage.Shell.Count, $"{clear} of {Cage.Shell.Count} places are free");
        }

        private void Anomalies()
        {
            var item = sapi.World.Collectibles.First(c => c.Code?.Path == "redmeat-raw");
            var at = Vec3dOf(scar.X, scar.Z);
            double Rate(double x, double z)
            {
                var inventory = new InventoryGeneric(1, "scartest", "1", sapi) { Pos = new BlockPos((int)x, Surface(x, z), (int)z, 0) };
                inventory[0].Itemstack = new ItemStack(item);
                return item.GetTransitionRateMul(sapi.World, inventory[0], EnumTransitionType.Perish);
            }
            Anomaly Of(AnomalyKind kind) => scar.Anomalies.First(a => a.Kind == kind);
            double outside = Rate(scar.X + scar.Reach + 30, scar.Z), fast = Rate(Of(AnomalyKind.Fast).X, Of(AnomalyKind.Fast).Z), still = Rate(Of(AnomalyKind.Still).X, Of(AnomalyKind.Still).Z), echo = Rate(Of(AnomalyKind.Echo).X, Of(AnomalyKind.Echo).Z);
            Check("food spoils fast in fast time, never in still time", outside > 0 && Math.Abs(fast / outside - scars.Config.FastTime) < 0.01 && still == 0 && Math.Abs(echo - outside) < 0.01, $"outside {outside}, fast {fast}, still {still}, echo {echo}");

            double Hours(double x, double z)
            {
                var pos = new BlockPos((int)x, Surface(x, z) + 12, (int)z, 0);
                var blocks = sapi.World.BlockAccessor;
                blocks.SetBlock(sapi.World.GetBlock(new AssetLocation("farmland-moist-medium")).Id, pos);
                blocks.SetBlock(sapi.World.GetBlock(new AssetLocation("crop-flax-1")).Id, pos.UpCopy());
                double hours = ((BlockEntityFarmland)blocks.GetBlockEntity(pos)).GetHoursForNextStage();
                blocks.SetBlock(0, pos.UpCopy());
                blocks.SetBlock(0, pos);
                return hours;
            }
            double normal = Hours(scar.X + scar.Reach + 30, scar.Z), quick = Hours(Of(AnomalyKind.Fast).X, Of(AnomalyKind.Fast).Z), slow = Hours(Of(AnomalyKind.Still).X, Of(AnomalyKind.Still).Z);
            Check("crops race in fast time and hardly grow in still time", normal / quick > 4 && slow / normal > 14, $"hours per stage: {normal:0.0}, {quick:0.0}, {slow:0.0}");
        }

        private static Vec3d Vec3dOf(double x, double z) => new Vec3d(x, 0, z);

        private void Seasons()
        {
            var calendar = sapi.World.Calendar;
            var pos = new BlockPos(pocket.X, sapi.World.SeaLevel + 5, pocket.Z, 0);
            var beside = pos.AddCopy((int)pocket.Radius + 4, 0, 0);
            Check("a pocket is stuck in its season", Math.Abs(calendar.GetSeasonRel(pos) - pocket.LockedSeason) < 0.001 && Math.Abs(calendar.GetSeasonRel(beside) - scars.TrueSeason(calendar.TotalDays, beside)) < 0.001, $"{calendar.GetSeason(pos)} inside, {calendar.GetSeason(beside)} outside");
            double min = 99, max = -99, minBeside = 99, maxBeside = -99, minStable = 99, maxStable = -99;
            for (int i = 0; i < 12; i++)
            {
                double day = calendar.TotalDays + i * calendar.DaysPerYear / 12.0;
                double inside = Mean(pos, day), outside = Mean(beside, day);
                min = Math.Min(min, inside); max = Math.Max(max, inside); minBeside = Math.Min(minBeside, outside); maxBeside = Math.Max(maxBeside, outside);
            }
            Check("its temperature hardly changes over the year", max - min < 0.5 * (maxBeside - minBeside) || maxBeside - minBeside < 6, $"inside {min:0.0} to {max:0.0}, outside {minBeside:0.0} to {maxBeside:0.0} degrees");
            for (int i = 0; i < 12; i++)
            {
                calendar.SetSeasonOverride(i / 12f);
                double s = StabilityAt(pos.X, pos.Y, pos.Z);
                minStable = Math.Min(minStable, s); maxStable = Math.Max(maxStable, s);
            }
            calendar.SetSeasonOverride(GameMath.Mod(pocket.LockedSeason + 0.5f, 1));
            double opposite = StabilityAt(pos.X, pos.Y, pos.Z);
            calendar.SetSeasonOverride(pocket.LockedSeason);
            double same = StabilityAt(pos.X, pos.Y, pos.Z);
            calendar.SetSeasonOverride(null);
            Check("it is calm in its season and worst half a year later", same > 0.75 && opposite <= minStable + 0.01 && opposite < same - 1.5, $"{same:0.00} and {opposite:0.00}");
        }

        /// <summary>Over a week, to level out the weather.</summary>
        private double Mean(BlockPos pos, double day)
        {
            double sum = 0;
            for (int i = 0; i < 28; i++) sum += sapi.World.BlockAccessor.GetClimateAt(pos, EnumGetClimateMode.ForSuppliedDateValues, day + i / 4.0).Temperature;
            return sum / 28;
        }

        private void Creatures()
        {
            var spawner = sapi.ModLoader.GetModSystem<ScarSpawner>();
            double rim = scar.Radius;
            while (scar.Depth(scar.X + rim, scar.Z) > 0.1) rim++;
            double edge = spawner.Danger(scar.X + rim, scar.Z), near = spawner.Danger(scar.X + 20, scar.Z);
            Check("more creatures towards the heart", edge == 0 && spawner.Crowd(near) >= 6, $"{spawner.Crowd(near)} near the heart");
            var spawned = new List<Entity>();
            var around = new Vec3d(scar.X, scar.HeartY - 4, scar.Z);
            for (int i = 0; i < 20; i++) { var e = spawner.TrySpawn(around, near); if (e != null) spawned.Add(e); }
            Check("they appear", spawned.Count > 10, $"{spawned.Count} of 20: {string.Join(", ", spawned.GroupBy(e => e.Code.Path).Select(g => g.Key + " " + g.Count()))}");
            foreach (var e in spawned) sapi.World.DespawnEntity(e, new EntityDespawnData { Reason = EnumDespawnReason.Removed });
        }

        private void Currents()
        {
            var water = sapi.World.Blocks.First(b => b.Code?.Path == "water-n-5" && b is IBlockFlowing);
            Vec3d Pushed(int x, int z)
            {
                var pos = new BlockPos(x, Surface(x, z) + 20, z, 0);
                sapi.World.BlockAccessor.SetBlock(water.Id, pos, BlockLayersAccess.Fluid);
                var entity = (EntityAgent)sapi.World.ClassRegistry.CreateEntity(sapi.World.GetEntityType(new AssetLocation("drifter-normal")));
                entity.World = sapi.World;
                entity.Api = sapi;
                entity.FeetInLiquid = true;
                entity.Pos.SetPos(pos.X + 0.5, pos.Y + 0.1, pos.Z + 0.5);
                entity.Pos.Motion.Set(0, 0, 0);
                new PModuleInLiquid().DoApply(1 / 30f, entity, entity.Pos, new EntityControls());
                sapi.World.BlockAccessor.SetBlock(0, pos, BlockLayersAccess.Fluid);
                return entity.Pos.Motion.Clone();
            }
            var outside = Pushed(scar.X + (int)scar.Reach + 30, scar.Z);
            var inside = Pushed(scar.X + 40, scar.Z);
            Check("water pushes against its flow", outside.Length() > 0 && Math.Abs(outside.X + inside.X) < 1e-6 && Math.Abs(outside.Z + inside.Z) < 1e-6, $"outside {outside}, inside {inside}");
        }

        private void Recipes()
        {
            var outputs = sapi.World.GridRecipes.Select(r => r.Output?.ResolvedItemStack?.Collectible.Code).Where(c => c?.Domain == "temporalscars").Select(c => c.Path).Distinct().ToList();
            var wanted = new[] { "charm", "lozenge", "anchor", "cage-rib", "cage-panel", "cage-regulator", "condenser", "engine-north" };
            Check("everything can be crafted", wanted.All(outputs.Contains), string.Join(", ", wanted.Except(outputs).DefaultIfEmpty("nothing missing")));
            var missing = sapi.World.Collectibles.Where(c => c.Code?.Domain == "temporalscars" && c.GetHeldItemName(new ItemStack(c)).Contains("temporalscars:")).Select(c => c.Code.Path).ToList();
            Check("everything has a name", missing.Count == 0, string.Join(", ", missing));
        }

        private void Containment()
        {
            var blocks = sapi.World.BlockAccessor;
            var heart = scar.HeartPos;
            var entity = (BlockEntityHeart)blocks.GetBlockEntity(heart);

            // A foothold, well away from the heart.
            var camp = new BlockPos(scar.X + (int)(scar.Radius * 0.4), 0, scar.Z, 0);
            camp.Y = Surface(camp.X, camp.Z) + 1;
            double before = StabilityAt(camp.X + 3, camp.Y, camp.Z);
            blocks.SetBlock(sapi.World.GetBlock(new AssetLocation("temporalscars:anchor")).Id, camp);
            double anchored = StabilityAt(camp.X + 3, camp.Y, camp.Z), beyond = StabilityAt(camp.X + 14, camp.Y, camp.Z);
            Check("an anchor steadies the ground around it", anchored >= 1.15 && beyond < 1 && before < 1, $"{before:0.00} before, {anchored:0.00} with it, {beyond:0.00} beyond");
            blocks.SetBlock(0, camp);
            Check("and stops when it is taken away", Math.Abs(StabilityAt(camp.X + 3, camp.Y, camp.Z) - before) < 0.01);

            foreach (var (offset, part) in Cage.Shell) blocks.SetBlock(CageId(part), new BlockPos(heart.X + offset.X, heart.Y + offset.Y, heart.Z + offset.Z, 0));
            var parts = Cage.Shell.GroupBy(p => p.Part).Select(g => g.Key + " " + g.Count());
            entity.CheckCage();
            double contained = StabilityAt(heart.X + 9, heart.Y, heart.Z);
            Check("a closed cage calms the scar", scar.Contained && contained > 0.7, $"stability beside it {contained:0.00}; {string.Join(", ", parts)}");
            Check("no more creatures", sapi.ModLoader.GetModSystem<ScarSpawner>().Danger(scar.X + 20, scar.Z) == 0);
            Check("no more anomalies", scar.Anomalies.All(a => scars.AnomalyAt(a.X, 100, a.Z) == null));

            var hole = new BlockPos(heart.X + 5, heart.Y, heart.Z, 0);
            blocks.SetBlock(0, hole);
            entity.CheckCage();
            Check("one missing part lets it loose", !scar.Contained);
            blocks.SetBlock(CageId(Cage.Part.Regulator), hole);
            entity.CheckCage();

            // Engine with an axle on it, and a condenser, both outside the cage.
            blocks.SetBlock(sapi.World.GetBlock(new AssetLocation("temporalscars:condenser")).Id, heart.AddCopy(0, 6, 0));
            blocks.SetBlock(sapi.World.GetBlock(new AssetLocation("temporalscars:engine-west")).Id, heart.AddCopy(6, 0, 0));
            var axle = sapi.World.GetBlock(new AssetLocation("woodenaxle-we"));
            blocks.SetBlock(axle.Id, heart.AddCopy(7, 0, 0));
            blocks.GetBlockEntity(heart.AddCopy(7, 0, 0))?.GetBehavior<BEBehaviorMPBase>()?.tryConnect(BlockFacing.WEST);
        }

        private int CageId(Cage.Part part) => sapi.World.GetBlock(new AssetLocation("temporalscars:cage-" + part.ToString().ToLowerInvariant())).Id;

        /// <summary>Some seconds and in-game days after "run": what a caged heart gives.</summary>
        private TextCommandResult Later()
        {
            passed = failed = 0;
            var blocks = sapi.World.BlockAccessor;
            var heart = scar.HeartPos;
            var condenser = blocks.GetBlockEntity(heart.AddCopy(0, 6, 0)) as BlockEntityCondenser;
            condenser?.Update();
            Check("the condenser gathers gears", condenser?.Ready > 0, condenser?.Ready);
            var engine = blocks.GetBlockEntity(heart.AddCopy(6, 0, 0))?.GetBehavior<BEBehaviorMPBase>();
            var axle = blocks.GetBlockEntity(heart.AddCopy(7, 0, 0))?.GetBehavior<BEBehaviorMPBase>();
            Check("the engine turns an axle", engine?.Network != null && axle?.Network == engine.Network && Math.Abs(engine.Network.Speed) > 0.3, $"speed {engine?.Network?.Speed}");
            return Done();
        }

        /// <summary>After a restart.</summary>
        private TextCommandResult Saved()
        {
            passed = failed = 0;
            Pick();
            Check("the caged heart is remembered", scar.Contained && scar.HeartY > 0, $"{scar.HeartPos}, contained {scar.Contained}");
            return Done();
        }
    }
}
