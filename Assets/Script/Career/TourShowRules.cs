using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Game;

namespace YARG.Career
{
    /// <summary>
    /// The rules of a show: modifiers every player gets and the slowest song speed allowed.
    /// </summary>
    public static class TourShowRules
    {
        public static bool HasRules(TourShow show)
        {
            return show is not null && (ForcedModifiers(show) != Modifier.None || show.MinSongSpeed is > 100);
        }

        public static Modifier ForcedModifiers(TourShow show)
        {
            return show?.ForcedModifiers ?? Modifier.None;
        }

        /// <summary>
        /// The chosen speed, or the show's minimum if that is faster. A minimum below 100% is ignored.
        /// </summary>
        public static float SongSpeed(TourShow show, float chosen)
        {
            if (show?.MinSongSpeed is not { } percent || percent < 100)
            {
                return chosen;
            }

            var minimum = Math.Min(percent, 5000) / 100f;
            return chosen < minimum ? minimum : chosen;
        }

        /// <summary>
        /// The player's own modifiers plus each forced one their instrument supports (<paramref
        /// name="possible"/>). A forced modifier replaces the own ones it conflicts with.
        /// </summary>
        public static Modifier PlayerModifiers(Modifier own, Modifier forced, Modifier possible)
        {
            var result = own;
            foreach (var modifier in Flags(forced & possible))
            {
                result &= ~ModifierConflicts.FromSingleModifier(modifier);
                result |= modifier;
            }

            return result;
        }

        /// <summary>The single flags of a modifier set, lowest first.</summary>
        public static IEnumerable<Modifier> Flags(Modifier modifiers)
        {
            return Enum.GetValues(typeof(Modifier)).Cast<Modifier>()
                .Where(modifier => modifier != Modifier.None && (modifiers & modifier) == modifier);
        }
    }
}
