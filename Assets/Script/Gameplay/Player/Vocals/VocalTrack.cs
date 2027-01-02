using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.Assertions;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Core.Logging;
using YARG.Gameplay.HUD;
using YARG.Gameplay.Visuals;
using YARG.Helpers.Extensions;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Settings;

namespace YARG.Gameplay.Player
{
    public partial class VocalTrack : GameplayBehaviour
    {
        private enum PartColorAssignment
        {
            None,
            FreeHarmoniesFallback,
            FixedPart,
        }

        private struct Range
        {
            public float Min;
            public float Max;

            public Range(float min, float max)
            {
                Min = min;
                Max = max;
            }

            public Range(VocalsRangeShift range)
            {
                // Pad out range based on note width
                float minPitch = range.MinimumPitch - NOTE_WIDTH_MULTIPLIER / 2;
                float maxPitch = range.MaximumPitch + NOTE_WIDTH_MULTIPLIER / 2;

                // Ensure range is at least a minimum size
                float rangeMiddle = (range.MaximumPitch + range.MinimumPitch) / 2;
                Min = Math.Min(rangeMiddle - (MINIMUM_SEMITONE_RANGE / 2), minPitch);
                Max = Math.Max(rangeMiddle + (MINIMUM_SEMITONE_RANGE / 2), maxPitch);

                var rangePadding = (Max - Min) * RANGE_PADDING_PERCENT;
                Min -= rangePadding;
                Max += rangePadding;
            }
        }

        private static readonly int _alphaMultiplier = Shader.PropertyToID("AlphaMultiplier");
        private static readonly int _laneColor1 = Shader.PropertyToID("_LaneColor1");
        private static readonly int _laneColor2 = Shader.PropertyToID("_LaneColor2");
        private static readonly int _laneColor3 = Shader.PropertyToID("_LaneColor3");
        private static readonly int _laneCount = Shader.PropertyToID("_LaneCount");

        public Color[] Colors { get; } = new Color[3];
        internal Instrument SourceInstrument => _originalVocalsTrack.Instrument;
        private readonly PartColorAssignment[] _partColorAssignments = new PartColorAssignment[3];
        private MaterialPropertyBlock _trackMaterialProperties;

        /// <summary>
        /// Time offset relative to 1.0 note speed
        /// </summary>
        public const float SPAWN_TIME_OFFSET = 25f;

        public float SpawnTimeOffset => SPAWN_TIME_OFFSET / TrackSpeed;

        // NOTE: all of these top and bottom edge variables are relative to the note spawners
        // which are off by 0.07 units. I'm not entirely sure where this offset originated from,
        // however it should eventually be fixed.

        /// <summary>
        /// The top edge of the vocal highway track when playing with 1 lyric lane
        /// </summary>
        private const float TRACK_TOP_ONE_LANE = 1.25f;

        /// <summary>
        /// The top edge of the vocal highway track when playing with 2 lyric lanes
        /// </summary>
        private const float TRACK_TOP_TWO_LANE = 0.93f;

        /// <summary>
        /// The top edge of the vocal highway track when playing with 3 lyric lanes
        /// </summary>
        private const float TRACK_TOP_THREE_LANE = 0.64f;

        /// <summary>
        /// The bottom edge of the vocal highway track
        /// </summary>
        private const float TRACK_BOTTOM = -0.63f;

        /// <summary>
        /// The amount of additional padding to apply to the visible semi-tone range, expressed as a percentage.
        /// </summary>
        private const float RANGE_PADDING_PERCENT = 0.1f;

        private const float NOTE_WIDTH_MULTIPLIER = 1.5f;

        /// <summary>
        /// The minimum vocal range that should be displayed on the vocal highway, in semi-tones.
        /// </summary>
        private const float MINIMUM_SEMITONE_RANGE = 20;

        /// <summary>
        /// The minimum amount of time a vocal range shift should take, in seconds.
        /// </summary>
        private const double MINIMUM_SHIFT_TIME = 0.25;

        /// <summary>
        /// The standard scaling factor for vocal scroll speeds.
        /// </summary>
        private const float STANDARD_SCROLL_SPEED = 5f;

        /// <summary>
        /// The minimum allowed aspect ratio for the vocal track
        /// </summary>
        private const float MIN_ASPECT_RATIO = 8.0f;

        /// <summary>
        /// The maximum allowed aspect ratio for the vocal track
        /// </summary>
        private const float MAX_ASPECT_RATIO = 13.0f;

        [SerializeField]
        private VocalsPlayer _vocalPlayerPrefab;
        [SerializeField]
        private VocalPercussionTrack _percussionTrackPrefab;

        [Space]
        [SerializeField]
        private MeshRenderer _trackRenderer;
        [SerializeField]
        private Material[] _trackMaterials;

        [Space]
        [SerializeField]
        private MeshRenderer _oneLaneGuidelineRenderer;
        [SerializeField]
        private MeshRenderer _twoLaneGuidelineRenderer;
        [SerializeField]
        private MeshRenderer _threeLaneGuidelineRenderer;

