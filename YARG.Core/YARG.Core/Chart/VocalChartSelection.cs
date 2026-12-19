using System;

namespace YARG.Core.Chart
{
    /// <summary>
    /// Selects the chart parts eligible for scoring, independently of the microphone roster.
    /// The live picker offers Harmonies and Solo.
    /// </summary>
    public enum VocalChartSelection : byte
    {
        Harmonies = 0,
        Solo = 1,
        Harm1 = 2,
        Harm2 = 3,
        Harm3 = 4,
    }

    public static class VocalChartSelectionExtensions
    {
        public static Instrument ToSourceInstrument(this VocalChartSelection selection)
        {
            return selection switch
            {
                VocalChartSelection.Solo => Instrument.Vocals,
                VocalChartSelection.Harmonies or VocalChartSelection.Harm1 or
                    VocalChartSelection.Harm2 or VocalChartSelection.Harm3 => Instrument.Harmony,
                _ => throw new ArgumentOutOfRangeException(nameof(selection)),
            };
        }

        public static int? GetHarmonyPartIndex(this VocalChartSelection selection)
        {
            return selection switch
            {
                VocalChartSelection.Harm1 => 0,
                VocalChartSelection.Harm2 => 1,
                VocalChartSelection.Harm3 => 2,
                VocalChartSelection.Harmonies or VocalChartSelection.Solo => null,
                _ => throw new ArgumentOutOfRangeException(nameof(selection)),
            };
        }
    }
}