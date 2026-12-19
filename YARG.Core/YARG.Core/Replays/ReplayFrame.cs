using System;
using System.IO;
using YARG.Core.Engine;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Keys;
using YARG.Core.Engine.Vocals;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.IO;

namespace YARG.Core.Replays
{
    public class ReplayFrame
    {
        private static readonly FourCC FRAME_TAG = new('R', 'P', 'F', 'M');

        public readonly YargProfile          Profile;
        public readonly BaseEngineParameters EngineParameters;
        public readonly BaseStats            Stats;
        public readonly GameInput[]          Inputs;

        internal VocalSessionDefinition? RecordedVocalSession { get; }

        public int InputCount => Inputs.Length;

        public ReplayFrame(YargProfile profile, BaseEngineParameters param, BaseStats stats, GameInput[] inputs)
            : this(profile, param, stats, inputs, null)
        {
        }

        internal ReplayFrame(YargProfile profile, BaseEngineParameters param, BaseStats stats, GameInput[] inputs,
            VocalSessionDefinition? recordedVocalSession)
        {
            Profile = profile;
            Stats = stats;
            EngineParameters = param;
            Inputs = inputs;
            RecordedVocalSession = recordedVocalSession;
            ValidateVocalInputs();
        }

        public ReplayFrame(ref FixedArrayStream stream, int version)
        {
            if (!FRAME_TAG.Matches(ref stream))
            {
                throw new Exception("RPFM tag not found");
            }

            Profile = new YargProfile(ref stream, version);
            switch (Profile.GameMode)
            {
                case GameMode.FiveFretGuitar:
                case GameMode.SixFretGuitar:
                    EngineParameters = new GuitarEngineParameters(ref stream, version);
                    Stats = new GuitarStats(ref stream, version);
                    break;
                case GameMode.FourLaneDrums:
                case GameMode.FiveLaneDrums:
                case GameMode.EliteDrums:
                    EngineParameters = new DrumsEngineParameters(ref stream, version);
                    Stats = new DrumsStats(ref stream, version);
                    break;
                case GameMode.Vocals:
                case GameMode.PartyVocals:
                    var parameters = new VocalsEngineParameters(ref stream, version);
                    EngineParameters = parameters;
                    if (version >= ReplayIO.VOCAL_SESSION_VERSION)
                    {
                        RecordedVocalSession = VocalSessionRecordingSettings.ReadSession(ref stream, Profile, parameters);
                    }
                    Stats = new VocalsStats(ref stream, version);
                    break;
                case GameMode.ProKeys:
                    EngineParameters = new KeysEngineParameters(ref stream, version);
                    Stats = new KeysStats(ref stream, version);
                    break;
                default:
                    throw new InvalidOperationException("Stat creation not implemented.");
            }

            int count = stream.Read<int>(Endianness.Little);
            Inputs = new GameInput[count];
            for (int i = 0; i < count; i++)
            {
                double time = stream.Read<double>(Endianness.Little);
                int action = stream.Read<int>(Endianness.Little);
                int value = stream.Read<int>(Endianness.Little);

                Inputs[i] = new GameInput(time, action, value);
            }
            ValidateVocalInputs();
        }

        private void ValidateVocalInputs()
        {
            int count;
            if (RecordedVocalSession != null)
            {
                if (RecordedVocalSession.Recording.InputValidation == VocalInputValidation.Legacy)
                {
                    return;
                }
                count = RecordedVocalSession.MicCount;
            }
            else if (Profile.GameMode == GameMode.PartyVocals)
            {
                if (Profile.CurrentInstrument != Instrument.PartyVocals || EngineParameters is not VocalsEngineParameters parameters)
                {
                    throw new InvalidDataException("Invalid Party Vocals replay configuration.");
                }
                count = parameters.PartyVocalsMicCount;
            }
            else
            {
                return;
            }

            foreach (var input in Inputs)
            {
                int mic = PartyVocalsInput.UnpackMic(input.Action);
                var action = PartyVocalsInput.UnpackAction(input.Action);
                if (mic < 0 || mic >= count || action > VocalsAction.StarPower)
                {
                    throw new InvalidDataException("Vocal replay input is outside the recorded session.");
                }
            }
        }

        public void Serialize(BinaryWriter writer)
        {
            var session = RecordedVocalSession;
            if (Profile.GameMode is GameMode.Vocals or GameMode.PartyVocals || session != null)
            {
                if (session == null || EngineParameters is not VocalsEngineParameters parameters)
                {
                    throw new InvalidDataException("Use VocalReplayFrameWriter to record a resolved vocal session.");
                }
                session.Recording.Validate(session.EffectiveSelection, Profile, parameters);
                ValidateVocalInputs();
            }

            FRAME_TAG.Serialize(writer);
            Profile.Serialize(writer);
            EngineParameters.Serialize(writer);
            session?.Recording.Serialize(writer, session.EffectiveSelection);
            Stats.Serialize(writer);

            writer.Write(InputCount);
            for (int i = 0; i < InputCount; i++)
            {
                writer.Write(Inputs[i].Time);
                writer.Write(Inputs[i].Action);
                writer.Write(Inputs[i].Integer);
            }
        }
    }
}