        [Space]
        [SerializeField]
        private MeshRenderer _oneLaneStarpowerOverlay;
        [SerializeField]
        private MeshRenderer _twoLaneStarpowerOverlay;
        [SerializeField]
        private MeshRenderer _threeLaneStarpowerOverlay;

        [Space]
        [SerializeField]
        private CountdownDisplay _countdownDisplay;

        [Space]
        [SerializeField]
        private Camera _trackCamera;
        [SerializeField]
        private Transform _playerContainer;
        [SerializeField]
        private Transform _percussionTrackContainer;
        [SerializeField]
        private VocalLyricContainer _lyricContainer;

        [Space]
        [SerializeField]
        private Pool[] _notePools;
        [SerializeField]
        private Pool _talkiePool;
        [SerializeField]
        private Pool _phraseLinePool;

        private readonly List<VocalsPlayer> _vocalPlayers = new();

        private RectTransform _vocalsImage;

        private float _currentTrackTop;
        private float _currentTrackBottom = TRACK_BOTTOM;

        // Authored layout, cached so lyric lane stretching is always applied from the prefab values
        private Vector3[] _baseNoteAreaPositions;
        private Vector3[] _baseNoteAreaScales;
        private float[] _baseHeldTextZ;
        private Material _starpowerMaterial;

        private VocalsTrack _originalVocalsTrack;
        private VocalsTrack _vocalsTrack;

        private Material _guidelineMaterial;
        private TextMeshPro _lyricWidthTester;

        private bool _isRangeChanging;
        private Range _viewRange;
        private Range _targetRange;
        private Range _previousRange;

        private int _nextRangeIndex = 1;
        private double _changeStartTime;
        private double _changeEndTime;

        private static int _totalHarms;

        public float TrackSpeed { get; private set; }

        public int LyricLaneCount { get; private set; }

        [HideInInspector]
        public bool AllowStarPower;

        /// <summary>
        /// The original (full-song) vocals track, before any practice section clipping.
        /// Used by systems such as <see cref="Gameplay.Player.GuidePitchManager"/> that
        /// need access to the complete note data.
        /// </summary>
        public VocalsTrack OriginalVocalsTrack => _originalVocalsTrack;

        /// <summary>
        /// How far unselected harmony parts' note colors are pulled toward grey when the
        /// practice guide pitch is enabled (0 = unchanged, 1 = fully grey).
        /// </summary>
        private const float UNSELECTED_DESATURATION = 1.0f;

        /// <summary>
        /// How much alpha unselected harmony parts' note colors keep when the practice guide
        /// pitch is enabled (1 = fully opaque, 0 = invisible). Unselected elements stay faintly
        /// visible: the talkie shaders (VocalsTalkieFade shadergraph, via VocalTalkieElement)
        /// consume alpha and apply their own 0.2 fade, so 0.5 here renders unselected talkies
        /// at half their normal opacity (0.5 × the talkie shader's 0.2 fade = ~10%),
        /// still greyscale. The note
        /// lines and glow (VocalsColorFade / VocalsGlow shadergraphs) use alpha-ignoring
        /// shaders, so they remain visible greyscale.
        /// </summary>
        private const float UNSELECTED_ALPHA = 0.5f;

        /// <summary>
        /// The harmony part currently targeted by the practice-mode guide pitch, or -1 when
        /// guide pitch is off (the default outside practice mode). While set, note visuals of
        /// the other harmony parts render desaturated. Kept in sync by
        /// <see cref="Gameplay.Player.GuidePitchManager"/>.
        /// </summary>
        public int GuidePitchPart { get; private set; } = -1;

        /// <summary>
        /// Returns the display color for a harmony part's note visuals. When the practice
        /// guide pitch is enabled, parts other than the guide-selected part are desaturated
        /// and dimmed so the sung part stays visually dominant: unselected talkies render
        /// at half their normal opacity (0.5 × the talkie shader's 0.2 fade = ~10%, see
        /// <see cref="UNSELECTED_ALPHA"/>) and stay greyscale. (The alpha only applies to
        /// elements whose shaders use the color's alpha — currently talkies; note tubes
        /// and glow use alpha-ignoring shaders and remain visible greyscale.)
        /// </summary>
        public Color GetPartColor(int harmonyPart)
        {
            var color = Colors[harmonyPart];
            if (GuidePitchPart >= 0 && harmonyPart != GuidePitchPart)
            {
                color = Color.Lerp(color, Desaturated(color), UNSELECTED_DESATURATION);
                color.a *= UNSELECTED_ALPHA;
            }

            return color;
        }

        private static Color Desaturated(Color color)
        {
            float gray = color.grayscale;
            return new Color(gray, gray, gray, color.a);
        }

