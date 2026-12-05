using System.Collections.Generic;
using UnityEngine;
using YARG.Core.Audio;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Decides whether two metered channels of one device are the same mic (a mono capsule copied to both channels,
    /// or a capsule array like a webcam's) or separate inputs (an interface with a mic on each input). It learns from
    /// the moments either channel is loud: the same mic is loud on both channels at nearly the same level, while
    /// separate inputs are loud on one and much quieter on the other. Until one kind of moment clearly outweighs the
    /// other, the channels' recent peaks decide, and a channel with no signal yet counts as the same mic.
    /// </summary>
    internal sealed class MicChannelTwins
    {
        private const float SAME_MIC_DB = 6f;
        private const float SEPARATE_INPUTS_DB = 20f;
        private const float SECONDS_TO_DECIDE = 0.15f;
        private const float WINNING_RATIO = 3f;

        private readonly struct ChannelPair
        {
            public readonly string Device;
            public readonly int LowChannel;
            public readonly int HighChannel;

            public ChannelPair(MicId a, MicId b)
            {
                Device = DeviceKey(a);
                LowChannel = Mathf.Min(a.Channel, b.Channel);
                HighChannel = Mathf.Max(a.Channel, b.Channel);
            }
        }

        private sealed class Evidence
        {
            public float SameSeconds;
            public float SeparateSeconds;
        }

        private readonly Dictionary<ChannelPair, Evidence> _evidence = new();

        public static bool IsSameDevice(MicId a, MicId b) => DeviceKey(a) == DeviceKey(b);

        public void Observe(MicLevel a, MicLevel b, float deltaTime)
        {
            var idA = a.Device.Id;
            var idB = b.Device.Id;
            bool isChannelPair = idA.Channel != idB.Channel && IsSameDevice(idA, idB);
            bool bothHeard = a.RecentPeak > MicLevel.SILENT_DB && b.RecentPeak > MicLevel.SILENT_DB;
            if (!isChannelPair || !bothHeard || (!a.IsLoud && !b.IsLoud))
            {
                return;
            }

            var pair = new ChannelPair(idA, idB);
            if (!_evidence.TryGetValue(pair, out var evidence))
            {
                evidence = new Evidence();
                _evidence[pair] = evidence;
            }

            float difference = Mathf.Abs(a.RecentPeak - b.RecentPeak);
            if (difference <= SAME_MIC_DB)
            {
                evidence.SameSeconds += deltaTime;
            }
            else if (difference >= SEPARATE_INPUTS_DB)
            {
                evidence.SeparateSeconds += deltaTime;
            }
        }

        public bool AreSameMic(MicLevel a, MicLevel b)
        {
            if (!IsSameDevice(a.Device.Id, b.Device.Id))
            {
                return false;
            }

            bool? learned = LearnedVerdict(new ChannelPair(a.Device.Id, b.Device.Id));
            if (learned.HasValue)
            {
                return learned.Value;
            }

            bool eitherSilent = a.Decibels <= MicLevel.SILENT_DB || b.Decibels <= MicLevel.SILENT_DB;
            return eitherSilent || Mathf.Abs(a.RecentPeak - b.RecentPeak) <= SAME_MIC_DB;
        }

        private bool? LearnedVerdict(ChannelPair pair)
        {
            if (!_evidence.TryGetValue(pair, out var evidence))
            {
                return null;
            }

            if (Outweighs(evidence.SameSeconds, evidence.SeparateSeconds))
            {
                return true;
            }

            return Outweighs(evidence.SeparateSeconds, evidence.SameSeconds) ? false : null;
        }

        private static bool Outweighs(float seconds, float otherSeconds)
        {
            return seconds >= SECONDS_TO_DECIDE && seconds >= otherSeconds * WINNING_RATIO;
        }

        private static string DeviceKey(MicId id) => id.EndpointId ?? id.BaseName;
    }
}
