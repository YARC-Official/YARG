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
    /// x = -100) so it is rendered into the highway output texture through
    /// the fixed static orthographic camera (see highways.hlsl).
    ///
    /// Position and scale are edited through the HUD edit mode: TrackView
    /// synchronizes a "Fail Meter Edit Target" DraggableHudElement with this
    /// component (same pattern as the highway edit target).
    /// </summary>
    public class FailMeter : MonoBehaviour
    {
        [SerializeField]
        private Transform _needleTemplate;

        // Needle layout relative to the meter root (which sits at the bar
        // center). The needle template is the original 512x350 uGUI canvas
        // (ring + pointer art are pre-offset inside it). The pointer stays at
        // a fixed x for every player; only the ring + icon fan out when
        // needles overlap. The canvas origin sits just right of the bar
        // center so the ring lands on the bar's right edge, matching the
        // reference layout.
        private const float NEEDLE_LOCAL_X = 0.14f;
        private const float NEEDLE_Y_MIN = -2.46f;
        private const float NEEDLE_Y_RANGE = 4.92f;

        // Ring (and icon) offset inside the needle canvas, in needle-local
        // units - lands the ring art center on the pointer's tip side.
        private const float RING_LOCAL_X = 1.045f;

        // Allows some overlap
        private const float HAPPINESS_COLLISION_RANGE = 0.06f;
        private const float NEEDLE_OVERLAP_OFFSET = 0.44f;

        // Per-player depth: the highway render camera sorts transparents along
        // +Z (see HighwayCameraRendering), matching the static ortho camera in
        // highways.hlsl at (-100, 100, -20) looking at +Z. A smaller world z is
        // closer to that camera and paints on top, so later players stack
        // above earlier ones. Values are large enough to survive the render
        // pipeline's sort-key quantization.
        private const float PLAYER_DEPTH_STEP = 0.5f;

        // Instrument icon size in world units inside the ring
        private const float ICON_WORLD_SIZE = 0.38f;

        // Approximate world-space size of the whole meter (bar + needles),
        // used by the HUD edit mode to size the edit target.
        public static readonly Vector2 MeterSizeWorld = new(1.6f, 5.5f);

        private readonly List<EngineManager.EngineContainer> _players = new();
        private readonly List<Transform> _needles = new();
        private readonly List<Transform> _playerIcons = new();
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
            if (SettingsManager.Settings.NoFail.Value != NoFailMode.NoMeter && !gameManager.IsPractice)
            {
                this.gameObject.SetActive(true);
            }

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
                // player's gameplay icon color. Sprites are tight-packed, so scale
                // the renderer to a consistent world size.
                var icon = needle.Find("PlayerIcon").Find("Icon").GetComponent<SpriteRenderer>();
                var spriteName = _players[i].GetInstrumentSprite(_gameManager.Song);
                if (!string.IsNullOrEmpty(spriteName))
                {
                    var sprite = Addressables.LoadAssetAsync<Sprite>(spriteName).WaitForCompletion();
                    if (sprite != null)
                    {
                        icon.sprite = sprite;
                        // Sprites are tight-packed and vary in size; normalize the
                        // icon to a consistent world size (accounting for the
                        // needle's parent scale).
                        icon.color = _gameManager.Players[i].Player.GetGameplayIconColor();
                    }
                }

                // Depth layering instead of sorting orders: the whole needle
                // stack gets a per-player z, and the ring/pointer get small
                // local z offsets so they stack consistently within a needle.
                var playerIcon = needle.Find("PlayerIcon");
                playerIcon.localPosition = playerIcon.localPosition.WithZ(playerIcon.localPosition.z + PLAYER_DEPTH_STEP * i);

                _needles.Add(needle);
                _playerIcons.Add(playerIcon);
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

            var x = _playerIcons[index].localPosition.x + _xOffsets[index] / needle.localScale.x;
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
        /// Called by TrackView when the fail meter edit target is dragged.
        /// </summary>
        public void SetOffset(Vector2 offset)
        {
            transform.position = _defaultWorldPos + (Vector3) offset;
        }

        /// <summary>
        /// Scales the whole meter uniformly. Called by TrackView when the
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
            }
        }
    }
    internal static class FailMeterExtensions
    {
        public static bool IsRegistered(this EngineManager engineManager, EngineManager.EngineContainer player) =>
            engineManager.Engines.Contains(player);
    }
}
