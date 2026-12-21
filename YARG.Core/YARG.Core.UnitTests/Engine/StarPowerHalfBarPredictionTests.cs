using System.Collections.Generic;
using NUnit.Framework;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Guitar.Engines;
using YARG.Core.Input;

namespace YARG.Core.UnitTests.Engine;

/// <summary>
/// Regression tests for replay verification mismatches caused by frame timing during whammy
/// Star Power gain.
///
/// GenerateQueuedUpdates predicts when whammy gain will first round Star Power up to at least
/// half a bar so it can queue the activation update. Any error in that prediction moves
/// Star Power activation to a different tick across frame rates, which rebases active sustains
/// on different ticks and changes the final score.
/// </summary>
public class StarPowerHalfBarPredictionTests
{
    private const uint RESOLUTION = 480;
    private const uint TICKS_PER_HALF_BAR = RESOLUTION * 4 * 4; // 7680
    private static readonly float[] StarMultiplierThresholds = [0.06f, 0.12f, 0.2f, 0.45f, 0.75f, 1.09f];
    private static readonly float[] SoloBonusStarMultiplierThresholds = [0.05f, 0.1f, 0.2f, 0.35f, 0.65f, 0.95f];

    private sealed class TestGuitarEngine(
        InstrumentDifficulty<GuitarNote> chart,
        SyncTrack syncTrack,
        GuitarEngineParameters engineParameters)
        : YargFiveFretGuitarEngine(chart, syncTrack, engineParameters, false)
    {
        public uint SimulateGain(uint quarterTick, uint lastQuarterTick, ref double tickRemainder)
        {
            return CalculateStarPowerGain(quarterTick, lastQuarterTick, ref tickRemainder);
        }
    }

    private static SyncTrack CreateDefaultSyncTrack()
    {
        var sync = new SyncTrack(RESOLUTION);
        sync.Tempos.Add(new TempoChange(120, 0, 0));
        sync.TimeSignatures.Add(new TimeSignatureChange(4, 4, 0.0, 0, 0, 0, 0, 0));
        return sync;
    }

    private static TestGuitarEngine CreateEngine(InstrumentDifficulty<GuitarNote> notes, SyncTrack syncTrack)
    {
        var engineParams = new GuitarEngineParameters(
            new HitWindowSettings(0.1, 0.1, 1.0, false, 0, 1.0, 1.0, 0.15, 0.25),
            4,
            0.25,
            0.05,
            StarMultiplierThresholds,
            SoloBonusStarMultiplierThresholds,
            0.1,
            0.1,
            0.1,
            false,
            true,
            false,
            false,
            true);

        return new TestGuitarEngine(notes, syncTrack, engineParams);
    }

