using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Research
{
    static class ResearchCommands
    {
        public static void Register(ICoreServerAPI sapi, ResearchSystem system)
        {
            var parsers = sapi.ChatCommands.Parsers;
            sapi.ChatCommands.Create("research")
                .WithDescription("Look at or change what players know")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("count")
                    .WithDescription("How much a player knows")
                    .WithArgs(parsers.OnlinePlayer("player"))
                    .HandleWith(args =>
                    {
                        KnowledgeBook book = system.Server.BookOf(((IPlayer)args[0]).PlayerUID);
                        return TextCommandResult.Success($"{book.Facts.Count} facts, {system.Content.Pages.Count(page => page.IsUnlocked(book))} of {system.Content.Pages.Count} pages, {book.Experiments.Count} experiments");
                    })
                .EndSubCommand()
                .BeginSubCommand("learn")
                    .WithDescription("Teach a player a fact, e.g. /research learn Name shape:knapping:axehead known")
                    .WithArgs(parsers.OnlinePlayer("player"), parsers.Word("subject"), parsers.Word("property"), parsers.OptionalWord("value"))
                    .HandleWith(args =>
                    {
                        system.Server.Learn(((IPlayer)args[0]).PlayerUID, new Fact((string)args[1], (string)args[2], (string)args[3]));
                        return TextCommandResult.Success("Noted.");
                    })
                .EndSubCommand()
                .BeginSubCommand("forget")
                    .WithDescription("Empty a player's journal")
                    .WithArgs(parsers.OnlinePlayer("player"))
                    .HandleWith(args =>
                    {
                        system.Server.Forget(((IPlayer)args[0]).PlayerUID);
                        return TextCommandResult.Success("The journal is empty again.");
                    })
                .EndSubCommand()
                .BeginSubCommand("test")
                    .WithDescription("Run the mod's self test near spawn (test worlds only: it places blocks)")
                    .HandleWith(_ => new ResearchTest(sapi, system).Start())
                .EndSubCommand();
        }
    }
}
