using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using OverhaulCore;
using OverhaulCore.Planet;
using OverhaulCore.Routing;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;
using WorldLayout.Plan;
using GameClimate = Vintagestory.API.Common.Climate;

namespace WorldLayout.Start
{
    /// <summary>
    /// Where a world starts. The game always starts in the middle of the map and places its story around it; here the start is
    /// a good spot on the planet, the story places move with it, and the first player can pick another spot on the map.
    /// </summary>
    public class StartSystem : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;

        ICoreServerAPI sapi;
        WorldLayoutSystem layout;
        IServerNetworkChannel channel;
        string chooser;

        // After the story places are determined (0.2).
        public override double ExecuteOrder() => 0.21;
        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            layout = api.ModLoader.GetModSystem<WorldLayoutSystem>();
            channel = api.Network.GetChannel(LayoutNetwork.Channel);
            if (!layout.Active) return;

            api.Event.InitWorldGenerator(InitWorldGen, "standard");
            api.Event.ServerRunPhase(EnumServerRunPhase.RunGame, CheckSpawnGround);
            api.Event.PlayerJoin += SendPlanet;
            api.Event.PlayerNowPlaying += OfferStart;
            channel.SetMessageHandler<StartChoice>(OnChoice);
            Commands(api);
        }

        void Commands(ICoreServerAPI api)
        {
            api.ChatCommands.GetOrCreate("planet")
                .BeginSubCommand("start")
                    .WithDescription("Open the planet map again to pick where the world starts, or move the start to a position. Do this before anyone has built, because the story locations move along")
                    .RequiresPrivilege(Privilege.controlserver)
                    .WithArgs(api.ChatCommands.Parsers.OptionalInt("x"), api.ChatCommands.Parsers.OptionalInt("z"))
                    .HandleWith(args =>
                    {
                        if (layout.Plan == null) return TextCommandResult.Error("The planet isn't ready yet.");
                        if (!args.Parsers[0].IsMissing && !args.Parsers[1].IsMissing) return Move((int)args[0], (int)args[1], true);
                        if (args.Caller.Player is not IServerPlayer player) return TextCommandResult.Error("From the console, give the position too: /planet start x z");
                        Offer(player);
                        return TextCommandResult.Success();
                    })
                .EndSubCommand()
                .BeginSubCommand("story")
                    .WithDescription("List where the story locations are and what the planet is like there")
                    .RequiresPrivilege(Privilege.controlserver)
                    .HandleWith(args => Story())
                .EndSubCommand();
        }

        // ---------------------------------------------------------------- the start and the story

        void InitWorldGen()
        {
            var record = layout.Record;
            if (record.StoryPlaced) return;
            var (x, z) = StartFinder.Default(layout.Plan, sapi.WorldManager.SaveGame.WorldConfiguration);
            SetStart(x, z);
            record.StartSettled = !sapi.WorldManager.SaveGame.WorldConfiguration.GetAsBool("planetStartScreen", true);
            record.StoryPlaced = true;
            layout.Store();
            var p = layout.Plan.At(record.StartX, record.StartZ);
            Mod.Logger.Notification("The world starts at {0}, {1}: {2:0} degrees {3}, yearly average {4:0.0} C, rain {5:P0}.", record.StartX, record.StartZ,
                Math.Abs(p.Latitude) * 90, p.Latitude >= 0 ? "north" : "south", p.Temperature, p.Rain);
        }

        void SetStart(int x, int z)
        {
            int y = DryGroundNear(ref x, ref z);
            layout.Record.StartX = x;
            layout.Record.StartZ = z;
            layout.Record.SpawnChecked = false;
            sapi.WorldManager.SaveGame.DefaultSpawn = new PlayerSpawnPos(x, y, z);
            PlaceStory(x, z);
        }

        /// <summary>Works out the ground before it exists and moves the spot off any lake.</summary>
        int DryGroundNear(ref int x, ref int z)
        {
            var ground = new ExactTerrain(sapi, sapi.ModLoader.GetModSystem<GenMaps>(), new object());
            int sea = sapi.World.SeaLevel;
            if (!ground.Ready) return sea + 10;
            for (int n = 0; n < 400; n++)
            {
                double r = 16 * Math.Sqrt(n), a = n * 2.399963;
                int px = x + (int)(r * Math.Cos(a)), pz = z + (int)(r * Math.Sin(a));
                int y = ground.Height(px, pz);
                if (y <= sea || y > sea + 60 || Math.Abs(ground.Height(px + 6, pz) - y) > 4 || Math.Abs(ground.Height(px, pz + 6) - y) > 4) continue;
                x = px; z = pz;
                return y + 1;
            }
            return Math.Max(sea, ground.Height(x, z)) + 1;
        }

        void PlaceStory(int startX, int startZ)
        {
            var story = sapi.ModLoader.GetModSystem<GenStoryStructures>();
            if (story?.scfg == null || !sapi.World.Config.GetAsString("loreContent", "true").ToBool(true)) return;
            var maps = sapi.ModLoader.GetModSystem<GenMaps>();
            var random = new PlanRandom(layout.Plan.Seed, 310 + startX * 7 + startZ);

            // Flat ground and weather for the old places is still on the generator's lists; start them afresh.
            maps.requireLandAt.Clear();
            Reset<List<ForceLandform>>(maps, "forceLandforms");
            Reset<List<ForceClimate>>(maps, "forceClimate");

            foreach (var plan in story.scfg.Structures)
            {
                var loc = story.Structures.Get(plan.Code);
                if (loc == null) continue;
                var from = plan.DependsOnStructure is string on && on != "spawn" ? story.Structures.Get(on) : null;
                int fromX = from?.CenterPos.X ?? startX, fromZ = from?.CenterPos.Z ?? startZ;
                double distance = Math.Max(Math.Abs(loc.CenterPos.X - fromX), Math.Abs(loc.CenterPos.Z - fromZ));
                // Already built close enough to the start: leave it.
                if (!(loc.DidGenerate && distance <= Math.Max(plan.MaxSpawnDistX, plan.MaxSpawnDistZ) * 1.5))
                {
                    var (x, z, dirX) = StorySpot(plan, fromX, fromZ, from?.DirX ?? 0, random);
                    int dx = x - loc.CenterPos.X, dz = z - loc.CenterPos.Z;
                    loc.CenterPos.Add(dx, 0, dz);
                    loc.Location.X1 += dx; loc.Location.X2 += dx;
                    loc.Location.Z1 += dz; loc.Location.Z2 += dz;
                    loc.DirX = dirX;
                    loc.WorldgenHeight = -1;
                    loc.DidGenerate = loc.DidGenerateAdditional = false;
                    loc.SchematicsSpawned = null;
                    story.Structures.Set(plan.Code, loc);
                }
                if (plan.ForceTemperature != null || plan.ForceRain != null)
                    maps.ForceClimateAt(new ForceClimate
                    {
                        Radius = loc.LandformRadius, CenterPos = loc.CenterPos,
                        Climate = (GameClimate.DescaleTemperature(plan.ForceTemperature ?? 0f) << 16) + ((plan.ForceRain ?? 0) << 8)
                    });
                if (plan.RequireLandform != null)
                    maps.ForceLandformAt(new ForceLandform { Radius = loc.LandformRadius, CenterPos = loc.CenterPos, LandformCode = plan.RequireLandform });
            }
            story.StoryStructureInstancesDirty = true;
        }

        static void Reset<T>(object target, string field) where T : new()
            => target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, new T());

        /// <summary>
        /// A dry spot at the game's own distance from the start or from the story place before it. If the land is too small for
        /// that, the search widens; in the worst case the game makes an island for it.
        /// </summary>
        (int x, int z, int dirX) StorySpot(WorldGenStoryStructure s, int fromX, int fromZ, int dir, PlanRandom random)
        {
            var planet = layout.Plan;
            int radius = Math.Max(s.LandformRadius, s.GenerationRadius) + 150;
            (int, int, int) best = default;
            float bestScore = float.MinValue;
            for (int n = 0; n < 900; n++)
            {
                double widen = n < 300 ? 1 : 1 + (n - 300) / 200.0;
                int dirX = dir != 0 && n < 200 ? dir : random.Int(2) * 2 - 1, dirZ = random.Int(2) * 2 - 1;
                double dx = random.Range(s.MinSpawnDistX, s.MaxSpawnDistX) * dirX, dz = random.Range(s.MinSpawnDistZ, s.MaxSpawnDistZ) * dirZ;
                if (n >= 300)
                {
                    // Any direction at about the same distance.
                    double far = Math.Sqrt(Math.Pow(Math.Max(Math.Abs(s.MinSpawnDistX), Math.Abs(s.MaxSpawnDistX)), 2) + Math.Pow(Math.Max(Math.Abs(s.MinSpawnDistZ), Math.Abs(s.MaxSpawnDistZ)), 2));
                    double r = far * random.Range(0.6f, 1) * widen, a = random.Range(0, 6.2832f);
                    dx = r * Math.Cos(a); dz = r * Math.Sin(a);
                    dirX = dx < 0 ? -1 : 1;
                }
                int x = fromX + (int)dx, z = fromZ + (int)dz;
                if (x < 2000 || z < 2000 || x > planet.SizeX - 2000 || z > planet.SizeZ - 2000) continue;
                var p = planet.At(x, z);
                bool polar = p.Landmass > 0 && planet.Landmasses[p.Landmass - 1].Type == LandType.Polar;
                if (p.Shore > radius && p.Mountain < 0.35f && !polar) return (x, z, dirX);
                float score = Math.Min(p.Shore, radius) - 600 * Math.Max(0, p.Mountain - 0.35f) - (polar ? 5000 : 0) - 100 * (float)(widen - 1);
                if (score > bestScore) { bestScore = score; best = (x, z, dirX); }
            }
            Mod.Logger.Notification("No fully dry, level place within reach for the story location {0}; it gets the best there is.", s.Code);
            return best;
        }

        TextCommandResult Story()
        {
            var story = sapi.ModLoader.GetModSystem<GenStoryStructures>();
            var lines = new List<string> { string.Format("Start at {0}, {1}", layout.Record.StartX, layout.Record.StartZ) };
            foreach (var (code, loc) in story.Structures)
            {
                var p = layout.Plan.At(loc.CenterPos.X, loc.CenterPos.Z);
                lines.Add(string.Format("{0}: {1}, {2}, {3:N0} blocks from the start, {4}, mountains {5:0.00}", code, loc.CenterPos.X, loc.CenterPos.Z,
                    Math.Sqrt(Math.Pow(loc.CenterPos.X - (double)layout.Record.StartX, 2) + Math.Pow(loc.CenterPos.Z - (double)layout.Record.StartZ, 2)),
                    p.IsLand ? string.Format("{0:N0} blocks from the coast", p.Shore) : "AT SEA", p.Mountain));
            }
            string text = string.Join("\n", lines);
            Mod.Logger.Notification(text);
            return TextCommandResult.Success(text);
        }

        /// <summary>Makes the land at a new start and sets the start's height to real, dry ground.</summary>
        void CheckSpawnGround()
        {
            if (layout.Record.SpawnChecked) return;
            int x = layout.Record.StartX, z = layout.Record.StartZ;
            sapi.WorldManager.LoadChunkColumnPriority(x / Cs - 1, z / Cs - 1, x / Cs + 1, z / Cs + 1, new ChunkLoadOptions
            {
                KeepLoaded = true,
                OnLoaded = () =>
                {
                    if (layout.Record.StartX != x || layout.Record.StartZ != z) return;   // moved meanwhile
                    var ba = sapi.World.BlockAccessor;
                    var pos = new BlockPos(0);
                    for (int n = 0; n < 200; n++)
                    {
                        double r = 2 * Math.Sqrt(n), a = n * 2.399963;
                        int px = x + (int)(r * Math.Cos(a)), pz = z + (int)(r * Math.Sin(a));
                        pos.Set(px, 0, pz);
                        int y = ba.GetTerrainMapheightAt(pos);
                        if (y <= 0) continue;
                        pos.Set(px, y + 1, pz);
                        if (ba.GetBlock(pos, BlockLayersAccess.Fluid).Id != 0 || ba.GetBlock(pos).SideSolid[BlockFacing.UP.Index]) continue;
                        sapi.WorldManager.SaveGame.DefaultSpawn = new PlayerSpawnPos(px, y + 1, pz);
                        layout.Record.SpawnChecked = true;
                        layout.Store();
                        Mod.Logger.Notification("Start checked: ground at {0}, {1}, {2}.", px, y, pz);
                        return;
                    }
                    Mod.Logger.Warning("No dry ground right at the start {0}, {1}.", x, z);
                }
            });
        }

        // ---------------------------------------------------------------- picking the start

        void SendPlanet(IServerPlayer player)
        {
            if (layout.Seasons.Map != null) channel.SendPacket(new PlanetInfo { Map = layout.Seasons.Map }, player);
        }

        /// <summary>The first player of a new world picks the start.</summary>
        void OfferStart(IServerPlayer player)
        {
            if (layout.Record.StartSettled || chooser != null && sapi.World.PlayerByUid(chooser) is IServerPlayer { ConnectionState: EnumClientState.Playing }) return;
            if (!sapi.Server.IsDedicated || player.HasPrivilege(Privilege.controlserver) || sapi.World.AllOnlinePlayers.Length == 1) Offer(player);
        }

        void Offer(IServerPlayer player)
        {
            chooser = player.PlayerUID;
            var plan = layout.Plan;
            int w = 900, h = Math.Clamp((int)(900L * plan.SizeZ / plan.SizeX), 100, 900);
            var land = PngWriter.Encode(w, h, PlanetRenderer.Draw(plan, w, h, PlanetMapMode.Land));
            var picture = new PlanetPicture { Png = land, SizeX = plan.SizeX, SizeZ = plan.SizeZ, StartX = layout.Record.StartX, StartZ = layout.Record.StartZ };
            picture.Describe(plan);
            channel.SendPacket(picture, player);
        }

        void OnChoice(IServerPlayer player, StartChoice choice)
        {
            if (player.PlayerUID != chooser) return;
            chooser = null;
            if (choice.Keep)
            {
                layout.Record.StartSettled = true;
                layout.Store();
                return;
            }
            var result = Move(choice.X, choice.Z, false);
            if (result.Status == EnumCommandStatus.Success) return;
            player.SendMessage(GlobalConstants.GeneralChatGroup, Lang.GetL(player.LanguageCode, "worldlayout:start-nowhere"), EnumChatType.Notification);
            Offer(player);
        }

        TextCommandResult Move(int x, int z, bool exact)
        {
            var spot = StartFinder.Near(layout.Plan, x, z);
            if (exact && layout.Plan.At(x, z).IsLand) spot = (x, z);
            if (spot == null) return TextCommandResult.Error("There is no land to start on near " + x + ", " + z + ".");
            // The generator reads the story lists on its own thread.
            if (!sapi.Server.PauseThread("chunkdbthread")) return TextCommandResult.Error("The world generator is busy. Try again in a moment.");
            try { SetStart(spot.Value.X, spot.Value.Z); }
            finally { sapi.Server.ResumeThread("chunkdbthread"); }
            layout.Record.StartSettled = true;
            layout.Store();
            CheckSpawnGround();

            var to = sapi.WorldManager.SaveGame.DefaultSpawn;
            foreach (var p in sapi.World.AllOnlinePlayers.OfType<IServerPlayer>())
                if (p.Entity != null) p.Entity.TeleportToDouble(to.x + 0.5, to.y ?? sapi.World.SeaLevel + 10, to.z + 0.5, () => OnGround(p.Entity));
            string text = string.Format("The world now starts at {0}, {1}.", to.x, to.z);
            Mod.Logger.Notification(text);
            return TextCommandResult.Success(text);
        }

        /// <summary>The height was worked out beforehand, so put the player on the ground that was really made.</summary>
        void OnGround(Entity entity)
        {
            var spawn = sapi.WorldManager.SaveGame.DefaultSpawn;
            if (layout.Record.SpawnChecked && spawn.y is int y) { entity.TeleportToDouble(spawn.x + 0.5, y, spawn.z + 0.5); return; }
            int ground = sapi.World.BlockAccessor.GetTerrainMapheightAt(entity.Pos.AsBlockPos);
            if (ground > 0) entity.TeleportToDouble(entity.Pos.X, ground + 1, entity.Pos.Z);
        }
    }
}
