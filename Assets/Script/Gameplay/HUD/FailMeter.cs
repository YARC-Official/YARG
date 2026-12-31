using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AddressableAssets;
using YARG.Core.Engine;
using YARG.Core.Logging;
using YARG.Settings;

namespace YARG.Gameplay.HUD
{
    public enum NoFailMode
    {
        Off,
        On,
        NoMeter
    }

    /// <summary>
    /// Static highway rendering of the band fail meter.
    ///
    /// The meter bar is drawn entirely in the shader
    /// (Assets/Art/Shaders/FailMeterStatic.shader) using the game state
    /// globals for the fill value - no tweens, no UI. The per-player needles
    /// are instantiated from the "Needle" template child (sprite ring +
    /// pointer + instrument icon) and positioned from player happiness.
    ///
    /// The whole hierarchy lives in the static highway region (world
    /// x = -115.333, y = 100) so it is rendered into the highway output
    /// texture through the fixed static orthographic camera (see
    /// highways.hlsl). The prefab position and sizes reproduce the old uGUI
    /// meter's on-screen spot (its bar centered 2% across, 50% up at 16:9);
    /// HUD edit mode offsets it from there. Note the static render happens
    /// inside the highway render target, so the highway camera's
    /// post-processing grades these colors, unlike the old overlay UI.
    ///
    /// Position and scale are edited through the HUD edit mode:
    /// <see cref="FailMeterEditTarget"/> synchronizes a "Fail Meter Edit Target"
    /// <see cref="DraggableHudElement"/> on the HUD canvas with this component.
    /// </summary>
    public class FailMeter : MonoBehaviour
    {
        [SerializeField]
        private Transform _needleTemplate;

        // Needle layout lives in the prefab (the art is the original 512x350
        // uGUI canvas, with the ring + pointer pre-offset inside it). The
        // pointer stays at a fixed x for every player; only the ring + icon
        // fan out when needles overlap.
        //
        // Values reproduce the old uGUI meter: the tooltip travels the same
        // span as the fill rect (bottom 2.87 world below the bar center to
        // 2.87 above it), so the pointer sits exactly at the fill level.
        private const float NEEDLE_Y_MIN = -2.8667f;
        private const float NEEDLE_Y_RANGE = 5.7333f;

        // Allows some overlap
        private const float HAPPINESS_COLLISION_RANGE = 0.06f;

        // World-unit fan-out per overlapping ring (converted to needle-local
        // by dividing by the needle scale). 28 canvas px of the old meter.
        private const float NEEDLE_OVERLAP_OFFSET = 0.4667f;

        // The meter sprites share a render queue above the bar's (see
        // FailMeterSprite.mat / FailMeterStatic.mat render queues), so layering
        // between them is decided by sorting order: icon below ring below
        // pointer, and later players above earlier ones. The base keeps the
        // meter clear of unrelated renderers that use the default order 0.
        private const int PLAYER_SORT_ORDER_BASE = 1000;
        private const int PLAYER_SORT_ORDER_STEP = 3;

        // Approximate world-space size of the whole meter (bar + needles),
        // used by the HUD edit mode to size the edit target.
        public static readonly Vector2 MeterSizeWorld = new(1.6f, 6.0952f);

        private readonly List<EngineManager.EngineContainer> _players = new();
        private readonly List<Transform> _needles = new();
        private readonly List<Transform> _playerIcons = new();
        private readonly List<float> _iconBaseX = new();
        private readonly List<float> _previousHappiness = new();
        private readonly List<float> _xOffsets = new();

        private EngineManager _engineManager;
        private GameManager _gameManager;

        private Vector3 _defaultWorldPos;

        /// <summary>
        /// World position of the meter with no HUD edit offset applied.
        /// Only valid after <see cref="Initialize"/>.
        /// </summary>
        public Vector3 DefaultWorldPosition => _defaultWorldPos;

        /// <summary>Current world position of the meter bar center.</summary>
        public Vector3 MeterCenter => transform.position;

        /// <summary>
        /// Approximate world-space size of the meter (bar + needles).
        /// Used by the HUD edit mode to size the edit target.
        /// </summary>
        public Vector2 SizeWorld => MeterSizeWorld;

        // GameManager will have to initialize us
        public void Initialize(EngineManager engineManager, GameManager gameManager)
        {
            // Hidden in practice mode: failing is not possible there.
            gameObject.SetActive(
                SettingsManager.Settings.NoFail.Value != NoFailMode.NoMeter && !gameManager.IsPractice);

            _gameManager = gameManager;
            _engineManager = engineManager;
            _players.AddRange(engineManager.Engines);

            _defaultWorldPos = transform.position;

            CreateNeedles();

            YargLogger.LogDebug("Initialized fail meter");
        }

