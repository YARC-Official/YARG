using UnityEngine;

namespace YARG.Gameplay.Visuals
{
    public readonly struct HighwayLaneLayout
    {
        public const int MIN_ADJUSTED_HIGHWAYS = 3;

        private static readonly Keyframe[] Keyframes =
        {
            new(3, new HighwayLaneLayout(0.95f, 0.60f, 6f, 0.02f, 0.72f)),
            new(4, new HighwayLaneLayout(1.00f, 0.75f, 11f, 0.02f, 0.72f)),
            new(5, new HighwayLaneLayout(1.00f, 0.80f, 14.5f, 0.035f, 0.75f)),
            new(8, new HighwayLaneLayout(1.04f, 0.80f, 36f, 0.043f, 0.85f)),
            new(10, new HighwayLaneLayout(1.04f, 0.80f, 45f, 0.043f, 0.85f)),
        };

        public readonly float ScaleFactor;
        public readonly float HeightPercent;
        public readonly float PitchDegrees;
        public readonly float TaperReduction;
        public readonly float BottomDistance;

        public HighwayLaneLayout(float scaleFactor, float heightPercent, float pitchDegrees, float taperReduction,
            float bottomDistance)
        {
            ScaleFactor = scaleFactor;
            HeightPercent = heightPercent;
            PitchDegrees = pitchDegrees;
            TaperReduction = taperReduction;
            BottomDistance = bottomDistance;
        }

        public static HighwayLaneLayout GetAdjusted(int highwayCount)
        {
            for (int i = 1; i < Keyframes.Length; i++)
            {
                var next = Keyframes[i];
                if (highwayCount > next.HighwayCount)
                {
                    continue;
                }

                var previous = Keyframes[i - 1];
                float t = (float) (highwayCount - previous.HighwayCount) / (next.HighwayCount - previous.HighwayCount);
                return Lerp(previous.Layout, next.Layout, t);
            }

            return Keyframes[^1].Layout;
        }

        public HighwayLaneLayout WithScaleFactor(float scaleFactor)
        {
            return new HighwayLaneLayout(scaleFactor, HeightPercent, PitchDegrees, TaperReduction, BottomDistance);
        }

        public Matrix4x4 GetPitchMatrix(Vector3 pivot)
        {
            if (Mathf.Approximately(PitchDegrees, 0f))
            {
                return Matrix4x4.identity;
            }

            return Matrix4x4.Translate(pivot) * Matrix4x4.Rotate(Quaternion.Euler(-PitchDegrees, 0f, 0f)) *
                Matrix4x4.Translate(-pivot);
        }

        private static HighwayLaneLayout Lerp(HighwayLaneLayout a, HighwayLaneLayout b, float t)
        {
            return new HighwayLaneLayout(
                Mathf.Lerp(a.ScaleFactor, b.ScaleFactor, t),
                Mathf.Lerp(a.HeightPercent, b.HeightPercent, t),
                Mathf.Lerp(a.PitchDegrees, b.PitchDegrees, t),
                Mathf.Lerp(a.TaperReduction, b.TaperReduction, t),
                Mathf.Lerp(a.BottomDistance, b.BottomDistance, t));
        }

        private readonly struct Keyframe
        {
            public readonly int HighwayCount;
            public readonly HighwayLaneLayout Layout;

            public Keyframe(int highwayCount, HighwayLaneLayout layout)
            {
                HighwayCount = highwayCount;
                Layout = layout;
            }
        }
    }
}
