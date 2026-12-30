using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.CommandAbbr;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace TechWeb
{
    public static class WebCommands
    {
        public static void Register(ICoreServerAPI sapi, TechWebSystem system)
        {
            var parsers = sapi.ChatCommands.Parsers;
            sapi.ChatCommands.Create("techweb")
                .WithDescription("Look at or change a player's tech web")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSub("nodes").WithDesc("List all nodes").HandleWith(_ => TextCommandResult.Success(string.Join("\n", system.Web.Nodes.Values.Select(node => $"{node.Branch} {node.Tier}: {node.Code}")))).EndSub()
                .BeginSub("show").WithDesc("What a player has opened").WithArgs(parsers.OnlinePlayer("player")).HandleWith(args =>
                {
                    Progress progress = system.Server.Of(((IPlayer)args[0]).PlayerUID);
                    return TextCommandResult.Success($"{progress.Open.Count} of {system.Web.Nodes.Count} open: {string.Join(", ", progress.Open)}");
                }).EndSub()
                .BeginSub("open").WithDesc("Open a node, or all of them").WithArgs(parsers.OnlinePlayer("player"), parsers.Word("node")).HandleWith(args =>
                {
                    string uid = ((IPlayer)args[0]).PlayerUID, code = (string)args[1];
                    if (code != "all" && !system.Web.Nodes.ContainsKey(code)) return TextCommandResult.Error("No node called " + code);
                    foreach (string node in code == "all" ? system.Web.Nodes.Keys.ToArray() : new[] { code }) system.Server.ForceOpen(uid, node);
                    return TextCommandResult.Success("Opened");
                }).EndSub()
                .BeginSub("reset").WithDesc("Close a player's whole web").WithArgs(parsers.OnlinePlayer("player")).HandleWith(args =>
                {
                    system.Server.Reset(((IPlayer)args[0]).PlayerUID);
                    return TextCommandResult.Success("Reset");
                }).EndSub()
                .BeginSub("test").WithDesc("Run the self test, with the devices at spawn or that many blocks from it (throwaway worlds only)").WithArgs(parsers.OptionalInt("dx"), parsers.OptionalInt("dz")).HandleWith(args =>
                {
                    BlockPos site = sapi.World.DefaultSpawnPosition.AsBlockPos.Add((int)args[0], 0, (int)args[1]);
                    new TechWebTest(sapi, system, site).Start();
                    return TextCommandResult.Success("Running, see [techwebtest] in server-main.log");
                }).EndSub();
        }
    }
}
