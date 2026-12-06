namespace YARG.Venue.Instruments
{
    /// <summary>
    /// Marker component for an instrument that needs exactly one contact point: a microphone in a hand
    /// (<see cref="InstrumentMountKind.HandheldHand"/>), a microphone stand, a drum seat or a keys stand
    /// (<see cref="InstrumentMountKind.StageFixed"/>).
    /// <para>
    /// It adds no fields of its own - <see cref="InstrumentAnchors.MountKind"/> carries the behaviour, and
    /// <see cref="InstrumentAnchors.MountPoint"/> carries the grip. It exists because <see cref="InstrumentAnchors"/> is
    /// abstract, and so the authoring tool has a concrete type to add when bootstrapping something that has no
    /// fretboard. Instruments that need more markers later (a drum kit's seat and sticks) get their own subclass; the
    /// authoring tool only cares that they are not <see cref="GuitarInstrumentAnchors"/>.
    /// </para>
    /// </summary>
    public class SingleMountInstrumentAnchors : InstrumentAnchors
    {
    }
}