        /// <summary>
        /// Called by <see cref="Gameplay.Player.GuidePitchManager"/> whenever the guide pitch
        /// state changes. Re-tints note elements already on screen; elements spawned
        /// afterwards pick the state up in their color initialization.
        /// </summary>
        public void SetGuidePitchPart(int part)
        {
            if (GuidePitchPart == part)
            {
                return;
            }

            GuidePitchPart = part;

            foreach (var pool in _notePools)
            {
                foreach (var pooled in pool.AllSpawned)
                {
                    if (pooled is not VocalNoteElement note)
                        continue;

                    note.RefreshColor();
                    note.UpdateLinePoints();
                }
            }

            foreach (var pooled in _talkiePool.AllSpawned)
            {
                if (pooled is VocalTalkieElement talkie)
                {
                    talkie.RefreshColor();
                }
            }
        }

        public float CurrentNoteWidth =>
            ((_currentTrackTop - _currentTrackBottom) / (_viewRange.Max - _viewRange.Min)) * NOTE_WIDTH_MULTIPLIER;

        protected override void GameplayAwake()
        {
            _trackMaterialProperties = new MaterialPropertyBlock();

            // Remember the prefab's note area layout and held lyric heights before anything moves them.
            // ApplyLyricLaneScale() always works from these originals, so stretching the lyric lanes
            // never compounds if it runs more than once.

            // Guidelines and star power overlays: position and height of the note area quads
            var noteArea = NoteAreaRenderers;
            _baseNoteAreaPositions = new Vector3[noteArea.Length];
            _baseNoteAreaScales = new Vector3[noteArea.Length];
            for (int i = 0; i < noteArea.Length; i++)
            {
                _baseNoteAreaPositions[i] = noteArea[i].transform.localPosition;
                _baseNoteAreaScales[i] = noteArea[i].transform.localScale;
            }

            // Held static lyric text: vertical position of each lane's text
            _baseHeldTextZ = new float[_staticLyricHoldText.Length];
            for (int i = 0; i < _staticLyricHoldText.Length; i++)
            {
                _baseHeldTextZ[i] = _staticLyricHoldText[i].transform.localPosition.z;
            }
        }

        private void Start()
        {
            Assert.AreEqual(_notePools.Length, 3,
                "Note pools must be of length three (one for each harmony part).");
        }

        /// <summary>
        /// Returns the vocal track's camera for registration
        /// with <see cref="HighwayCameraRendering"/>. The camera's standalone rendering is
        /// disabled here so the shared highway camera owns the output.
        /// </summary>
        public Camera GetTrackCamera()
        {
            return _trackCamera;
        }

        public void InitializeCamera(RectTransform vocalsImage)
        {
            _vocalsImage = vocalsImage;

            // Reset the Rect to full screen. HighwayCameraRendering applies the vocal layout
            // through the orthographic projection matrix.
            _trackCamera.rect = new Rect(0, 0, 1, 1);

            // Disable standalone rendering. HighwayCameraRendering still uses this camera
            // as a matrix/config source for shared highway rendering.
            _trackCamera.enabled = false;
        }

        public Rect GetVocalLayoutRect()
        {
            var vocalsSize = _vocalsImage.ToScreenSpace();
            var imageAspectRatio = vocalsSize.width / vocalsSize.height;
            var clampedAspectRatio = Math.Clamp(imageAspectRatio, MIN_ASPECT_RATIO, MAX_ASPECT_RATIO);

            float heightPixels = vocalsSize.height;
            float widthPixels = heightPixels * clampedAspectRatio;

            // Convert to normalized coordinates
            float heightNormalized = heightPixels / Screen.height;
            float widthNormalized = widthPixels / Screen.width;

            // Center horizontally and position below stats overlay
            float xPos = (1.0f - widthNormalized) / 2.0f;
            var statsHeightNormalized = StatsManager.Instance.GetComponent<RectTransform>().ToScreenSpace().height / Screen.height;
            float yPos = 1.0f - heightNormalized - statsHeightNormalized;

            return new Rect(xPos, yPos, widthNormalized, heightNormalized);
        }

