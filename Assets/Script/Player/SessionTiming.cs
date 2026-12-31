using System;
using System.Collections.Generic;
using UnityEngine;

namespace YARG.Player
{
    // Keep hits by profile ID across songs, using the current calibration for each read or write.
    internal sealed class SessionTiming
    {
        private static readonly Dictionary<Guid, SessionTiming> ByProfile = new();

        private readonly List<double> _offsets = new();
        private double _sum;

        public IReadOnlyList<double> RawOffsets => _offsets;
        public int Count => _offsets.Count;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void StartSession() => ByProfile.Clear();

        public static SessionTiming For(Guid profileId)
        {
            if (!ByProfile.TryGetValue(profileId, out var timing))
            {
                timing = new SessionTiming();
                ByProfile.Add(profileId, timing);
            }

            return timing;
        }

        public double GetAverageOffset(double calibration) =>
            Count == 0 ? 0 : _sum / Count - calibration;

        public void Record(IReadOnlyList<double> samples, int firstNewSample, double calibration)
        {
            for (int i = firstNewSample; i < samples.Count; i++)
            {
                // Undo the calibration already applied to the input time.
                double rawOffset = samples[i] + calibration;
                _offsets.Add(rawOffset);
                _sum += rawOffset;
            }
        }

        public void Reset()
        {
            _offsets.Clear();
            _sum = 0;
        }
    }
}
