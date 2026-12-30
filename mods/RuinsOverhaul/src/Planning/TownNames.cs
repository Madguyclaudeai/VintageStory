namespace RuinsOverhaul.Planning
{
    public static class TownNames
    {
        static readonly string[] First = { "Ald", "Bram", "Carn", "Dun", "Esk", "Fen", "Gar", "Harrow", "Isk", "Kel", "Lorn", "Mor", "Nar", "Oster", "Pell", "Rav", "Sel", "Thorn", "Ulver", "Wex", "Yar", "Brack", "Cald", "Stan" };
        static readonly string[] Last = { "mere", "wick", "holm", "ford", "stead", "gate", "moor", "barrow", "dale", "worth", "bridge", "fell", "march", "combe", "haven", "stow", "ley", "burgh" };

        public static string Make(ref Hash rand) => rand.Pick(First) + rand.Pick(Last);
    }
}
