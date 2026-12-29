using System.Linq;
using System.Numerics;
using Magic.Ley;
using Vintagestory.API.Common.Entities;

namespace Magic.Spells
{
    /// <summary>Which effects a player has learned, by studying a refined crystal at a spell table. Kept on the player, never lost.</summary>
    public static class SpellKnowledge
    {
        const string Key = "magicEffects";

        public static bool Knows(Entity player, int effect) => (player.WatchedAttributes.GetInt(Key) & (1 << effect)) != 0;

        public static int Count(Entity player) => BitOperations.PopCount((uint)player.WatchedAttributes.GetInt(Key));

        public static int[] Effects(Entity player) => Enumerable.Range(0, Aspects.Codes.Length).Where(e => Knows(player, e)).ToArray();

        public static bool KnowsForm(Entity player, SpellForm form) => Count(player) >= SpellDesign.EffectsNeeded(form);

        /// <summary>False if they knew it already.</summary>
        public static bool Learn(Entity player, int effect)
        {
            if (Knows(player, effect)) return false;
            player.WatchedAttributes.SetInt(Key, player.WatchedAttributes.GetInt(Key) | (1 << effect));
            return true;
        }
    }
}
