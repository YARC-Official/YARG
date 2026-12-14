using System;
using UnityEngine;

namespace YARG.Gameplay.Visuals
{
    public static class HighwayOverlap
    {
        public const int MAX_SEPARATION_PASSES = 6;

        private const float MIN_SEPARATION_FACTOR = 0.5f;
        private const float SEPARATION_TOLERANCE_PX = 0.5f;

        public static bool TryGetShrinkFactors(Extent?[] extents, float[] factors)
        {
            Array.Fill(factors, 1f);

            bool overlapping = false;
            for (int i = 0; i + 1 < extents.Length; i++)
            {
                if (!extents[i].HasValue || !extents[i + 1].HasValue)
                {
                    continue;
                }

                var left = extents[i].Value;
                var right = extents[i + 1].Value;

                float overlap = left.Right - right.Left;
                if (overlap <= SEPARATION_TOLERANCE_PX)
                {
                    continue;
                }

                overlapping = true;

                float factor = 1f - 2f * overlap / (left.Width + right.Width);
                factors[i] = Mathf.Min(factors[i], factor);
                factors[i + 1] = Mathf.Min(factors[i + 1], factor);
            }

            for (int i = 0; i < factors.Length; i++)
            {
                factors[i] = Mathf.Max(factors[i], MIN_SEPARATION_FACTOR);
            }

            return overlapping;
        }

        public readonly struct Extent
        {
            public readonly float Left;
            public readonly float Right;

            public float Width => Right - Left;

            public Extent(float left, float right)
            {
                Left = left;
                Right = right;
            }
        }
    }
}
