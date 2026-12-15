using System.Collections.Generic;
using YARG.Core;
using YARG.Core.Game;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The song options one card collected for its instrument: the difficulties and modifiers it
    /// can choose from, and the modifiers allowed to stay active even though they are not possible.
    /// </summary>
    internal sealed class CardOptions
    {
        public CardOptions()
        {
        }

        public CardOptions(List<Difficulty> difficulties, List<Modifier> modifiers, Modifier excusableModifiers)
        {
            Difficulties = difficulties;
            Modifiers = modifiers;
            ExcusableModifiers = excusableModifiers;
        }

        public IReadOnlyList<Difficulty> Difficulties { get; } = new List<Difficulty>();
        public IReadOnlyList<Modifier> Modifiers { get; } = new List<Modifier>();
        public Modifier ExcusableModifiers { get; }
    }
}
