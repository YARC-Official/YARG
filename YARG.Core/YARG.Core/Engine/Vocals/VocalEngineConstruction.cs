using System.Collections.Generic;
using YARG.Core.Chart;

namespace YARG.Core.Engine.Vocals
{
    public enum VocalEngineConsumer
    {
        Gameplay,
        Analyzer,
    }

    public sealed class VocalEngineConstruction
    {
        public VocalSessionDefinition Session { get; }
        public IReadOnlyList<VocalsPart> Parts { get; }
        public VocalsEngine Engine { get; }
        public InstrumentDifficulty<VocalNote> PrimaryTrack { get; }
        public InstrumentDifficulty<VocalNote> RegistrationTrack { get; }
        public int SelectedPartIndex { get; }
        public int RegistrationIndex { get; }

        internal VocalEngineConstruction(VocalSessionDefinition session, IReadOnlyList<VocalsPart> parts,
            VocalsEngine engine, InstrumentDifficulty<VocalNote> primaryTrack,
            InstrumentDifficulty<VocalNote> registrationTrack, int selectedPartIndex, int registrationIndex)
        {
            Session = session;
            Parts = parts;
            Engine = engine;
            PrimaryTrack = primaryTrack;
            RegistrationTrack = registrationTrack;
            SelectedPartIndex = selectedPartIndex;
            RegistrationIndex = registrationIndex;
        }
    }
}