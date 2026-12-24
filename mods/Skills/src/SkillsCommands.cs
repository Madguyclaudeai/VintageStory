using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Skills
{
    static class SkillsCommands
    {
        public static void Register(ICoreServerAPI sapi, SkillsSystem system)
        {
            var parsers = sapi.ChatCommands.Parsers;
            sapi.ChatCommands.Create("skills")
                .WithDescription("Look at or change players' skills")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("show")
                    .WithDescription("A player's unspent experience and perks")
                    .WithArgs(parsers.OnlinePlayer("player"))
                    .HandleWith(args =>
                    {
                        SkillBook book = system.Server.BookOf(((IPlayer)args[0]).PlayerUID);
                        string xp = string.Join(", ", book.Xp.Select(entry => entry.Key + " " + SkillsDialog.Number(entry.Value)).Append("general " + SkillsDialog.Number(book.General)));
                        return TextCommandResult.Success(xp + "\n" + string.Join(", ", book.Perks.Select(perk => perk.Key + " " + perk.Value.Rank)));
                    })
                .EndSubCommand()
                .BeginSubCommand("give")
                    .WithDescription("Give experience in a skill, or in 'general'")
                    .WithArgs(parsers.OnlinePlayer("player"), parsers.Word("skill"), parsers.Double("amount"))
                    .HandleWith(args =>
                    {
                        string skill = (string)args[1];
                        double amount = (double)args[2];
                        if (skill != "general" && system.Content.Category(skill) == null) return TextCommandResult.Error("Skills: general, " + string.Join(", ", system.Content.Categories.Select(category => category.Code)));
                        system.Server.Give(((IPlayer)args[0]).PlayerUID, skill == "general" ? null : skill, amount);
                        return TextCommandResult.Success("Done.");
                    })
                .EndSubCommand()
                .BeginSubCommand("reset")
                    .WithDescription("Remove all of a player's experience and perks")
                    .WithArgs(parsers.OnlinePlayer("player"))
                    .HandleWith(args =>
                    {
                        system.Server.Reset(((IPlayer)args[0]).PlayerUID);
                        return TextCommandResult.Success("Done.");
                    })
                .EndSubCommand()
                .BeginSubCommand("test")
                    .WithDescription("Run the mod's self test near spawn (test worlds only: it places blocks)")
                    .HandleWith(_ => new SkillsTest(sapi, system).Start())
                .EndSubCommand();
        }
    }
}
