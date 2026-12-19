using System.Text.Json;
using NUnit.Framework;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Vocals;
using YARG.Core.Engine.Vocals.Engines;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.Replays;
using YARG.Core.Replays.Analyzer;
using YARG.Core.UnitTests.Engine;

namespace YARG.Core.UnitTests.Replays;

public sealed class VocalReplayGoldenTests
{
    private const string BASELINE_COMMIT = "adc3888a0268afc6c0e15f6891f611f0bdc7637b";
    private const int TICKS_PER_SECOND = 960;

    internal static readonly string[] ScenarioNames =
    [
        "regular-solo", "fixed-harm1", "fixed-harm2", "fixed-harm2-playback", "fixed-harm3",
        "fixed-harm3-playback", "old-free", "old-free-fallback", "party-solo", "party-harmony",
        "party-silent-slots", "mixed-band",
    ];

    private static readonly double[] UpdateTimes =
        new[] { -1920, -960, -1, 0 }.Concat(Enumerable.Range(1, 95).Select(i => i * 15))
            .Concat(new[] { 121, 359, 361, 599, 601, 719, 721, 839, 841, 959, 961, 1450, 2400 })
            .Order().Select(tick => (double) tick / TICKS_PER_SECOND).ToArray();

    [TestCaseSource(nameof(ScenarioNames))]
    public void HistoricalScoringMatchesPinnedBaseline(string name)
    {
        var expected = LoadFixture(name);
        var actual = Capture(name);
        Assert.That(JsonElement.DeepEquals(actual, expected), Is.True,
            () => $"{name} drifted from the historical baseline.\nExpected: {expected}\nActual: {actual}");
    }

    [Test]
    public void RegularSoloFixtureDetectsNaiveCoordinatorSubstitution()
    {
        var regular = LoadFixture("regular-solo").GetProperty("Result").GetProperty("Players")[0];
        var substitute = Capture("regular-solo", substituteCoordinator: true)
            .GetProperty("Result").GetProperty("Players")[0];

        // A carried note spans an otherwise empty phrase. Its base-score contribution
        // is different in the one-part coordinator, regardless of the selected track.
        Assert.That(substitute.GetProperty("BaseScore").GetInt32(),
            Is.Not.EqualTo(regular.GetProperty("BaseScore").GetInt32()));
    }

    [TestCaseSource(nameof(ScenarioNames))]
    public void AnalyzerReproducesFrozenVocalStatsWithFixedUpdates(string name)
    {
        var (chart, singers) = Scenario(name);
        var frames = singers.Select(singer => CreateFrame(singer,
            chart.GetVocalsTrack(singer.Mode == GameMode.PartyVocals ? singer.Source : singer.Instrument))).ToArray();
        var info = FixtureReplayInfo();
        var data = new ReplayData(new(), new(), new(), true, frames, Array.Empty<double>());
        var results = ReplayAnalyzer.AnalyzeReplay(chart, info, data, UpdateTimes);
        var expected = LoadFixture(name).GetProperty("Result").GetProperty("Players");

        for (int index = 0; index < results.Length; index++)
        {
            var actual = VocalGoldenTestSupport.StatsSnapshot((VocalsStats) results[index].ResultStats);
            Assert.That(JsonElement.DeepEquals(actual, expected[index].GetProperty("Stats")), Is.True,
                () => $"{name} player {index} changed: {actual}");
            Assert.That(results[index].OriginalStats, Is.SameAs(frames[index].Stats));
            Assert.That(results[index].OriginalStats.CommittedScore, Is.Zero);
            Assert.That(frames[index].EngineParameters.HitWindow.Scale, Is.EqualTo(1.0),
                "Analyzing a non-unit-speed replay may not rescale the original parameters.");
        }
    }

    [Test]
    public void ReorderingFixedPartsKeepsEachRecordedVoiceIndependent()
    {
        var chart = CreateChart(sparse: false);
        var frames = Enumerable.Range(0, 3)
            .Select(part => CreateFrame(new Singer(GameMode.Vocals, Instrument.Harmony, (byte) part), chart.Harmony))
            .ToArray();
        var info = FixtureReplayInfo();

        var ordered = Analyze(frames);
        var reversed = Analyze(frames.Reverse().ToArray());
        for (int index = 0; index < ordered.Length; index++)
        {
            var counterpart = reversed[reversed.Length - 1 - index];
            Assert.That(counterpart.Frame, Is.SameAs(ordered[index].Frame));
            var expected = VocalGoldenTestSupport.StatsSnapshot((VocalsStats) ordered[index].ResultStats);
            var actual = VocalGoldenTestSupport.StatsSnapshot((VocalsStats) counterpart.ResultStats);
            Assert.That(JsonElement.DeepEquals(actual, expected), Is.True, $"Fixed part {index}");
        }

        AnalysisResult[] Analyze(ReplayFrame[] orderedFrames) => ReplayAnalyzer.AnalyzeReplay(chart, info,
            new ReplayData(new(), new(), new(), true, orderedFrames, Array.Empty<double>()), UpdateTimes);
    }

