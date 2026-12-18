using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Core.Chart.Events;
using CharacterStateType = YARG.Core.Chart.Events.CharacterState.CharacterStateType;

namespace YARG.Venue
{
    /// <summary>
    /// Makes the cymbals of a venue's drum kit follow their animations like a weight on a spring, so that they keep
    /// rocking for a while after a hit. They swing further in the intense sections of a song, and less in mellow ones.
    /// </summary>
    public sealed class CymbalSwing
    {
        // The venues' rides swing about a third as far as their crashes
        private static readonly Dictionary<string, (float IntenseSwingSize, float LargestAngle)> _swingsByName = new()
        {
            { "Crash1", (1.7f, 60f) },
            { "Crash2", (1.7f, 60f) },
            { "Ride", (2f, 30f) },
        };

        private const float MELLOW_SWING_SIZE = 0.7f;

        // How often a cymbal rocks back and forth, and the seconds in which it loses about two thirds of its swing. At
        // this rate the first swing is as large as in the venues' animations.
        private const float SWINGS_PER_SECOND = 3f;
        private const float SETTLE_TIME = 0.4f;

        // The spring overshoots when it moves in larger steps than this, and does not catch up after a long freeze
        private const float LONGEST_STEP = 1f / 120f;
        private const float LONGEST_FRAME = 0.1f;

        private class Cymbal
        {
            public Transform  Transform;
            public Quaternion RestRotation;
            public Quaternion AnimatedRotation;
            public Quaternion SwungRotation;
            public float      IntenseSwingSize;
            public float      LargestAngle;

            // The axis of the rotation from rest, as long as its angle in degrees
            public Vector3 Swing;
            public Vector3 SwingVelocity;
        }

        private readonly Cymbal[]                      _cymbals;
        private readonly IReadOnlyList<CharacterState> _characterStates;

        public CymbalSwing(Animator drumKit, IReadOnlyList<CharacterState> characterStates)
        {
            _characterStates = characterStates;
            _cymbals = drumKit.GetComponentsInChildren<Transform>()
                .Where(bone => _swingsByName.ContainsKey(bone.name))
                .Select(bone => new Cymbal
                {
                    Transform = bone,
                    RestRotation = bone.localRotation,
                    AnimatedRotation = bone.localRotation,
                    SwungRotation = bone.localRotation,
                    IntenseSwingSize = _swingsByName[bone.name].IntenseSwingSize,
                    LargestAngle = _swingsByName[bone.name].LargestAngle,
                })
                .ToArray();
        }

        /// <summary>
        /// Has to run after the animator has moved the cymbals.
        /// </summary>
        public void MoveCymbals(double visualTime, float deltaTime)
        {
            var state = GetCharacterState(visualTime);
            foreach (var cymbal in _cymbals)
            {
                // The animator does not move the cymbals while it is culled, and their own swing is not its animation
                if (cymbal.Transform.localRotation != cymbal.SwungRotation)
                {
                    cymbal.AnimatedRotation = cymbal.Transform.localRotation;
                }

                MoveSwing(cymbal, GetAnimatedSwing(cymbal) * GetSwingSize(cymbal, state), deltaTime);

                float angle = cymbal.Swing.magnitude;
                cymbal.SwungRotation = cymbal.RestRotation * Quaternion.AngleAxis(
                    cymbal.LargestAngle * (float) System.Math.Tanh(angle / cymbal.LargestAngle), cymbal.Swing);
                cymbal.Transform.localRotation = cymbal.SwungRotation;
            }
        }

        private CharacterStateType GetCharacterState(double visualTime)
        {
            var currentState = CharacterStateType.Play;
            foreach (var state in _characterStates)
            {
                if (state.Time > visualTime)
                {
                    break;
                }

                currentState = state.Type;
            }

            return currentState;
        }

        private static Vector3 GetAnimatedSwing(Cymbal cymbal)
        {
            var rotation = Quaternion.Inverse(cymbal.RestRotation) * cymbal.AnimatedRotation;
            rotation.ToAngleAxis(out float angle, out var axis);
            return axis * Mathf.DeltaAngle(0f, angle);
        }

        private static float GetSwingSize(Cymbal cymbal, CharacterStateType state) => state switch
        {
            CharacterStateType.Intense => cymbal.IntenseSwingSize,
            CharacterStateType.Mellow  => MELLOW_SWING_SIZE,
            _                          => 1f,
        };

        private static void MoveSwing(Cymbal cymbal, Vector3 animatedSwing, float deltaTime)
        {
            const float ANGULAR_FREQUENCY = 2f * Mathf.PI * SWINGS_PER_SECOND;

            float frameTime = Mathf.Min(deltaTime, LONGEST_FRAME);
            int steps = Mathf.CeilToInt(frameTime / LONGEST_STEP);
            float stepTime = steps > 0 ? frameTime / steps : 0f;
            for (int i = 0; i < steps; i++)
            {
                var acceleration = ANGULAR_FREQUENCY * ANGULAR_FREQUENCY * (animatedSwing - cymbal.Swing) -
                    2f / SETTLE_TIME * cymbal.SwingVelocity;
                cymbal.SwingVelocity += acceleration * stepTime;
                cymbal.Swing += cymbal.SwingVelocity * stepTime;
            }
        }
    }
}
