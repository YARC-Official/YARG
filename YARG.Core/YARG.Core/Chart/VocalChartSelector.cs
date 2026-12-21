using System;
using System.Collections.Generic;
using YARG.Core.Game;
using YARG.Core.Song;

namespace YARG.Core.Chart
{
    public static class VocalChartSelector
    {
        public static VocalChartSelection ForPreference(PartyVocalsChartPreference preference) =>
            preference == PartyVocalsChartPreference.Solo ? VocalChartSelection.Solo : VocalChartSelection.Harmonies;

        public static bool TryResolve(SongChart chart, VocalChartSelection requested, out VocalChartSelection effective)
        {
            return Resolve(requested, HasContent(chart, requested),
                requested == VocalChartSelection.Harmonies && HasContent(chart, VocalChartSelection.Solo), out effective);
        }

        public static bool TryResolve(SongEntry song, VocalChartSelection requested, out VocalChartSelection effective)
        {
            var source = requested.ToSourceInstrument();
            bool available = requested.GetHarmonyPartIndex() is int index ? song[source][index] : song.HasInstrument(source);
            return Resolve(requested, available,
                requested == VocalChartSelection.Harmonies && song.HasInstrument(Instrument.Vocals), out effective);
        }

        private static bool Resolve(VocalChartSelection requested, bool available, bool soloAvailable,
            out VocalChartSelection effective)
        {
            if (available)
            {
                effective = requested;
                return true;
            }

            if (requested == VocalChartSelection.Harmonies && soloAvailable)
            {
                effective = VocalChartSelection.Solo;
                return true;
            }

            effective = default;
            return false;
        }

        /// <summary>
        /// Clones the resolved chart for a single engine. The original harmony indices remain stable.
        /// </summary>
        public static List<VocalsPart> PrepareParts(SongChart chart, VocalChartSelection selection, YargProfile profile)
        {
            if (!HasContent(chart, selection))
            {
                throw new InvalidOperationException($"The {selection} vocal chart is unavailable.");
            }

            return PrepareRecordedParts(chart, selection, profile);
        }

        // A historical fixed part can legitimately contain no singing on this chart.
        internal static List<VocalsPart> PrepareRecordedParts(SongChart chart, VocalChartSelection selection,
            YargProfile profile)
        {
            var sourceParts = chart.GetVocalsTrack(selection.ToSourceInstrument()).Parts;
            var fixedPart = selection.GetHarmonyPartIndex();
            if (sourceParts.Count == 0 || fixedPart >= sourceParts.Count)
            {
                throw new InvalidOperationException($"The {selection} vocal chart has no recorded part.");
            }

            int slotCount = fixedPart.HasValue ? Math.Max(3, sourceParts.Count) : sourceParts.Count;
            var prepared = new List<VocalsPart>(slotCount);
            for (int index = 0; index < slotCount; index++)
            {
                if (fixedPart.HasValue && index != fixedPart.Value)
                {
                    prepared.Add(new VocalsPart(true, new(), new(), new(), new(), new()));
                    continue;
                }

                var clone = sourceParts[index].Clone();
                if (selection == VocalChartSelection.Harm2)
                {
                    // This derived list contains lyrics from both HARM2 and HARM3.
                    clone.MergedStaticLyricPhrases.Clear();
                }
                profile.ApplyVocalModifiers(clone);
                prepared.Add(clone);
            }
            return prepared;
        }

        private static bool HasContent(SongChart chart, VocalChartSelection selection)
        {
            var track = chart.GetVocalsTrack(selection.ToSourceInstrument());
            var fixedPart = selection.GetHarmonyPartIndex();
            if (fixedPart is int index)
            {
                return index < track.Parts.Count && PartyVocalsChartSelection.HasContent(track.Parts[index]);
            }
            return PartyVocalsChartSelection.HasContent(track);
        }
    }
}