using UnityEngine;
using YARG.Core.Chart;
using YARG.Core.Engine.Vocals;
using YARG.Helpers;

namespace YARG.Gameplay.Player
{
    public sealed class VocalNeedleView
    {
        private const float POSITION_LERP = 30f;
        private const float APPEAR_SNAP_MULTIPLIER = 10f;
        private const float ROTATION_LERP = 25f;
        private const float MAX_ROTATION = 12f;
        private const float OUTLINE_WIDTH = 7f;
        private static readonly int OutlineWidthID = Shader.PropertyToID("_OutlineWidth");
        private static readonly int OutlineColorID = Shader.PropertyToID("_OutlineColor");

        private readonly Transform _positionRoot;
        private readonly GameObject _visualContainer;
        private readonly MeshRenderer _renderer;
        private readonly Transform _needleTransform;
        private readonly ParticleGroup _particles;
        private readonly ParticleSystem[] _particleSystems;
        private readonly MaterialPropertyBlock _properties = new();
        private readonly Vector3 _initialPosition;
        private readonly Quaternion _initialRotation;
        private Color _color;
        private bool _hasFeedback;
        private bool _outlined;

        public VocalNeedleView(Transform positionRoot, GameObject visualContainer, MeshRenderer renderer,
            Transform needleTransform, ParticleGroup particles, Color color)
        {
            _positionRoot = positionRoot;
            _visualContainer = visualContainer;
            _renderer = renderer;
            _needleTransform = needleTransform;
            _particles = particles;
            _particleSystems = particles.GetComponentsInChildren<ParticleSystem>(true);
            _initialPosition = positionRoot.localPosition;
            _initialRotation = needleTransform.localRotation;
            renderer.GetPropertyBlock(_properties);
            _color = color;
            Reset();
        }

        /// <param name="unpitched">The voice has no pitch, so the needle sits at the bottom of the track.</param>
        public void Update(VocalNote target, float pitch, bool unpitched, bool singing, bool hitting, Color color,
            GameManager gameManager, VocalsEngineParameters parameters, bool hide)
        {
            if (!singing || hide)
            {
                Stop();
                return;
            }

            float positionRate = POSITION_LERP;
            if (!_visualContainer.activeSelf)
            {
                _visualContainer.SetActive(true);
                positionRate *= APPEAR_SNAP_MULTIPLIER;
            }

            float targetPitch = target?.PitchAtSongTime(gameManager.VisualTime) ?? -1f;
            float rotation = 0f;
            bool onNote = target != null && hitting;
            SetFeedback(onNote && !gameManager.Rewinding, color);

            if (onNote)
            {
                if (!target.IsNonPitched)
                {
                    var (distance, _) = PitchDistance(targetPitch, pitch);
                    float deadZone = parameters.PitchWindowPerfect / 2;
                    float adjusted = distance >= 0 ? Mathf.Max(0, distance - deadZone) : Mathf.Min(0, distance + deadZone);
                    float window = parameters.PitchWindow - deadZone;
                    rotation = window > 0 ? Mathf.Clamp(adjusted / window, -1, 1) * MAX_ROTATION : 0;
                    pitch = targetPitch;
                }
                else
                {
                    pitch += 12f;
                }
            }
            else if (target != null && !target.IsNonPitched)
            {
                var (_, octaveShift) = PitchDistance(targetPitch, pitch);
                pitch = pitch % 12f + 12f * ((int) (targetPitch / 12f) + octaveShift);
            }
            else
            {
                pitch += 12f;
            }

            float targetZ = unpitched ? gameManager.VocalTrack.BottomPosition : gameManager.VocalTrack.GetPosForPitch(pitch);
            var position = _positionRoot.localPosition;
            position.z = Mathf.Lerp(position.z, targetZ, Time.deltaTime * positionRate);
            _positionRoot.localPosition = position;
            _needleTransform.rotation = Quaternion.Lerp(_needleTransform.rotation,
                Quaternion.Euler(0, rotation + 90f, 0), Time.deltaTime * ROTATION_LERP);
        }

        private void SetFeedback(bool enabled, Color color)
        {
            if (enabled) _particles.Play();
            else _particles.Stop();

            if (_hasFeedback && _color == color && _outlined == enabled) return;
            _properties.SetFloat(OutlineWidthID, enabled ? OUTLINE_WIDTH : 0);
            _properties.SetColor(OutlineColorID, color);
            _renderer.SetPropertyBlock(_properties);
            foreach (var system in _particleSystems)
            {
                var main = system.main;
                main.startColor = color;
            }
            _color = color;
            _hasFeedback = true;
            _outlined = enabled;
        }

        public void Stop()
        {
            SetFeedback(false, _color);
            _visualContainer.SetActive(false);
        }

        public void Reset()
        {
            Stop();
            foreach (var system in _particleSystems) system.Clear();
            _positionRoot.localPosition = _initialPosition;
            _needleTransform.localRotation = _initialRotation;
        }

        private static (float Distance, int OctaveShift) PitchDistance(float target, float other)
        {
            target %= 12f;
            other %= 12f;
            float closest = other - target;
            int octaveShift = 0;
            float upper = other + 12f - target;
            if (Mathf.Abs(upper) < Mathf.Abs(closest))
            {
                closest = upper;
                octaveShift = 1;
            }
            float lower = other - 12f - target;
            if (Mathf.Abs(lower) < Mathf.Abs(closest))
            {
                closest = lower;
                octaveShift = -1;
            }
            return (closest, octaveShift);
        }
    }
}