    private static JsonElement LoadFixture(string name)
    {
        string path = Path.Combine(TestContext.CurrentContext.TestDirectory, "Replays", "Fixtures", "Vocals", "scoring.json");
        using var expected = JsonDocument.Parse(File.ReadAllBytes(path));
        return expected.RootElement.GetProperty(name).Clone();
    }

    private sealed record Singer(GameMode Mode, Instrument Instrument, byte Part = 0,
        Instrument Source = Instrument.Harmony, int MicCount = 1, int ActiveMic = 0, bool Playback = false,
        double Speed = 1.0, Modifier Modifier = Modifier.None);

    private static (SongChart Chart, Singer[] Singers) Scenario(string name)
    {
        var chart = CreateChart(sparse: name == "old-free-fallback");
        var solo = new Singer(GameMode.Vocals, Instrument.Vocals);
        var fixedHarmony = new Singer(GameMode.Vocals, Instrument.Harmony);
        var oldFree = new Singer(GameMode.Vocals, Instrument.PartyVocals);
        var party = new Singer(GameMode.PartyVocals, Instrument.PartyVocals);
        Singer[] singers = name switch
        {
            "regular-solo" => [solo],
            "fixed-harm1" => [fixedHarmony],
            "fixed-harm2" => [fixedHarmony with { Part = 1 }],
            "fixed-harm2-playback" => [fixedHarmony with { Part = 1, Playback = true }],
            "fixed-harm3" => [fixedHarmony with { Part = 2, Speed = 0.75, Modifier = Modifier.UnpitchedOnly }],
            "fixed-harm3-playback" => [fixedHarmony with { Part = 2, Speed = 0.75, Modifier = Modifier.UnpitchedOnly, Playback = true }],
            "old-free" or "old-free-fallback" => [oldFree],
            "party-solo" => [party with { Source = Instrument.Vocals }],
            "party-harmony" => [party],
            "party-silent-slots" => [party with { MicCount = 3, ActiveMic = 1 }],
            "mixed-band" => [oldFree, party with { MicCount = 3, ActiveMic = 1 }, fixedHarmony with { Part = 2, Playback = true }],
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };
        return (chart, singers);
    }

    internal static JsonElement Capture(string name, bool substituteCoordinator = false)
    {
        var (chart, singers) = Scenario(name);
        var sessions = singers.Select(singer => CreateSession(chart, singer, substituteCoordinator)).ToArray();
        return JsonSerializer.SerializeToElement(new
        {
            Baseline = BASELINE_COMMIT,
            // These scoring scenarios model the pinned format20 engine7/profile10 data.
            // The historical binary layout coverage lives in the codec fixtures.
            ReplayVersion = 20, EngineVersion = 7, ProfileVersion = 10,
            ChartSha256 = ChartFingerprint(chart),
            UpdatesSha256 = VocalGoldenTestSupport.Fingerprint(writer =>
            {
                foreach (double time in UpdateTimes)
                    writer.Write(time);
            }),
            Players = singers.Select((singer, slot) => new
            {
                GameMode = (byte) singer.Mode,
                Instrument = (byte) singer.Instrument,
                singer.Part,
                RecordedSource = (byte) singer.Source,
                singer.MicCount, singer.Speed, Modifier = singer.Modifier.ToString(),
                InputsSha256 = VocalGoldenTestSupport.InputFingerprint(sessions[slot].Inputs),
            }),
            Result = VocalGoldenTestSupport.Run(chart, sessions, UpdateTimes),
        });
    }

    private static ReplayInfo FixtureReplayInfo() =>
        new("", "", 20, 7, default, "", "", "", default, default, 1, UpdateTimes[^1], 0,
            StarAmount.None, Array.Empty<PauseInfo>(), false, Array.Empty<ReplayStats>());