    [Test]
    public void HalfBarTime_MatchesFirstTickWhereRoundedSpReachesHalfBar_AcrossAllRemainderPhases()
    {
        var sync = CreateDefaultSyncTrack();
        var emptyNotes = new InstrumentDifficulty<GuitarNote>(
            Instrument.FiveFretGuitar, Difficulty.Expert, [], new(), new());
        var engine = CreateEngine(emptyNotes, sync);

        const uint startTick = 154880;

        // Sweeping initial deficits across 32 SP ticks covers all 15 possible remainder phases
        // (m/15 for m in [-7..7]), including +2 jumps where SP skips TicksPerHalfSpBar directly
        // from TicksPerHalfSpBar - 1 to TicksPerHalfSpBar + 1.
        for (uint initialDeficit = 1; initialDeficit <= 32; initialDeficit++)
        {
            uint startSp = TICKS_PER_HALF_BAR - initialDeficit;

            // Find the true first tick where single-tick stepping reaches >= half bar
            uint? expectedCrossingTick = null;
            uint stepSp = startSp;
            double stepRemainder = 0.0;
            for (uint tick = startTick + 1; tick <= startTick + 64; tick++)
            {
                stepSp += engine.SimulateGain(tick, tick - 1, ref stepRemainder);
                if (expectedCrossingTick is null && stepSp >= TICKS_PER_HALF_BAR)
                {
                    expectedCrossingTick = tick;
                    break;
                }
            }

            Assert.That(expectedCrossingTick, Is.Not.Null,
                $"Expected crossing for initialDeficit={initialDeficit}");

            // Now simulate frame boundaries landing at every tick from the crossing tick onward,
            // both in a single jump from startTick and via an intermediate frame before crossing.
            for (uint maxWhammyTick = expectedCrossingTick!.Value;
                 maxWhammyTick <= expectedCrossingTick.Value + 40;
                 maxWhammyTick++)
            {
                double remainder = 0.0;
                uint simulatedSp = startSp + engine.SimulateGain(maxWhammyTick, startTick, ref remainder);

                double halfBarTime = BaseEngine.CalculateStarPowerHalfBarTime(
                    sync, maxWhammyTick, simulatedSp, remainder, TICKS_PER_HALF_BAR);

                Assert.That(sync.TimeToTick(halfBarTime), Is.EqualTo(expectedCrossingTick.Value),
                    $"single-step: initialDeficit={initialDeficit}, maxWhammyTick={maxWhammyTick}, sp={simulatedSp}, rem={remainder}");

                if (expectedCrossingTick.Value > startTick + 1)
                {
                    uint midTick = startTick + (expectedCrossingTick.Value - startTick) / 2;
                    double splitRemainder = 0.0;
                    uint splitSp = startSp + engine.SimulateGain(midTick, startTick, ref splitRemainder);
                    splitSp += engine.SimulateGain(maxWhammyTick, midTick, ref splitRemainder);

                    double splitHalfBarTime = BaseEngine.CalculateStarPowerHalfBarTime(
                        sync, maxWhammyTick, splitSp, splitRemainder, TICKS_PER_HALF_BAR);

                    Assert.That(sync.TimeToTick(splitHalfBarTime), Is.EqualTo(expectedCrossingTick.Value),
                        $"multi-step: initialDeficit={initialDeficit}, midTick={midTick}, maxWhammyTick={maxWhammyTick}, sp={splitSp}, rem={splitRemainder}");
                }
            }
        }
    }

