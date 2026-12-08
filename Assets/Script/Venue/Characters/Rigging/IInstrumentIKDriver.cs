using System;
using YARG.Core.Chart;
using YARG.Venue.Instruments;
using AnimationStateType = YARG.Venue.Characters.VenueCharacter.AnimationStateType;
using AnimationType = YARG.Core.Chart.AnimationEvent.AnimationType;

namespace YARG.Venue.Characters.Rigging
{
    /// <summary>
    /// Per-role procedural IK driver. Receives chart/animation events from <see cref="VenueCharacter"/>
    /// regardless of whether the character's AnimatorController has matching states.
    /// </summary>
    public interface IInstrumentIKDriver : IDisposable
    {
        void Initialize(VenueCharacter character, CharacterRigController rig, InstrumentAnchors anchors);
        void OnGenericStateChanged(AnimationStateType state);
        void OnLeftHandPositionChanged(int fretIndex1To20);
        void OnGuitarNote(GuitarNote note, bool isStrumUp);
        void OnDrumEvent(AnimationType drumType, double impactSongTime, float duration);
        void OnKeysNote(int midiPitch, bool isChord, float duration);
        void Tick(float deltaTime, double songTime);
        void Reset();
    }

    /// <summary>
    /// No-op base so role drivers only override what they need.
    /// </summary>
    public abstract class InstrumentIKDriverBase : IInstrumentIKDriver
    {
        protected VenueCharacter        Character { get; private set; }
        protected CharacterRigController Rig       { get; private set; }
        protected InstrumentAnchors     Anchors   { get; private set; }

        public virtual void Initialize(VenueCharacter character, CharacterRigController rig, InstrumentAnchors anchors)
        {
            Character = character;
            Rig = rig;
            Anchors = anchors;
        }

        public virtual void OnGenericStateChanged(AnimationStateType state)
        {
        }

        public virtual void OnLeftHandPositionChanged(int fretIndex1To20)
        {
        }

        public virtual void OnGuitarNote(GuitarNote note, bool isStrumUp)
        {
        }

        public virtual void OnDrumEvent(AnimationType drumType, double impactSongTime, float duration)
        {
        }

        public virtual void OnKeysNote(int midiPitch, bool isChord, float duration)
        {
        }

        public virtual void Tick(float deltaTime, double songTime)
        {
        }

        public virtual void Reset()
        {
        }

        public virtual void Dispose()
        {
        }
    }
}