        public void Initialize(VocalsTrack vocalsTrack, YargPlayer primaryPlayer, float? trackSpeed)
        {
            _originalVocalsTrack = vocalsTrack;

            // Each lane is assigned later by the player singing that part. Start
            // with the legacy defaults so unclaimed lanes are not affected by the
            // profile of whichever player initialized the shared vocal track.
            bool isHarmony = vocalsTrack.Instrument is Instrument.Harmony or Instrument.PartyVocals;
            Array.Clear(_partColorAssignments, 0, _partColorAssignments.Length);
            for (int i = 0; i < Colors.Length; i++)
            {
                Colors[i] = ColorProfile.Default.Vocals.GetPartColor(i, isHarmony).ToUnityColor();
            }

            // Apply the modifiers of the primary player. All players should have the
            // same modifier(s) chosen.
            foreach (var part in _originalVocalsTrack.Parts)
            {
                primaryPlayer.Profile.ApplyVocalModifiers(part);
            }

            _vocalsTrack = _originalVocalsTrack.Clone();

            float scalingFactor;

            // If the chart provided a vocal scrolling speed, use it. Note that the default value of 2300 in DTAs
            // is treated as no value.
            if (trackSpeed is not null)
            {
                scalingFactor = trackSpeed.Value;
            }

            // If we're in scrolling lyrics mode and weren't provided a vocal scroll speed, determine if we need
            // to increase the speed to keep the lyrics from being pushed too far out of sync.
            else if (!SettingsManager.Settings.StaticVocalsMode.Value)
            {
                scalingFactor = GetScrollSpeedScalingFactor(vocalsTrack.Parts);
            }

            // If we're in static lyrics mode, we don't need to worry about checking the lyric offsets.
            else
            {
                scalingFactor = 1f;
            }

            TrackSpeed = scalingFactor * STANDARD_SCROLL_SPEED;

            _lyricContainer.TrackSpeed = TrackSpeed;

            // Reset first
            _totalHarms = 0;

            // Get the number of harmony parts in the song
            var parts = _vocalsTrack.Parts;
            foreach (var part in parts)
            {
                if (part.IsHarmony && part.NotePhrases.Count > 0)
                {
                    _totalHarms++;
                }
            }

            // Choose the correct amount of lanes
            LyricLaneCount = 1;
            if (vocalsTrack.Instrument == Instrument.Harmony || vocalsTrack.Instrument == Instrument.PartyVocals)
            {
                LyricLaneCount = _totalHarms switch
                {
                    1 => 1, // Just in case there's a 1-harm chart
                    2 => 2,
                    3 => SettingsManager.Settings.UseThreeLaneLyricsInHarmony.Value ? 3 : 2,
                    _ => 3,
                };
            }

            // Create trackers and indices
            _phraseMarkerIndices = new int[parts.Count];
            _scrollingNoteTrackers = new ScrollingPhraseNoteTracker[parts.Count];
            _scrollingLyricTrackers = new ScrollingPhraseNoteTracker[parts.Count];
            _staticPhraseTrackers = new StaticPhraseTracker[parts.Count];
            _staticPhraseQueues = new Queue<VocalStaticLyricPhraseElement>[parts.Count];



            // Create PhraseNoteTrackers
            for (int i = 0; i < parts.Count; i++)
            {
                _scrollingNoteTrackers[i] = new ScrollingPhraseNoteTracker(parts[i], false);
                _scrollingLyricTrackers[i] = new ScrollingPhraseNoteTracker(parts[i], true);
                _staticPhraseTrackers[i] = CreateStaticPhraseTracker(parts, i);
                _staticPhraseQueues[i] = new Queue<VocalStaticLyricPhraseElement>();
            }

            // Set the correct track material and track top constant
            _trackRenderer.material = _trackMaterials[LyricLaneCount - 1];
            RefreshTrackLaneColors();
            _currentTrackTop = LyricLaneCount switch
            {
                1 => TRACK_TOP_ONE_LANE,
                2 => TRACK_TOP_TWO_LANE,
                3 => TRACK_TOP_THREE_LANE,
                _ => throw new Exception("Unreachable.")
            };

            // Initialize the starpower overlays
            _oneLaneStarpowerOverlay.gameObject.SetActive(LyricLaneCount == 1);
            _twoLaneStarpowerOverlay.gameObject.SetActive(LyricLaneCount == 2);
            _threeLaneStarpowerOverlay.gameObject.SetActive(LyricLaneCount == 3);
            _starpowerMaterial = LyricLaneCount switch
            {
                1 => _oneLaneStarpowerOverlay.material,
                2 => _twoLaneStarpowerOverlay.material,
                3 => _threeLaneStarpowerOverlay.material,
                _ => throw new Exception("Unreachable.")
            };

            // Initialize the guideline renderers
            _oneLaneGuidelineRenderer.gameObject.SetActive(LyricLaneCount == 1);
            _twoLaneGuidelineRenderer.gameObject.SetActive(LyricLaneCount == 2);
            _threeLaneGuidelineRenderer.gameObject.SetActive(LyricLaneCount == 3);
            _guidelineMaterial = LyricLaneCount switch
            {
                1 => _oneLaneGuidelineRenderer.material,
                2 => _twoLaneGuidelineRenderer.material,
                3 => _threeLaneGuidelineRenderer.material,
                _ => throw new Exception("Unreachable.")
            };

            if (SettingsManager.Settings.StaticVocalsMode.Value)
            {
                foreach (var heldPhraseEl in _staticLyricHoldText)
                {
                    heldPhraseEl.Initialize();
                }

                switch (LyricLaneCount)
                {
                    case 1:
                        _staticLyricHoldText[1].gameObject.SetActive(false);
                        _staticLyricHoldText[2].gameObject.SetActive(false);
                        break;
                    case 2:
                        _staticLyricHoldText[2].gameObject.SetActive(false);
                        _staticLyricHoldText[1].transform.localPosition =
                            _staticLyricHoldText[2].transform.localPosition;
                        break;
                }
            }
            else
            {
                foreach (var heldPhraseEl in _staticLyricHoldText)
                {
                    heldPhraseEl.gameObject.SetActive(false);
                }
            }

            ApplyLyricLaneScale();

            // this should never happen, yell in the logs if it does
            if (_vocalsTrack.RangeShifts.Count < 1)
            {
                YargLogger.Fail("No vocal range shifts were calculated!");
                _vocalsTrack.RangeShifts.Add(new(48, 72, 0, 0, 0, 0));
            }

            // Set pitch range
            SetRange(_vocalsTrack.RangeShifts[0]);

            // Hide overlay
            _starpowerMaterial.SetFloat(_alphaMultiplier, 0f);

            PrepareLyricSpawns();
            PrewarmVocalPools();

            AllowStarPower = true;
        }

