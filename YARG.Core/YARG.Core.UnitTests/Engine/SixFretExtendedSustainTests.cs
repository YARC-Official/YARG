using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using YARG.Core.Chart;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Guitar.Engines;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.UnitTests.Parsing;
using static YARG.Core.UnitTests.Engine.SixFretTestHelpers;

namespace YARG.Core.UnitTests.Engine;

/// <summary>
/// Regression coverage for the scenarios in the "Extended sustains on 6-Fret" Discord report: playing a
/// note to the left of a held extended sustain (right-to-left), including when the held sustain is a barre.
/// Each test drives a human (non-bot) engine with timed fret and strum inputs and checks that every note is
/// hit and no sustain is dropped early. The reported problem does not reproduce in these cases.
/// </summary>
public class SixFretExtendedSustainTests : EngineTester
{
    private const uint RESOLUTION = 480;
    private const double TICKS_PER_SECOND = 960.0; // 480 ticks per beat at 120 BPM
    private const double FRAME_STEP = 1.0 / 240.0;
    private const double SONG_END = 2.5;
    private const double END_TIME_TOLERANCE = 1e-6;

    private static readonly object[] PRESETS =
    {
        new object[] { "Default" },
        new object[] { "Casual" },
    };

    #region Single-note extended sustains

    [TestCaseSource(nameof(PRESETS))]
    public void LeftToRight_ExtendedSustain_TapHigherNote(string preset)
    {
        // Control case (reported as working): B1 extended sustain, W3 tap while B1 is held.
        var held = Note(SixFretGuitarFret.Black1, GuitarNoteType.Strum, 0, 1440, extended: true);
        var next = Note(SixFretGuitarFret.White3, GuitarNoteType.Tap, 480, 0);

        var inputs = new InputScript()
            .Press(0.0, GuitarAction.Black1Fret).Strum(0.0)
            .Press(0.5, GuitarAction.White3Fret)
            .Release(0.6, GuitarAction.White3Fret)
            .Release(1.6, GuitarAction.Black1Fret);

        var result = Play(preset, inputs, held, next);

        result.AssertAllHitNoDrops(2);
    }

    [TestCaseSource(nameof(PRESETS))]
    public void RightToLeft_ExtendedSustain_TapLowerNote(string preset)
    {
        // Original report: W3 extended sustain, B1 tap while W3 is held.
        var held = Note(SixFretGuitarFret.White3, GuitarNoteType.Strum, 0, 1440, extended: true);
        var next = Note(SixFretGuitarFret.Black1, GuitarNoteType.Tap, 480, 0);

        var inputs = new InputScript()
            .Press(0.0, GuitarAction.White3Fret).Strum(0.0)
            .Press(0.5, GuitarAction.Black1Fret)
            .Release(0.6, GuitarAction.Black1Fret)
            .Release(1.6, GuitarAction.White3Fret);

        var result = Play(preset, inputs, held, next);

        result.AssertAllHitNoDrops(2);
    }

    [TestCaseSource(nameof(PRESETS))]
    public void RightToLeft_ExtendedSustain_StrumLowerNote(string preset)
    {
        // Same as above, but the lower note is strummed.
        var held = Note(SixFretGuitarFret.White3, GuitarNoteType.Strum, 0, 1440, extended: true);
        var next = Note(SixFretGuitarFret.Black1, GuitarNoteType.Strum, 480, 0);

        var inputs = new InputScript()
            .Press(0.0, GuitarAction.White3Fret).Strum(0.0)
            .Press(0.5, GuitarAction.Black1Fret).Strum(0.5)
            .Release(0.6, GuitarAction.Black1Fret)
            .Release(1.6, GuitarAction.White3Fret);

        var result = Play(preset, inputs, held, next);

        result.AssertAllHitNoDrops(2);
    }

    #endregion

    #region Barre extended sustains

    [TestCaseSource(nameof(PRESETS))]
    public void MiddleBarre_ExtendedSustain_StrumLeftSustain_Black1(string preset)
    {
        // Sep 11 report: B2+W2 barre extended sustain, then a sustain on the left (B1) while the barre is held.
        // Reported as not registering, even when strummed.
        var barre = Chord(GuitarNoteType.Strum, 0, 1440, extended: true,
            SixFretGuitarFret.Black2, SixFretGuitarFret.White2);
        var left = Note(SixFretGuitarFret.Black1, GuitarNoteType.Strum, 480, 480, extended: true);

        var inputs = new InputScript()
            .Press(0.0, GuitarAction.Black2Fret, GuitarAction.White2Fret).Strum(0.0)
            .Press(0.5, GuitarAction.Black1Fret).Strum(0.5)
            .Release(1.05, GuitarAction.Black1Fret)
            .Release(1.6, GuitarAction.Black2Fret, GuitarAction.White2Fret);

        var result = Play(preset, inputs, barre, left);

        result.AssertAllHitNoDrops(2);
    }

