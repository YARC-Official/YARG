using System;
using System.IO;
using YARG.Core.Engine.Vocals;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.IO;

namespace YARG.Core.Replays
{
    public static class VocalReplayFrameWriter
    {
        /// <summary>
        /// Captures the current performance while keeping the session's original scoring and registration rules.
        /// For a replay participant, use the recorded profile and its resolved session.
        /// </summary>
        public static ReplayFrame Create(YargProfile profile, VocalsEngineParameters parameters, VocalsStats stats,
            GameInput[] inputs, VocalSessionDefinition session)
        {
            var recordedParameters = parameters.CloneForReplay(session);
            session.Recording.Validate(session.EffectiveSelection, profile, recordedParameters);
            if (profile.CurrentInstrument != session.ScoreInstrument)
            {
                throw new InvalidDataException("The profile instrument does not match the resolved vocal session.");
            }

            var recordedProfile = SnapshotProfile(profile);
            var recordedStats = new VocalsStats(stats) { StarPowerRevives = stats.StarPowerRevives };
            return new ReplayFrame(recordedProfile, recordedParameters, recordedStats, (GameInput[]) inputs.Clone(), session);
        }

        private static YargProfile SnapshotProfile(YargProfile profile)
        {
            // Use the binary snapshot to keep replay layout independent of live JSON migration.
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes);
            profile.Serialize(writer);
            int length = (int) bytes.Length;
            using var buffer = FixedArray<byte>.Alloc(length);
            bytes.GetBuffer().AsSpan(0, length).CopyTo(buffer.Span);
            var stream = buffer.ToValueStream();
            return new YargProfile(ref stream);
        }
    }
}