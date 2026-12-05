using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Core.Engine;
using YARG.Gameplay.Visuals;
using YARG.Helpers.Extensions;
using YARG.Helpers.UI;
using YARG.Player;

namespace YARG.Gameplay.HUD
{
    public class TrackView : MonoBehaviour
    {

        [SerializeField]
        private RectTransform _highwayEditContainer;
        [SerializeField]
        private RectTransform _failMeterEditContainer;
        [SerializeField]
        private RectTransform _topElementContainer;
        [SerializeField]
        private RectTransform _centerElementContainer;
        [SerializeField]
        private RectTransform _scaleContainer;

        [Space]
        [SerializeField]
        private SoloBox _soloBox;
        
        [SerializeField]
        private TextNotifications _textNotifications;
        [SerializeField]
        private CountdownDisplay _countdownDisplay;
        [SerializeField]
        private PlayerNameDisplay _playerNameDisplay;

        [SerializeField]
        private TrackPlayerMenu _playerMenuPrefab;

        private TrackPlayerMenu _playerMenu;

        public bool IsPlayerMenuOpen => _playerMenu?.IsOpen == true;


        private HighwayCameraRendering _highwayRenderer;
        private Vector3 _lastTrackPlayerPosition;

        private const float CENTER_ELEMENT_DEPTH = 0.35f;

        private DraggableHudElement _topDraggable;
        private DraggableHudElement _highwayDraggable;
        private DraggableHudElement _failMeterDraggable;
        private RectTransform _topElementParentRect;
        private Canvas _highwayEditCanvas;
        private RectTransform _highwayEditParentRect;
        private Canvas _failMeterEditCanvas;
        private RectTransform _failMeterEditParentRect;
        private FailMeter _failMeter;
        private bool _defaultsInitialized;
        private int _highwayIndex;
        private GameManager _gameManager;

        private bool _isSoloActive;
        private bool _isUnisonActive;
        private bool _isCodaActive;

        private readonly Vector3 _hiddenPosition = new(-10000f, -10000f, 0f);
        private float ExtraTopElementOffset => 8f * Screen.height / 1000f;

        public void Initialize(HighwayCameraRendering highwayRenderer)
        {
            _highwayRenderer = highwayRenderer;
            _topDraggable = _topElementContainer.GetComponent<DraggableHudElement>();
            _highwayDraggable = _highwayEditContainer.GetComponent<DraggableHudElement>();
            _topElementParentRect = _topElementContainer.parent as RectTransform;
            _highwayEditCanvas = _highwayEditContainer.GetComponentInParent<Canvas>();
            _highwayEditParentRect = _highwayEditContainer.parent as RectTransform;

            // The fail meter may be inactive at this point (practice or
            // NoFail = NoMeter deactivates it during loading)
            _failMeter = FindObjectsByType<FailMeter>(FindObjectsInactive.Include, FindObjectsSortMode.None).FirstOrDefault();
            if (_failMeter != null)
            {
                _failMeterDraggable = _failMeterEditContainer.GetComponent<DraggableHudElement>();
                _failMeterEditCanvas = _failMeterEditContainer.GetComponentInParent<Canvas>();
                _failMeterEditParentRect = _failMeterEditContainer.parent as RectTransform;
                _failMeterDraggable.PositionChanged += OnFailMeterDraggablePositionChanged;
                _failMeterDraggable.ScaleChanged += OnFailMeterDraggableScaleChanged;
            }

            _defaultsInitialized = false;
            _highwayDraggable.PositionChanged += OnHighwayDraggablePositionChanged;
            _highwayDraggable.ScaleChanged += OnHighwayDraggableScaleChanged;
            _highwayRenderer.SetScaleMultiplier(_highwayDraggable.CurrentScale);

            _centerElementContainer.position = _hiddenPosition;
        }

        public void UpdateHUDPosition(int highwayIndex, int highwayCount)
        {
            _highwayIndex = highwayIndex;

            // Scale ui according to number of highways,
            // 1 highway = 1.0 scale, 2 highways = 0.9 scale, 3 highways = 0.8 scale, etc, minimum of 0.5
            var newScale = Math.Max(0.5f, 1.1f - (0.1f * highwayCount));
            _scaleContainer.localScale = _scaleContainer.localScale.WithX(newScale).WithY(newScale);

            if (!_defaultsInitialized)
            {
                SetupDefaultHudPositions();
                _defaultsInitialized = true;
            }

            UpdateHudElements(highwayIndex);
        }