    [TestCaseSource(nameof(PRESETS))]
    public void MiddleBarre_ExtendedSustain_StrumLeftSustain_White1(string preset)
    {
        // Same as above with the left sustain on the white row.
        var barre = Chord(GuitarNoteType.Strum, 0, 1440, extended: true,
            SixFretGuitarFret.Black2, SixFretGuitarFret.White2);
        var left = Note(SixFretGuitarFret.White1, GuitarNoteType.Strum, 480, 480, extended: true);

        var inputs = new InputScript()
            .Press(0.0, GuitarAction.Black2Fret, GuitarAction.White2Fret).Strum(0.0)
            .Press(0.5, GuitarAction.White1Fret).Strum(0.5)
            .Release(1.05, GuitarAction.White1Fret)
            .Release(1.6, GuitarAction.Black2Fret, GuitarAction.White2Fret);

        var result = Play(preset, inputs, barre, left);

        result.AssertAllHitNoDrops(2);
    }

    [TestCaseSource(nameof(PRESETS))]
    public void MiddleBarre_ExtendedSustain_TapLeftSustain(string preset)
    {
        // Reporter plays with All Taps, so the left sustain is a tap.
        var barre = Chord(GuitarNoteType.Tap, 0, 1440, extended: true,
            SixFretGuitarFret.Black2, SixFretGuitarFret.White2);
        var left = Note(SixFretGuitarFret.Black1, GuitarNoteType.Tap, 480, 480, extended: true);

        var inputs = new InputScript()
            .Press(0.0, GuitarAction.Black2Fret, GuitarAction.White2Fret)
            .Press(0.5, GuitarAction.Black1Fret)
            .Release(1.05, GuitarAction.Black1Fret)
            .Release(1.6, GuitarAction.Black2Fret, GuitarAction.White2Fret);

        var result = Play(preset, inputs, barre, left);

        result.AssertAllHitNoDrops(2);
    }

    [TestCaseSource(nameof(PRESETS))]
    public void RightBarre_ExtendedSustain_StrumLeftSustain(string preset)
    {
        // Reporter assumed a right barre (B3+W3) behaves the same as the middle one.
        var barre = Chord(GuitarNoteType.Strum, 0, 1440, extended: true,
            SixFretGuitarFret.Black3, SixFretGuitarFret.White3);
        var left = Note(SixFretGuitarFret.Black1, GuitarNoteType.Strum, 480, 480, extended: true);

        var inputs = new InputScript()
            .Press(0.0, GuitarAction.Black3Fret, GuitarAction.White3Fret).Strum(0.0)
            .Press(0.5, GuitarAction.Black1Fret).Strum(0.5)
            .Release(1.05, GuitarAction.Black1Fret)
            .Release(1.6, GuitarAction.Black3Fret, GuitarAction.White3Fret);

        var result = Play(preset, inputs, barre, left);

        result.AssertAllHitNoDrops(2);
    }

    [TestCaseSource(nameof(PRESETS))]
    public void MiddleBarre_ExtendedSustain_StrumRightSustain(string preset)
    {
        // Control case (reported as working): a sustain on the right of the barre.
        var barre = Chord(GuitarNoteType.Strum, 0, 1440, extended: true,
            SixFretGuitarFret.Black2, SixFretGuitarFret.White2);
        var right = Note(SixFretGuitarFret.Black3, GuitarNoteType.Strum, 480, 480, extended: true);

        var inputs = new InputScript()
            .Press(0.0, GuitarAction.Black2Fret, GuitarAction.White2Fret).Strum(0.0)
            .Press(0.5, GuitarAction.Black3Fret).Strum(0.5)
            .Release(1.05, GuitarAction.Black3Fret)
            .Release(1.6, GuitarAction.Black2Fret, GuitarAction.White2Fret);

        var result = Play(preset, inputs, barre, right);

        result.AssertAllHitNoDrops(2);
    }

    #endregion

    #region Charts loaded through the .chart parser

    // GHL .chart note numbers: W1=0, W2=1, W3=2, B1=3, B2=4, B3=8, tap flag=6. 192 ticks per beat at 120 BPM.

