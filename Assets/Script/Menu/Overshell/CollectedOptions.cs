using System.Collections.Generic;
using YARG.Core;
using YARG.Core.Game;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The song options one card collected for its instrument: the difficulties and modifiers it can
    /// choose from, the excusable subset, and a version that bumps every time options are replaced.
    /// </summary>
    internal sealed class CollectedOptions
    {
        public List<Difficulty> Difficulties { get; } = new();

        public List<Modifier> Modifiers { get; } = new();

        public Modifier ExcusableModifiers { get; set; }

        public int Version { get; internal set; }
    }
}