        private void UpdateHudElements(int highwayIndex)
        {
            // Apply highway offset first so top/center positions are calculated from the current track position.
            UpdateTrackPosition(highwayIndex);
            UpdateTopHud(highwayIndex);
            UpdateCenterHud(highwayIndex);
            UpdateFailMeterEditTarget();
        }

        private void SetupDefaultHudPositions()
        {
            // Compute highway default at center (offset 0)
            _highwayRenderer.SetHorizontalOffsetPx(0);
            _highwayDraggable.SetDefaultPosition(GetHighwayDefaultPosition());

            SetHighwayOffsetX(_highwayDraggable.CurrentPosition.x);
            UpdateTopDefaultPosition();

            // The fail meter default is static (it does not follow the track)
            if (_failMeterDraggable != null)
            {
                _failMeterDraggable.SetDefaultPosition(GetFailMeterDefaultPosition());
                _failMeter?.SetScale(_failMeterDraggable.CurrentScale);
            }
        }

        private Vector2 GetFailMeterDefaultPosition()
        {
            if (_failMeter == null)
            {
                return _hiddenPosition;
            }

            var screen = HighwayCameraRendering.StaticWorldToScreenPoint(_failMeter.DefaultWorldPosition);
            return _failMeterEditParentRect.ScreenPointToLocalPoint(screen) ?? _hiddenPosition;
        }

        private void UpdateTopDefaultPosition()
        {
            _topDraggable.SetDefaultPosition(GetTopDefaultPosition());
        }

        private Vector2 GetTopDefaultPosition()
        {
            var topScreenPosition =
                _highwayRenderer.GetTrackPositionScreenSpaceRaised(0, 0.5f, 1.0f)?.AddY(ExtraTopElementOffset)
                ?? _hiddenPosition;
            return _topElementParentRect.ScreenPointToLocalPoint(topScreenPosition) ?? _hiddenPosition;
        }

        private Vector2 GetHighwayDefaultPosition()
        {
            var trackBounds = _highwayRenderer.GetTrackBoundsScreenSpaceRaised(0);
            return _highwayEditParentRect.ScreenPointToLocalPoint(trackBounds.center) ?? _hiddenPosition;
        }

        private void UpdateTopHud(int highwayIndex)
        {
            if (_topDraggable.HasCustomPosition)
            {
                return;
            }

            // Place top elements at 100% depth of the track, plus some extra amount above the track.
            var topPosition =
                _highwayRenderer.GetTrackPositionScreenSpace(highwayIndex, 0.5f, 1.0f)?.AddY(ExtraTopElementOffset)
                ?? _hiddenPosition;
            _topElementContainer.position = topPosition;
        }

        private void UpdateCenterHud(int highwayIndex)
        {
            var trackPositionScreenSpace =
                _highwayRenderer.GetTrackPositionScreenSpace(highwayIndex, 0.5f, CENTER_ELEMENT_DEPTH);
            var centerPosition = trackPositionScreenSpace ?? _hiddenPosition;
            _centerElementContainer.transform.position = centerPosition;
        }

        // Keep the edit box sized to the track bounds and vertically centered to the track.
        private void UpdateTrackPosition(int highwayIndex)
        {
            bool hasCustomPosition = _highwayDraggable.HasCustomPosition;
            SetHighwayOffsetX(hasCustomPosition ? _highwayDraggable.CurrentPosition.x : 0f);

            var trackBounds = _highwayRenderer.GetTrackBoundsScreenSpace(highwayIndex);
            if (_playerMenu != null && _playerMenu.gameObject.activeSelf)
            {
                UpdatePlayerMenuPosition(highwayIndex);
            }

            if (trackBounds == null)
            {
                HideHighwayEditContainer();
                return;
            }

            //Set highway edit box size in canvas units
            float width = trackBounds.Value.width / _highwayEditCanvas.scaleFactor;
            float height = trackBounds.Value.height / _highwayEditCanvas.scaleFactor;
            _highwayEditContainer.sizeDelta = new Vector2(width, height);

            //Center the highway edit box on the highway
            var trackCenterScreenSpace = trackBounds.Value.center;
            var localCenter = _highwayEditParentRect.ScreenPointToLocalPoint(trackCenterScreenSpace);
            if (localCenter == null)
            {
                HideHighwayEditContainer();
                return;
            }

            float targetX = hasCustomPosition
                ? _highwayDraggable.CurrentPosition.x
                : localCenter.Value.x;
            _highwayEditContainer.anchoredPosition = new Vector2(targetX, localCenter.Value.y);
        }