        /// <summary>
        /// Applies a vocal player's selected color profile to the parts that player can sing.
        /// A fixed-part singer owns their lane's color. Free Harmonies supplies profile colors
        /// for every otherwise-unclaimed part, regardless of player initialization order.
        /// </summary>
        public void AssignPartColor(YargPlayer player)
        {
            var session = player.VocalSession;
            if (session.SourceInstrument != SourceInstrument)
            {
                return;
            }

            bool isHarmony = session.SourceInstrument == Instrument.Harmony;
            if (session.EffectiveSelection == VocalChartSelection.Harmonies)
            {
                bool changed = false;
                for (int partIndex = 0; partIndex < Colors.Length; partIndex++)
                {
                    changed |= TryAssignPartColor(player, partIndex, isHarmony,
                        PartColorAssignment.FreeHarmoniesFallback);
                }

                if (changed)
                {
                    RefreshTrackLaneColors();
                }
                return;
            }

            int fixedPartIndex = session.EffectiveSelection.GetHarmonyPartIndex() ?? 0;
            if (TryAssignPartColor(player, fixedPartIndex, isHarmony, PartColorAssignment.FixedPart))
            {
                RefreshTrackLaneColors();
            }
        }

        private bool TryAssignPartColor(YargPlayer player, int partIndex, bool isHarmony,
            PartColorAssignment assignment)
        {
            if (partIndex < 0 || partIndex >= Colors.Length)
            {
                YargLogger.LogFormatWarning("Cannot assign vocal color for out-of-range part {0}.", partIndex);
                return false;
            }

            // The first assignment at a given priority wins. A fixed-part singer may replace
            // an earlier Free Harmonies fallback, but a fallback never replaces a fixed owner.
            if ((int) _partColorAssignments[partIndex] >= (int) assignment)
            {
                return false;
            }

            Colors[partIndex] = player.ColorProfile.Vocals
                .GetPartColor(partIndex, isHarmony)
                .ToUnityColor();
            _partColorAssignments[partIndex] = assignment;
            return true;
        }

        private void RefreshTrackLaneColors()
        {
            _trackRenderer.GetPropertyBlock(_trackMaterialProperties);
            _trackMaterialProperties.SetColor(_laneColor1, Colors[0]);
            _trackMaterialProperties.SetColor(_laneColor2, Colors[1]);
            _trackMaterialProperties.SetColor(_laneColor3, Colors[2]);
            _trackMaterialProperties.SetFloat(_laneCount, LyricLaneCount);
            _trackRenderer.SetPropertyBlock(_trackMaterialProperties);
        }

        public VocalsPlayer CreatePlayer()
        {
            var player = Instantiate(_vocalPlayerPrefab, _playerContainer);
            _vocalPlayers.Add(player);

            return player;
        }

        public VocalPercussionTrack CreatePercussionTrack()
        {
            var percussionTrack = Instantiate(_percussionTrackPrefab, _percussionTrackContainer);

            // Space out the percussion tracks evenly
            const float FULL_HEIGHT = TRACK_TOP_ONE_LANE - TRACK_BOTTOM;
            var offset = FULL_HEIGHT / (_percussionTrackContainer.childCount + 1);
            for (int i = 0; i < _percussionTrackContainer.childCount; i++)
            {
                var child = _percussionTrackContainer.GetChild(i);
                child.localPosition = child.localPosition.WithZ(TRACK_TOP_ONE_LANE - offset * (i + 1));
            }

            return percussionTrack;
        }

        public void UpdateCountdown(double countdownLength, double endTime)
        {
            if (_countdownDisplay == null)
            {
                return;
            }

            _countdownDisplay.UpdateCountdown(countdownLength, endTime);
        }

