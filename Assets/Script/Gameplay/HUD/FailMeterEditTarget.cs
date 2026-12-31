using UnityEngine;
using YARG.Gameplay.Visuals;
using YARG.Helpers.Extensions;

namespace YARG.Gameplay.HUD
{
    /// <summary>
    /// Synchronizes the HUD Edit Mode target for <see cref="FailMeter"/> with its
    /// world-space position and scale in the static highway region.
    ///
    /// Hosted on the gameplay HUD Canvas rather than inside <see cref="TrackView"/>
    /// so it works across all single-player modes (including vocals-only) and stays
    /// synced even while gameplay is paused.
    /// </summary>
    [RequireComponent(typeof(RectTransform), typeof(DraggableHudElement))]
    public class FailMeterEditTarget : GameplayBehaviour
    {
        private static readonly Vector2 HiddenPosition = new(-10000f, -10000f);

        [SerializeField]
        private FailMeter _failMeter;

        private RectTransform _rectTransform;
        private RectTransform _parentRect;
        private Canvas _canvas;
        private DraggableHudElement _draggable;
        private bool _songStarted;

        protected override void GameplayAwake()
        {
            _rectTransform = GetComponent<RectTransform>();
            _parentRect = _rectTransform.parent as RectTransform;
            _canvas = GetComponentInParent<Canvas>();
            _draggable = GetComponent<DraggableHudElement>();

            _draggable.PositionChanged += OnPositionChanged;
            _draggable.ScaleChanged += OnScaleChanged;
            _draggable.EditModeChanged += OnEditModeChanged;
        }

        protected override void OnSongStarted()
        {
            if (GameManager.Players.Count > 1)
            {
                enabled = false;
                return;
            }

            _songStarted = true;
            SyncEditTarget();
        }

        private void LateUpdate()
        {
            if (!_songStarted)
            {
                return;
            }

            SyncEditTarget();
        }

        public void SyncEditTarget()
        {
            if (_failMeter == null || _parentRect == null)
            {
                _rectTransform.anchoredPosition = HiddenPosition;
                return;
            }

            _draggable.SetDefaultPosition(GetDefaultPosition());

            if (!_failMeter.gameObject.activeInHierarchy)
            {
                _rectTransform.anchoredPosition = HiddenPosition;
                return;
            }

            var meterScreen = HighwayCameraRendering.StaticWorldToScreenPoint(_failMeter.MeterCenter);
            var localCenter = _parentRect.ScreenPointToLocalPoint(meterScreen);
            if (localCenter == null)
            {
                _rectTransform.anchoredPosition = HiddenPosition;
                return;
            }

            _rectTransform.anchoredPosition = localCenter.Value;

            // Size the edit box to the meter bounds in canvas units (the meter
            // itself is scaled uniformly by HUD edit mode).
            var size = _failMeter.SizeWorld * _failMeter.transform.localScale.x;
            float scaleFactor = Mathf.Max(_canvas != null ? _canvas.scaleFactor : 1f, 0.0001f);
            _rectTransform.sizeDelta = size * (HighwayCameraRendering.StaticPixelsPerWorldUnit / scaleFactor);
        }

        private Vector2 GetDefaultPosition()
        {
            if (_failMeter == null || _parentRect == null)
            {
                return HiddenPosition;
            }

            var screen = HighwayCameraRendering.StaticWorldToScreenPoint(_failMeter.DefaultWorldPosition);
            return _parentRect.ScreenPointToLocalPoint(screen) ?? HiddenPosition;
        }

        private void OnPositionChanged(Vector2 position)
        {
            if (_failMeter == null || _parentRect == null)
            {
                return;
            }

            if (!_draggable.HasCustomPosition)
            {
                _failMeter.SetOffset(Vector2.zero);
                return;
            }

            // Convert the canvas-space delta from the default position into a
            // world-space offset within the static region.
            var defaultScreen = HighwayCameraRendering.StaticWorldToScreenPoint(_failMeter.DefaultWorldPosition);
            var defaultLocal = _parentRect.ScreenPointToLocalPoint(defaultScreen);
            if (defaultLocal == null)
            {
                return;
            }

            var offsetLocal = position - defaultLocal.Value;
            float pxPerUnit = Mathf.Max(HighwayCameraRendering.StaticPixelsPerWorldUnit, 0.0001f);
            float scaleFactor = _canvas != null ? _canvas.scaleFactor : 1f;
            _failMeter.SetOffset(offsetLocal * (scaleFactor / pxPerUnit));
        }

        private void OnScaleChanged(float scale)
        {
            _failMeter?.SetScale(scale);
            SyncEditTarget();
        }

        private void OnEditModeChanged(bool _)
        {
            SyncEditTarget();
        }

        protected override void GameplayDestroy()
        {
            if (_draggable != null)
            {
                _draggable.PositionChanged -= OnPositionChanged;
                _draggable.ScaleChanged -= OnScaleChanged;
                _draggable.EditModeChanged -= OnEditModeChanged;
            }
        }
    }
}
