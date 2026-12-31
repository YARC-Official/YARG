using System;
using System.Globalization;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Core.Replays;
using YARG.Menu.Navigation;
using YARG.Settings;

namespace YARG.Gameplay.HUD
{
    public class ReplayController : GameplayBehaviour
    {
        private const string TIME_FORMATTING = @"h\:mm\:ss\.fff";

        [SerializeField]
        private RectTransform _container;
        [SerializeField]
        private RectTransform _showHudButtonArrow;
        [SerializeField]
        private RectTransform _showHudButton;

        [Space]
        [SerializeField]
        private GameObject _playButton;
        [SerializeField]
        private GameObject _pauseButton;
        [SerializeField]
        private TMP_InputField _timeInput;
        [SerializeField]
        private TMP_InputField _speedInput;
        [SerializeField]
        private TextMeshProUGUI _songLengthText;
        [SerializeField]
        private Slider _timelineSlider;
        [Space]
        [SerializeField]
        private GameObject _notificationArea;

        [Space]
        [SerializeField]
        private float _hudAnimationTime;

        private ReplayData _replay;

        private float _hudHiddenY;
        private bool _hudVisible;

        private bool _sliderPauseState;

        private TextMeshProUGUI _notificationText;

        private PauseInfo[] _pauses;
        private int         _pauseIndex;

        private double _lastVisualTime;

        protected override void GameplayAwake()
        {
            if (GameManager.ReplayInfo == null)
            {
                Destroy(gameObject);
                return;
            }

            // Get the hidden position based on the container, accounting for show button arrow height
            _hudHiddenY = -_container.sizeDelta.y + _showHudButton.sizeDelta.y;
            _container.position = _container.position.WithY(-_container.sizeDelta.y);

            // Set up notification area
            _notificationText = _notificationArea.GetComponentInChildren<TextMeshProUGUI>();
            _notificationArea.SetActive(false);

            // Listen for menu inputs
            Navigator.Instance.NavigationEvent += OnNavigationEvent;
        }

        protected override void GameplayDestroy()
        {
            if (Navigator.Instance != null)
            {
                Navigator.Instance.NavigationEvent -= OnNavigationEvent;
            }
        }

        protected override void OnSongLoaded()
        {
            _songLengthText.text = " / " + TimeSpan
                .FromSeconds(GameManager.SongLength + GameManager.SONG_START_DELAY)
                .ToString(TIME_FORMATTING);

            _replay = GameManager.ReplayData;
        }

        protected override void OnSongStarted()
        {
            _pauses = GameManager.ReplayInfo.Pauses;
            YargLogger.LogFormatDebug("Found {0} pauses", _pauses.Length);
            _lastVisualTime = GameManager.VisualTime;

            // Set the playback speed to the replay speed
            if (_replay.Frames.Length > 0)
            {
                SetSpeed((float) _replay.Frames[0].EngineParameters.SongSpeed, reseek: false);
            }
        }

        private void Update()
        {
            if (_pauses.Length > 0)
            {
                // When we reach a pause time, set the notification
                while (_pauseIndex < _pauses.Length && _pauses[_pauseIndex].PauseTime <= GameManager.VisualTime)
                {
                    if (!GameManager.IsSeekingReplay && _pauses[_pauseIndex].PauseTime > _lastVisualTime)
                    {
                        ShowPauseNotification(_pauses[_pauseIndex].PauseLength);
                    }

                    _pauseIndex++;
                }
            }

            if (!_hudVisible)
            {
                return;
            }

            if (!GameManager.Paused)
            {
                UpdateTimeControls();
            }

            if (_timelineSlider.value >= 1.0f)
            {
                //End of song, pause
                SetPaused(true);
            }
        }

        private void UpdateTimeControls()
        {
            _timeInput.text = TimeSpan
                .FromSeconds(GameManager.VisualTime + GameManager.SONG_START_DELAY)
                .ToString(TIME_FORMATTING);

            _timelineSlider.value = Mathf.Clamp01((float) (GameManager.SongTime / GameManager.SongLength));
        }