        private void HideHighwayEditContainer()
        {
            _highwayEditContainer.anchoredPosition =
                _highwayEditContainer.anchoredPosition.WithY(_hiddenPosition.y);
        }

        private bool UpdatePlayerMenuPosition(int highwayIndex)
        {
            var bounds = _highwayRenderer.GetTrackBoundsScreenSpaceRaised(highwayIndex);
            var baseX = _highwayRenderer.GetTrackBottomScreenX(highwayIndex);
            if (!baseX.HasValue || bounds.width <= 0f)
            {
                _playerMenu.HideImmediate();
                return false;
            }

            _playerMenu.SetLayout(baseScreenX: baseX.Value, trackWidth: bounds.width);
            return true;
        }

        // Keep the fail meter edit target synced to the meter's on-screen
        // position and size (same pattern as the highway edit target).
        private void UpdateFailMeterEditTarget()
        {
            if (_failMeter == null)
            {
                _failMeterEditContainer.position = _hiddenPosition;
                return;
            }

            if (_failMeterDraggable != null)
            {
                _failMeterDraggable.SetDefaultPosition(GetFailMeterDefaultPosition());
            }

            if (!_failMeter.gameObject.activeInHierarchy)
            {
                _failMeterEditContainer.position = _hiddenPosition;
                return;
            }

            // Center the edit box on the meter
            var meterScreen = HighwayCameraRendering.StaticWorldToScreenPoint(_failMeter.MeterCenter);
            _failMeterEditContainer.position = meterScreen;

            // Size the edit box to the meter bounds in canvas units (the meter
            // itself is scaled uniformly by HUD edit mode).
            var size = _failMeter.SizeWorld * _failMeter.transform.localScale.x;
            float scaleFactor = Mathf.Max(_failMeterEditCanvas.scaleFactor, 0.0001f);
            _failMeterEditContainer.sizeDelta = size * (HighwayCameraRendering.StaticPixelsPerWorldUnit / scaleFactor);
        }

        private void OnFailMeterDraggablePositionChanged(Vector2 position)
        {
            if (_failMeter == null)
            {
                return;
            }

            if (!_failMeterDraggable.HasCustomPosition &&
                (!_defaultsInitialized || !_failMeter.gameObject.activeInHierarchy))
            {
                _failMeter.SetOffset(Vector2.zero);
                return;
            }

            // Convert the canvas-space delta from the default position into a
            // world-space offset within the static region
            var defaultScreen = HighwayCameraRendering.StaticWorldToScreenPoint(_failMeter.DefaultWorldPosition);
            var defaultLocal = _failMeterEditParentRect.ScreenPointToLocalPoint(defaultScreen);
            if (defaultLocal == null)
            {
                return;
            }

            var offsetLocal = position - defaultLocal.Value;
            float pxPerUnit = Mathf.Max(HighwayCameraRendering.StaticPixelsPerWorldUnit, 0.0001f);
            _failMeter.SetOffset(offsetLocal * (_failMeterEditCanvas.scaleFactor / pxPerUnit));
        }

        private void OnFailMeterDraggableScaleChanged(float scale)
        {
            _failMeter?.SetScale(scale);
            UpdateFailMeterEditTarget();
        }

        private void OnHighwayDraggablePositionChanged(Vector2 position)
        {
            UpdateHudElements(0);
            UpdateTopDefaultPosition();
        }

        private void OnHighwayDraggableScaleChanged(float scale)
        {
            _highwayRenderer.SetScaleMultiplier(scale);
            UpdateTopHud(0);
            UpdateCenterHud(0);
            UpdateTrackPosition(0);
            UpdateTopDefaultPosition();
        }