        private void Update()
        {
            double time = GameManager.VisualTime;

            // Handle range changes
            var ranges = _vocalsTrack.RangeShifts;
            while (_nextRangeIndex < ranges.Count && ranges[_nextRangeIndex].Time < time)
            {
                StartRangeChange(ranges[_nextRangeIndex]);
                _nextRangeIndex++;
            }

            // Update the range
            if (_isRangeChanging)
            {
                float changePercent = (float)YargMath.InverseLerpD(_changeStartTime, _changeEndTime, time);

                if (changePercent >= 1f)
                {
                    // If the change has finished, stop!
                    _isRangeChanging = false;
                    _viewRange.Min = _targetRange.Min;
                    _viewRange.Max = _targetRange.Max;
                    UpdateHighwayGuidelines();
                }
                else
                {
                    float newMin = Mathf.Lerp(_previousRange.Min, _targetRange.Min, changePercent);
                    float newMax = Mathf.Lerp(_previousRange.Max, _targetRange.Max, changePercent);

                    _viewRange.Min = newMin;
                    _viewRange.Max = newMax;
                    UpdateHighwayGuidelines();
                }

                // Update notes to match new range values
                // Doing this in VocalNoteElement.UpdateElement is less reliable
                // and doesn't correctly update in the last frame of the range shift
                foreach (var pool in _notePools)
                {
                    foreach (var pooled in pool.AllSpawned)
                    {
                        if (pooled is not VocalNoteElement note)
                            continue;

                        note.UpdateLinePoints();
                    }
                }
            }

            // Try to spawn lyrics and notes
            UpdateSpawning();

            // Fade on/off the starpower overlay
            bool starpowerActive = IsAnyStarPowerActive();
            float currentStarpower = _starpowerMaterial.GetFloat(_alphaMultiplier);
            if (starpowerActive)
            {
                _starpowerMaterial.SetFloat(_alphaMultiplier,
                    Mathf.Lerp(currentStarpower, 1f, Time.deltaTime * 2f));
            }
            else
            {
                _starpowerMaterial.SetFloat(_alphaMultiplier,
                    Mathf.Lerp(currentStarpower, 0f, Time.deltaTime * 4f));
            }
        }

        private bool IsAnyStarPowerActive()
        {
            for (int i = 0; i < _vocalPlayers.Count; i++)
            {
                if (_vocalPlayers[i].Engine.EngineStats.IsStarPowerActive)
                {
                    return true;
                }
            }

            return false;
        }

        private void UpdateHighwayGuidelines()
        {
            const int DEFAULT_GUIDELINE_SCALE = 24;     // The semi-tone range of the guideline texture

            var scale = (_viewRange.Max - _viewRange.Min) / DEFAULT_GUIDELINE_SCALE;
            var offset = (_viewRange.Min % DEFAULT_GUIDELINE_SCALE) / DEFAULT_GUIDELINE_SCALE;
            _guidelineMaterial.mainTextureOffset = new Vector2(1, offset);
            _guidelineMaterial.mainTextureScale = new Vector2(1, scale);
        }

        private void SetRange(VocalsRangeShift range)
        {
            _previousRange = _viewRange;
            _targetRange = new Range(range);
            _viewRange = _targetRange;

            _changeStartTime = range.Time;
            _changeEndTime = range.Time;
            _isRangeChanging = false;

            UpdateHighwayGuidelines();
        }

        private void StartRangeChange(VocalsRangeShift range)
        {
            _previousRange = _viewRange;
            _targetRange = new Range(range);

            _changeStartTime = range.Time;
            _changeEndTime = range.Time + Math.Max(MINIMUM_SHIFT_TIME, range.TimeLength);
            _isRangeChanging = true;

            // UpdateHighwayGuidelines() is not needed here as it is handled in Update().
        }

        // Lyric lane stretching for vocal font scaling.
        // These are V coordinates (0 = bottom, 1 = top) on the authored track textures.
        private const float LANE_BORDER_LO = 0.02f;
        private const float LANE_BORDER_HI = 0.98f;
        private const float BOTTOM_BAND_TOP = 0.20f;
        private const float TOP_BANDS_BOTTOM_TWO_LANE = 0.855f;
        private const float TOP_BANDS_BOTTOM_THREE_LANE = 0.70f;

        private static readonly int _bottomBandShown = Shader.PropertyToID("_BottomBandShown");
        private static readonly int _topBandStart = Shader.PropertyToID("_TopBandStart");
        private static readonly int _topBandShown = Shader.PropertyToID("_TopBandShown");

        // Guidelines and star power overlays for 1, 2 and 3 lanes, all sized to the note area
        private MeshRenderer[] NoteAreaRenderers => new[]
        {
            _oneLaneGuidelineRenderer, _twoLaneGuidelineRenderer, _threeLaneGuidelineRenderer,
            _oneLaneStarpowerOverlay, _twoLaneStarpowerOverlay, _threeLaneStarpowerOverlay,
        };

        /// <summary>
        /// How much of the vocal font scaling the lyric lanes grow by. Growing them by the full
        /// scale would squish the note area too much at 2x, so they grow by part of it.
        /// </summary>
        private const float LYRIC_LANE_GROWTH = 0.4f;

        /// <summary>
        /// How much taller the lyric lanes are than authored. Grows with vocal font scaling,
        /// but only by part of it (<see cref="LYRIC_LANE_GROWTH"/>), to keep as much of the note area as possible.
        /// </summary>
        private static float LyricLaneScale =>
            1f + (VocalLyricContainer.VocalFontScale - 1f) * LYRIC_LANE_GROWTH;

