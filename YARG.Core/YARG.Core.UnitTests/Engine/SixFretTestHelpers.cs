using YARG.Core.Chart;
using YARG.Core.Input;

namespace YARG.Core.UnitTests.Engine;

/// <summary>
/// Note and input helpers shared by the six-fret engine tests.
/// </summary>
internal static class SixFretTestHelpers
{
    /// <summary>
    /// Converts fret buttons into an int button mask.
    /// </summary>
    public static int Mask(params GuitarAction[] frets)
    {
        var mask = 0;
        foreach (var fret in frets)
        {
            mask |= 1 << (int) fret;
        }

        return mask;
    }

    /// <summary>
    /// Links each note to its neighbours, the way the chart loader does.
    /// </summary>
    public static void LinkNotes(params GuitarNote[] notes)
    {
        for (int i = 0; i < notes.Length; i++)
        {
            if (i > 0)
            {
                notes[i].PreviousNote = notes[i - 1];
            }

            if (i < notes.Length - 1)
            {
                notes[i].NextNote = notes[i + 1];
            }
        }
    }
}
