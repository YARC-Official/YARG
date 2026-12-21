using UnityEngine;
using YARG.Core.Chart;
using YARG.Core.Logging;

namespace YARG.Gameplay.Visuals
{
    public class VocalNoteElement : VocalElement
    {
        private static readonly int Dimensions    = Shader.PropertyToID("_Dimensions");
        private static readonly int BaseColor     = Shader.PropertyToID("_BaseColor");
        private static readonly int GlowColor     = Shader.PropertyToID("_GlowColor");
        private static readonly int GlowIntensity = Shader.PropertyToID("_GlowIntensity");

        private const float SP_GLOW_INTENSITY     = 1f;
        private const float NORMAL_GLOW_INTENSITY = 0.4f;

        private const float NOTE_POINT_PADDING = 1f / 15f;

        public VocalNote NoteRef { get; set; }

        public override double ElementTime => NoteRef.Time;

        protected override float RemovePointOffset => VocalTrack.GetPosForTime(NoteRef.TotalTimeLength);

        [SerializeField]
        private LineRenderer[] _lineRenderers;
        [SerializeField]
        private float[] _lineWidthMultipliers;

        [SerializeField]
        private LineRenderer _glowLineRenderer;
        [SerializeField]
        private float _glowWidthMultiplier;

        private Vector3[] _points;
        private float _leftEdge;
        private float _rightEdge;
        private bool _linesCulled;
        private bool _glowCulled;

        private bool _isSpGlow;

        protected override void InitializeElement()
        {
            YargLogger.Assert(_lineRenderers.Length == _lineWidthMultipliers.Length,
                "Line renderer count does not match width multiplier count!");
            YargLogger.Assert(_glowLineRenderer, "Glow line renderer is null!");

            // Keep the initial setup order used by the original vocal-note renderer:
            // color the solid tube layers, initialize all line geometry (including the
            // glow shader's dimensions), then let SetSpGlow apply the glow state after
            // EnableFromPool returns. Applying the glow block before its dimensions
            // exist can leave newly pooled pitch tubes with an empty glow render.
            ApplyLineColor(VocalTrack.GetPartColor(NoteRef.HarmonyPart));
            UpdateLinePoints();
        }

        /// <summary>
        /// Re-applies this note's colors: the part color on the note lines and the glow color
        /// on the glow line. Called when the practice guide pitch part changes so notes already
        /// on screen re-tint. Follow with <see cref="UpdateLinePoints"/> when the tube geometry
        /// also needs to be recalculated.
        /// </summary>
        public void RefreshColor()
        {
            var color = VocalTrack.GetPartColor(NoteRef.HarmonyPart);
            ApplyLineColor(color);
            ApplyGlowColor(color);
        }

        private void ApplyLineColor(Color color)
        {
            MaterialPropertyInstance.Instance.Clear();
            MaterialPropertyInstance.Instance.SetColor(BaseColor, color);

            // Set line color
            foreach (var line in _lineRenderers)
            {
                line.SetPropertyBlock(MaterialPropertyInstance.Instance);
            }
        }

        private void ApplyGlowColor(Color color)
        {
            _glowLineRenderer.GetPropertyBlock(MaterialPropertyInstance.Instance);

            if (_isSpGlow)
            {
                MaterialPropertyInstance.Instance.SetColor(GlowColor, Color.lightGoldenRod);
                MaterialPropertyInstance.Instance.SetFloat(GlowIntensity, SP_GLOW_INTENSITY);
            }
            else
            {
                MaterialPropertyInstance.Instance.SetColor(GlowColor, color);
                MaterialPropertyInstance.Instance.SetFloat(GlowIntensity, NORMAL_GLOW_INTENSITY);
            }
            _glowLineRenderer.SetPropertyBlock(MaterialPropertyInstance.Instance);
        }

        public void SetSpGlow(bool isSp)
        {
            _isSpGlow = isSp;
            ApplyGlowColor(VocalTrack.GetPartColor(NoteRef.HarmonyPart));
        }

        public void UpdateLinePoints()
        {
            // A parent and each pitch change contribute two endpoints. Reuse
            // the buffer across line layers, range changes and pool recycling.
            int count = (NoteRef.ChildNotes.Count + 1) * 2;
            if (_points == null || _points.Length != count)
            {
                _points = new Vector3[count];
            }

            int index = 0;
            _leftEdge = 0f;
            _rightEdge = 0f;
            var glowLength = 0f;
            Vector3? lastPoint = null;
            foreach (var note in NoteRef.AllNotes)
            {
                var z = VocalTrack.GetPosForPitch(note.Pitch);
                var p1 = new Vector3(VocalTrack.GetPosForTime(note.Time - NoteRef.Time), 0f, z);
                var p2 = new Vector3(VocalTrack.GetPosForTime(note.TimeEnd - NoteRef.Time), 0f, z);
                _points[index++] = p1;
                _points[index++] = p2;
                _leftEdge = Mathf.Min(_leftEdge, p1.x);
                _rightEdge = Mathf.Max(_rightEdge, p2.x);
                if (lastPoint.HasValue)
                {
                    glowLength += Vector3.Distance(lastPoint.Value, p1);
                }

                glowLength += (p2.x - p1.x);
                lastPoint = p2;
            }

            float width = VocalTrack.CurrentNoteWidth;

            _points[0] = _points[0].AddX(NOTE_POINT_PADDING);
            _points[^1] = _points[^1].AddX(-NOTE_POINT_PADDING);
            glowLength += 2 * width;

            // Set line info
            for (int lineIndex = 0; lineIndex < _lineRenderers.Length; lineIndex++)
            {
                var line = _lineRenderers[lineIndex];

                // Would have liked to just use widthMultiplier here, but
                // that doesn't seem to work correctly for some reason
                line.widthMultiplier = width * _lineWidthMultipliers[lineIndex];

                line.positionCount = count;
                line.SetPositions(_points);
            }

            var glowLineWidth = width * _glowWidthMultiplier;
            _glowLineRenderer.widthMultiplier = glowLineWidth;
            _glowLineRenderer.positionCount = count;
            var endPadding = (width * 0.75f) + NOTE_POINT_PADDING;
            _points[0] = _points[0].AddX(-endPadding);
            _points[^1] = _points[^1].AddX(endPadding);
            _glowLineRenderer.SetPositions(_points);

            // Leave space for end caps and the glow around bends in a slide.
            _leftEdge -= endPadding + glowLineWidth;
            _rightEdge += endPadding + glowLineWidth;

            MaterialPropertyInstance.Instance.SetVector(Dimensions, new Vector2(glowLength, glowLineWidth));
            _glowLineRenderer.SetPropertyBlock(MaterialPropertyInstance.Instance);
        }

        internal void UpdateVisibility(float halfWidth)
        {
            float x = transform.localPosition.x;
            // Removing upcoming solid layers can change the rendering of
            // overlapping notes at the left edge. Keep them until they pass.
            bool past = x + _rightEdge < -halfWidth;
            if (_linesCulled != past)
            {
                _linesCulled = past;
                foreach (var line in _lineRenderers)
                {
                    line.forceRenderingOff = past;
                }
            }

            bool hideGlow = past || x + _leftEdge > halfWidth;
            if (_glowCulled != hideGlow)
            {
                _glowCulled = hideGlow;
                _glowLineRenderer.forceRenderingOff = hideGlow;
            }
        }

        protected override void UpdateElement()
        {
        }

        protected override void HideElement()
        {
        }
    }
}
