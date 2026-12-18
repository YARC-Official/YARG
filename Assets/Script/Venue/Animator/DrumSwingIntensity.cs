using System.Collections.Generic;
using YARG.Core.Chart.Events;
using CharacterStateType = YARG.Core.Chart.Events.CharacterState.CharacterStateType;

namespace YARG.Venue
{
    /// <summary>
    /// How far the drummer's sticks and the cymbals swing at each time in a song: further in its intense sections, and
    /// less in mellow ones.
    /// </summary>
    public sealed class DrumSwingIntensity
    {
        private const float MELLOW_SWING_SIZE = 0.7f;

        private readonly IReadOnlyList<CharacterState> _characterStates;

        private int _nextStateIndex;

        public DrumSwingIntensity(IReadOnlyList<CharacterState> characterStates)
        {
            _characterStates = characterStates;
        }

        /// <returns>The size of a swing as a multiple of the one in the venue's animations.</returns>
        public float GetSwingSize(double time, float intenseSwingSize) => GetCharacterState(time) switch
        {
            CharacterStateType.Intense => intenseSwingSize,
            CharacterStateType.Mellow  => MELLOW_SWING_SIZE,
            _                          => 1f,
        };

        private CharacterStateType GetCharacterState(double time)
        {
            while (_nextStateIndex < _characterStates.Count && _characterStates[_nextStateIndex].Time <= time)
            {
                _nextStateIndex++;
            }

            while (_nextStateIndex > 0 && _characterStates[_nextStateIndex - 1].Time > time)
            {
                _nextStateIndex--;
            }

            return _nextStateIndex > 0 ? _characterStates[_nextStateIndex - 1].Type : CharacterStateType.Play;
        }
    }
}
