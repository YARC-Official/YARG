using System.Collections.Generic;

namespace YARG.Career
{
    /// <summary>
    /// Picks the song that plays behind the band's home screen: a random one of its starred songs, weighted
    /// by stars.
    /// </summary>
    public static class CareerBandAnthem
    {
        /// <summary>
        /// Weighted pick: <paramref name="roll"/> is from 0 up to (not including) the sum of the weights.
        /// Returns -1 when nothing can be picked.
        /// </summary>
        public static int Pick(IReadOnlyList<int> weights, int roll)
        {
            if (weights is null || roll < 0)
            {
                return -1;
            }

            for (var i = 0; i < weights.Count; i++)
            {
                if (weights[i] <= 0)
                {
                    continue;
                }

                if (roll < weights[i])
                {
                    return i;
                }

                roll -= weights[i];
            }

            return -1;
        }

        public static int Total(IReadOnlyList<int> weights)
        {
            var total = 0;
            for (var i = 0; i < (weights?.Count ?? 0); i++)
            {
                if (weights[i] > 0)
                {
                    total += weights[i];
                }
            }

            return total;
        }
    }
}
