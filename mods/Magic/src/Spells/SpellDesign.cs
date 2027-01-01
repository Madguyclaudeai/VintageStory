using System;
using System.Linq;
using Magic.Ley;
using ProtoBuf;
using Vintagestory.API.Datastructures;

namespace Magic.Spells
{
    /// <summary>How a spell leaves the focus. Only ever add at the end: saved spells hold the number.</summary>
    public enum SpellForm { Self, Bolt, Cone, Burst }

    /// <summary>
    /// A spell a player put together: one effect (the aspect it draws on), one form, and how strong, far and long.
    /// Everything a spell can do and what it costs follows from these numbers.
    /// </summary>
    [ProtoContract]
    public class SpellDesign
    {
        public const int MaxLevel = 3, MaxNameLength = 24;
        /// <summary>What a spell costs on a focus of its own crystal, compared to others.</summary>
        internal const double AttunedCost = 0.75;

        internal static readonly double[] effectCost = { 12, 6, 10, 8, 12, 16, 6, 14 };
        static readonly double[] formCost = { 1, 1, 1.6, 2 };

        [ProtoMember(1)] public string Name = "";
        /// <summary>Index into <see cref="Aspects.Codes"/>.</summary>
        [ProtoMember(2)] public int Effect;
        [ProtoMember(3)] public SpellForm Form = SpellForm.Bolt;
        [ProtoMember(4)] public int Power = 1;
        [ProtoMember(5)] public int Reach = 1;
        [ProtoMember(6)] public int Duration = 1;

        /// <summary>How many effects a player must know before they can use a form.</summary>
        public static int EffectsNeeded(SpellForm form) => form == SpellForm.Cone ? 2 : form == SpellForm.Burst ? 4 : 1;

        /// <summary>Strength compared with power 1.</summary>
        public float Strength => 0.25f + 0.75f * Power;

        /// <summary>Blocks: the length of a bolt or cone, or the radius of a burst. On oneself it is the area around the caster that some effects touch.</summary>
        public int Range => Form switch { SpellForm.Bolt => 4 + 8 * Reach, SpellForm.Cone => 3 + 2 * Reach, SpellForm.Burst => 2 + 2 * Reach, _ => 1 + Reach };

        /// <summary>How long a lasting effect holds. Blessings on oneself last much longer than hindrances on others.</summary>
        public int Seconds => (Duration == 1 ? 8 : Duration == 2 ? 16 : 30) * (Form == SpellForm.Self ? 6 : 1);

        /// <summary>How long a light holds, in game hours.</summary>
        public double LightHours => Duration == 1 ? 2 : Duration == 2 ? 8 : 24;

        string Aspect => Aspects.Codes[Effect];

        /// <summary>Not every number matters to every spell. The ones that don't are free.</summary>
        public bool UsesPower => Form != SpellForm.Self || !(Aspect == "fire" || Aspect == "light");
        public bool UsesReach => Form != SpellForm.Self || Aspect == "water";
        public bool UsesDuration => Aspect == "light" || Aspect == "frost" || Aspect == "earth" || Form == SpellForm.Self && (Aspect == "fire" || Aspect == "air" || Aspect == "shadow");

        /// <summary>Charge used by one cast. A focus made with a crystal of the spell's own aspect needs a quarter less.</summary>
        public double Cost(int attuned = -1)
            => Math.Round(effectCost[Effect] * formCost[(int)Form] * (UsesPower ? Strength : 1) * (UsesReach ? 0.7 + 0.3 * Reach : 1) * (UsesDuration ? 0.7 + 0.3 * Duration : 1) * (attuned == Effect ? AttunedCost : 1), 1);

        /// <summary>Whether all parts are within their limits. Designs come from players, so check before using one.</summary>
        public bool Valid => Effect >= 0 && Effect < Aspects.Codes.Length && Enum.IsDefined(Form) && InRange(Power) && InRange(Reach) && InRange(Duration);

        static bool InRange(int level) => level >= 1 && level <= MaxLevel;

        /// <summary>A name without formatting characters, or the fallback if nothing is left.</summary>
        public static string CleanName(string name, string fallback)
        {
            string clean = new string((name ?? "").Where(c => !char.IsControl(c) && c != '<' && c != '>').ToArray()).Trim();
            if (clean.Length > MaxNameLength) clean = clean.Substring(0, MaxNameLength).TrimEnd();
            return clean.Length == 0 ? fallback : clean;
        }

        public ITreeAttribute ToTree()
        {
            var tree = new TreeAttribute();
            tree.SetString("name", Name);
            // The code, not the number: easier to read, and safe if the order ever had to change.
            tree.SetString("effect", Aspects.Codes[Effect]);
            tree.SetInt("form", (int)Form);
            tree.SetInt("power", Power);
            tree.SetInt("reach", Reach);
            tree.SetInt("duration", Duration);
            return tree;
        }

        public static SpellDesign FromTree(ITreeAttribute tree)
        {
            if (tree == null) return null;
            var spell = new SpellDesign
            {
                Name = tree.GetString("name", ""),
                Effect = Aspects.IndexOf(tree.GetString("effect")),
                Form = (SpellForm)tree.GetInt("form"),
                Power = tree.GetInt("power", 1),
                Reach = tree.GetInt("reach", 1),
                Duration = tree.GetInt("duration", 1)
            };
            return spell.Valid ? spell : null;
        }
    }

    /// <summary>Sent when a player uses the spell table: a design to write, or the number of a spell to erase.</summary>
    [ProtoContract]
    public class SpellTablePacket
    {
        [ProtoMember(1)] public SpellDesign Design;
        [ProtoMember(2)] public int Erase = -1;
    }
}
