using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace RiverTravel
{
    /// <summary>
    /// /traveltest build, then /traveltest report: boats in water channels high above spawn, with an animal as the
    /// rider. Runs from the server console. The game moves no boats while nobody is near, so the test steps them itself.
    /// </summary>
    public class TravelTestCommand
    {
        private const int Length = 60, HalfWidth = 3;
        private const double RowingSpeed = 0.066;    // a raft at full paddle

        private readonly ICoreServerAPI sapi;
        private readonly List<Run> runs = new List<Run>();

        private class Run
        {
            public string Name;
            public int Water;
            public BlockPos From;
            public EntityBoat Boat;
            public Entity Rider;
            public Vec3d Start;
            public double Low, High;        // expected drift, blocks per second
        }

        public TravelTestCommand(ICoreServerAPI sapi)
        {
            this.sapi = sapi;
        }

        public void Register()
        {
            sapi.ChatCommands.Create("traveltest")
                .WithDescription("River Life: Travel checks: build, then report")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("build").HandleWith(_ => Build()).EndSubCommand()
                .BeginSubCommand("report").HandleWith(_ => Report()).EndSubCommand();
        }

        private Block Get(string code) => sapi.World.GetBlock(new AssetLocation(code));

        private TextCommandResult Build()
        {
            Clear();
            BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            int size = GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority(spawn.X / size - 2, spawn.Z / size - 3, spawn.X / size + 3, spawn.Z / size + 3, new ChunkLoadOptions { KeepLoaded = true });

            Add("still water", "game:boat-raft-oak", "water-still-7", true, -0.05, 0.05);
            Add("flowing water", "game:boat-raft-oak", "water-e-7", true, 1.1, 2);
            Add("rapids, raft", "game:boat-raft-oak", "rapidwater-e-7", true, 2, 3.4);
            Add("rapids, barge", "rivertravel:barge-oak", "rapidwater-e-7", true, 2, 3.4);
            Add("rapids, empty raft stays", "game:boat-raft-oak", "rapidwater-e-7", false, -0.1, 0.1);
            return TextCommandResult.Success(runs.Count + " boats launched");
        }

        private void Add(string name, string boatCode, string waterCode, bool rider, double low, double high)
        {
            BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            var from = new BlockPos(spawn.X - 20, sapi.World.SeaLevel + 90, spawn.Z - 24 + runs.Count * (HalfWidth * 2 + 3), 0);
            IBulkBlockAccessor ba = sapi.World.GetBlockAccessorBulkUpdate(true, false);
            int wall = Get("rock-granite").Id;
            var pos = new BlockPos(0);
            for (int x = -1; x <= Length; x++)
            {
                for (int z = -HalfWidth - 1; z <= HalfWidth + 1; z++)
                {
                    bool edge = x < 0 || x == Length || Math.Abs(z) > HalfWidth;
                    for (int y = -1; y <= 1; y++)
                    {
                        pos.Set(from.X + x, from.Y + y, from.Z + z);
                        if (edge || y < 0) ba.SetBlock(wall, pos);
                    }
                }
            }
            ba.Commit();

            var run = new Run { Name = name, Water = Get(waterCode).Id, From = from, Low = low, High = high };
            Fill(run);
            run.Boat = Spawn(boatCode, from.ToVec3d().Add(6.5, 1, 0.5), GameMath.PIHALF) as EntityBoat;
            if (rider && run.Boat != null)
            {
                run.Rider = Spawn("game:chicken-junglefowl-adult-female", from.ToVec3d().Add(6.5, 1.5, 0.5), 0)
                    ?? Spawn(FirstCreature(), from.ToVec3d().Add(6.5, 1.5, 0.5), 0);
                Mount(run.Rider, run.Boat);
            }
            run.Start = run.Boat?.Pos.XYZ;
            runs.Add(run);
        }

        private void Fill(Run run)
        {
            IBlockAccessor ba = sapi.World.BlockAccessor;
            ba.WalkBlocks(run.From.AddCopy(0, 0, -HalfWidth), run.From.AddCopy(Length - 1, 0, HalfWidth),
                (_, x, y, z) => ba.SetBlock(run.Water, new BlockPos(x, y, z, 0), BlockLayersAccess.Fluid));
        }

        private string FirstCreature() => sapi.World.EntityTypes.First(t => t.Code.Path.StartsWith("hare") && t.Class == "EntityAgent").Code.ToString();

        private Entity Spawn(string code, Vec3d pos, float yaw)
        {
            EntityProperties type = sapi.World.GetEntityType(new AssetLocation(code));
            if (type == null) return null;
            Entity entity = sapi.World.ClassRegistry.CreateEntity(type);
            entity.Pos.SetPos(pos);
            entity.Pos.Yaw = yaw;
            entity.AlwaysActive = true;     // no player is near
            sapi.World.SpawnEntity(entity);
            return entity;
        }

        private TextCommandResult Report()
        {
            var report = new StringBuilder();
            int passed = 0, failed = 0;
            void Check(string name, bool ok, string detail)
            {
                if (ok) passed++; else failed++;
                report.AppendLine((ok ? "PASS " : "FAIL ") + name + ": " + detail);
            }

            const double seconds = 12;
            // Chance has its own check below.
            bool tipOver = RiverTravelModSystem.Config.RapidsTipOver;
            RiverTravelModSystem.Config.RapidsTipOver = false;
            foreach (Run run in runs)
            {
                if (run.Boat == null)
                {
                    Check(run.Name, false, "no such boat");
                    continue;
                }
                Fill(run);      // the game has turned most of the flowing blocks still by now
                bool wantRider = run.Rider != null;
                if (wantRider && !BoatCurrentPatch.Occupied(run.Boat)) Mount(run.Rider, run.Boat);
                Simulate(run.Boat, 1);
                run.Start = run.Boat.Pos.XYZ;
                Simulate(run.Boat, seconds);
                double speed = (run.Boat.Pos.X - run.Start.X) / seconds;
                Check(run.Name, run.Boat.Swimming && BoatCurrentPatch.Occupied(run.Boat) == wantRider && speed >= run.Low && speed <= run.High,
                    speed.ToString("0.00") + " blocks/s, expected " + run.Low + " to " + run.High + ", hull " + Rapids.Hull(run.Boat).ToString("0.0")
                    + (run.Boat.Swimming ? "" : ", not afloat (" + run.Boat.State + " at " + run.Boat.Pos.XYZ + ", water "
                        + sapi.World.BlockAccessor.GetBlock(run.From.AddCopy(6, 0, 0), BlockLayersAccess.Fluid).Code + ", rider " + run.Rider?.Code + ")") + (BoatCurrentPatch.Occupied(run.Boat) == wantRider ? "" : ", rider lost"));
            }

            CheckPaddling(Check);
            RiverTravelModSystem.Config.RapidsTipOver = tipOver;
            CheckWreck(Check);
            EntityBoat parked = runs.Find(r => r.Name == "rapids, empty raft stays")?.Boat;
            if (parked != null)
            {
                double x = parked.Pos.X;
                Simulate(parked, 120);
                Check("empty raft stays for two minutes", Math.Abs(parked.Pos.X - x) < 1, "moved " + (parked.Pos.X - x).ToString("0.00") + " blocks");
            }
            Check("barge recipe", sapi.World.GridRecipes.Any(r => r.Output?.ResolvedItemStack?.Item?.Code.Path == "barge-oak"), "craftable");
            var slots = runs.Find(r => r.Name == "rapids, barge")?.Boat?.GetBehavior<EntityBehaviorRideableAccessories>()?.Inventory.Count ?? 0;
            Check("barge storage", slots >= 7, slots + " slots");

            report.Append(passed + " passed, " + failed + " failed");
            foreach (string line in report.ToString().Split('\n')) sapi.Logger.Notification("[traveltest] " + line.TrimEnd());
            Clear();
            return TextCommandResult.Success(report.ToString());
        }

        private static readonly System.Reflection.MethodInfo Update = HarmonyLib.AccessTools.Method(typeof(EntityBoat), "updateBoatAngleAndMotion");

        private static readonly System.Reflection.MethodInfo DoMount = HarmonyLib.AccessTools.Method(typeof(EntityAgent), "doMount");

        /// <summary>Puts an animal in the rower's seat, which the game only allows for players.</summary>
        private static void Mount(Entity rider, EntityBoat boat)
        {
            DoMount.Invoke(rider, new object[] { boat.GetBehavior<EntityBehaviorSeatable>().Seats.First(s => s.CanControl) });
        }

        /// <summary>Steps a boat as the game does: motion, then physics. A forward speed stands in for a rower.</summary>
        private static void Simulate(EntityBoat boat, double seconds, double forward = 0)
        {
            const float step = 1 / 30f;
            var physics = boat.GetBehavior<EntityBehaviorPassivePhysicsMultiBox>();
            boat.State = EnumEntityState.Active;
            for (double t = 0; t < seconds; t += step)
            {
                if (forward != 0) boat.ForwardSpeed = forward;
                Update.Invoke(boat, new object[] { step });
                if (boat.Swimming && boat.GetBehavior<EntityBehaviorSeatable>().Controller != null)
                {
                    // The rower's game does this part
                    if (boat.ForwardSpeed != 0)
                    {
                        Vec3d ahead = boat.Pos.GetViewVector().Mul((float)-boat.ForwardSpeed).ToVec3d();
                        boat.Pos.Motion.X = ahead.X;
                        boat.Pos.Motion.Z = ahead.Z;
                    }
                    BoatCurrentPatch.Carry(boat, RiverWater.PushUnder(boat), step);
                }
                // Not OnPhysicsTick: the server leaves a boat with a rider to the rider's client.
                int parts = boat.Pos.Motion.Length() > 0.1 ? 10 : 1;
                for (int i = 0; i < parts; i++)
                {
                    physics.SetState(boat.Pos);
                    physics.MotionAndCollision(boat.Pos, step / parts);
                    physics.ApplyTests(boat.Pos);
                }
            }
        }

        /// <summary>Paddling speed plus and minus the current: sets the forward speed a rower would have and reads the motion.</summary>
        private void CheckPaddling(Action<string, bool, string> check)
        {
            EntityBoat raft = runs.Find(r => r.Name == "flowing water")?.Boat;
            if (raft == null) return;
            double Speed(float yaw)
            {
                raft.Pos.SetPos(runs.Find(r => r.Boat == raft).From.ToVec3d().Add(Length / 2 + 0.5, 0.6, 0.5));
                raft.Pos.Yaw = yaw;
                Simulate(raft, 2, RowingSpeed);
                double x = raft.Pos.X;
                Simulate(raft, 2, RowingSpeed);
                return (raft.Pos.X - x) / 2;
            }
            double one = Speed(GameMath.PIHALF), other = Speed(-GameMath.PIHALF);
            double down = Math.Max(one, other), up = -Math.Min(one, other);
            check("paddling with and against the current", down > 3.6 && up > 1.5 && up < 2.6,
                down.ToString("0.00") + " blocks/s downstream, " + up.ToString("0.00") + " upstream");
        }

        private void CheckWreck(Action<string, bool, string> check)
        {
            EntityBoat raft = runs.Find(r => r.Name == "rapids, raft")?.Boat;
            if (raft == null) return;
            int tipped = 0;
            var rower = runs.Find(r => r.Name == "rapids, raft").Rider as EntityAgent;
            for (int i = 0; i < 2000; i++)
            {
                raft.WatchedAttributes.SetFloat(Rapids.HullKey, 90);
                if (rower.MountedOn == null) Mount(rower, raft);
                Rapids.Batter(raft, 1);
                if (rower.MountedOn == null) tipped++;
            }
            check("raft tips over now and then", tipped > 5 && tipped < 35, tipped + " times in 2000 s, about 16 expected");
            check("raft wears in rapids", Rapids.Hull(raft) < 100, "hull " + Rapids.Hull(raft).ToString("0.0"));
            Vec3d at = raft.Pos.XYZ;
            raft.WatchedAttributes.SetFloat(Rapids.HullKey, 0.1f);
            Rapids.Batter(raft, 1);
            check("raft breaks up", !raft.Alive, raft.Alive ? "still whole" : "gone");
            check("rider survives the wreck", rower.Alive && rower.MountedOn == null, "swimming");

            EntityBoat barge = runs.Find(r => r.Name == "rapids, barge")?.Boat;
            if (barge != null) check("barge is tougher", Rapids.Hull(barge) > 90 && Rapids.Hull(barge) < 100, "hull " + Rapids.Hull(barge).ToString("0.0"));
        }

        private void Clear()
        {
            foreach (Run run in runs)
            {
                run.Rider?.Die(EnumDespawnReason.Removed);
                run.Boat?.Die(EnumDespawnReason.Removed);
                IBulkBlockAccessor ba = sapi.World.GetBlockAccessorBulkUpdate(true, false);
                ba.WalkBlocks(run.From.AddCopy(-1, -1, -HalfWidth - 1), run.From.AddCopy(Length, 1, HalfWidth + 1), (block, x, y, z) =>
                {
                    var pos = new BlockPos(x, y, z, 0);
                    ba.SetBlock(0, pos);
                    ba.SetBlock(0, pos, BlockLayersAccess.Fluid);
                });
                ba.Commit();
            }
            runs.Clear();
        }
    }
}