    [Test]
    public void Parsed_MiddleBarre_IsFlaggedAsExtendedSustain()
    {
        var chart = LoadExpertGhl(
            "0 = N 4 576",
            "0 = N 1 576",
            "192 = N 3 192");

        var notes = chart.SixFretGuitar.GetDifficulty(Difficulty.Expert).Notes;
        var barre = notes[0];

        using (Assert.EnterMultipleScope())
        {
            Assert.That(notes, Has.Count.EqualTo(2));
            Assert.That(barre.NoteMask, Is.EqualTo(Mask(GuitarAction.Black2Fret, GuitarAction.White2Fret)));
            Assert.That(barre.IsExtendedSustain, Is.True);
            Assert.That(notes[1].Fret, Is.EqualTo((int) SixFretGuitarFret.Black1));
        }
    }

    [Test]
    public void Harness_ReportsMiss_WhenLowerNoteIsNotPlayed()
    {
        var chart = LoadExpertGhl(
            "0 = N 4 576",
            "0 = N 1 576",
            "192 = N 3 192");

        var inputs = new InputScript()
            .Press(0.0, GuitarAction.Black2Fret, GuitarAction.White2Fret).Strum(0.0)
            .Release(1.6, GuitarAction.Black2Fret, GuitarAction.White2Fret);

        var result = Play("Default", inputs, chart);

        Assert.That(result.MissCount, Is.EqualTo(1));
    }

    [TestCase(0.9, TestName = "Harness_ReportsDrop_WhenBarreIsReleasedEarly")]
    [TestCase(1.42, TestName = "Harness_ReportsDrop_WhenBarreIsReleasedAfterBurstPoint")]
    public void Harness_ReportsDrop_WhenBarreIsReleasedBeforeItsEnd(double releaseTime)
    {
        // The barre ends at 1.5s; its burst point (where scoring is already complete) starts at 1.375s
        var chart = LoadExpertGhl(
            "0 = N 4 576",
            "0 = N 1 576");

        var inputs = new InputScript()
            .Press(0.0, GuitarAction.Black2Fret, GuitarAction.White2Fret).Strum(0.0)
            .Release(releaseTime, GuitarAction.Black2Fret, GuitarAction.White2Fret);

        var result = Play("Default", inputs, chart);

        Assert.That(result.DropCount, Is.EqualTo(1));
    }

    [TestCaseSource(nameof(PRESETS))]
    public void Parsed_MiddleBarre_ExtendedSustain_StrumLeftSustain(string preset)
    {
        var chart = LoadExpertGhl(
            "0 = N 4 576",
            "0 = N 1 576",
            "192 = N 3 192");

        var inputs = new InputScript()
            .Press(0.0, GuitarAction.Black2Fret, GuitarAction.White2Fret).Strum(0.0)
            .Press(0.5, GuitarAction.Black1Fret).Strum(0.5)
            .Release(1.05, GuitarAction.Black1Fret)
            .Release(1.6, GuitarAction.Black2Fret, GuitarAction.White2Fret);

        var result = Play(preset, inputs, chart);

        result.AssertAllHitNoDrops(2);
    }

    [TestCaseSource(nameof(PRESETS))]
    public void Parsed_MiddleBarre_ExtendedSustain_TapLeftSustain(string preset)
    {
        var chart = LoadExpertGhl(
            "0 = N 4 576",
            "0 = N 1 576",
            "0 = N 6 0",
            "192 = N 3 192",
            "192 = N 6 0");

        var inputs = new InputScript()
            .Press(0.0, GuitarAction.Black2Fret, GuitarAction.White2Fret)
            .Press(0.5, GuitarAction.Black1Fret)
            .Release(1.05, GuitarAction.Black1Fret)
            .Release(1.6, GuitarAction.Black2Fret, GuitarAction.White2Fret);

        var result = Play(preset, inputs, chart);

        result.AssertAllHitNoDrops(2);
    }

    [TestCaseSource(nameof(PRESETS))]
    public void Parsed_RightToLeft_ExtendedSustain_TapLowerNote(string preset)
    {
        var chart = LoadExpertGhl(
            "0 = N 2 576",
            "192 = N 3 0",
            "192 = N 6 0");

        var inputs = new InputScript()
            .Press(0.0, GuitarAction.White3Fret).Strum(0.0)
            .Press(0.5, GuitarAction.Black1Fret)
            .Release(0.6, GuitarAction.Black1Fret)
            .Release(1.6, GuitarAction.White3Fret);

        var result = Play(preset, inputs, chart);

        result.AssertAllHitNoDrops(2);
    }

    #endregion

    #region Off-beat human timing