        /// <summary>
        /// Stretches the lyric lanes so scaled lyrics fit in them: the bottom lane grows upward,
        /// the harmony lanes grow downward, and the note area between them shrinks to make room.
        /// The track texture, lyric positions, note range, guidelines and star power overlay all move together.
        /// </summary>
        private void ApplyLyricLaneScale()
        {
            float laneScale = LyricLaneScale;
            float topBandsBottom = LyricLaneCount switch
            {
                1 => LANE_BORDER_HI, // No harmony lanes, so nothing to grow at the top
                2 => TOP_BANDS_BOTTOM_TWO_LANE,
                3 => TOP_BANDS_BOTTOM_THREE_LANE,
                _ => throw new Exception("Unreachable.")
            };

            // Where the band edges end up once stretched, in texture V
            float bottomBandShown = LANE_BORDER_LO + (BOTTOM_BAND_TOP - LANE_BORDER_LO) * laneScale;
            float topBandsShown = LANE_BORDER_HI - (LANE_BORDER_HI - topBandsBottom) * laneScale;

            _trackRenderer.GetPropertyBlock(_trackMaterialProperties);
            _trackMaterialProperties.SetFloat(_bottomBandShown, bottomBandShown);
            _trackMaterialProperties.SetFloat(_topBandStart, topBandsBottom);
            _trackMaterialProperties.SetFloat(_topBandShown, topBandsShown);
            _trackRenderer.SetPropertyBlock(_trackMaterialProperties);

            // The track is a quad: its height is its Y scale, centered on its Z position
            var trackTransform = _trackRenderer.transform;
            float trackHeight = trackTransform.localScale.y;
            float trackBottomZ = trackTransform.localPosition.z - trackHeight / 2f;

            // Moves a vertical position the same way the shader stretches the texture under it
            float RemapZ(float z)
            {
                float v = (z - trackBottomZ) / trackHeight;
                if (v > LANE_BORDER_LO && v <= BOTTOM_BAND_TOP)
                {
                    v = LANE_BORDER_LO + (v - LANE_BORDER_LO) * laneScale;
                }
                else if (v >= topBandsBottom && v < LANE_BORDER_HI)
                {
                    v = LANE_BORDER_HI - (LANE_BORDER_HI - v) * laneScale;
                }

                return trackBottomZ + v * trackHeight;
            }

            _lyricContainer.RepositionLanes(RemapZ);

            for (int i = 0; i < _staticLyricHoldText.Length; i++)
            {
                // With 2 lanes, the middle held text is drawn in the top lane (see Initialize)
                float baseZ = LyricLaneCount == 2 && i == 1 ? _baseHeldTextZ[2] : _baseHeldTextZ[i];
                var t = _staticLyricHoldText[i].transform;
                t.localPosition = t.localPosition.WithZ(RemapZ(baseZ));
            }

            // Hand the space the lanes gained over from the note area
            float bottomGrowth = (bottomBandShown - BOTTOM_BAND_TOP) * trackHeight;
            float topGrowth = (topBandsBottom - topBandsShown) * trackHeight;
            _currentTrackBottom = TRACK_BOTTOM + bottomGrowth;
            _currentTrackTop -= topGrowth;

            var noteArea = NoteAreaRenderers;
            for (int i = 0; i < noteArea.Length; i++)
            {
                var t = noteArea[i].transform;
                t.localPosition = _baseNoteAreaPositions[i].WithZ(
                    _baseNoteAreaPositions[i].z + (bottomGrowth - topGrowth) / 2f);
                t.localScale = _baseNoteAreaScales[i].WithY(
                    _baseNoteAreaScales[i].y - bottomGrowth - topGrowth);
            }
        }

        public float GetPosForTime(double time)
        {
            return (float)time * TrackSpeed;
        }

        public float GetPosForPitch(float pitch)
        {
            float rangePercent = Mathf.InverseLerp(_viewRange.Min, _viewRange.Max, pitch);
            var trackPosition = Mathf.Lerp(_currentTrackBottom, _currentTrackTop, rangePercent);
            return Mathf.Clamp(trackPosition, _currentTrackBottom, _currentTrackTop);
        }

        public void ResetPracticeSection() => SkipTo(double.MinValue);

        public void SkipTo(double time)
        {
            // Skip if no vocals
            if (!gameObject.activeSelf) return;

            // Reset indices
            for (int i = 0; i < _scrollingNoteTrackers.Length; i++)
            {
                _phraseMarkerIndices[i] = GetFirstPhraseLineIndex(i, time);
                _scrollingNoteTrackers[i]?.SkipToNote(time);
                _scrollingLyricTrackers[i]?.SkipToLyric(time);
                int leftmostStaticPhraseIndex = _staticPhraseTrackers[i]?.SkipTo(time) ?? 0;
                _staticPhraseQueues[i]?.Clear();
                _highestEnqueuedPhrasePairIndices[i] = leftmostStaticPhraseIndex - 1;
                _rightEdges[i] = DEFAULT_STATIC_LYRICS_RIGHT_EDGE;
                _noMoreStaticPhrases[i] = false;
                _staticLyricHoldText[i].Reset();
            }


            // Return everything
            foreach (var pool in _notePools)
            {
                pool.ReturnAllObjects();
            }

            _lyricContainer.ResetVisuals();
            _talkiePool.ReturnAllObjects();

            // Reset pitch range
            // SetPracticeSection() already takes care of removing irrelevant ranges,
            // so we can just use the first range here
            _nextRangeIndex = 1;
            SetRange(_vocalsTrack.RangeShifts[0]);
        }