    [Test]
    public void HalfBarTime_AccountsForWhammyTickRemainder()
    {
        var sync = CreateDefaultSyncTrack();
        const uint maxWhammyTick = 154906;
        const uint simulatedSpAmount = 7683;

        // Same rounded SP amount (7683) at the same maxWhammyTick (154906) corresponds to
        // different crossing ticks depending on the carried remainder:
        //   r = -5/15 -> unrounded = 7682.6667 -> at 154904: 7680.5333 (rounds to 7681), at 154903: 7679.4667 (7679)
        //   r = -3/15 -> unrounded = 7682.8000 -> at 154903: 7679.6000 (rounds to 7680), at 154902: 7678.5333 (7679)
        double timeForNeg5 = BaseEngine.CalculateStarPowerHalfBarTime(
            sync, maxWhammyTick, simulatedSpAmount, -5.0 / 15.0, TICKS_PER_HALF_BAR);
        double timeForNeg3 = BaseEngine.CalculateStarPowerHalfBarTime(
            sync, maxWhammyTick, simulatedSpAmount, -3.0 / 15.0, TICKS_PER_HALF_BAR);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(sync.TimeToTick(timeForNeg5), Is.EqualTo(154904));
            Assert.That(sync.TimeToTick(timeForNeg3), Is.EqualTo(154903));
        }
    }

    [Test]
    public void WhammyActivation_ProducesIdenticalActivationTickAndScore_AcrossFrameRates()
    {
        // Build a chart with one SP phrase (a short SP sustain whose whammy gain leaves a
        // non-multiple-of-16 deficit before half-bar, ending the phrase to award 1/4 bar = 3840
        // SP ticks) followed by a long SP sustain. Whammying the second sustain crosses half a bar
        // on a tick with a negative remainder while Star Power input is held, activating SP
        // mid-sustain and rebasing the sustain on the activation tick.
        var sync = CreateDefaultSyncTrack();

        const uint firstStartTick = 480;
        const uint firstLengthTicks = 480;
        double firstStartTime = sync.TickToTime(firstStartTick);
        double firstEndTime = sync.TickToTime(firstStartTick + firstLengthTicks);

        var spPhraseNote = new GuitarNote(
            FiveFretGuitarFret.Green, GuitarNoteType.Strum, GuitarNoteFlags.None,
            NoteFlags.StarPower | NoteFlags.StarPowerStart | NoteFlags.StarPowerEnd,
            firstStartTime, firstEndTime - firstStartTime, firstStartTick, firstLengthTicks);

        const uint sustainStartTick = 1440;
        const uint sustainLengthTicks = 4800; // 10 beats, plenty to cross half bar and continue scoring
        double sustainStartTime = sync.TickToTime(sustainStartTick);
        double sustainLengthTime = sync.TickToTime(sustainStartTick + sustainLengthTicks) - sustainStartTime;

        var spSustainNote = new GuitarNote(
            FiveFretGuitarFret.Red, GuitarNoteType.Strum, GuitarNoteFlags.None,
            NoteFlags.StarPower | NoteFlags.StarPowerStart,
            sustainStartTime, sustainLengthTime, sustainStartTick, sustainLengthTicks);

        spPhraseNote.NextNote = spSustainNote;
        spSustainNote.PreviousNote = spPhraseNote;

        var inputs = new List<GameInput>
        {
            // Hit first SP sustain and pulse whammy so the whammy timer expires at +0.43s
            // (tick 893), leaving a 3451 SP deficit. The second sustain then crosses half-bar
            // at tick 4723 with an unrounded gain of 3450.6667 (negative remainder -5/15).
            new(firstStartTime - 0.02, (int) GuitarAction.GreenFret, true),
            new(firstStartTime, (int) GuitarAction.StrumDown, true),
            new(firstStartTime + 0.02, (int) GuitarAction.StrumDown, false),
            new(firstStartTime + 0.05, (int) GuitarAction.Whammy, 1.0f),
            new(firstStartTime + 0.18, (int) GuitarAction.Whammy, 1.0f),
            new(firstEndTime + 0.02, (int) GuitarAction.GreenFret, false),

            // Hit second SP sustain and hold fret + Star Power activation input
            new(sustainStartTime - 0.02, (int) GuitarAction.RedFret, true),
            new(sustainStartTime, (int) GuitarAction.StrumDown, true),
            new(sustainStartTime + 0.02, (int) GuitarAction.StrumDown, false),
            new(sustainStartTime + 0.05, (int) GuitarAction.StarPower, true),
        };

        // Keep whammy active across the entire sustain (pulse every 0.1s)
        double sustainEndTime = sync.TickToTime(sustainStartTick + sustainLengthTicks);
        for (double t = sustainStartTime + 0.05; t < sustainEndTime; t += 0.1)
        {
            inputs.Add(new GameInput(t, (int) GuitarAction.Whammy, 1.0f));
        }

        inputs.Add(new GameInput(sustainEndTime + 0.05, (int) GuitarAction.StarPower, false));
        inputs.Add(new GameInput(sustainEndTime + 0.05, (int) GuitarAction.RedFret, false));
        inputs.Sort((a, b) => a.Time.CompareTo(b.Time));

        double endTime = sustainEndTime + 0.5;
        int[] frameRates = [24, 30, 45, 60, 72, 75, 120, 144];

        uint? baselineActivationTick = null;
        int? baselineScore = null;

        foreach (int fps in frameRates)
        {
            // Recreate notes per run since engine mutates note hit/SP flags
            var n1 = spPhraseNote.Clone();
            var n2 = spSustainNote.Clone();
            n1.NextNote = n2;
            n2.PreviousNote = n1;

            var difficulty = new InstrumentDifficulty<GuitarNote>(
                Instrument.FiveFretGuitar, Difficulty.Expert, [n1, n2], new(), new());
            var engine = CreateEngine(difficulty, sync);

            int inputIdx = 0;
            double dt = 1.0 / fps;
            for (double frameTime = 0.0; frameTime <= endTime; frameTime += dt)
            {
                while (inputIdx < inputs.Count && inputs[inputIdx].Time <= frameTime)
                {
                    var input = inputs[inputIdx++];
                    engine.QueueInput(ref input);
                }

                engine.Update(frameTime);
            }

            Assert.That(engine.BaseStats.StarPowerActivationCount, Is.EqualTo(1),
                $"Expected SP activation at {fps} FPS");

            if (baselineActivationTick is null)
            {
                baselineActivationTick = engine.StarPowerTickActivationPosition;
                baselineScore = engine.EngineStats.TotalScore;
            }
            else
            {
                Assert.That(engine.StarPowerTickActivationPosition, Is.EqualTo(baselineActivationTick.Value),
                    $"Activation tick differed at {fps} FPS");
                Assert.That(engine.EngineStats.TotalScore, Is.EqualTo(baselineScore!.Value),
                    $"Total score differed at {fps} FPS");
            }
        }
    }
}
