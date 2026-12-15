using System.Collections.Generic;
using YARG.Core;
using YARG.Core.Game;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The song options one card collected for its instrument: the difficulties and modifiers it
    /// can choose from, the excusable modifier subset, the song's instrument set, and a version
    /// that increments every time options are replaced whole.
    /// </summary>
    internal sealed class CardOptions
    {
        public List<Difficulty> Difficulties { get; } = new();
        public List<Modifier> Modifiers { get; } = new();
        public Modifier ExcusableModifiers { get; set; }
        public IReadOnlyList<Instrument> SongInstruments { get; set; } = new Instrument[0];
        public int Version { get; internal set; }
    }
}
