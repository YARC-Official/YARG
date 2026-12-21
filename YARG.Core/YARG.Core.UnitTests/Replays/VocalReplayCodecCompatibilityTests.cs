using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using NUnit.Framework;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Vocals;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.IO;
using YARG.Core.Replays;
using YARG.Core.Replays.Analyzer;
using YARG.Core.Song;
using YARG.Core.UnitTests.Song;

namespace YARG.Core.UnitTests.Replays;

public class VocalReplayCodecCompatibilityTests
{
    [Test]
    public void CurrentWriterRequiresVocalRecordingSettings()
    {
        var (result, _, original) = ReplayIO.TryDeserialize(FixturePath("v9-solo.replay"), default);
        Assert.That(result, Is.EqualTo(ReplayReadResult.Valid));
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        Assert.Throws<InvalidDataException>(() => original.Frames[0].Serialize(writer));
    }

    [TestCase(VocalChartSelection.Harmonies, 1)]
    [TestCase(VocalChartSelection.Solo, 1)]
    [TestCase(VocalChartSelection.Harm1, 5)]
    [TestCase(VocalChartSelection.Harm2, 5)]
    [TestCase(VocalChartSelection.Harm3, 7)]
    public void Format21RoundTripsAllSelectionsAndDeclaredSlots(VocalChartSelection selection, int count)
    {
        var initial = CreateLiveFrame(selection, count);
        initial.Profile.VenueCharacter = "singer";
        initial.Profile.VenueInstrument = "microphone";
        initial.Profile.CanControlMenus = false;
        initial.Profile.PartyVocalsChartPreference = PartyVocalsChartPreference.Solo;
        var restored = ReadCurrentFrame(WriteFrame(initial));
        var session = VocalReplaySessionResolver.Resolve(new SongChart(480), CurrentInfo(), restored);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(restored.Profile.VenueCharacter, Is.EqualTo("singer"));
            Assert.That(restored.Profile.VenueInstrument, Is.EqualTo("microphone"));
            Assert.That(restored.Profile.CanControlMenus, Is.False);
            Assert.That(restored.Profile.PartyVocalsChartPreference, Is.EqualTo(PartyVocalsChartPreference.Solo));
            Assert.That(restored.Profile.GameMode, Is.EqualTo(GameMode.Vocals));
            Assert.That(restored.Profile.CurrentInstrument, Is.EqualTo(Instrument.PartyVocals));
            Assert.That(session.EffectiveSelection, Is.EqualTo(selection));
            Assert.That(session.SourceInstrument, Is.EqualTo(selection.ToSourceInstrument()));
            Assert.That(session.MicCount, Is.EqualTo(count));
            Assert.That(session.Recording.Scoring, Is.EqualTo(VocalScoringRules.Cooperative));
            Assert.That(session.Recording.OriginReplayVersion, Is.EqualTo(21));
            Assert.That(session.Recording.OriginEngineVersion, Is.EqualTo(ReplayIO.ENGINE_VERSION));
            Assert.That(session.Recording.OriginProfileVersion, Is.EqualTo(YargProfile.PROFILE_VERSION));
            Assert.That(InputBits(restored), Is.EqualTo(InputBits(initial)));
        }
    }

    [TestCase(-2, 0)] // count
    [TestCase(-2, 8)]
    [TestCase(-1, (int) Instrument.Vocals)] // inconsistent with Harm2
    [TestCase(0, 255)] // selection
    [TestCase(1, 255)] // scoring revision
    [TestCase(1, 1)] // legacy scoring with incompatible mode, count and track
    [TestCase(2, 255)] // registration policy
    [TestCase(2, 0)] // known but incompatible registration policy
    [TestCase(3, 255)] // input validation policy
    [TestCase(3, 0)] // known but incompatible input policy
    [TestCase(4, 20)] // impossible origin for the current scoring rules
    [TestCase(8, -1)] // origin engine
    [TestCase(12, -1)] // origin profile
    [TestCase(16, 2)] // analyzer registration index
    [TestCase(20, 1)] // gameplay registration index
    public void Format21RejectsCorruptedVocalSettings(int offset, int value)
    {
        var frame = CreateLiveFrame(VocalChartSelection.Harm2, 5);
        byte[] bytes = WriteFrame(frame);
        int position = ExtensionOffset(frame) + offset;
        if (offset < 4)
            bytes[position] = (byte) value;
        else
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(position), value);
        if (offset == -2)
            Assert.Throws<ArgumentOutOfRangeException>(() => ReadCurrentFrame(bytes));
        else
            Assert.Throws<InvalidDataException>(() => ReadCurrentFrame(bytes));
    }

    [Test]
    public void Format21RejectsATruncatedVocalSettingsEnvelope()
    {
        var frame = CreateLiveFrame(VocalChartSelection.Harm2, 5);
        byte[] bytes = WriteFrame(frame);
        Assert.Throws<InvalidOperationException>(() => ReadCurrentFrame(bytes[..(ExtensionOffset(frame) + 23)]));
    }

    [Test]
    public void UnknownFutureReplayVersionIsRejected()
    {
        byte[] bytes = File.ReadAllBytes(FixturePath("v20-identities.replay"));
        const int magicSize = 8;
        int lengthOffset = magicSize + HashWrapper.HASH_SIZE_IN_BYTES;
        int headerLength = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(lengthOffset));
        var header = bytes.AsSpan(lengthOffset + sizeof(int), headerLength);
        BinaryPrimitives.WriteInt32LittleEndian(header, ReplayIO.REPLAY_VERSIONS.CURRENT + 1);
        HashWrapper.Hash(header).HashBytes.CopyTo(bytes.AsSpan(magicSize));
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, bytes);
            Assert.That(ReplayIO.TryDeserialize(path, default).Result, Is.EqualTo(ReplayReadResult.InvalidVersion));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [TestCase(-1, 0)]
    [TestCase(5, 0)]
    [TestCase(0, 255)]
    public void Format21RejectsInvalidPackedInputWhenReadingAndWriting(int mic, int action)
    {
        var frame = CreateLiveFrame(VocalChartSelection.Harm2, 5);
        int invalidAction = PartyVocalsInput.Pack(mic, (VocalsAction) action);
        byte[] bytes = WriteFrame(frame);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(bytes.Length - 8), invalidAction);
        Assert.Throws<InvalidDataException>(() => ReadCurrentFrame(bytes));

        frame.Inputs[0] = new GameInput(0.125, invalidAction, 60f);
        Assert.Throws<InvalidDataException>(() => WriteFrame(frame));
    }

    [Test]
    public void EmbeddedLegacyFrameKeepsPermissiveActionPolicyAndNewSnapshot()
    {
        var (result, info, data) = ReplayIO.TryDeserialize(FixturePath("v19-free.replay"), default);
        Assert.That(result, Is.EqualTo(ReplayReadResult.Valid));
        var original = data.Frames[0];
        var session = VocalReplaySessionResolver.Resolve(MakeChart(), info, original);
        var parameters = (VocalsEngineParameters) original.EngineParameters;
        var stats = new VocalsStats { CommittedScore = 42, StarPowerRevives = 2 };
        var inputs = new[] { new GameInput(0.25, 255, unchecked((int) 0x80000000)) };
        var outgoing = VocalReplayFrameWriter.Create(original.Profile, parameters, stats, inputs, session);
        stats.CommittedScore = 0;
        stats.StarPowerRevives = 0;
        inputs[0] = default;
        parameters.SongSpeed = 3;

        var restored = ReadCurrentFrame(WriteFrame(outgoing));
        Assert.That(InputBits(restored), Is.EqualTo(new[] { (0.25, 255, int.MinValue) }));
        Assert.That(restored.Stats.CommittedScore, Is.EqualTo(42));
        Assert.That(restored.Stats.StarPowerRevives, Is.EqualTo(2));
        Assert.That(restored.EngineParameters.SongSpeed, Is.EqualTo(0.875));
        Assert.That(outgoing.Profile, Is.Not.SameAs(original.Profile));
        Assert.That(restored.Profile.Version, Is.EqualTo(YargProfile.PROFILE_VERSION));
        Assert.That(restored.RecordedVocalSession!.Recording.OriginProfileVersion, Is.EqualTo(9));
    }

    [Test]
    public void MixedReplayRetainsFirstOriginAndScoringAcrossTwoSaves()
    {
        var chart = MakeChart();
        var live = CreateLiveFrame(VocalChartSelection.Harmonies, 1);
        var sources = new List<(ReplayInfo Info, ReplayFrame Frame)> { (CurrentInfo(), live) };
        string[] oldFiles = ["v19-free.replay", "v9-solo.replay", "v12-harm2.replay", "v20-identities.replay"];
        foreach (string name in oldFiles)
        {
            var (result, info, data) = ReplayIO.TryDeserialize(FixturePath(name), default);
            Assert.That(result, Is.EqualTo(ReplayReadResult.Valid));
            sources.AddRange(data.Frames.Select(frame => (info, frame)));
        }

        var sessions = sources.Select(entry => VocalReplaySessionResolver.Resolve(chart, entry.Info, entry.Frame)).ToArray();
        var initial = MakeData(sources.Select((entry, index) => VocalReplayFrameWriter.Create(entry.Frame.Profile,
            (VocalsEngineParameters) entry.Frame.EngineParameters, (VocalsStats) entry.Frame.Stats,
            entry.Frame.Inputs, sessions[index])).ToArray());
        var reference = ReplayAnalyzer.AnalyzeReplay(chart, CurrentInfo(), initial, UpdateTimes());
        var song = new TestSongEntry();
        song.SetMetadata(name: "Vocal session");
        string temp = Path.Combine(Path.GetTempPath(), $"yarg-replay-{Guid.NewGuid():N}");
        try
        {
            var previous = initial;
            for (int pass = 0; pass < 2; pass++)
            {
                var data = MakeData(previous.Frames.Select((frame, index) => VocalReplayFrameWriter.Create(frame.Profile,
                    (VocalsEngineParameters) frame.EngineParameters, (VocalsStats) reference[index].ResultStats,
                    frame.Inputs, sessions[index])).ToArray());
                var metadata = data.Frames.Select((frame, index) =>
                    frame.Stats.ConstructReplayStats(frame.Profile.Name, isReplayPlayer: pass > 0 || index > 0)).ToArray();
                string folder = Path.Combine(temp, pass.ToString());
                Directory.CreateDirectory(folder);
                var (success, saved) = ReplayIO.TrySerialize(folder, song, 1, 2, 0, StarAmount.None, [], false, metadata, data);
                Assert.That(success, Is.True);
                var (readResult, info, restored) = ReplayIO.TryDeserialize(saved.FilePath, default);
                Assert.That(readResult, Is.EqualTo(ReplayReadResult.Valid));
                Assert.That(info.ReplayVersion, Is.EqualTo(21));
                Assert.That(info.EngineVersion, Is.EqualTo(ReplayIO.ENGINE_VERSION));
                var analyzed = ReplayAnalyzer.AnalyzeReplay(chart, info, restored, UpdateTimes());
                var manager = new EngineManager();

                for (int slot = 0; slot < restored.PlayerCount; slot++)
                {
                    var frame = restored.Frames[slot];
                    var source = sources[slot].Frame;
                    var resolved = VocalReplaySessionResolver.Resolve(chart, info, frame);
                    var parameters = (VocalsEngineParameters) frame.EngineParameters;
                    var playback = VocalEngineFactory.Create(chart, frame.Profile, resolved, parameters, VocalEngineConsumer.Gameplay);
                    var registered = manager.Register(playback.Engine, playback.RegistrationTrack,
                        playback.RegistrationIndex, chart, RockMeterPreset.Normal);

                    Assert.That(DescribeSession(resolved), Is.EqualTo(DescribeSession(sessions[slot])));
                    Assert.That(registered.EngineId, Is.EqualTo(slot));
                    Assert.That(registered.HarmonyIndex, Is.EqualTo(sessions[slot].Recording.PlaybackIndex));
                    Assert.That(frame.Profile.GameMode, Is.EqualTo(source.Profile.GameMode));
                    Assert.That(frame.Profile.CurrentInstrument, Is.EqualTo(source.Profile.CurrentInstrument));
                    Assert.That(frame.Profile.Version, Is.EqualTo(YargProfile.PROFILE_VERSION));
                    Assert.That(parameters.PartyVocalsChartSource, Is.EqualTo(resolved.SourceInstrument));
                    Assert.That(InputBits(frame), Is.EqualTo(InputBits(source)));
                    Assert.That(info.Stats[slot].IsReplayPlayer, Is.EqualTo(pass > 0 || slot > 0));
                    Assert.That(frame.Stats.CommittedScore, Is.EqualTo(reference[slot].ResultStats.CommittedScore));
                    Assert.That(JsonElement.DeepEquals(
                        VocalGoldenTestSupport.StatsSnapshot((VocalsStats) analyzed[slot].ResultStats),
                        VocalGoldenTestSupport.StatsSnapshot((VocalsStats) reference[slot].ResultStats)), Is.True,
                        $"Analysis changed for saved pass {pass}, slot {slot}.");
                }

                Assert.That(restored.Frames[0].RecordedVocalSession!.Recording.Scoring, Is.EqualTo(VocalScoringRules.Cooperative));
                Assert.That(restored.Frames[1].RecordedVocalSession!.Recording.Scoring, Is.EqualTo(VocalScoringRules.FreeHarmony));
                Assert.That(restored.Frames[1].Stats.CommittedScore, Is.Not.EqualTo(sources[1].Frame.Stats.CommittedScore));
                sessions = restored.Frames.Select(frame => VocalReplaySessionResolver.Resolve(chart, info, frame)).ToArray();
                previous = restored;
            }

            Assert.That(sources.Skip(1).Select(entry => entry.Frame.Stats.CommittedScore), Is.All.EqualTo(375));
            Assert.That(sources[2].Frame.Profile.Version, Is.EqualTo(6));
            Assert.That(((VocalsEngineParameters) sources[2].Frame.EngineParameters).PartyVocalsChartSource, Is.EqualTo(Instrument.Harmony));
            foreach (string name in oldFiles)
                AssertFixtureHash(name);
        }
        finally
        {
            if (Directory.Exists(temp))
                Directory.Delete(temp, recursive: true);
        }
    }

    private static (VocalChartSelection, int, VocalScoringRules, VocalRegistrationTrack, VocalInputValidation, int, int, int, int, int)
        DescribeSession(VocalSessionDefinition session) => (session.EffectiveSelection, session.MicCount, session.Recording.Scoring,
            session.Recording.Registration, session.Recording.InputValidation, session.Recording.OriginReplayVersion,
            session.Recording.OriginEngineVersion, session.Recording.OriginProfileVersion,
            session.Recording.AnalyzerIndex, session.Recording.PlaybackIndex);

    private static ReplayFrame CreateLiveFrame(VocalChartSelection selection, int count)
    {
        var profile = new YargProfile { GameMode = GameMode.Vocals, CurrentInstrument = Instrument.PartyVocals };
        var session = new VocalSessionDefinition(selection, selection, count);
        var parameters = new VocalsEngineParameters(new HitWindowSettings(0.1, 0.1, 1, false, 0, 1, 1, 0, 0), 4,
            [0.25f, 0.5f, 1, 2, 3, 4], [0.5f, 1, 2, 3, 4, 5], 1.5f, 0.5f, 0.75, 60, true, 1000) { SongSpeed = 1 };
        return VocalReplayFrameWriter.Create(profile, parameters, new VocalsStats(),
            [new GameInput(0.125, PartyVocalsInput.Pack(0, VocalsAction.Pitch), 60f)], session);
    }

    private static SongChart MakeChart()
    {
        var chart = new SongChart(480);
        chart.SyncTrack.Tempos.Add(new TempoChange(120, 0, 0));
        chart.SyncTrack.TimeSignatures.Add(new TimeSignatureChange(4, 4, 0, 0, 0, 0, 0, 0));
        chart.Vocals.Parts.Add(MakePart(false, 0));
        for (int i = 0; i < 3; i++)
            chart.Harmony.Parts.Add(MakePart(true, i));
        return chart;

        static VocalsPart MakePart(bool harmony, int part)
        {
            var phrase = new VocalNote(NoteFlags.None, false, 0, 1, 0, 960);
            phrase.AddChildNote(new VocalNote(60 + part, part, VocalNoteType.Lyric, 0, 0.5, 0, 480));
            return new VocalsPart(harmony, new() { new VocalsPhrase(0, 1, 0, 960, phrase, new()) }, new(), new(), new(), new());
        }
    }

    private static byte[] WriteFrame(ReplayFrame frame)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        frame.Serialize(writer);
        return bytes.ToArray();
    }

    private static int ExtensionOffset(ReplayFrame frame)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        frame.Profile.Serialize(writer);
        frame.EngineParameters.Serialize(writer);
        return 4 + (int) bytes.Length;
    }

    private static ReplayFrame ReadCurrentFrame(byte[] bytes)
    {
        using var buffer = FixedArray<byte>.Alloc(bytes.Length);
        bytes.AsSpan().CopyTo(buffer.Span);
        var stream = buffer.ToValueStream();
        var frame = new ReplayFrame(ref stream, ReplayIO.REPLAY_VERSIONS.CURRENT);
        Assert.That(stream.Position, Is.EqualTo(bytes.Length));
        return frame;
    }

    private static ReplayInfo CurrentInfo() => new("", "", ReplayIO.REPLAY_VERSIONS.CURRENT, ReplayIO.ENGINE_VERSION,
        default, "", "", "", default, default, 1, 2, 0, StarAmount.None, [], false, []);

    private static ReplayData MakeData(ReplayFrame[] frames) => new(new(), new(), new(), true, frames, []);

    private static (double Time, int Action, int Integer)[] InputBits(ReplayFrame frame) =>
        frame.Inputs.Select(input => (input.Time, input.Action, input.Integer)).ToArray();

    private static double[] UpdateTimes() => Enumerable.Range(-64, 193).Select(tick => tick / 64d).ToArray();

    [TestCase("v9-solo.replay", 9, 4, 6, Instrument.Vocals, 0)]
    [TestCase("v10-solo.replay", 10, 4, 6, Instrument.Vocals, 0)]
    [TestCase("v12-harm2.replay", 12, 4, 7, Instrument.Harmony, 1)]
    [TestCase("v13-solo.replay", 13, 4, 7, Instrument.Vocals, 0)]
    [TestCase("v15-solo.replay", 15, 5, 8, Instrument.Vocals, 0)]
    [TestCase("v16-solo.replay", 16, 5, 8, Instrument.Vocals, 0)]
    [TestCase("v17-solo.replay", 17, 5, 9, Instrument.Vocals, 0)]
    [TestCase("v18-solo.replay", 18, 5, 9, Instrument.Vocals, 0)]
    [TestCase("v19-free.replay", 19, 6, 9, Instrument.PartyVocals, 0)]
    public void ReadsHistoricalReplay(string name, int version, int engine, int profileVersion,
        Instrument instrument, int part)
    {
        string path = FixturePath(name);
        var (result, info, data) = ReplayIO.TryDeserialize(path, new ReplayReadOptions { KeepFrameTimes = true });
        Assert.That(result, Is.EqualTo(ReplayReadResult.Valid));
        Assert.That(data.PlayerCount, Is.EqualTo(1));
        var frame = data.Frames[0];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(info.ReplayVersion, Is.EqualTo(version));
            Assert.That(info.EngineVersion, Is.EqualTo(engine));
            Assert.That(info.Stats[0].Score, Is.EqualTo(375));
            Assert.That(info.Stats[0].IsReplayPlayer, Is.False);
            Assert.That(info.Pauses, Has.Length.EqualTo(version >= 11 ? 1 : 0));
            Assert.That(info.CensorshipEnabled, Is.EqualTo(version >= 18));
            Assert.That(data.NoFail, Is.EqualTo(version >= 17));
            Assert.That(data.GetRockMeterPreset(frame.Profile.RockMeterPreset)?.Name,
                Is.EqualTo(version >= 17 ? RockMeterPreset.Normal.Name : null));
            Assert.That(data.FrameTimes, Is.EqualTo(new[] { 0.0625, 0.125, 0.25 }));
            AssertFrame(frame, version, profileVersion, GameMode.Vocals, instrument, part, 1, Instrument.Harmony, 0);
        }
        AssertFixtureHash(name);
    }

    [Test]
    public void Format20PreservesAllRawVocalIdentitiesAndSilentSlots()
    {
        const string NAME = "v20-identities.replay";
        var (result, info, data) = ReplayIO.TryDeserialize(FixturePath(NAME), default);
        Assert.That(result, Is.EqualTo(ReplayReadResult.Valid));
        Assert.That(info.ReplayVersion, Is.EqualTo(20));
        Assert.That(info.EngineVersion, Is.EqualTo(7));
        Assert.That(data.Frames, Has.Length.EqualTo(6));
        Assert.That(info.Stats.Select(stat => stat.IsReplayPlayer), Is.EqualTo(new[] { false, true, false, true, false, true }));

        using (Assert.EnterMultipleScope())
        {
            AssertFrame(data.Frames[0], 20, 10, GameMode.Vocals, Instrument.Vocals, 0, 1, Instrument.Harmony, 0);
            AssertFrame(data.Frames[1], 20, 10, GameMode.Vocals, Instrument.Harmony, 2, 1, Instrument.Harmony, 0);
            AssertFrame(data.Frames[2], 20, 10, GameMode.Vocals, Instrument.PartyVocals, 0, 1, Instrument.Harmony, 0);
            AssertFrame(data.Frames[3], 20, 10, GameMode.PartyVocals, Instrument.PartyVocals, 0, 1, Instrument.Vocals, 0);
            AssertFrame(data.Frames[4], 20, 10, GameMode.PartyVocals, Instrument.PartyVocals, 0, 3, Instrument.Harmony, 2);
            AssertFrame(data.Frames[5], 20, 10, GameMode.PartyVocals, Instrument.PartyVocals, 0, 7, Instrument.Harmony, 2);
        }
        AssertFixtureHash(NAME);
    }

    [TestCase("v5-metadata.replay", 5)]
    [TestCase("v8-metadata.replay", 8)]
    public void LegacyHeadersRemainMetadataOnly(string name, int version)
    {
        var (result, info, data) = ReplayIO.TryDeserialize(FixturePath(name), default);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Is.EqualTo(ReplayReadResult.MetadataOnly));
            Assert.That(info.ReplayVersion, Is.EqualTo(version));
            Assert.That(info.SongName, Is.EqualTo("Fixture Song"));
            Assert.That(data, Is.Null);
        }
        AssertFixtureHash(name);
    }

    [Test]
    public void ProfileBeforeExplicitModeRetainsRecordedInstrumentAndPart()
    {
        const string NAME = "profile-v5-harm3.bin";
        byte[] bytes = File.ReadAllBytes(FixturePath(NAME));
        using var buffer = FixedArray<byte>.Alloc(bytes.Length);
        bytes.AsSpan().CopyTo(buffer.Span);
        var stream = buffer.ToValueStream();
        var profile = new YargProfile(ref stream);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(profile.Version, Is.EqualTo(5));
            Assert.That(profile.GameMode, Is.EqualTo(GameMode.Vocals));
            Assert.That(profile.CurrentInstrument, Is.EqualTo(Instrument.Harmony));
            Assert.That(profile.HarmonyIndex, Is.EqualTo(2));
            Assert.That(stream.Position, Is.EqualTo(bytes.Length));
        }
        AssertFixtureHash(NAME);
    }

    [TestCase("profile-v10-venue.bin", 19, 10, true)]
    [TestCase("profile-v11-menu.bin", 19, 11, false)]
    [TestCase("profile-v10-vocals.bin", 20, 10, true)]
    [TestCase("profile-v10-vocals.bin", 21, 10, true)]
    public void ReplayVersionSelectsTheOriginalProfileLayout(string fixture, int replayVersion,
        int profileVersion, bool canControlMenus)
    {
        var bytes = File.ReadAllBytes(FixturePath(fixture));
        using var buffer = FixedArray<byte>.Alloc(bytes.Length);
        bytes.AsSpan().CopyTo(buffer.Span);
        var stream = buffer.ToValueStream();
        var profile = new YargProfile(ref stream, replayVersion);
        Assert.That(stream.Position, Is.EqualTo(bytes.Length));
        Assert.That(profile.Version, Is.EqualTo(profileVersion));
        Assert.That(profile.CanControlMenus, Is.EqualTo(canControlMenus));
        if (replayVersion == 19)
        {
            Assert.That(profile.VenueCharacter, Is.EqualTo("venue-character"));
            Assert.That(profile.VenueInstrument, Is.EqualTo("venue-instrument"));
        }
        else
        {
            Assert.That(profile.PartyVocalsChartPreference, Is.EqualTo(PartyVocalsChartPreference.Solo));
        }
        AssertFixtureHash(fixture);
    }

    internal static string FixturePath(string name) =>
        Path.Combine(TestContext.CurrentContext.TestDirectory, "Replays", "Fixtures", "Vocals", name);

    private static void AssertFrame(ReplayFrame frame, int version, int profileVersion, GameMode mode,
        Instrument instrument, int part, int count, Instrument source, int activeMic)
    {
        var parameters = (VocalsEngineParameters) frame.EngineParameters;
        var stats = (VocalsStats) frame.Stats;
        Assert.That(frame.Profile.Version, Is.EqualTo(profileVersion));
        Assert.That(frame.Profile.GameMode, Is.EqualTo(mode));
        Assert.That(frame.Profile.CurrentInstrument, Is.EqualTo(instrument));
        Assert.That(frame.Profile.HarmonyIndex, Is.EqualTo(part));
        Assert.That(frame.Profile.NoteSpeed, Is.EqualTo(1.25f));
        Assert.That(parameters.SongSpeed, Is.EqualTo(0.875));
        Assert.That(parameters.HitWindow.LaneAutohitWindow, Is.EqualTo(version >= 10 ? 0.03125 : 0));
        Assert.That(parameters.HitWindow.LaneProximityProtectionWindow, Is.EqualTo(version >= 15 ? 0.015625 : 0));
        Assert.That(parameters.StarMultiplierThresholds, Is.EqualTo(new[] { 0.25f, 0.5f, 1f, 2f, 3f }));
        Assert.That(parameters.SoloBonusStarMultiplierThresholds[0], Is.EqualTo(version >= 13 ? 0.5f : 0));
        Assert.That(parameters.PartyVocalsMicCount, Is.EqualTo(count));
        Assert.That(parameters.PartyVocalsChartSource, Is.EqualTo(source));
        Assert.That(stats.CommittedScore, Is.EqualTo(375));
        Assert.That(stats.TicksHit, Is.EqualTo(90));
        Assert.That(stats.TicksMissed, Is.EqualTo(30));
        Assert.That(stats.HasCarryNote, Is.True);
        Assert.That(stats.AverageMultiplier, Is.EqualTo(version >= 16 ? 1.625f : 0));
        Assert.That(stats.StarPowerRevives, Is.EqualTo(version >= 17 ? 2 : 0));
        Assert.That(frame.Inputs.Select(input => (input.Time, input.Action, input.Integer)), Is.EqualTo(new[]
        {
            (0.125, activeMic << 8, 0x42700000),
            (0.125, (activeMic << 8) | 1, 1),
            (0.25, activeMic << 8, int.MinValue),
        }));
    }

    private static void AssertFixtureHash(string name)
    {
        using var manifest = JsonDocument.Parse(File.ReadAllBytes(FixturePath("manifest.json")));
        var expected = manifest.RootElement.GetProperty(name).GetProperty("sha256").GetString();
        var hash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(FixturePath(name))));
        Assert.That(hash, Is.EqualTo(expected), $"Historical fixture {name} changed");
    }
}