    private static ReplayFrame CreateFrame(Singer singer, VocalsTrack track)
    {
        var profile = new YargProfile
        {
            GameMode = singer.Mode,
            CurrentInstrument = singer.Instrument,
            CurrentDifficulty = Difficulty.Expert,
            HarmonyIndex = singer.Part,
        };
        if (singer.Modifier != Modifier.None)
            profile.AddSingleModifier(singer.Modifier);

        var parameters = new VocalsEngineParameters(new HitWindowSettings(0.1, 0.1, 1.0, false, 0, 1, 1, 0, 0),
            4, VocalsEngineTests.StarMultiplierThresholds, VocalsEngineTests.SoloBonusStarMultiplierThresholds,
            1.5f, 0.5f, 0.75, 64.0, false, 1000, singer.MicCount, singer.Source) { SongSpeed = singer.Speed };
        int targetPart = singer.Mode == GameMode.PartyVocals && track.Instrument == Instrument.Harmony && singer.ActiveMic > 0
            ? singer.ActiveMic : singer.Instrument == Instrument.PartyVocals ? 0 : singer.Part;
        var inputs = CreateInputs(track.Instrument == Instrument.Harmony, targetPart, singer.ActiveMic);
        return new ReplayFrame(profile, parameters, new VocalsStats(), inputs.ToArray());
    }

    private static VocalGoldenTestSupport.Session CreateSession(SongChart chart, Singer singer,
        bool substituteCoordinator)
    {
        bool party = singer.Mode == GameMode.PartyVocals;
        var track = chart.GetVocalsTrack(party ? singer.Source : singer.Instrument);
        var frame = CreateFrame(singer, track);
        var profile = frame.Profile;
        var parameters = (VocalsEngineParameters) frame.EngineParameters;
        if (!substituteCoordinator)
        {
            var session = VocalReplaySessionResolver.Resolve(chart, FixtureReplayInfo(), frame);
            var consumer = singer.Playback ? VocalEngineConsumer.Gameplay : VocalEngineConsumer.Analyzer;
            var construction = VocalEngineFactory.Create(chart, profile, session, parameters, consumer);
            return new VocalGoldenTestSupport.Session(construction.Engine, construction.RegistrationTrack,
                construction.RegistrationIndex, new RockMeterPreset("Vocal golden"), frame.Inputs);
        }

        // The negative control deliberately swaps the regular Solo algorithm for
        // the historical coordinator without changing the chart or input stream.
        var parts = VocalChartSelector.PrepareParts(chart, VocalChartSelection.Solo, profile);
        var primary = parts[0].CloneAsInstrumentDifficulty();
        var merged = PartyVocalsCoordinatorEngine.BuildMergedTrack(parts, primary);
        var naive = new PartyVocalsCoordinatorEngine(merged, parts, chart.SyncTrack, parameters, false, 1);
        return new VocalGoldenTestSupport.Session(naive, primary, 0, new RockMeterPreset("Vocal golden"), frame.Inputs);
    }

    private static SongChart CreateChart(bool sparse)
    {
        var chart = new SongChart(480);
        chart.SyncTrack.Tempos.Add(new TempoChange(120, 0, 0));
        chart.SyncTrack.TimeSignatures.Add(new TimeSignatureChange(4, 4, 0, 0, 0, 0, 0, 0));
        chart.Vocals.Parts.Add(CreatePart(harmony: false, ordinal: 0));
        for (int ordinal = 0; ordinal < 3; ordinal++)
        {
            chart.Harmony.Parts.Add(sparse && ordinal == 0
                ? new VocalsPart(true, new(), new(), new(), new(), new())
                : CreatePart(harmony: true, ordinal));
        }
        return chart;
    }

