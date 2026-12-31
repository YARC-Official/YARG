using System.Collections.Generic;
using UnityEngine;
using YARG.Audio.BASS;
using YARG.Core.Audio;
using YARG.Settings;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// What a microphone heard this frame: no loud tap, a single loud tap, or a loud tap soon after the previous one.
    /// </summary>
    internal enum MicTap
    {
        None,
        Tap,
        DoubleTap,
    }

    /// <summary>
    /// One microphone input being metered: either a free input opened just for metering, or a mic a player holds.
    /// Tracks its smoothed level, whether it is currently loud, and whether it was just tapped once or twice in a row.
    /// Each update drains queued tap frames before reading the new peak, so a tap is judged against the level it
    /// arrived with.
    /// </summary>
    internal sealed class MicLevel
    {
        public const float SILENT_DB = -160f;
        private const float METER_RANGE_DB = 40f;
        private const float METER_FALL_PER_SECOND = 1.5f;
        private const float LOUD_ABOVE_NOISE_DB = 15f;
        private const float NOISE_FLOOR_RISE_PER_SECOND = 3f;
        private const float RECENT_PEAK_FALL_PER_SECOND = 60f;
        private const float DOUBLE_TAP_MIN_SECONDS = 0.1f;
        private const float DOUBLE_TAP_MAX_SECONDS = 1f;

        private float? _noiseFloor;
        private double _lastLoudTapTime = double.NegativeInfinity;

        private readonly struct MicSource
        {
            public readonly InputDeviceInfo? FreeInput;
            public readonly BassMicDevice Device;

            public MicSource(InputDeviceInfo? freeInput, BassMicDevice device)
            {
                FreeInput = freeInput;
                Device = device;
            }
        }

        private MicSource _source;

        public InputDeviceInfo? FreeInput => _source.FreeInput;
        public BassMicDevice Device => _source.Device;
        public float Level { get; private set; }
        public float Decibels { get; private set; } = float.NegativeInfinity;
        public float RecentPeak { get; private set; } = float.NegativeInfinity;
        public float SensitivityDb { get; set; }
        public MicTap LastTap { get; private set; }
        public float? PendingTapAge { get; private set; }

        public bool IsFree => FreeInput.HasValue;

        public bool IsLoud =>
            Decibels > SILENT_DB &&
            Decibels >= SensitivityDb &&
            DecibelsAboveNoise >= LOUD_ABOVE_NOISE_DB;

        public float DecibelsAboveNoise => _noiseFloor.HasValue ? Decibels - _noiseFloor.Value : 0f;

        public MicLevel(InputDeviceInfo? freeInput, BassMicDevice device)
        {
            _source = new MicSource(freeInput, device);
        }

        public void HandTo(BassMicDevice heldDevice)
        {
            _source = new MicSource(null, heldDevice);
            ClearPendingTap();
        }

        public void StartPendingTap() => PendingTapAge = 0f;

        public void ClearPendingTap() => PendingTapAge = null;

        public void Update(float deltaTime, bool trackTaps)
        {
            var loudTapTimes = DrainTapTimes();
            Decibels = Device.TakePeakDecibels();
            RecentPeak = Mathf.Max(Decibels, RecentPeak - RECENT_PEAK_FALL_PER_SECOND * deltaTime);
            UpdateLevel(deltaTime);
            UpdateTaps(loudTapTimes, trackTaps);
            PendingTapAge += deltaTime;
        }

        private void UpdateLevel(float deltaTime)
        {
            if (Decibels <= SILENT_DB)
            {
                Level = Mathf.Max(0f, Level - METER_FALL_PER_SECOND * deltaTime);
                return;
            }

            float aboveNoise = Decibels - TrackNoiseFloor(Decibels, deltaTime);
            float target = Mathf.Clamp01(aboveNoise / METER_RANGE_DB);
            Level = Mathf.Max(target, Level - METER_FALL_PER_SECOND * deltaTime);
        }

        private void UpdateTaps(List<double> loudTapTimes, bool trackTaps)
        {
            bool heardLoudTap = loudTapTimes != null && trackTaps && IsLoud;
            if (!heardLoudTap)
            {
                LastTap = MicTap.None;
                return;
            }

            bool tappedTwiceInThisBatch = false;
            for (int tapIndex = 1; tapIndex < loudTapTimes.Count; tapIndex++)
            {
                double secondsBetweenTaps = loudTapTimes[tapIndex] - loudTapTimes[tapIndex - 1];
                if (IsInDoubleTapWindow(secondsBetweenTaps))
                {
                    tappedTwiceInThisBatch = true;
                }
            }

            double lastTapTime = loudTapTimes[loudTapTimes.Count - 1];
            double secondsSincePreviousTap = lastTapTime - _lastLoudTapTime;
            bool followsPreviousTapInWindow = IsInDoubleTapWindow(secondsSincePreviousTap);
            bool isDoubleTap = tappedTwiceInThisBatch || followsPreviousTapInWindow;
            LastTap = isDoubleTap ? MicTap.DoubleTap : MicTap.Tap;
            _lastLoudTapTime = lastTapTime;
        }

        private static bool IsInDoubleTapWindow(double secondsBetweenTaps) =>
            secondsBetweenTaps >= DOUBLE_TAP_MIN_SECONDS &&
            secondsBetweenTaps <= DOUBLE_TAP_MAX_SECONDS;

        private List<double> DrainTapTimes()
        {
            List<double> loudTapTimes = null;
            while (Device.DequeueOutputFrame(out var frame))
            {
                if (!frame.IsHit)
                {
                    continue;
                }

                loudTapTimes ??= new List<double>();
                loudTapTimes.Add(frame.Time);
            }

            return loudTapTimes;
        }

        private float TrackNoiseFloor(float decibels, float deltaTime)
        {
            float floor = _noiseFloor.HasValue
                ? Mathf.Min(decibels, _noiseFloor.Value + NOISE_FLOOR_RISE_PER_SECOND * deltaTime)
                : decibels;
            _noiseFloor = floor;
            return floor;
        }
    }
}
