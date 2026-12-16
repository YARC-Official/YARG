using System;
using System.Collections.Generic;
using System.IO;
using YARG.Core.Chart;
using YARG.Core.Engine.Vocals.Engines;
using YARG.Core.Game;
using YARG.Core.Replays;

namespace YARG.Core.Engine.Vocals
{
    public static class VocalEngineFactory
    {
        public static VocalEngineConstruction Create(SongChart chart, YargProfile profile,
            VocalSessionDefinition session, VocalsEngineParameters parameters, VocalEngineConsumer consumer)
        {
            IReadOnlyList<VocalsPart> parts = session.Recording.Scoring switch
            {
                VocalScoringRules.Cooperative => VocalChartSelector.PrepareParts(chart, session.EffectiveSelection, profile),
                VocalScoringRules.Regular => VocalChartSelector.PrepareRecordedParts(chart, session.EffectiveSelection, profile),
                _ => PartyVocalsChartSelection.CreateModifiedParts(chart, session.SourceInstrument, profile),
            };

            return CreateFromParts(chart.SyncTrack, profile, session, parameters, parts, consumer);
        }

        public static VocalEngineConstruction CreateFromParts(SyncTrack sync, YargProfile profile,
            VocalSessionDefinition session, VocalsEngineParameters parameters, IReadOnlyList<VocalsPart> parts,
            VocalEngineConsumer consumer)
        {
            int selectedPart = session.EffectiveSelection.GetHarmonyPartIndex() ?? 0;
            if (selectedPart >= parts.Count)
            {
                throw new InvalidDataException("The selected vocal part is absent from the chart.");
            }

            var preparedParameters = parameters.CloneForEngine();
            var primary = parts[selectedPart].CloneAsInstrumentDifficulty();
            var registrationTrack = primary;
            VocalsEngine engine;
            if (session.Recording.Scoring == VocalScoringRules.Regular)
            {
                // Keep the phrase notes independent, as in the historical regular engine.
                var engineTrack = parts[selectedPart].CloneAsInstrumentDifficulty();
                engine = new YargVocalsEngine(engineTrack, sync, preparedParameters, profile.IsBot);
            }
            else
            {
                var merged = PartyVocalsCoordinatorEngine.BuildMergedTrack(parts, primary);
                engine = new PartyVocalsCoordinatorEngine(merged, parts, sync, preparedParameters, profile.IsBot,
                    session.MicCount, useSharedDirectCredit: session.Recording.Scoring == VocalScoringRules.Cooperative);
                if (session.Recording.Registration == VocalRegistrationTrack.Merged)
                {
                    registrationTrack = merged;
                }
            }

            int registrationIndex = consumer switch
            {
                VocalEngineConsumer.Analyzer => session.Recording.AnalyzerIndex,
                VocalEngineConsumer.Gameplay => session.Recording.PlaybackIndex,
                _ => throw new ArgumentOutOfRangeException(nameof(consumer)),
            };
            return new VocalEngineConstruction(session, parts, engine, primary, registrationTrack,
                selectedPart, registrationIndex);
        }
    }
}