    private static VocalsPart CreatePart(bool harmony, int ordinal)
    {
        var part = new VocalsPart(harmony, new(), new(), new(), new(), new());
        int pitch = BasePitch(harmony, ordinal);

        AddPhrase(120, 240, [(120, 120, pitch), (240, 120, pitch + 1)], starPower: true);
        AddPhrase(360, 240, [(360, 240, -1)], starPower: true);
        AddPhrase(600, 120, [(645, 315, pitch)]);
        AddPhrase(720, 120, []); // Carry only, with no lyric that starts in this phrase.
        AddPhrase(840, 120, [(870, 80, pitch + 2)]);
        if (ordinal == 0)
            AddPhrase(960, 240, [(1005, 1, -1), (1095, 1, -1), (1155, 1, -1)], percussion: true);
        if (ordinal == 1)
            AddPhrase(1260, 120, [(1260, 120, pitch)], starPower: true); // Only present in merged registration.
        return part;

        void AddPhrase(uint tick, uint length, (uint Tick, uint Length, int Pitch)[] notes,
            bool starPower = false, bool percussion = false)
        {
            var flags = starPower ? NoteFlags.StarPower | NoteFlags.StarPowerStart | NoteFlags.StarPowerEnd : NoteFlags.None;
            var parent = new VocalNote(flags, percussion, Time(tick), Time(length), tick, length);
            foreach (var note in notes)
            {
                var type = percussion ? VocalNoteType.Percussion : VocalNoteType.Lyric;
                parent.AddChildNote(new VocalNote(note.Pitch, ordinal, type, Time(note.Tick), Time(note.Length),
                    note.Tick, note.Length));
            }
            part.NotePhrases.Add(new VocalsPhrase(Time(tick), Time(length), tick, length, parent, new()));
            if (starPower)
                part.OtherPhrases.Add(new Phrase(PhraseType.StarPower, Time(tick), Time(length), tick, length));
        }
    }

    private static GameInput[] CreateInputs(bool harmony, int part, int mic)
    {
        int pitch = BasePitch(harmony, part);
        var inputs = new List<GameInput>();
        for (uint tick = 135; tick <= 345; tick += 15)
            inputs.Add(new GameInput(Time(tick), PartyVocalsInput.Pack(mic, VocalsAction.Pitch), (float) (tick <= 240 ? pitch : pitch + 1)));
        for (uint tick = 375; tick <= 585; tick += 15)
            inputs.Add(new GameInput(Time(tick), PartyVocalsInput.Pack(mic, VocalsAction.Pitch), 47.5f));
        inputs.Add(new GameInput(Time(615), PartyVocalsInput.Pack(mic, VocalsAction.StarPower), true));
        for (uint tick = 660; tick <= 945; tick += tick >= 780 ? 30u : 15u)
            inputs.Add(new GameInput(Time(tick), PartyVocalsInput.Pack(mic, VocalsAction.Pitch), (float) pitch));

        int hit = PartyVocalsInput.Pack(mic, VocalsAction.Hit);
        inputs.Add(new GameInput(Time(985), hit, true));
        inputs.Add(new GameInput(Time(1005), hit, false));
        inputs.Add(new GameInput(Time(1005), hit, true)); // Same-time order is part of the fixture.
        inputs.Add(new GameInput(Time(1200), hit, true));
        if (harmony && part == 1)
        {
            for (uint tick = 1275; tick <= 1365; tick += 15)
                inputs.Add(new GameInput(Time(tick), PartyVocalsInput.Pack(mic, VocalsAction.Pitch), (float) pitch));
        }
        return inputs.ToArray();
    }

    private static string ChartFingerprint(SongChart chart) => VocalGoldenTestSupport.Fingerprint(writer =>
    {
        writer.Write(chart.Resolution);
        foreach (var tempo in chart.SyncTrack.Tempos)
        {
            writer.Write(tempo.Tick);
            writer.Write(tempo.BeatsPerMinute);
        }
        foreach (var timeSignature in chart.SyncTrack.TimeSignatures)
        {
            writer.Write(timeSignature.Tick);
            writer.Write(timeSignature.Numerator);
            writer.Write(timeSignature.Denominator);
        }
        foreach (var part in chart.Vocals.Parts.Concat(chart.Harmony.Parts))
        {
            writer.Write(part.IsHarmony);
            writer.Write(part.OtherPhrases.Count);
            foreach (var phrase in part.OtherPhrases)
            {
                writer.Write((int) phrase.Type);
                writer.Write(phrase.Tick);
                writer.Write(phrase.TickLength);
            }
            writer.Write(part.NotePhrases.Count);
            foreach (var phrase in part.NotePhrases)
            {
                var parent = phrase.PhraseParentNote;
                writer.Write(parent.Tick);
                writer.Write(parent.TickLength);
                writer.Write((int) parent.Flags);
                writer.Write((int) parent.Type);
                writer.Write(parent.ChildNotes.Count);
                foreach (var note in parent.ChildNotes)
                {
                    writer.Write(note.Tick);
                    writer.Write(note.TickLength);
                    writer.Write(note.Pitch);
                    writer.Write(note.HarmonyPart);
                    writer.Write((int) note.Type);
                }
            }
        }
    });

    private static int BasePitch(bool harmony, int ordinal) => harmony ? 62 + 3 * ordinal : 60;
    private static double Time(uint tick) => (double) tick / TICKS_PER_SECOND;
}