using System.IO;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace CraftingBench
{
    public class BenchCommands
    {
        readonly ICoreServerAPI sapi;

        public BenchCommands(ICoreServerAPI sapi) => this.sapi = sapi;

        public void Register()
        {
            sapi.ChatCommands.Create("craftingbench")
                .WithDescription("Crafting bench tools for testing and balancing")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("recipes").WithDescription("Write which recipes are made by hand and which at the bench to Logs/craftingbench-recipes.txt").HandleWith(_ => ListRecipes()).EndSubCommand()
                .BeginSubCommand("test").WithDescription("Run the self test. Results are tagged [benchtest] in the server log.").HandleWith(_ => new BenchTest(sapi).Start()).EndSubCommand();
        }

        TextCommandResult ListRecipes()
        {
            var text = new StringBuilder();
            foreach (var side in sapi.World.GridRecipes.GroupBy(BenchRules.NeedsBench).OrderByDescending(group => group.Key))
            {
                text.AppendLine((side.Key ? "== AT THE BENCH: " : "== BY HAND: ") + side.Count());
                foreach (var file in side.GroupBy(recipe => recipe.Name?.ToString()).OrderBy(group => group.Key))
                {
                    var outputs = file.Select(recipe => recipe.Output.ResolvedItemStack?.Collectible.Code.ToShortString()).Distinct().ToList();
                    text.AppendLine($"{file.Key} ({file.Count()}): {string.Join(", ", outputs.Take(6))}{(outputs.Count > 6 ? ", ..." : "")}");
                }
            }
            string path = Path.Combine(GamePaths.Logs, "craftingbench-recipes.txt");
            File.WriteAllText(path, text.ToString());
            return TextCommandResult.Success("Wrote " + path);
        }
    }
}