        private void SetHighwayOffsetX(float xOffsetLocal)
        {
            float offsetPx = xOffsetLocal * _highwayEditCanvas.scaleFactor;
            _highwayRenderer.SetHorizontalOffsetPx(offsetPx);
        }

        public void UpdateCountdown(double countdownLength, double endTime)
        {
            _countdownDisplay.UpdateCountdown(countdownLength, endTime);
        }

        public void StartSolo(SoloSection solo)
        {
            _soloBox.StartSolo(solo);
            _isSoloActive = true;
            // No text notifications during the solo
            UpdateTextNotificationStatus();
        }

        public void EndSolo(int soloBonus)
        {
            _soloBox.EndSolo(soloBonus, () =>
            {
                // Show text notifications again
                _isSoloActive = false;
                UpdateTextNotificationStatus();
            });
        }

        public void StartUnison()
        {
            _isUnisonActive = true;
            UpdateTextNotificationStatus();
        }

        public void EndUnison()
        {
            _isUnisonActive = false;
            UpdateTextNotificationStatus();
        }

        public void HideSoloForUnison()
        {
            _soloBox.ToggleSoloBoxForUnison(true);
        }

        public void ShowSoloAfterUnison()
        {
            _soloBox.ToggleSoloBoxForUnison(false);
        }

        public bool GetUnisonAndSoloOverlap(RectTransform unisonRect)
        {
            var soloBoxRect = _soloBox.transform as RectTransform;
            return soloBoxRect.Overlaps(unisonRect);
        }

        public void StartCoda()
        {
            _isCodaActive = true;
            UpdateTextNotificationStatus();
        }

        public void EndCoda()
        {
            _isCodaActive = false;
            UpdateTextNotificationStatus();
        }

        private void UpdateTextNotificationStatus()
        {
            _textNotifications.SetActive(!_isSoloActive && !_isUnisonActive && !_isCodaActive);
        }

        public void UpdateNoteStreak(int streak)
        {
            _textNotifications.UpdateNoteStreak(streak);
        }

        public void ShowNewHighScore()
        {
            _textNotifications.ShowNewHighScore();
        }

        public void ShowFullCombo()
        {
            _textNotifications.ShowFullCombo();
        }

        public void ShowHotStart()
        {
            _textNotifications.ShowHotStart();
        }

        public void ShowBassGroove()
        {
            _textNotifications.ShowBassGroove();
        }

        public void ShowStarPowerReady()
        {
            _textNotifications.ShowStarPowerReady();
        }

        public void ShowStrongFinish() => _textNotifications.ShowStrongFinish();

        public void ShowPlayerName(YargPlayer player) => _playerNameDisplay.ShowPlayer(player);

        public void CreatePlayerMenu(YargPlayer player, GameManager gameManager)
        {
            _playerMenu = Instantiate(_playerMenuPrefab, transform);
            _playerMenu.Initialize(player, gameManager);
            _playerMenu.HideImmediate();
        }

        public void OpenPlayerMenu(IReadOnlyList<PlayerMenuItem> items)
        {
            if (!UpdatePlayerMenuPosition(_highwayIndex))
            {
                return;
            }

            _playerMenu.SetItems(items);
            _playerMenu.Open();
        }

        public void ClosePlayerMenu() => _playerMenu?.Close();

        public void RefreshPlayerMenu() => _playerMenu?.Refresh();

        public void SetPlayerMenuItems(IReadOnlyList<PlayerMenuItem> items) => _playerMenu?.SetItems(items);

        public void ForceReset()
        {
            _isSoloActive = false;
            _isUnisonActive = false;
            _isCodaActive = false;
            UpdateTextNotificationStatus();

            _soloBox.ForceReset();
            _textNotifications.ForceReset();
            _countdownDisplay.ForceReset();
        }

        private void OnDestroy()
        {
            _highwayDraggable.PositionChanged -= OnHighwayDraggablePositionChanged;
            _highwayDraggable.ScaleChanged -= OnHighwayDraggableScaleChanged;

            if (_failMeterDraggable != null)
            {
                _failMeterDraggable.PositionChanged -= OnFailMeterDraggablePositionChanged;
                _failMeterDraggable.ScaleChanged -= OnFailMeterDraggableScaleChanged;
            }
        }
    }
}
