using System.IO;
using YARG.Core.Chart;
using YARG.Core.Engine.Vocals;

namespace YARG.Core.Replays
{
    public static class VocalReplaySessionResolver
    {
        public static VocalSessionDefinition Resolve(SongChart chart, ReplayInfo info, ReplayFrame frame)
        {
            if (frame.EngineParameters is not VocalsEngineParameters parameters)
            {
                throw new InvalidDataException("Expected vocal engine parameters.");
            }

            if (info.ReplayVersion >= ReplayIO.VOCAL_SESSION_VERSION)
            {
                return frame.RecordedVocalSession ?? throw new InvalidDataException("The vocal recording settings are missing.");
            }

            var profile = frame.Profile;
            var registration = VocalRegistrationTrack.Primary;
            var inputValidation = VocalInputValidation.Legacy;
            int micCount = 1;
            VocalChartSelection selection;
            VocalScoringRules scoring;

            switch (profile.GameMode, profile.CurrentInstrument)
            {
                case (GameMode.Vocals, Instrument.Vocals):
                    selection = VocalChartSelection.Solo;
                    scoring = VocalScoringRules.Regular;
                    break;
                case (GameMode.Vocals, Instrument.Harmony):
                    selection = profile.HarmonyIndex switch
                    {
                        0 => VocalChartSelection.Harm1,
                        1 => VocalChartSelection.Harm2,
                        2 => VocalChartSelection.Harm3,
                        _ => throw new InvalidDataException("The recorded harmony part is invalid."),
                    };
                    scoring = VocalScoringRules.Regular;
                    break;
                case (GameMode.Vocals, Instrument.PartyVocals):
                    // The older Free Harmony fallback tested HARM1 rather than all loaded parts.
                    selection = ToFamilySelection(chart.GetVocalsTrack(Instrument.PartyVocals).Instrument);
                    scoring = VocalScoringRules.FreeHarmony;
                    break;
                case (GameMode.PartyVocals, Instrument.PartyVocals) when info.ReplayVersion == 20:
                    selection = ToFamilySelection(parameters.PartyVocalsChartSource);
                    micCount = parameters.PartyVocalsMicCount;
                    scoring = VocalScoringRules.Cooperative20;
                    registration = VocalRegistrationTrack.Merged;
                    inputValidation = VocalInputValidation.Packed;
                    break;
                default:
                    throw new InvalidDataException("The recorded vocal mode and instrument are inconsistent.");
            }

            var recording = new VocalSessionRecordingSettings(scoring, registration, inputValidation,
                info.ReplayVersion, info.EngineVersion, profile.Version, 0, profile.HarmonyIndex);
            return new VocalSessionDefinition(selection, selection, micCount, profile.CurrentInstrument, recording);
        }

        private static VocalChartSelection ToFamilySelection(Instrument source) => source switch
        {
            Instrument.Vocals => VocalChartSelection.Solo,
            Instrument.Harmony => VocalChartSelection.Harmonies,
            _ => throw new InvalidDataException("The recorded vocal source is invalid."),
        };
    }
}