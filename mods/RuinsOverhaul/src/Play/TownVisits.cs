using System.Collections.Generic;
using System.Linq;
using RuinsOverhaul.Planning;
using RuinsOverhaul.Worldgen;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RuinsOverhaul.Play
{
    /// <summary>Tells players the name of a town the first time they walk into it, and the console commands.</summary>
    public class TownVisits : ModSystem
    {
        const string Seen = "ruinsoverhaul:seen";

        ICoreServerAPI sapi;
        RuinsWorldgen gen;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            gen = api.ModLoader.GetModSystem<RuinsWorldgen>();
            if (api.ModLoader.GetModSystem<RuinsModSystem>().Config.AnnounceTowns) api.Event.RegisterGameTickListener(_ => Look(), 1500);
            var parsers = api.ChatCommands.Parsers;
            api.ChatCommands.Create("ruins").WithDescription("Ruined towns").RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("near").WithDescription("Towns around here, or around the spawn from the console").WithArgs(parsers.OptionalInt("distance", 2000)).HandleWith(Near).EndSubCommand()
                .BeginSubCommand("stats").WithDescription("What world generation did since the server started").HandleWith(_ => TextCommandResult.Success(Stats())).EndSubCommand();
        }

        void Look()
        {
            if (gen.Towns == null) return;
            foreach (var p in sapi.World.AllOnlinePlayers)
            {
                if (!(p is IServerPlayer player) || player.ConnectionState != EnumClientState.Playing || player.Entity == null) continue;
                var town = Inside((int)player.Entity.Pos.X, (int)player.Entity.Pos.Y, (int)player.Entity.Pos.Z);
                if (town == null) continue;
                var seen = player.GetModData(Seen, new List<string>());
                if (seen.Contains(town.Id)) continue;
                seen.Add(town.Id);
                player.SetModData(Seen, seen);
                sapi.SendIngameDiscovery(player, "ruinsoverhaul-town", null, town.Name);
            }
        }

        /// <summary>The town someone is in: inside the walls of one above ground, or in the streets of a buried one.</summary>
        public TownPlan Inside(int x, int y, int z) => gen.Towns.Near(x, z, 200).FirstOrDefault(t =>
            (double)(t.X - x) * (t.X - x) + (double)(t.Z - z) * (t.Z - z) < t.Radius * t.Radius
            && (!t.Buried || y >= t.UnderY - 3 && y <= t.UnderY + 14) && gen.Stands(t));

        TextCommandResult Near(TextCommandCallingArgs args)
        {
            if (gen.Towns == null) return TextCommandResult.Error("This world has no ruined towns.");
            var pos = args.Caller.Entity?.Pos.AsBlockPos ?? sapi.World.DefaultSpawnPosition.AsBlockPos;
            var spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            var lines = gen.Towns.Near(pos.X, pos.Z, (int)args[0]).OrderBy(t => (long)(t.X - pos.X) * (t.X - pos.X) + (long)(t.Z - pos.Z) * (t.Z - pos.Z)).Take(12)
                .Select(t => $"{t.Name}: {t.X - spawn.X}, {t.Z - spawn.Z}{(t.Buried ? $", buried at y={t.UnderY}" : "")} ({t.Style.Code}, {t.Cause}, age {t.Age:0.0}, {t.Lots.Count} buildings, radius {t.Radius}{(t.Mine != null ? ", mine" : "")})").ToList();
            return TextCommandResult.Success(lines.Count == 0 ? "No towns that near." : string.Join("\n", lines));
        }

        public string Stats() => $"{gen.StatChunks} chunk columns, {gen.StatTouched} with ruins, {gen.StatBuildings} buildings, left out for water {gen.StatWet}, for steep ground {gen.StatSteep}, {gen.StatErrors} errors, {gen.MsPerChunk:0.00} ms per column"
            + (gen.LastError == null ? "" : "\nLast error: " + gen.LastError);
    }
}