        private void CreateNeedles()
        {
            for (int i = 0; i < _players.Count; i++)
            {
                var needle = Instantiate(_needleTemplate, transform);
                needle.name = $"FailMeter Needle {i}";
                needle.gameObject.SetActive(true);

                // Icon from the player's instrument sprite, tinted with the
                // player's gameplay icon color.
                var playerIcon = needle.Find("PlayerIcon");
                var icon = playerIcon.Find("Icon").GetComponent<SpriteRenderer>();
                var spriteName = _players[i].GetInstrumentSprite(_gameManager.Song);
                if (!string.IsNullOrEmpty(spriteName))
                {
                    var sprite = Addressables.LoadAssetAsync<Sprite>(spriteName).WaitForCompletion();
                    if (sprite != null)
                    {
                        icon.sprite = sprite;
                        icon.color = _gameManager.Players[i].Player.GetGameplayIconColor();
                    }
                }

                // Explicit sorting orders: the render queue is shared, and the
                // render camera's transparency sort (view distance along -Y)
                // is dominated by needle height, so it cannot order players.
                int sortOrder = PLAYER_SORT_ORDER_BASE + PLAYER_SORT_ORDER_STEP * i;
                icon.sortingOrder = sortOrder;
                playerIcon.Find("Ring").GetComponent<SpriteRenderer>().sortingOrder = sortOrder + 1;
                needle.Find("Pointer").GetComponent<SpriteRenderer>().sortingOrder = sortOrder + 2;

                _needles.Add(needle);
                _playerIcons.Add(playerIcon);
                _iconBaseX.Add(playerIcon.localPosition.x);
                _previousHappiness.Add(_players[i].Happiness);
                _xOffsets.Add(0f);

                SetNeedleLocalPosition(i);
            }
        }

        private void SetNeedleLocalPosition(int index)
        {
            float happiness = Mathf.Clamp01(_players[index].Happiness);
            var needle = _needles[index];
            needle.localPosition = needle.localPosition.WithY(NEEDLE_Y_MIN + happiness * NEEDLE_Y_RANGE);
        }

        private void SetIconOffset(int index)
        {
            var needle = _needles[index];
            if (needle == null || needle.localScale.x == 0f)
            {
                return;
            }

            var x = _iconBaseX[index] + _xOffsets[index] / needle.localScale.x;
            _playerIcons[index].localPosition = _playerIcons[index].localPosition.WithX(x);
        }

        private void Update()
        {
            // No need for any of this if we're paused anyway
            if (_engineManager == null || _gameManager == null || _gameManager.Paused)
            {
                return;
            }

            for (var i = _players.Count - 1; i >= 0; i--)
            {
                if (!_engineManager.IsRegistered(_players[i]))
                {
                    HidePlayerMeter(i);
                    continue;
                }

                // Check if we will overlap another needle
                int overlap = 0;
                for (var j = i; j >= 0; j--)
                {
                    if (j == i || !_engineManager.IsRegistered(_players[j]))
                    {
                        // Ignore self
                        continue;
                    }

                    if (Math.Abs(_players[i].Happiness - _players[j].Happiness) < HAPPINESS_COLLISION_RANGE)
                    {
                        overlap++;
                    }
                }

                var xOffset = NEEDLE_OVERLAP_OFFSET * overlap;
                if (!Mathf.Approximately(_xOffsets[i], xOffset))
                {
                    _xOffsets[i] = xOffset;
                    SetIconOffset(i);
                }

                // Position from happiness (direct assignment, no tween)
                if (_previousHappiness[i] != _players[i].Happiness)
                {
                    SetNeedleLocalPosition(i);
                    _previousHappiness[i] = _players[i].Happiness;
                }
            }
        }

        private void HidePlayerMeter(int index)
        {
            if (_needles[index] != null && _needles[index].gameObject.activeSelf)
            {
                _needles[index].gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// Applies an offset (in world units) from the default position.
        /// Called by <see cref="FailMeterEditTarget"/> when the fail meter edit target is dragged.
        /// </summary>
        public void SetOffset(Vector2 offset)
        {
            transform.position = _defaultWorldPos + (Vector3) offset;
        }

        /// <summary>
        /// Scales the whole meter uniformly. Called by <see cref="FailMeterEditTarget"/> when the
        /// fail meter edit target is scaled.
        /// </summary>
        public void SetScale(float scale)
        {
            transform.localScale = Vector3.one * scale;
        }

        private void OnDestroy()
        {
            if (_needles != null)
            {
                foreach (var needle in _needles)
                {
                    if (needle != null)
                    {
                        Destroy(needle.gameObject);
                    }
                }
                _needles.Clear();
                _playerIcons.Clear();
                _iconBaseX.Clear();
            }
        }
    }
    internal static class FailMeterExtensions
    {
        public static bool IsRegistered(this EngineManager engineManager, EngineManager.EngineContainer player) =>
            engineManager.Engines.Contains(player);
    }
}
