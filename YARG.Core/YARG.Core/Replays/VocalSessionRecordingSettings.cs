using System.IO;
using YARG.Core.Chart;
using YARG.Core.Engine.Vocals;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Core.IO;

namespace YARG.Core.Replays
{
    internal enum VocalScoringRules : byte
    {
        Regular = 0,
        FreeHarmony = 1,
        Cooperative20 = 2,
        Cooperative = 3,
    }

    internal enum VocalRegistrationTrack : byte
    {
        Primary = 0,
        Merged = 1,
    }

    internal enum VocalInputValidation : byte
    {
        Legacy = 0,
        Packed = 1,
    }

    internal sealed class VocalSessionRecordingSettings
    {
        internal VocalScoringRules Scoring { get; }
        internal VocalRegistrationTrack Registration { get; }
        internal VocalInputValidation InputValidation { get; }
        internal int OriginReplayVersion { get; }
        internal int OriginEngineVersion { get; }
        internal int OriginProfileVersion { get; }
        internal int AnalyzerIndex { get; }
        internal int PlaybackIndex { get; }

        internal VocalSessionRecordingSettings(VocalScoringRules scoring, VocalRegistrationTrack registration,
            VocalInputValidation inputValidation, int originReplayVersion, int originEngineVersion,
            int originProfileVersion, int analyzerIndex, int playbackIndex)
        {
            Scoring = scoring;
            Registration = registration;
            InputValidation = inputValidation;
            OriginReplayVersion = originReplayVersion;
            OriginEngineVersion = originEngineVersion;
            OriginProfileVersion = originProfileVersion;
            AnalyzerIndex = analyzerIndex;
            PlaybackIndex = playbackIndex;
        }

        internal static VocalSessionRecordingSettings ForLive() =>
            new(VocalScoringRules.Cooperative, VocalRegistrationTrack.Merged, VocalInputValidation.Packed,
                ReplayIO.REPLAY_VERSIONS.CURRENT, ReplayIO.ENGINE_VERSION, YargProfile.PROFILE_VERSION, 0, 0);

        internal static VocalSessionDefinition ReadSession(ref FixedArrayStream stream, YargProfile profile,
            VocalsEngineParameters parameters)
        {
            var selection = (VocalChartSelection) stream.ReadByte();
            var recording = new VocalSessionRecordingSettings((VocalScoringRules) stream.ReadByte(),
                (VocalRegistrationTrack) stream.ReadByte(), (VocalInputValidation) stream.ReadByte(),
                stream.Read<int>(Endianness.Little), stream.Read<int>(Endianness.Little),
                stream.Read<int>(Endianness.Little), stream.Read<int>(Endianness.Little),
                stream.Read<int>(Endianness.Little));
            recording.Validate(selection, profile, parameters);
            return new VocalSessionDefinition(selection, selection, parameters.PartyVocalsMicCount,
                profile.CurrentInstrument, recording);
        }

        internal void Serialize(BinaryWriter writer, VocalChartSelection selection)
        {
            writer.Write((byte) selection);
            writer.Write((byte) Scoring);
            writer.Write((byte) Registration);
            writer.Write((byte) InputValidation);
            writer.Write(OriginReplayVersion);
            writer.Write(OriginEngineVersion);
            writer.Write(OriginProfileVersion);
            writer.Write(AnalyzerIndex);
            writer.Write(PlaybackIndex);
        }

        internal void Validate(VocalChartSelection selection, YargProfile profile, VocalsEngineParameters parameters)
        {
            if (selection > VocalChartSelection.Harm3 || selection.ToSourceInstrument() != parameters.PartyVocalsChartSource)
            {
                throw new InvalidDataException("The recorded vocal selection and source are inconsistent.");
            }

            if (OriginReplayVersion < ReplayIO.REPLAY_VERSIONS.DATA_MIN ||
                OriginReplayVersion > ReplayIO.REPLAY_VERSIONS.CURRENT || OriginEngineVersion < 0 ||
                OriginProfileVersion < 0 || OriginProfileVersion > YargProfile.PROFILE_VERSION)
            {
                throw new InvalidDataException("The vocal recording origin is invalid.");
            }

            bool oneMic = parameters.PartyVocalsMicCount == 1;
            bool isFamily = selection is VocalChartSelection.Solo or VocalChartSelection.Harmonies;
            bool legacy = OriginReplayVersion < ReplayIO.VOCAL_SESSION_VERSION && oneMic &&
                Registration == VocalRegistrationTrack.Primary && InputValidation == VocalInputValidation.Legacy;
            bool packed = Registration == VocalRegistrationTrack.Merged && InputValidation == VocalInputValidation.Packed;
            bool cooperativeIdentity = profile.CurrentInstrument == Instrument.PartyVocals;
            bool valid = Scoring switch
            {
                VocalScoringRules.Regular => legacy && profile.GameMode == GameMode.Vocals &&
                    (profile.CurrentInstrument == Instrument.Vocals && selection == VocalChartSelection.Solo ||
                    profile.CurrentInstrument == Instrument.Harmony && selection.GetHarmonyPartIndex() == profile.HarmonyIndex),
                VocalScoringRules.FreeHarmony => legacy && isFamily && cooperativeIdentity && profile.GameMode == GameMode.Vocals,
                VocalScoringRules.Cooperative20 => packed && isFamily && cooperativeIdentity &&
                    profile.GameMode == GameMode.PartyVocals && OriginReplayVersion == 20,
                VocalScoringRules.Cooperative => packed && cooperativeIdentity && profile.GameMode == GameMode.Vocals &&
                    OriginReplayVersion >= ReplayIO.VOCAL_SESSION_VERSION,
                _ => false,
            };

            int expectedPlaybackIndex = Scoring == VocalScoringRules.Cooperative ? 0 : profile.HarmonyIndex;
            if (!valid || AnalyzerIndex != 0 || PlaybackIndex != expectedPlaybackIndex)
            {
                throw new InvalidDataException("The vocal recording settings are inconsistent with its identity.");
            }
        }
    }
}