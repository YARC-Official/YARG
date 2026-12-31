using System;
using UnityEngine;
using YARG.Core.Logging;
using YARG.Gameplay.Player;
using YARG.Helpers.Extensions;
using YARG.Settings;

namespace YARG.Gameplay.Visuals
{
    public class HitWindowDisplay : MonoBehaviour
    {
        private Transform   _transformCache;
        private TrackPlayer _player;
        private GameManager _gameManager;

        private void Awake()
        {
            _player = GetComponentInParent<TrackPlayer>();
            _gameManager = FindAnyObjectByType<GameManager>();

            _transformCache = transform;
            if (!SettingsManager.Settings.ShowHitWindow.Value)
            {
                gameObject.SetActive(false);
            }
        }

        private void Start()
        {
            if (_player is null)
            {
                return;
            }

            SetHitWindowSize();
        }

        public void SetHitWindowSize()
        {
            var window = _player.BaseEngine.CalculateHitWindow();

            double totalWindow = -window.FrontEnd + window.BackEnd;
            double windowCenter = (-window.FrontEnd - window.BackEnd) / 2;

            double videoCalibration = SettingsManager.Settings.VideoCalibration.Value / 1000.0;
            double videoCalibrationInSongTime = videoCalibration * _gameManager.SongSpeed;
            double calibratedCenter = windowCenter + _player.InputCalibration - videoCalibrationInSongTime;

            float length = (float) totalWindow * _player.NoteSpeed;
            float position = (float) calibratedCenter * _player.NoteSpeed;

            // Only update the hit window if it changed
            bool lengthUnchanged = Mathf.Approximately(length, _transformCache.localScale.y);
            bool positionUnchanged = Mathf.Approximately(position, _transformCache.localPosition.z);
            if (lengthUnchanged && positionUnchanged)
            {
                return;
            }

            YargLogger.LogFormatDebug("Updating window to {0}ms at {1}%", Math.Floor(totalWindow * 1000), _player.BaseEngine.BaseParameters.SongSpeed * 100);

            _transformCache.localScale = _transformCache.localScale.WithY(length);
            _transformCache.localPosition = _transformCache.localPosition.WithZ(position);
        }

        private void Update()
        {
            // Player could be null if the hit window display is being used in customisation menu
            if (_player is null)
            {
                return;
            }

            SetHitWindowSize();
        }
    }
}
