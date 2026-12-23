using Magic.Ley;
using Vintagestory.API.Config;

namespace Magic.Spells
{
    /// <summary>Spells in words, in the reader's language.</summary>
    public static class SpellText
    {
        static string Code(SpellForm form) => form.ToString().ToLowerInvariant();

        public static string Effect(int effect) => Lang.Get("magic:effect-" + Aspects.Codes[effect]);
        public static string Form(SpellForm form) => Lang.Get("magic:form-" + Code(form));

        /// <summary>Short: "Fire bolt, power 2, 20 blocks".</summary>
        public static string Describe(SpellDesign s) => Lang.Get(s.Form == SpellForm.Self ? "magic:spell-short-self" : "magic:spell-short", Effect(s.Effect), Form(s.Form), s.Power, s.Range);

        /// <summary>What it does, in a sentence.</summary>
        public static string Explain(SpellDesign s)
        {
            bool self = s.Form == SpellForm.Self;
            string text = Lang.Get("magic:does-" + Aspects.Codes[s.Effect] + (self ? "-self" : ""));
            string reach = Lang.Get("magic:reach-" + Code(s.Form), s.Range);
            string time = Aspects.Codes[s.Effect] switch
            {
                "light" => Lang.Get("magic:lasts-hours", s.LightHours),
                "earth" when !self => Lang.Get("magic:lasts-seconds", s.Seconds / 2),
                "frost" => Lang.Get("magic:lasts-seconds", s.Seconds),
                "earth" or "air" or "fire" or "shadow" when self => Lang.Get("magic:lasts-seconds", s.Seconds),
                _ => ""
            };
            return (text + " " + reach + " " + time).Trim();
        }
    }
}
