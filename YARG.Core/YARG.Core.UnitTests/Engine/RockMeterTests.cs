using NUnit.Framework;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Drums.Engines;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Guitar.Engines;
using YARG.Core.Game;
using YARG.Core.Input;

namespace YARG.Core.UnitTests.Engine;

/// <summary>
/// Tests how drum note hits and misses move the rock meter.
/// </summary>
public class RockMeterTests : EngineTester
{
    private const double CHORD_TIME = 1.0;
    private const double PAST_CHORD_TIME = 2.0;

    [Test]
    public void MissedKickInPartiallyHitChord_DrainsRockMeter()
    {
        var (engine, container) = CreateDrumSetup(FourLaneDrumPad.Kick, FourLaneDrumPad.RedDrum);
        float startingHappiness = container.Happiness;

        HitPad(engine, CHORD_TIME, DrumsAction.RedDrum);
        engine.Update(PAST_CHORD_TIME);

        Assert.That(container.Happiness, Is.LessThan(startingHappiness));
    }

    [Test]
    public void FullyHitChord_RecoversTheSameRegardlessOfHitOrder()
    {
        var (kickFirstEngine, kickFirstContainer) = CreateDrumSetup(FourLaneDrumPad.Kick, FourLaneDrumPad.RedDrum);
        var (snareFirstEngine, snareFirstContainer) = CreateDrumSetup(FourLaneDrumPad.Kick, FourLaneDrumPad.RedDrum);
        float startingHappiness = kickFirstContainer.Happiness;

        HitPad(kickFirstEngine, CHORD_TIME, DrumsAction.Kick);
        HitPad(kickFirstEngine, CHORD_TIME, DrumsAction.RedDrum);
        HitPad(snareFirstEngine, CHORD_TIME, DrumsAction.RedDrum);
        HitPad(snareFirstEngine, CHORD_TIME, DrumsAction.Kick);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(kickFirstContainer.Happiness, Is.GreaterThan(startingHappiness));
            Assert.That(kickFirstContainer.Happiness, Is.EqualTo(snareFirstContainer.Happiness));
        }
    }

    [TestCase(2)]
    [TestCase(3)]
    public void FullyHitDrumChord_RecoversSameAsSingleNoteHit(int chordSize)
    {
        var (singleEngine, singleContainer) = CreateDrumSetup(FourLaneDrumPad.RedDrum);
        var chordPads = GetDrumPads(chordSize);
        var (chordEngine, chordContainer) = CreateDrumSetup(chordPads);

        HitPad(singleEngine, CHORD_TIME, DrumsAction.RedDrum);
        foreach (var pad in chordPads)
        {
            HitPad(chordEngine, CHORD_TIME, ToDrumsAction(pad));
        }

        Assert.That(chordContainer.Happiness, Is.EqualTo(singleContainer.Happiness).Within(1e-6f));
    }

    [TestCase(2)]
    [TestCase(3)]
    public void FullyMissedDrumChord_DrainsSameAsSingleNoteMiss(int chordSize)
    {
        var (singleEngine, singleContainer) = CreateDrumSetup(FourLaneDrumPad.RedDrum);
        var (chordEngine, chordContainer) = CreateDrumSetup(GetDrumPads(chordSize));

        singleEngine.Update(PAST_CHORD_TIME);
        chordEngine.Update(PAST_CHORD_TIME);

        Assert.That(chordContainer.Happiness, Is.EqualTo(singleContainer.Happiness).Within(1e-6f));
    }

    [Test]
    public void PartialDrumMiss_DrainsLessThanFullMiss()
    {
        var (partialEngine, partialContainer) = CreateDrumSetup(FourLaneDrumPad.Kick, FourLaneDrumPad.RedDrum);
        var (fullMissEngine, fullMissContainer) = CreateDrumSetup(FourLaneDrumPad.Kick, FourLaneDrumPad.RedDrum);
        float startingHappiness = partialContainer.Happiness;

        HitPad(partialEngine, CHORD_TIME, DrumsAction.RedDrum);
        partialEngine.Update(PAST_CHORD_TIME);
        fullMissEngine.Update(PAST_CHORD_TIME);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(partialContainer.Happiness, Is.LessThan(startingHappiness));
            Assert.That(partialContainer.Happiness, Is.GreaterThan(fullMissContainer.Happiness));
        }
    }

    [Test]
    public void GuitarChord_DoesNotScaleDownHitOrMiss()
    {
        var (singleHitEngine, singleHitContainer) = CreateGuitarSetup(FiveFretGuitarFret.Green);
        var (chordHitEngine, chordHitContainer) = CreateGuitarSetup(FiveFretGuitarFret.Green, FiveFretGuitarFret.Red);

        HitGuitarChord(singleHitEngine, CHORD_TIME, GuitarAction.GreenFret);
        HitGuitarChord(chordHitEngine, CHORD_TIME, GuitarAction.GreenFret, GuitarAction.RedFret);

        var (singleMissEngine, singleMissContainer) = CreateGuitarSetup(FiveFretGuitarFret.Green);
        var (chordMissEngine, chordMissContainer) = CreateGuitarSetup(FiveFretGuitarFret.Green, FiveFretGuitarFret.Red);

        singleMissEngine.Update(PAST_CHORD_TIME);
        chordMissEngine.Update(PAST_CHORD_TIME);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(chordHitContainer.Happiness, Is.EqualTo(singleHitContainer.Happiness).Within(1e-6f));
            Assert.That(chordMissContainer.Happiness, Is.EqualTo(singleMissContainer.Happiness).Within(1e-6f));
        }
    }

    private static FourLaneDrumPad[] GetDrumPads(int chordSize)
    {
        return chordSize switch
        {
            2 => new[] { FourLaneDrumPad.Kick, FourLaneDrumPad.RedDrum },
            3 => new[] { FourLaneDrumPad.Kick, FourLaneDrumPad.RedDrum, FourLaneDrumPad.GreenCymbal },
            _ => throw new System.ArgumentOutOfRangeException(nameof(chordSize))
        };
    }

    private static DrumsAction ToDrumsAction(FourLaneDrumPad pad)
    {
        return pad switch
        {
            FourLaneDrumPad.Kick => DrumsAction.Kick,
            FourLaneDrumPad.RedDrum => DrumsAction.RedDrum,
            FourLaneDrumPad.GreenCymbal => DrumsAction.GreenCymbal,
            _ => throw new System.ArgumentOutOfRangeException(nameof(pad))
        };
    }

    private static (YargDrumsEngine Engine, EngineManager.EngineContainer Container) CreateDrumSetup(
        params FourLaneDrumPad[] pads)
    {
        var parent = new DrumNote(pads[0], DrumNoteType.Neutral, DrumNoteFlags.None,
            NoteFlags.None, CHORD_TIME, 480);
        for (int i = 1; i < pads.Length; i++)
        {
            parent.AddChildNote(new DrumNote(pads[i], DrumNoteType.Neutral, DrumNoteFlags.None,
                NoteFlags.None, CHORD_TIME, 480));
        }

        var notes = new InstrumentDifficulty<DrumNote>(Instrument.ProDrums, Difficulty.Expert,
            new List<DrumNote> { parent }, new(), new());
        var syncTrack = new SyncTrack(480);
        syncTrack.Tempos.Add(new TempoChange(120, 0, 0));
        var engineParams = new DrumsEngineParameters(
            new HitWindowSettings(0.1, 0.1, 1.0, false, 0, 1.0, 1.0, 0.15, 0.25),
            4,
            StarMultiplierThresholds,
            SoloBonusStarMultiplierThresholds,
            DrumsEngineParameters.DrumMode.ProFourLane,
            false,
            true);
        var engine = new YargDrumsEngine(notes, syncTrack, engineParams, false, false);

        var manager = new EngineManager();
        var chart = new SongChart(480);
        var container = manager.Register(engine, notes, chart, RockMeterPreset.Normal);
        manager.InitializeHappiness(false);

        return (engine, container);
    }

    private static (YargFiveFretGuitarEngine Engine, EngineManager.EngineContainer Container) CreateGuitarSetup(
        params FiveFretGuitarFret[] frets)
    {
        var parent = new GuitarNote(frets[0], GuitarNoteType.Strum, GuitarNoteFlags.None,
            NoteFlags.None, CHORD_TIME, 0, 480, 0);
        for (int i = 1; i < frets.Length; i++)
        {
            parent.AddChildNote(new GuitarNote(frets[i], GuitarNoteType.Strum, GuitarNoteFlags.None,
                NoteFlags.None, CHORD_TIME, 0, 480, 0));
        }

        var notes = new InstrumentDifficulty<GuitarNote>(Instrument.FiveFretGuitar, Difficulty.Expert,
            new List<GuitarNote> { parent }, new(), new());
        var syncTrack = new SyncTrack(480);
        syncTrack.Tempos.Add(new TempoChange(120, 0, 0));
        var engineParams = new GuitarEngineParameters(
            hitWindow: new HitWindowSettings(0.1, 0.1, 1.0, false, 0, 1.0, 1.0, 0.15, 0.25),
            maxMultiplier: 4,
            spWhammyBuffer: 0.05,
            sustainDropLeniency: 0.05,
            starMultiplierThresholds: StarMultiplierThresholds,
            soloBonusStarMultiplierThresholds: SoloBonusStarMultiplierThresholds,
            hopoLeniency: 0.05,
            strumLeniency: 0.05,
            strumLeniencySmall: 0.05,
            infiniteFrontEnd: false,
            antiGhosting: true,
            soloTaps: false,
            noStarPowerOverlap: false,
            enableLanes: true);
        var engine = new YargFiveFretGuitarEngine(notes, syncTrack, engineParams, false);

        var manager = new EngineManager();
        var chart = new SongChart(480);
        var container = manager.Register(engine, notes, chart, RockMeterPreset.Normal);
        manager.InitializeHappiness(false);

        return (engine, container);
    }

    private static void HitPad(YargDrumsEngine engine, double time, DrumsAction action)
    {
        var input = GameInput.Create(time, action, 1.0f);
        engine.QueueInput(ref input);
        engine.Update(time);
    }

    private static void HitGuitarChord(YargFiveFretGuitarEngine engine, double time, params GuitarAction[] frets)
    {
        foreach (var fret in frets)
        {
            var fretInput = GameInput.Create(time, fret, true);
            engine.QueueInput(ref fretInput);
        }

        var strumInput = GameInput.Create(time, GuitarAction.StrumDown, true);
        engine.QueueInput(ref strumInput);
        engine.Update(time);
    }
}
