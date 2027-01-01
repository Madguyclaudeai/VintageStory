using Vintagestory.API.Config;

namespace FoodAndCooking
{
    /// <summary>
    /// The game's own guides tell a new player to cook straight on the fire. Changes just those words, in
    /// English, so the rest of each guide stays the game's. A sentence that is not found is left as it is.
    /// </summary>
    public static class GuideTexts
    {
        private const string Spit = "<a href=\"handbook://block-foodandcooking:spit\">roasting spit</a>";

        private const string Stick = "<a href=\"handbook://item-foodandcooking:roastingstick\">roasting stick</a>";

        public static readonly (string Key, string From, string To)[] Changes =
        {
            ("game:craftinginfo-starterguide-text", "You can now use the firepit to cook roots and meat, or light",
                "You can now cook roots and meat on a " + Stick + " held over it, or on a " + Spit + " in it. You can also use the firepit to light"),
            ("game:craftinginfo-mealcooking-text", "require no pot at all, just prepare the item directly over a firepit.",
                "require no pot at all, just hold them over a firepit on a " + Stick + ", or put them on a " + Spit + " or in a frying pan."),
            ("game:tutorial-firststeps-19", "Use a firepit to create torches and to roast meat or cattail roots, or to make meals.",
                "Use a firepit to create torches, to roast meat or cattail roots on a " + Stick + " or " + Spit + ", or to make meals.")
        };

        /// <summary>Returns how many texts say the new thing now.</summary>
        public static int Apply()
        {
            if (!Lang.AvailableLanguages.TryGetValue("en", out var english)) return 0;
            int right = 0;
            foreach ((string key, string from, string to) in Changes)
            {
                bool there = false;
                foreach (TranslationEntriesBucket bucket in english.GetAllBuckets().Values)
                {
                    if (!bucket.entryCache.TryGetValue(key, out string text)) continue;
                    if (text.Contains(from)) bucket.entryCache[key] = text = text.Replace(from, to);
                    there |= text.Contains(to);
                }
                if (there) right++;
            }
            return right;
        }
    }
}