    private static readonly object[] TIMING_OFFSETS =
    {
        new object[] { "Default", -0.04, 0.0 },
        new object[] { "Default", 0.0, 0.03 },
        new object[] { "Default", -0.04, 0.03 },
        new object[] { "Default", 0.04, 0.04 },
        new object[] { "Casual", -0.04, 0.03 },
    };

    [TestCaseSource(nameof(TIMING_OFFSETS))]
    public void Parsed_MiddleBarre_ExtendedSustain_StrumLeftSustain_OffBeat(string preset, double fretOffset,
        double strumOffset)
    {
        var chart = LoadExpertGhl(
            "0 = N 4 576",
            "0 = N 1 576",
            "192 = N 3 192");

        double fretTime = 0.5 + fretOffset;
        double strumTime = 0.5 + strumOffset;

        var inputs = new InputScript()
            .Press(0.0, GuitarAction.Black2Fret, GuitarAction.White2Fret).Strum(0.0)
            .Press(fretTime, GuitarAction.Black1Fret).Strum(strumTime)
            .Release(1.05, GuitarAction.Black1Fret)
            .Release(1.6, GuitarAction.Black2Fret, GuitarAction.White2Fret);

        var result = Play(preset, inputs, chart);

        result.AssertAllHitNoDrops(2);
    }

    private static readonly object[] FRET_OFFSETS =
    {
        new object[] { "Default", -0.04 },
        new object[] { "Default", 0.0 },
        new object[] { "Default", 0.04 },
        new object[] { "Casual", -0.04 },
    };

    [TestCaseSource(nameof(FRET_OFFSETS))]
    public void Parsed_RightToLeft_ExtendedSustain_TapLowerNote_OffBeat(string preset, double fretOffset)
    {
        var chart = LoadExpertGhl(
            "0 = N 2 576",
            "192 = N 3 0",
            "192 = N 6 0");

        double fretTime = 0.5 + fretOffset;
        double releaseTime = fretTime + 0.1;

        var inputs = new InputScript()
            .Press(0.0, GuitarAction.White3Fret).Strum(0.0)
            .Press(fretTime, GuitarAction.Black1Fret)
            .Release(releaseTime, GuitarAction.Black1Fret)
            .Release(1.6, GuitarAction.White3Fret);

        var result = Play(preset, inputs, chart);

        result.AssertAllHitNoDrops(2);
    }

    #endregion

    #region Test helpers

    private static SongChart LoadExpertGhl(params string[] noteLines)
    {
        var chartText = ChartText.Chart(
            ChartText.SongSection(),
            ChartText.SyncSection(),
            ChartText.Section("ExpertGHLGuitar", noteLines));

        return SongChart.FromDotChart(ParseSettings.Default_Chart, chartText.AsSpan());
    }

    private static GuitarNote Note(SixFretGuitarFret fret, GuitarNoteType type, uint tick, uint tickLength,
        bool extended = false)
    {
        var flags = extended ? GuitarNoteFlags.ExtendedSustain : GuitarNoteFlags.None;
        double time = tick / TICKS_PER_SECOND;
        double timeLength = tickLength / TICKS_PER_SECOND;
        return new GuitarNote(fret, type, flags, NoteFlags.None, time, timeLength, tick, tickLength);
    }

    private static GuitarNote Chord(GuitarNoteType type, uint tick, uint tickLength, bool extended,
        params SixFretGuitarFret[] frets)
    {
        var parent = Note(frets[0], type, tick, tickLength, extended);
        foreach (var fret in frets.Skip(1))
        {
            var child = Note(fret, type, tick, tickLength, extended);
            parent.AddChildNote(child);
        }

        return parent;
    }

    private static PlayResult Play(string presetName, InputScript inputs, params GuitarNote[] notes)
    {
        LinkNotes(notes);

        var difficulty = new InstrumentDifficulty<GuitarNote>(Instrument.SixFretGuitar, Difficulty.Expert,
            new(notes), new(), new());

        var syncTrack = new SyncTrack(RESOLUTION);
        syncTrack.Tempos.Add(new TempoChange(120, 0, 0));

        return Play(presetName, inputs, difficulty, syncTrack);
    }

    private static PlayResult Play(string presetName, InputScript inputs, SongChart chart)
    {
        var difficulty = chart.SixFretGuitar.GetDifficulty(Difficulty.Expert);
        return Play(presetName, inputs, difficulty, chart.SyncTrack);
    }

    private static PlayResult Play(string presetName, InputScript inputs, InstrumentDifficulty<GuitarNote> difficulty,
        SyncTrack syncTrack)
    {
        var preset = GetPreset(presetName);
        var engineParams = preset.SixFretGuitar.Create(StarMultiplierThresholds, SoloBonusStarMultiplierThresholds, false);

        var engine = new YargSixFretGuitarEngine(difficulty, syncTrack, engineParams, false);
        var result = new PlayResult(engine);

        inputs.Run(engine, SONG_END, FRAME_STEP);

        return result;
    }

