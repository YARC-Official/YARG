using System;
using System.Collections.Generic;
using System.Linq;
using CharacterType = YARG.Venue.Characters.VenueCharacter.CharacterType;

namespace YARG.Venue.VenueCamera
{
    public enum VenueScreenShotReason
    {
        NobodyIsPlaying,
        OnlyMemberPlaying,
        Solo,
        RandomMemberPlaying
    }

    public readonly struct VenueScreenShot
    {
        public readonly double                Time;
        public readonly VenueScreenShotReason Reason;
        public readonly CharacterType         Subject;

        public VenueScreenShot(double time, VenueScreenShotReason reason, CharacterType subject)
        {
            Time = time;
            Reason = reason;
            Subject = subject;
        }
    }

    /// <summary>
    /// Decides from the chart which band member a venue's screen camera shows at each moment of the song.
    /// </summary>
    public static class VenueScreenShotList
    {
        // A member still has a part while resting for up to this many measures
        private const int MEASURES_OF_REST_WITHIN_A_PART = 2;
        private const int MEASURES_PER_RANDOM_SHOT = 4;
        private const double SHORTEST_SHOT_SECONDS = 2.0;

        private static readonly CharacterType[] _soloPriority =
        {
            CharacterType.Guitar, CharacterType.Bass, CharacterType.Drums, CharacterType.Keys, CharacterType.Vocals
        };

        public static List<(double Start, double End)> FindParts(IEnumerable<(double Start, double End)> notes,
            IReadOnlyList<double> measureTimes)
        {
            var parts = new List<(double Start, double End)>();
            foreach (var note in notes.OrderBy(note => note.Start))
            {
                if (parts.Count > 0 && CountMeasureLinesBetween(measureTimes, parts[^1].End, note.Start) <=
                    MEASURES_OF_REST_WITHIN_A_PART)
                {
                    parts[^1] = (parts[^1].Start, Math.Max(parts[^1].End, note.End));
                }
                else
                {
                    parts.Add(note);
                }
            }

            return parts;
        }

        public static List<VenueScreenShot> Build(
            IReadOnlyDictionary<CharacterType, List<(double Start, double End)>> partsByMember,
            IReadOnlyDictionary<CharacterType, List<(double Start, double End)>> solosByMember,
            IReadOnlyList<double> measureTimes, Random random)
        {
            var shots = new List<VenueScreenShot>();
            var changeTimes = partsByMember.Values.Concat(solosByMember.Values)
                .SelectMany(spans => spans.SelectMany(span => new[] { span.Start, span.End }))
                .Distinct().OrderBy(time => time).ToArray();

            for (int i = 0; i < changeTimes.Length; i++)
            {
                double start = changeTimes[i];
                double end = i + 1 < changeTimes.Length ? changeTimes[i + 1] : double.MaxValue;
                if (end - start < SHORTEST_SHOT_SECONDS)
                {
                    continue;
                }

                var membersPlaying = partsByMember.Where(parts => IsWithinAny(parts.Value, start))
                    .Select(parts => parts.Key).OrderBy(member => member).ToArray();
                var soloists = _soloPriority.Where(member => partsByMember.ContainsKey(member) &&
                    solosByMember.TryGetValue(member, out var solos) && IsWithinAny(solos, start)).ToArray();

                if (soloists.Length > 0)
                {
                    AddShotUnlessSameAsLast(shots, start, VenueScreenShotReason.Solo, soloists[0]);
                }
                else if (membersPlaying.Length == 0)
                {
                    AddShotUnlessSameAsLast(shots, start, VenueScreenShotReason.NobodyIsPlaying, default);
                }
                else if (membersPlaying.Length == 1)
                {
                    AddShotUnlessSameAsLast(shots, start, VenueScreenShotReason.OnlyMemberPlaying, membersPlaying[0]);
                }
                else
                {
                    AddRandomShots(shots, membersPlaying, start, end, measureTimes, random);
                }
            }

            return shots;
        }

        private static void AddRandomShots(List<VenueScreenShot> shots, CharacterType[] membersPlaying, double start,
            double end, IReadOnlyList<double> measureTimes, Random random)
        {
            double shotTime = start;
            int measuresSinceShot = 0;
            int measureIndex = CountMeasureLinesBetween(measureTimes, double.MinValue, start);
            while (true)
            {
                bool hasLastSubject = shots.Count > 0 && shots[^1].Reason != VenueScreenShotReason.NobodyIsPlaying;
                var otherMembers = membersPlaying.Where(member => !hasLastSubject || member != shots[^1].Subject)
                    .ToArray();
                shots.Add(new VenueScreenShot(shotTime, VenueScreenShotReason.RandomMemberPlaying,
                    otherMembers[random.Next(otherMembers.Length)]));

                do
                {
                    if (measureIndex >= measureTimes.Count || end - measureTimes[measureIndex] < SHORTEST_SHOT_SECONDS)
                    {
                        return;
                    }

                    measuresSinceShot++;
                    measureIndex++;
                } while (measuresSinceShot < MEASURES_PER_RANDOM_SHOT ||
                    measureTimes[measureIndex - 1] - shotTime < SHORTEST_SHOT_SECONDS);

                shotTime = measureTimes[measureIndex - 1];
                measuresSinceShot = 0;
            }
        }

        private static void AddShotUnlessSameAsLast(List<VenueScreenShot> shots, double time,
            VenueScreenShotReason reason, CharacterType subject)
        {
            if (shots.Count == 0 || shots[^1].Reason != reason || shots[^1].Subject != subject)
            {
                shots.Add(new VenueScreenShot(time, reason, subject));
            }
        }

        private static bool IsWithinAny(List<(double Start, double End)> spans, double time)
        {
            return spans.Any(span => span.Start <= time && time < span.End);
        }

        private static int CountMeasureLinesBetween(IReadOnlyList<double> measureTimes, double start, double end)
        {
            return measureTimes.Count(time => time > start && time <= end);
        }
    }
}
