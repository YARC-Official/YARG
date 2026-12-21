using NUnit.Framework;
using YARG.Core.Chart;
using YARG.Core.Engine.Vocals;

namespace YARG.Core.UnitTests.Game;

public class VocalSessionDefinitionTests
{
    [TestCase(VocalChartSelection.Solo, Instrument.Vocals, 1)]
    [TestCase(VocalChartSelection.Harmonies, Instrument.Harmony, 7)]
    [TestCase(VocalChartSelection.Harm1, Instrument.Harmony, 1)]
    [TestCase(VocalChartSelection.Harm2, Instrument.Harmony, 5)]
    [TestCase(VocalChartSelection.Harm3, Instrument.Harmony, 7)]
    public void ChartSelectionDoesNotLimitMicrophoneCount(VocalChartSelection chart, Instrument source, int micCount)
    {
        var session = new VocalSessionDefinition(chart, chart, micCount);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(session.EffectiveSelection, Is.EqualTo(chart));
            Assert.That(session.SourceInstrument, Is.EqualTo(source));
            Assert.That(session.MicCount, Is.EqualTo(micCount));
            Assert.That(session.ScoreInstrument, Is.EqualTo(Instrument.PartyVocals));
        }
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(8)]
    public void InvalidCountIsRejectedBeforeEngineConstruction(int count)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new VocalSessionDefinition(VocalChartSelection.Harmonies, VocalChartSelection.Harmonies, count));
    }

    [Test]
    public void InvalidSelectionAndReverseFallbackAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new VocalSessionDefinition((VocalChartSelection) 255, VocalChartSelection.Solo, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new VocalSessionDefinition(VocalChartSelection.Solo, (VocalChartSelection) 255, 1));
        Assert.Throws<ArgumentException>(() =>
            new VocalSessionDefinition(VocalChartSelection.Solo, VocalChartSelection.Harmonies, 1));
    }

    [Test]
    public void SoloFallbackPreservesRequestedHarmonies()
    {
        var session = new VocalSessionDefinition(VocalChartSelection.Harmonies, VocalChartSelection.Solo, 2);
        Assert.That(session.RequestedSelection, Is.EqualTo(VocalChartSelection.Harmonies));
        Assert.That(session.EffectiveSelection, Is.EqualTo(VocalChartSelection.Solo));
        Assert.That(session.SourceInstrument, Is.EqualTo(Instrument.Vocals));
    }
}