    private static EnginePreset GetPreset(string presetName)
    {
        return presetName switch
        {
            "Default" => EnginePreset.Default,
            "Casual"  => EnginePreset.Casual,
            _         => throw new ArgumentException($"Unknown engine preset '{presetName}'", nameof(presetName)),
        };
    }

    /// <summary>
    /// Timed list of fret and strum inputs, replayed against an engine alongside regular frame updates.
    /// </summary>
    private sealed class InputScript
    {
        private readonly List<GameInput> _inputs = new();

        public InputScript Press(double time, params GuitarAction[] frets)
        {
            foreach (var fret in frets)
            {
                _inputs.Add(GameInput.Create(time, fret, true));
            }

            return this;
        }

        public InputScript Release(double time, params GuitarAction[] frets)
        {
            foreach (var fret in frets)
            {
                _inputs.Add(GameInput.Create(time, fret, false));
            }

            return this;
        }

        public InputScript Strum(double time)
        {
            _inputs.Add(GameInput.Create(time, GuitarAction.StrumDown, true));
            _inputs.Add(GameInput.Create(time + 0.01, GuitarAction.StrumDown, false));
            return this;
        }

        public void Run(YargSixFretGuitarEngine engine, double endTime, double frameStep)
        {
            var ordered = _inputs.OrderBy(input => input.Time).ToList();
            int nextInput = 0;

            int frameCount = (int) (endTime / frameStep);
            for (int frame = 0; frame <= frameCount; frame++)
            {
                double frameTime = frame * frameStep;
                while (nextInput < ordered.Count && ordered[nextInput].Time <= frameTime)
                {
                    var input = ordered[nextInput];
                    engine.QueueInput(ref input);
                    nextInput++;
                }

                engine.Update(frameTime);
            }
        }
    }

    /// <summary>
    /// Collects hits, misses, dropped sustains, overstrums and ghost inputs reported by the engine.
    /// </summary>
    private sealed class PlayResult
    {
        private readonly YargSixFretGuitarEngine _engine;
        private readonly List<string> _hits = new();
        private readonly List<string> _misses = new();
        private readonly List<string> _drops = new();
        private int _overstrums;
        private int _sustainsStarted;
        private int _sustainsEnded;

        public int MissCount => _misses.Count;
        public int DropCount => _drops.Count;

        public PlayResult(YargSixFretGuitarEngine engine)
        {
            _engine = engine;
            engine.OnNoteHit += (_, note) => _hits.Add(Describe(note));
            engine.OnNoteMissed += (_, note) => _misses.Add(Describe(note));
            engine.OnSustainStart += _ => _sustainsStarted++;
            engine.OnSustainEnd += (note, time, _) =>
            {
                _sustainsEnded++;

                // The finished flag turns true once a sustain reaches its burst point, so a late drop would
                // still report finished. Ending before the note's end time is what makes it a drop.
                bool endedEarly = time < note.TimeEnd - END_TIME_TOLERANCE;
                if (endedEarly)
                {
                    _drops.Add($"{Describe(note)} dropped at {time:F3}s");
                }
            };
            engine.OnOverstrum += () => _overstrums++;
        }

        public void AssertAllHitNoDrops(int expectedHits)
        {
            int ghostInputs = _engine.EngineStats.GhostInputs;
            string summary = $"hits=[{string.Join(", ", _hits)}] misses=[{string.Join(", ", _misses)}] " +
                $"drops=[{string.Join(", ", _drops)}] overstrums={_overstrums} ghosts={ghostInputs} " +
                $"sustains started={_sustainsStarted} ended={_sustainsEnded}";

            using (Assert.EnterMultipleScope())
            {
                Assert.That(_hits, Has.Count.EqualTo(expectedHits), summary);
                Assert.That(_misses, Is.Empty, summary);
                Assert.That(_drops, Is.Empty, summary);
                Assert.That(_overstrums, Is.Zero, summary);
                Assert.That(ghostInputs, Is.Zero, summary);
                Assert.That(_sustainsEnded, Is.EqualTo(_sustainsStarted), summary);
            }
        }

        private static string Describe(GuitarNote note)
        {
            var frets = new List<string>();
            foreach (var child in note.AllNotes)
            {
                frets.Add(((SixFretGuitarFret) child.Fret).ToString());
            }

            return $"{string.Join("+", frets)}@{note.Tick}";
        }
    }

    #endregion
}
