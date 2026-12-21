using System;
using YARG.Core.Chart;
using YARG.Core.Replays;

namespace YARG.Core.Engine.Vocals
{
    /// <summary>
    /// The resolved chart selection and declared microphone roster used to prepare a vocal engine.
    /// Keep the requested selection so song-specific fallback does not update the profile preference.
    /// </summary>
    public sealed class VocalSessionDefinition
    {
        public VocalChartSelection RequestedSelection { get; }
        public VocalChartSelection EffectiveSelection { get; }
        public Instrument SourceInstrument { get; }
        public Instrument ScoreInstrument { get; }
        public int MicCount { get; }
        internal VocalSessionRecordingSettings Recording { get; }

        public VocalSessionDefinition(VocalChartSelection requestedSelection,
            VocalChartSelection effectiveSelection, int micCount)
            : this(requestedSelection, effectiveSelection, micCount, Instrument.PartyVocals, VocalSessionRecordingSettings.ForLive())
        {
        }

        internal VocalSessionDefinition(VocalChartSelection requestedSelection,
            VocalChartSelection effectiveSelection, int micCount, Instrument scoreInstrument,
            VocalSessionRecordingSettings recording)
        {
            requestedSelection.ToSourceInstrument();
            SourceInstrument = effectiveSelection.ToSourceInstrument();
            if (requestedSelection != effectiveSelection &&
                (requestedSelection != VocalChartSelection.Harmonies || effectiveSelection != VocalChartSelection.Solo))
            {
                throw new ArgumentException("The effective chart must match the request or be a Solo fallback.",
                    nameof(effectiveSelection));
            }
            if (micCount < 1 || micCount > VocalsEngineParameters.MAX_PARTY_MIC_COUNT)
            {
                throw new ArgumentOutOfRangeException(nameof(micCount));
            }

            RequestedSelection = requestedSelection;
            EffectiveSelection = effectiveSelection;
            ScoreInstrument = scoreInstrument;
            MicCount = micCount;
            Recording = recording;
        }
    }
}