        public void ToggleHUD()
        {
            if (_hudVisible)
            {
                // Hide hud (make sure to use unscaled time)
                _container
                    .DOMoveY(_hudHiddenY, _hudAnimationTime)
                    .SetEase(Ease.OutQuint)
                    .SetUpdate(true);

                _showHudButtonArrow.rotation = Quaternion.Euler(0f, 0f, 180f);
            }
            else
            {
                // Show hud (make sure to use unscaled time)
                _container
                    .DOMoveY(0f, _hudAnimationTime)
                    .SetEase(Ease.OutQuint)
                    .SetUpdate(true);

                _showHudButtonArrow.rotation = Quaternion.Euler(0f, 0f, 0f);
            }

            _hudVisible = !_hudVisible;
        }

        public void SetPaused(bool paused)
        {
            // Skip if that's already the pause state
            if (paused == GameManager.Paused)
            {
                return;
            }

            if (paused)
            {
                GameManager.Pause(false);

                _playButton.gameObject.SetActive(true);
                _pauseButton.gameObject.SetActive(false);
            }
            else
            {
                GameManager.Resume();

                _playButton.gameObject.SetActive(false);
                _pauseButton.gameObject.SetActive(true);
            }
        }

        public void TogglePause()
        {
            SetPaused(!GameManager.Paused);
        }

        public void OnTimeInputEndEdit()
        {
            if (TimeSpan.TryParse(_timeInput.text, out var timeSpan))
            {
                // Prevent the audio from going out of bounds
                var newTime = Math.Clamp(timeSpan.TotalSeconds, 0, GameManager.SongLength);

                // Make sure to correct for the start delay
                SetReplayTime(newTime - GameManager.SONG_START_DELAY);
            }

            UpdateTimeControls();
        }

        public void OnTimelineSliderPointerDown()
        {
            _sliderPauseState = GameManager.Paused;
            SetPaused(true);
        }

        public void OnTimelineSliderPointerUp()
        {
            SetReplayTime(GameManager.SongLength * _timelineSlider.value);
            SetPaused(_sliderPauseState);
        }

        public void OnSpeedInputEndEdit()
        {
            if (!int.TryParse(_speedInput.text.TrimEnd('%'), NumberStyles.Number, null, out int speed))
            {
                speed = 100;
            }

            SetSpeed(speed / 100f);
        }

        public void AdjustSpeed(float increment)
        {
            SetSpeed(GameManager.SongSpeed + increment);
        }

        private void SetSpeed(float speed, bool reseek = true)
        {
            GameManager.SetSongSpeed(speed);

            // Reset replay time for user-driven speed changes to prevent inconsistencies
            if (reseek)
            {
                SetReplayTime(GameManager.InputTime);
            }

            _speedInput.text = $"{GameManager.SongSpeed * 100f:0}%";
        }

        private void SetReplayTime(double time)
        {
            YargLogger.LogFormatDebug("Set replay time to {0}", time);

            GameManager.IsSeekingReplay = true;

            // Do this before we do it for the players so the notes don't get destroyed early
            GameManager.SetSongTime(time, 0);

            // EngineManager's state will get fixed when the players play up to time
            GameManager.EngineManager.ResetState();

            foreach (var player in GameManager.Players)
            {
                player.ResetEngineForReplaySeek();
            }

            GameManager.AwardUnisonBonuses(time);

            bool isCodaActive = false;
            foreach (var player in GameManager.Players)
            {
                player.SetReplayTime(time);
                isCodaActive |= player.BaseEngine.IsCodaActive;
            }

            if (isCodaActive)
            {
                GameManager.ShowCodaBox();
            }

            GameManager.VocalTrack.SkipTo(time);

            // Reset pause index
            _pauseIndex = 0;
            while (_pauseIndex < _pauses.Length && _pauses[_pauseIndex].PauseTime <= time)
            {
                _pauseIndex++;
            }

            _lastVisualTime = time;

            GameManager.IsSeekingReplay = false;
        }

        private void OnNavigationEvent(NavigationContext context)
        {
            if (context.Action == MenuAction.Select)
            {
                ToggleHUD();
            }
            else if (context.Action == MenuAction.Start)
            {
                GameManager.TogglePause();
            }
        }

        private void ShowPauseNotification(double pauseLength)
        {
            _notificationText.SetText($"Song paused for {TimeSpan.FromSeconds(pauseLength):s\\.f} seconds");
            _notificationArea.SetActive(true);
            UniTask.Delay(TimeSpan.FromSeconds(2)).ContinueWith(() => _notificationArea.SetActive(false)).Forget();
        }
    }
}
