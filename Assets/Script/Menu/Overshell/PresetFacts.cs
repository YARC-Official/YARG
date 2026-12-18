using System;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// One pickable preset (engine, note theme, or highway) as the settings screens list it.
    /// Built-ins come first, then customs, in container order.
    /// </summary>
    internal sealed class PresetFacts
    {
        public readonly Guid Id;
        public readonly string Name;
        public readonly PresetKind Kind;
        public readonly bool IsBuiltIn;

        public PresetFacts(Guid id, string name, PresetKind kind, bool isBuiltIn)
        {
            Id = id;
            Name = name;
            Kind = kind;
            IsBuiltIn = isBuiltIn;
        }
    }

    internal enum PresetKind
    {
        EnginePreset,
        NoteTheme,
        HighwayPreset,
    }
}
