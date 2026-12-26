using System;
using System.Collections.Generic;
using System.Linq;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>A test the bench offers, from assets/*/config/research/tests/. Changing how a test plays mostly means changing this data.</summary>
    public class LabTestDef
    {
        public const string Heat = "heat", Mix = "mix";

        public string Code;
        /// <summary>"heat" (watch a sample melt) or "mix" (find the shares of a two-metal alloy).</summary>
        public string Kind;

        // ---- Heat ----

        /// <summary>Which kinds of smelting count: Smelt, Cook, Bake, Convert, Fire.</summary>
        public string[] SmeltTypes = { "Smelt" };
        /// <summary>Degrees per second for a gentle, steady and fierce fire.</summary>
        public double[] HeatSpeeds = { 20, 60, 160 };
        /// <summary>How long one piece of fuel keeps the fire going.</summary>
        public double FuelSeconds = 45;
        /// <summary>The sample starts to sag this many degrees early, differently each time, so the warning can't be used as a measure.</summary>
        public double SoftenFrom = 40, SoftenTo = 110;
        /// <summary>Width in degrees of the range a perfectly timed call gives. Every degree late adds two.</summary>
        public double Sharpest = 20;

        // ---- Mix ----

        /// <summary>Subject of the alloy. The right shares come from the game's own alloy recipe.</summary>
        public string Alloy;
        /// <summary>Subject of the metal whose share the player chooses.</summary>
        public string Part;
        /// <summary>Subject of the other metal.</summary>
        public string Rest;
        /// <summary>Lang keys.</summary>
        public string PartName, RestName;
        /// <summary>Pieces of each metal used for one bar.</summary>
        public int Cost = 1;
        /// <summary>Highest share in percent that can be tried.</summary>
        public int MaxShare = 40;
        /// <summary>
        /// Where one clue gives way to the next, from least to most of the part. 0 is the lowest right share, 1 the highest.
        /// Striking changes at 0 and bending at 1, so only the two together point at the answer.
        /// </summary>
        public double[] Strike = { -1, 0, 2.5 }, Bend = { -0.5, 1, 2.5 };

        public string Process => "lab-" + Code;
    }

    /// <summary>What the bench answers to the player.</summary>
    [ProtoContract]
    public class LabReply
    {
        /// <summary>Lang key.</summary>
        [ProtoMember(1)] public string Text;
        [ProtoMember(2)] public string[] Args;
        /// <summary>Set when a fire was lit.</summary>
        [ProtoMember(3)] public HeatRun Run;
        /// <summary>The clues of a poured bar, counted from 1; 0 when none was poured.</summary>
        [ProtoMember(4)] public int Strike;
        [ProtoMember(5)] public int Bend;

        public LabReply() { }
        public LabReply(string text, params string[] args)
        {
            Text = "research:lab-" + text;
            Args = args;
        }
    }

    /// <summary>One heat test under way.</summary>
    [ProtoContract]
    public class HeatRun
    {
        public const double RoomTemperature = 20;

        [ProtoMember(1)] public string Sample;
        /// <summary>As hot as the fuel gets.</summary>
        [ProtoMember(2)] public double MaxTemperature;
        [ProtoMember(3)] public double MeltsAt;
        [ProtoMember(4)] public double SoftensAt;
        /// <summary>Server only.</summary>
        public long StartedMs;

        /// <summary>How far the sample has sagged: 0 as it was, up to 0.2 while softening, 1 a puddle.</summary>
        public double Slump(double temperature)
        {
            if (temperature < SoftensAt) return 0;
            if (temperature < MeltsAt) return 0.2 * (temperature - SoftensAt) / Math.Max(1, MeltsAt - SoftensAt);
            return 0.2 + 0.8 * Math.Min(1, (temperature - MeltsAt) / 25);
        }
    }

    /// <summary>The rules of the tests, apart from the block that runs them.</summary>
    public static class LabRules
    {
        const double Step = 5;

        /// <summary>
        /// What a call at this temperature is worth. The range always holds the true point, but not in its middle,
        /// so another try can narrow it further.
        /// </summary>
        public static (double? low, double? high) Judge(LabTestDef test, double calledAt, double meltsAt, double precision, double random)
        {
            if (calledAt < meltsAt)
            {
                double low = Math.Floor(Math.Min(calledAt, meltsAt - 1) / Step) * Step;
                return (low < 50 ? null : low, null);
            }
            double width = (test.Sharpest + 2 * (calledAt - meltsAt)) / Math.Max(1, precision);
            double below = width * (0.2 + 0.6 * random);
            return (Math.Max(0, Math.Floor((meltsAt - below) / Step) * Step), Math.Ceiling((meltsAt + width - below) / Step) * Step);
        }

        public static bool Melts(LabTestDef test, ItemStack stack)
        {
            CombustibleProperties props = stack?.Collectible.CombustibleProps;
            // What needs a crucible turns liquid; the rest only changes, like flint in a fire
            return props?.SmeltedStack != null && props.RequiresContainer && props.MeltingPoint > 0 && test.SmeltTypes.Contains(props.SmeltingType.ToString());
        }

        /// <summary>The metal a piece holds: nuggets and bits count as what they melt into.</summary>
        public static string MetalIn(ItemStack stack) => stack == null ? null : Subjects.Of(stack.Collectible.CombustibleProps?.SmeltedStack?.ResolvedItemstack ?? stack);

        public static AlloyRecipe RecipeOf(ICoreAPI api, LabTestDef test) =>
            api.GetMetalAlloys().FirstOrDefault(recipe => recipe.Enabled && recipe.Ingredients.Length == 2 && recipe.Output.ResolvedItemstack != null && Subjects.Of(recipe.Output.ResolvedItemstack) == test.Alloy);

        /// <summary>The mixing test for these two pieces, if there is one.</summary>
        public static LabTestDef MixFor(ICoreAPI api, IEnumerable<LabTestDef> tests, ItemStack one, ItemStack two)
        {
            string a = MetalIn(one), b = MetalIn(two);
            if (a == null || b == null) return null;
            return tests.FirstOrDefault(test => test.Kind == LabTestDef.Mix && (test.Part == a || test.Part == b) && RecipeOf(api, test) is AlloyRecipe recipe
                && recipe.Ingredients.All(part => Subjects.Of(part.ResolvedItemstack) is string metal && (metal == a || metal == b)) && a != b);
        }

        /// <summary>Right shares in percent of one metal in an alloy.</summary>
        public static (double low, double high) Shares(MetalAlloyIngredient part) => (Math.Round(part.MinRatio * 100, 1), Math.Round(part.MaxRatio * 100, 1));

        public static (double low, double high) Shares(AlloyRecipe recipe, LabTestDef test) => Shares(recipe.Ingredients.First(part => Subjects.Of(part.ResolvedItemstack) == test.Part));

        /// <summary>How a bar with this share takes a hammer blow and a bend, each from 0 to 3.</summary>
        public static (int strike, int bend) Clues(LabTestDef test, double share, (double low, double high) right)
        {
            double at = (share - right.low) / Math.Max(0.1, right.high - right.low);
            // The right range includes both its ends: striking changes on reaching 0, bending on passing 1
            return (test.Strike.Count(limit => at >= limit - 1e-6), test.Bend.Count(limit => at > limit + 1e-6));
        }

        /// <summary>Fills placeholders; arguments that are lang keys themselves are translated.</summary>
        public static string Text(string key, string[] args) =>
            Lang.Get(key, (args ?? Array.Empty<string>()).Select(arg => (object)(arg.Contains(':') && Lang.HasTranslation(arg) ? Lang.Get(arg) : arg)).ToArray());
    }
}