        private int GetFirstPhraseLineIndex(int harmonyIndex, double time)
        {
            if (harmonyIndex >= _vocalsTrack.Parts.Count)
            {
                return 0;
            }

            var phrases = _vocalsTrack.Parts[harmonyIndex].NotePhrases;
            int index = phrases.FindIndex(phrase => phrase.TimeEnd >= time);
            return index >= 0 ? index : phrases.Count;
        }

        public void SetPracticeSection(uint start, uint end)
        {
            // Skip if no vocals
            if (!gameObject.activeSelf)
            {
                return;
            }

            _vocalsTrack = _originalVocalsTrack.CloneInTickRange(start, end);
            if (_vocalsTrack.RangeShifts.Count == 0)
            {
                var originalRanges = _originalVocalsTrack.RangeShifts;
                _vocalsTrack.RangeShifts.Add(originalRanges.LastOrDefault(r => r.Tick <= start) ?? originalRanges[0]);
            }

            var parts = _vocalsTrack.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                _scrollingNoteTrackers[i] = new ScrollingPhraseNoteTracker(part, false);
                _scrollingLyricTrackers[i] = new ScrollingPhraseNoteTracker(part, true);
                _staticPhraseTrackers[i] = CreateStaticPhraseTracker(parts, i);
                _staticPhraseQueues[i].Clear();
            }

            PrepareLyricSpawns();
            PrewarmVocalPools();

            ResetPracticeSection();
        }

        private TextMeshPro GetLyricWidthTester()
        {
            if (_lyricWidthTester != null)
            {
                return _lyricWidthTester;
            }

            _lyricWidthTester = gameObject.AddComponent<TextMeshPro>();
            _lyricWidthTester.enabled = false;
            _lyricWidthTester.text = string.Empty;
            return _lyricWidthTester;
        }

        // Should only be used when the chart did not provide an explicit vocal scroll speed. Finds the largest distance
        // between a note tube and its associated lyric element (computed with respect to the default scroll speed). If
        // that distance is too big, returns an increased vocal scroll speed
        private float GetScrollSpeedScalingFactor(List<VocalsPart> parts)
        {
            var textWidthTester = GetLyricWidthTester();

            const float DEFAULT_TRACK_SPEED = 5;
            const int THRESHOLD = 300;

            // Lyrics are drawn wider when vocal font scaling is above 1x, so measure them at that size
            float fontScale = VocalLyricContainer.VocalFontScale;

            var greatestOffset = 0d;

            foreach (var part in parts)
            {
                var lastEdgeTime = double.NegativeInfinity;

                foreach (var phrase in part.NotePhrases)
                {
                    foreach (var lyric in phrase.Lyrics)
                    {
                        if (lyric.PitchSlide)
                        {
                            continue;
                        }

                        if (lyric.Time < lastEdgeTime)
                        {
                            // This lyric is too early to be spawned right on cue, and will have to be offset.
                            // Check if the offset is the biggest we've seen so far
                            greatestOffset = Math.Max(greatestOffset, lastEdgeTime - lyric.Time);
                        }
                        var spawnTime = Math.Max(lyric.Time, lastEdgeTime);

                        textWidthTester.text = lyric.Text;
                        var width = textWidthTester.GetPreferredValues().x * fontScale;

                        lastEdgeTime = spawnTime + (width + VocalLyricContainer.LYRIC_SPACING) / DEFAULT_TRACK_SPEED;
                    }
                }
            }

            if (greatestOffset < THRESHOLD)
            {
                return 1f;
            }

            // Every 200 units past the threshold increases the scaling factor (plus an initial increase for
            // passing the threshold in the first place)
            int severity = (((int)greatestOffset - THRESHOLD) / 200) + 1;

            return 1f + (severity * 0.2f);
        }

        private StaticPhraseTracker CreateStaticPhraseTracker(List<VocalsPart> parts, int index)
        {
            if (SettingsManager.Settings.UseThreeLaneLyricsInHarmony.Value || index == 0)
            {
                // In 3-lane mode, each lane gets its own tracker with no merging.
                // In 2-lane mode, HARM1 still gets its own tracker with no merging.
                return new StaticPhraseTracker(parts[index].StaticLyricPhrases);
            }

            return index switch
            {
                // In 2-lane mode, HARM2 gets HARM3 as a merged part.
                1 => new StaticPhraseTracker(parts[1].MergedStaticLyricPhrases),
                // HARM3 is handled by HARM2 in 2-lane mode.
                _ => null
            };
        }
    }
}
