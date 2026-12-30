using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using YARG.Core;
using YARG.Core.Logging;
using YARG.Gameplay.Player;
using YARG.Helpers.Extensions;
using YARG.Themes;

namespace YARG.Gameplay.Visuals
{
    public class LaneElement : TrackElement<TrackPlayer>
    {
        // Maximum time in seconds where consecutive lanes at the same note index should be combined
        public const float COMBINE_LANE_THRESHOLD = 0.1f;

        // Conversion rate from end cap bone movement units to 1 TrackElement.GetZPositionAtTime unit
        private const float LANE_LENGTH_RATIO = 0.02f;

        private const float FULL_WIDTH_LANE_SCALE = 0.5f;

        private const float  THIN_LANE_WIDTH = 0.32f;
        private const double WIDEN_DURATION  = 0.2;

        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");

        private const string EMISSION_ENABLED_KEYWORD = "_EMISSION_ENABLED";
        private const string EMISSION_DISABLED_KEYWORD = "_EMISSION_DISABLED";
        private const string EMISSION_COLORCORRECTION = "_EMISSION_ENABLED_WITH_COLOR_CORRECTION";

        private static Dictionary<Instrument,float> _scaleByInstrument = new();

        public static void DefineLaneScale(Instrument instrument, int subdivisions)
        {
            _scaleByInstrument[instrument] = TrackPlayer.TRACK_WIDTH / subdivisions;
        }

        [SerializeField]
        private Transform _meshTransform;

        [SerializeField]
        private Transform _endCapPlacement;

        [Space]
        [SerializeField]
        private SkinnedMeshRenderer _meshRenderer;

        [Space]
        [SerializeField]
        private int _innerMaterialIndex;


        public override double ElementTime => _startTime;
        [HideInInspector]
        public double EndTime;

        protected override float RemovePointOffset => _zLength;

        private Material _innerMaterial;
        private int      _startIndex;
        private int      _endIndex = -1;

        private double _startTime;

        private float _xPosition;
        private float _xOffset;

        private float _zLength;

        private float _scale;

        private Color _color;

        private bool _isFullWidth = false;

        private float _fill       = 1f;
        private float _startFill  = 1f;
        private float _targetFill = 1f;

        private double? _widenTime;

        public void SetAppearance(Instrument instrument, int index, float lateralPosition, int subdivisions, Color color)
        {
            _xPosition = GetElementX(lateralPosition, subdivisions);

            SetAppearance(instrument, index, _xPosition, color);
        }

        public void SetAppearance(Instrument instrument, int index, float xPosition, Color color)
        {
            _startIndex = index;
            _xPosition = xPosition;
            _scale = _scaleByInstrument[instrument];
            _color = color;
        }

        public void SetEmissionColor(float normalizedTime)
        {
            SetEmissionColor(_color, normalizedTime);
        }

        // Emission color independent of the lane's base color (e.g. 6-fret BRE lanes
        // are black at rest but glow white when hit)
        public void SetEmissionColor(Color emissionColor, float normalizedTime)
        {
            // var strength = 1 - Mathf.Sin(Mathf.Pow(normalizedTime, 0.5f) * 1.6f);
            // var strength = Mathf.Atan(normalizedTime * 8) * -0.69f + 1;
            var strength = 1 - Mathf.Pow(normalizedTime, 0.2f);
            var newColor = emissionColor * (strength * _targetFill);

            _innerMaterial.SetColor(EmissionColor, newColor);
            _innerMaterial.DisableKeyword(EMISSION_DISABLED_KEYWORD);
            _innerMaterial.DisableKeyword(EMISSION_COLORCORRECTION);
            _innerMaterial.EnableKeyword(EMISSION_ENABLED_KEYWORD);
        }

        public void ResetEmissionState()
        {
            _innerMaterial.SetColor(EmissionColor, _color);
            _innerMaterial.DisableKeyword(EMISSION_ENABLED_KEYWORD);
            _innerMaterial.EnableKeyword(EMISSION_DISABLED_KEYWORD);
        }

        public void MultiplyScale(float scaleOffset)
        {
            _scale *= scaleOffset;

            if (Initialized)
            {
                RenderScale();
            }
        }

