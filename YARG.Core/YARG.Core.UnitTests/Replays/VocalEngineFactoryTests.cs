using NUnit.Framework;
using YARG.Core.Chart;
using YARG.Core.Engine.Vocals;
using YARG.Core.Engine.Vocals.Engines;
using YARG.Core.Replays;
using YARG.Core.Input;
using YARG.Core.Engine;
using YARG.Core.UnitTests.Engine;

namespace YARG.Core.UnitTests.Replays;

public class VocalEngineFactoryTests
{
    [Test]
    public void RawFormat20IdentityControlsScoringAndRegistration()
    {
        var chart = MakeChart();
        var (result, info, data) = ReplayIO.TryDeserialize(
            VocalReplayCodecCompatibilityTests.FixturePath("v20-identities.replay"), default);
        Assert.That(result, Is.EqualTo(ReplayReadResult.Valid));

        for (int index = 0; index < data.Frames.Length; index++)
        {
            var frame = data.Frames[index];
            var descriptor = VocalReplaySessionResolver.Resolve(chart, info, frame);
            Assert.That(descriptor.EffectiveSelection, Is.EqualTo(new[]
            {
                VocalChartSelection.Solo, VocalChartSelection.Harm3, VocalChartSelection.Harmonies,
                VocalChartSelection.Solo, VocalChartSelection.Harmonies, VocalChartSelection.Harmonies,
            }[index]));
            Assert.That(descriptor.MicCount, Is.EqualTo(new[] { 1, 1, 1, 1, 3, 7 }[index]));
            var parameters = (VocalsEngineParameters) frame.EngineParameters;
            var gameplay = VocalEngineFactory.Create(chart, frame.Profile, descriptor, parameters, VocalEngineConsumer.Gameplay);
            var analyzer = VocalEngineFactory.Create(chart, frame.Profile, descriptor, parameters, VocalEngineConsumer.Analyzer);

            Assert.That(gameplay.Engine, index <= 1 ? Is.TypeOf<YargVocalsEngine>() : Is.TypeOf<PartyVocalsCoordinatorEngine>());
            Assert.That(gameplay.RegistrationIndex, Is.EqualTo(index == 1 ? 2 : 0));
            Assert.That(gameplay.SelectedPartIndex, Is.EqualTo(index == 1 ? 2 : 0));
            Assert.That(analyzer.RegistrationIndex, Is.Zero);
            Assert.That(gameplay.Session.ScoreInstrument, Is.EqualTo(frame.Profile.CurrentInstrument));
            if (index == 2)
            {
                Assert.That(gameplay.RegistrationTrack, Is.SameAs(gameplay.PrimaryTrack));
            }
            if (index >= 3)
            {
                Assert.That(gameplay.RegistrationTrack, Is.Not.SameAs(gameplay.PrimaryTrack));
            }
        }
    }

    [Test]
    public void ReplayEngineSpeedChangesCannotModifyRecordedParameters()
    {
        var (result, info, data) = ReplayIO.TryDeserialize(
            VocalReplayCodecCompatibilityTests.FixturePath("v12-harm2.replay"), default);
        Assert.That(result, Is.EqualTo(ReplayReadResult.Valid));
        var chart = MakeChart();
        var frame = data.Frames.Single();
        var parameters = (VocalsEngineParameters) frame.EngineParameters;
        var descriptor = VocalReplaySessionResolver.Resolve(chart, info, frame);
        var construction = VocalEngineFactory.Create(chart, frame.Profile, descriptor, parameters,
            VocalEngineConsumer.Gameplay);

        construction.Engine.SetSpeed(0.5);
        Assert.That(parameters.SongSpeed, Is.EqualTo(0.875));
        Assert.That(parameters.HitWindow.Scale, Is.EqualTo(1));
        Assert.That(frame.Profile.HarmonyIndex, Is.EqualTo(1));
    }

    [Test]
    public void MissingOneAdjacentStarPowerPhraseDoesNotStripTheNext()
    {
        var chart = MakeChart();
        var phrases = chart.Vocals.Parts[0].NotePhrases;
        phrases.Clear();
        for (uint phrase = 0; phrase < 2; phrase++)
        {
            uint tick = phrase * 960;
            // Loaded vocal scoring flags contain StarPower without start/end markers.
            var parent = new VocalNote(NoteFlags.StarPower, false, phrase, 1, tick, 960);
            parent.AddChildNote(new VocalNote(60, 0, VocalNoteType.Lyric, phrase, 0.5, tick, 480));
            phrases.Add(new VocalsPhrase(phrase, 1, tick, 960, parent, new()));
        }

        var (result, info, data) = ReplayIO.TryDeserialize(
            VocalReplayCodecCompatibilityTests.FixturePath("v9-solo.replay"), default);
        Assert.That(result, Is.EqualTo(ReplayReadResult.Valid));
        var frame = data.Frames.Single();
        var descriptor = VocalReplaySessionResolver.Resolve(chart, info, frame);
        var parameters = new VocalsEngineParameters(new HitWindowSettings(0.1, 0.1, 1, false, 0, 1, 1, 0, 0),
            4, VocalsEngineTests.StarMultiplierThresholds, VocalsEngineTests.SoloBonusStarMultiplierThresholds,
            1.5f, 0.5f, 0.75, 60, false, 1000) { SongSpeed = 1 };
        var construction = VocalEngineFactory.Create(chart, frame.Profile, descriptor, parameters, VocalEngineConsumer.Analyzer);
        var inputs = Enumerable.Range(1, 30)
            .Select(index => new GameInput(1 + index / 60d, (int) VocalsAction.Pitch, 60f)).ToArray();
        var updateTimes = Enumerable.Range(-60, 211).Select(index => index / 60d).ToArray();

        var snapshot = VocalGoldenTestSupport.Run(chart, new[]
        {
            new VocalGoldenTestSupport.Session(construction.Engine, construction.RegistrationTrack,
                construction.RegistrationIndex, YARG.Core.Game.RockMeterPreset.Normal, inputs),
        }, updateTimes);
        var stats = snapshot.GetProperty("Players")[0].GetProperty("Stats");
        Assert.That(stats.GetProperty("StarPowerPhrasesHit").GetInt32(), Is.EqualTo(1));
    }

    private static SongChart MakeChart()
    {
        var chart = new SongChart(480);
        chart.SyncTrack.Tempos.Add(new TempoChange(120, 0, 0));
        chart.SyncTrack.TimeSignatures.Add(new TimeSignatureChange(4, 4, 0, 0, 0, 0, 0, 0));
        chart.Vocals.Parts.Add(MakePart(false, 0));
        for (int index = 0; index < 3; index++)
        {
            chart.Harmony.Parts.Add(MakePart(true, index));
        }
        return chart;
    }

    private static VocalsPart MakePart(bool harmony, int index)
    {
        var parent = new VocalNote(NoteFlags.None, false, 0, 1, 0, 960);
        parent.AddChildNote(new VocalNote(60 + index, index, VocalNoteType.Lyric, 0, 0.5, 0, 480));
        return new VocalsPart(harmony, new() { new VocalsPhrase(0, 1, 0, 960, parent, new()) },
            new(), new(), new(), new());
    }
}