        public void WidenAt(double time)
        {
            _fill = _startFill = 0f;
            _targetFill = 1f;
            _widenTime = time;
        }

        public void SetFill(float fill)
        {
            if (Mathf.Approximately(fill, _targetFill))
            {
                return;
            }

            _startFill = _fill;
            _targetFill = fill;
            _widenTime = GameManager.VisualTime;
        }

        public void SetTimeRange(double startTime, double endTime)
        {
            _startTime = startTime;
            EndTime = endTime;

            _zLength = GetZPositionAtTime(endTime) - GetZPositionAtTime(startTime);

            if (Initialized)
            {
                RenderLength();
            }
        }

        public void SetIndexRange(int startIndex, int endIndex)
        {
            if (endIndex == startIndex)
            {
                endIndex = -1;
            }

            _startIndex = startIndex;
            _endIndex = endIndex;
        }

        public bool ContainsIndex(int index)
        {
            if (_endIndex == -1)
            {
                return index == _startIndex;
            }

            return index >= _startIndex && index <= _endIndex;
        }

        public void SetXPosition(float position)
        {
            if (position == _xPosition)
            {
                return;
            }

            _xPosition = position;

            if (Initialized)
            {
                transform.localPosition = transform.localPosition.WithX(_xPosition + _xOffset);
            }
        }

        public void OffsetXPosition(float offset)
        {
            if (offset == _xOffset)
            {
                return;
            }

            _xOffset = offset;

            if (Initialized)
            {
                transform.localPosition = transform.localPosition.WithX(_xPosition + _xOffset);
            }
        }

        public void ToggleFullWidth(bool state)
        {
            if (state == _isFullWidth)
            {
                return;
            }

            _isFullWidth = state;

            //_meshRenderer.sortingOrder += _isFullWidth ? -50 : 50;
            _meshTransform.localPosition = _meshTransform.localPosition.WithY(_isFullWidth ? -0.01f : 0);

            if (Initialized)
            {
                RenderFullWidth();
            }
        }

        protected override void InitializeElement()
        {
            RenderFullWidth();
            RenderScale();

            // Set position
            // Prevent mesh overlap with adjacent lanes
            transform.localPosition = transform.localPosition.WithX(_xPosition + _xOffset);

            // Initialize material
            _innerMaterial = _meshRenderer.materials[_innerMaterialIndex];
            _innerMaterial.color = _color;

            if (_isFullWidth)
            {
                var newColor = _color / 48f;

                _innerMaterial.SetColor(EmissionColor, newColor);
                _innerMaterial.DisableKeyword(EMISSION_DISABLED_KEYWORD);
                _innerMaterial.DisableKeyword(EMISSION_COLORCORRECTION);
                _innerMaterial.EnableKeyword(EMISSION_ENABLED_KEYWORD);
            }
            else
            {
                ResetEmissionState();
            }
        }

        protected override void UpdateElement()
        {
            if (_widenTime is not { } widenTime)
            {
                return;
            }

            float progress = Mathf.Clamp01((float) ((GameManager.VisualTime - widenTime) / WIDEN_DURATION));
            _fill = Mathf.Lerp(_startFill, _targetFill, progress);
            RenderScale();
        }

        protected override void HideElement()
        {
            ToggleFullWidth(false);
            _widenTime = null;
            _fill = _startFill = _targetFill = 1f;
        }

        private void RenderLength()
        {
            _endCapPlacement.localPosition = _endCapPlacement.localPosition.WithY(_zLength * LANE_LENGTH_RATIO / _scale);
        }

        private void RenderScale()
        {
            _meshTransform.localScale = new Vector3(_scale * Mathf.Lerp(THIN_LANE_WIDTH, 1f, _fill), 1f, _scale);
            RenderLength();
        }

        private void RenderFullWidth()
        {
            // This is the only shape key on the mesh, has an index of 0
            _meshRenderer.SetBlendShapeWeight(0, _isFullWidth ? 100 : 0);

            if (_isFullWidth == true)
            {
                SetXPosition(0);

                _scale = FULL_WIDTH_LANE_SCALE;

                if (Initialized)
                {
                    RenderScale();
                }
            }
            else
            {
                _meshTransform.localPosition.WithY(0);
            }
        }
    }
}