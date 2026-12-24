using DG.Tweening;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Keys;
using YARG.Core.Engine.Keys.Engines;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Core.Replays;
using YARG.Gameplay.Visuals;
using YARG.Helpers.Extensions;

namespace YARG.Gameplay.Player
{
    public class ProKeysPlayer : TrackPlayer<ProKeysEngine, ProKeysNote>
    {
        public struct RangeShift
        {
            public static readonly RangeShift Default = new()
            {
                Time = 0,
                TimeLength = 0,
                Tick = 0,
                TickLength = 0,
                Key = 0,
            };

            public double Time;
            public double TimeLength;

            public uint Tick;
            public uint TickLength;

            public int Key;
        }

        public struct RangeShiftIndicator
        {
            public double Time;
            public bool LeftSide;
        }

        // The key is really a ProKeysAction, but we have to store it as a regular int because - unlike any other instrument
        // currently - Pro Keys' BRE lanes can change from one BRE to the next within the same song (due to range shifts),
        // meaning we have to pass the indexes to CurrentCoda.
        private Dictionary<int, int> _actionToBreLaneIndex;

        // Record of the most recent time that each BRE lane has been lit up by any of the actions that map to it
        private Dictionary<int, double> _breLaneIndexToMostRecentTime = new();

        public const int WHITE_KEY_VISIBLE_COUNT = 10;
        public const int TOTAL_KEY_COUNT = 25;

        private const int SHIFT_INDICATOR_MEASURES_BEFORE = 4;
        private const int MAX_TOTAL_BRE_LANES = 4;

        protected override float[] StarMultiplierThresholds { get; set; } =
        {
            0.06f, 0.12f, 0.2f, 0.47f, 0.78f, 1.15f
        };

        public KeysEngineParameters EngineParams { get; private set; }

        public override bool ShouldUpdateInputsOnResume => true;

        public float RangeShiftOffset => _currentOffset;

        [Header("Pro Keys Specific")]
        [SerializeField]
        private KeysArray _keysArray;
        [SerializeField]
        private ProKeysTrackOverlay _trackOverlay;
        [SerializeField]
        private Pool _shiftIndicatorPool;
        [SerializeField]
        private KeyedPool _chordBarPool;
        [SerializeField]
        private MeshRenderer _leftOutOfRangeFlasher;
        [SerializeField]
        private MeshRenderer _rightOutOfRangeFlasher;

        private List<RangeShift> _rangeShifts;
        private readonly List<RangeShiftIndicator> _shiftIndicators = new();

        private int _rangeShiftIndex;
        private int _shiftIndicatorIndex;

        private bool _isOffsetChanging;

        private double _offsetStartTime;
        private double _offsetEndTime;

        private float                _previousOffset;
        private float                _currentOffset;
        private float                _targetOffset;
        private int                  _currentIndex;

        private List<LaneParameters> _breLaneParameters;

        private (int minimumKeyInRange, int maximumKeyInRange) _minAndMaxKeysInRange => _rangeShifts[_rangeShiftIndex - 1].Key switch
            {
                ProKeysUtilities.LOW_C => (ProKeysUtilities.LOW_C, ProKeysUtilities.HIGH_E),
                ProKeysUtilities.LOW_D => (ProKeysUtilities.LOW_C_SHARP, ProKeysUtilities.HIGH_F_SHARP),
                ProKeysUtilities.LOW_E => (ProKeysUtilities.LOW_D_SHARP, ProKeysUtilities.HIGH_G_SHARP),
                ProKeysUtilities.LOW_F => (ProKeysUtilities.LOW_F, ProKeysUtilities.HIGH_A_SHARP),
                ProKeysUtilities.LOW_G => (ProKeysUtilities.LOW_F_SHARP, ProKeysUtilities.HIGH_B),
                ProKeysUtilities.LOW_A => (ProKeysUtilities.LOW_G_SHARP, ProKeysUtilities.HIGH_C),
                _ => throw new ArgumentOutOfRangeException("Unexpected Pro Keys range")
            };
        private Tween _leftOutOfRangeTween;
        private Tween _rightOutOfRangeTween;

        protected override InstrumentDifficulty<ProKeysNote> GetNotes(SongChart chart)
        {
            var track = chart.ProKeys.Clone();
            return track.GetDifficulty(Player.Profile.CurrentDifficulty);
        }

        protected override ProKeysEngine CreateEngine()
        {
            if (!Player.IsReplay)
            {
                // Create the engine params from the engine preset
                EngineParams = Player.EnginePreset.ProKeys.Create(StarMultiplierThresholds, SoloBonusStarMultiplierThresholds, false);
            }
            else
            {
                // Otherwise, get from the replay
                EngineParams = (KeysEngineParameters) Player.EngineParameterOverride;
            }

            if (EngineContainer != null)
            {
                GameManager.EngineManager.Unregister(EngineContainer);
                EngineContainer = null;
            }

            var engine = new YargProKeysEngine(NoteTrack, SyncTrack, EngineParams, Player.Profile.IsBot);
            EngineContainer = GameManager.EngineManager.Register(
                engine: engine,
                instrumentDifficulty: NoteTrack,
                chart: Chart,
                rockMeterPreset: Player.RockMeterPreset,
                engineTimeOffset: InputCalibration);

            HitWindow = EngineParams.HitWindow;

            YargLogger.LogFormatDebug("Note count: {0}", NoteTrack.Notes.Count);

            engine.OnNoteHit += OnNoteHit;
            engine.OnNoteMissed += OnNoteMissed;
            engine.OnOverhit += OnOverhit;

            engine.OnSustainStart += OnSustainStart;
            engine.OnSustainEnd += OnSustainEnd;

            engine.OnSoloStart += OnSoloStart;
            engine.OnSoloEnd += OnSoloEnd;

            engine.OnCodaStart += OnCodaStart;
            engine.OnCodaEnd += OnCodaEnd;

            engine.OnStarPowerPhraseHit += OnStarPowerPhraseHit;
            engine.OnStarPowerStatus += OnStarPowerStatus;
            engine.OnStarPowerReady += OnStarPowerReady;

            engine.OnKeyStateChange += OnKeyStateChange;

            engine.OnCountdownChange += OnCountdownChange;

            EngineContainer.OnHappinessNearFail += OnHappinessNearFail;
            EngineContainer.OnHappinessOverFail += OnHappinessOverFail;

            return engine;
        }

        protected override Fret PrewarmHit()
        {
            uint tick = SyncTrack.Resolution;
            double time = SyncTrack.TickToTime(tick);
            var track = new InstrumentDifficulty<ProKeysNote>(NoteTrack.Instrument, NoteTrack.Difficulty);
            track.Notes.Add(new ProKeysNote(ProKeysUtilities.MIDDLE_C, 0, 0, time, 0, tick, 0));
            var warmup = new YargProKeysEngine(track, SyncTrack, EngineParams, isBot: true);
            warmup.Update(time);
            return _keysArray.PrewarmHit(ProKeysUtilities.MIDDLE_C);
        }

        protected override void FinishInitialization()
        {
            base.FinishInitialization();

            GetRangeShifts();

            _keysArray.Initialize(this, Player.ThemePreset, Player.ColorProfile.ProKeys);
            _trackOverlay.Initialize(this, Player.ColorProfile.ProKeys);
            var flasherColor = _leftOutOfRangeFlasher.material.color;
            _leftOutOfRangeFlasher.material.color = new Color(flasherColor.r, flasherColor.g, flasherColor.b, 0.0f);
            _rightOutOfRangeFlasher.material.color = new Color(flasherColor.r, flasherColor.g, flasherColor.b, 0.0f);

            _leftOutOfRangeTween = DOTween.Sequence(_leftOutOfRangeFlasher.material)
                .Append(_leftOutOfRangeFlasher.material.DOFade(1.0f, 0.05f))
                .Append(_leftOutOfRangeFlasher.material.DOFade(0.0f, 0.6f))
                .SetAutoKill(false).Pause().SetEase(Ease.Linear).SetLink(gameObject);

            _rightOutOfRangeTween = DOTween.Sequence(_rightOutOfRangeFlasher.material)
                .Append(_rightOutOfRangeFlasher.material.DOFade(1.0f, 0.05f))
                .Append(_rightOutOfRangeFlasher.material.DOFade(0.0f, 0.6f))
                .SetAutoKill(false).Pause().SetEase(Ease.Linear).SetLink(gameObject);

            StartAtFirstRangeShift();

            LaneElement.DefineLaneScale(Player.Profile.CurrentInstrument, WHITE_KEY_VISIBLE_COUNT);
        }

        protected override void ResetDifficulty(double time)
        {
            Engine.ReplaceChart(NoteTrack);
            base.ResetDifficulty(time);

            GetRangeShifts();
            ResetRangeShift(time);
        }

        public override void SetReplayTime(double time)
        {
            ResetRangeShift(time);
            base.SetReplayTime(time);
        }

        private void ResetRangeShift(double time)
        {
            _shiftIndicatorPool.ReturnAllObjects();
            _shiftIndicatorIndex = 0;

            int lastStartedShift = _rangeShifts.FindLastIndex(shift => shift.Time <= time);
            int currentShift = Math.Max(0, lastStartedShift);

            RangeShiftTo(_rangeShifts[currentShift], timeLength: 0);
            _rangeShiftIndex = currentShift + 1;
        }

        public override void ResetPracticeSection()
        {
            base.ResetPracticeSection();
            StartAtFirstRangeShift();
        }

        private void StartAtFirstRangeShift()
        {
            RangeShiftTo(_rangeShifts[0], timeLength: 0);
            _rangeShiftIndex = 1;
            _shiftIndicatorIndex = 0;
        }

        public override void SetPracticeSection(uint start, uint end)
        {
            base.SetPracticeSection(start, end);

            GetRangeShifts();

            int startIndex = _rangeShifts.FindIndex(r => r.Tick >= start);

            // No range shifts were >= start, so get the one prior.
            if(startIndex == -1)
            {
                startIndex = _rangeShifts.FindLastIndex(r => r.Tick < start);
            }

            // If the range shift is not on the starting tick, get the one before it.
            // This is so that the correct range is used at the start of the section.
            if (_rangeShifts[startIndex].Tick > start && startIndex > 0)
            {
                // Only get the previous range shift if there are notes before the current first range shift.
                // If there are no notes, we can just automatically shift to it at the start of the section like in Quickplay.
                if (Notes.Count > 0 && Notes[0].Tick < _rangeShifts[startIndex].Tick)
                {
                    startIndex--;
                }
            }

            int endIndex = _rangeShifts.FindIndex(r => r.Tick >= end);
            if (endIndex == -1)
            {
                endIndex = _rangeShifts.Count;
            }

            int shiftsInSection = Math.Max(endIndex - startIndex, 1);
            _rangeShifts = _rangeShifts.GetRange(startIndex, shiftsInSection);

            StartAtFirstRangeShift();
        }

        protected override void ResetLastHitTimes()
        {
            for (var i = 0; i < MAX_TOTAL_BRE_LANES; i++)
            {
                _breLaneIndexToMostRecentTime[i] = 0;
            }
        }

        protected override void OnNoteHit(int index, ProKeysNote note)
        {
            base.OnNoteHit(index, note);

            if (GameManager.Paused) return;

            (NotePool.GetByKey(note) as ProKeysNoteElement)?.HitNote();
            _keysArray.PlayHitAnimation(note.Key);

            // Chord bars are spawned based on the parent element
            var parent = note.ParentOrSelf;
            (_chordBarPool.GetByKey(parent) as ProKeysChordBarElement)?.CheckForChordHit();
        }

        protected override void OnNoteMissed(int index, ProKeysNote chordParent)
        {
            base.OnNoteMissed(index, chordParent);

            (NotePool.GetByKey(chordParent) as ProKeysNoteElement)?.MissNote();
        }

        private void OnOverhit(int key)
        {
            base.OnOverhit();

            _keysArray.PlayMissAnimation(key);
        }

        private void OnSustainStart(ProKeysNote parent)
        {
            _keysArray.SetSustained(parent.Key, true);
        }

        private void OnSustainEnd(ProKeysNote parent, double timeEnded, bool finished)
        {
            (NotePool.GetByKey(parent) as ProKeysNoteElement)?.SustainEnd(finished);

            _keysArray.SetSustained(parent.Key, false);

            // Mute the stem if you let go of the sustain too early.
            // Leniency is handled by the engine's sustain burst threshold.
            if (!finished)
            {
                // Do we want to check if its part of a chord, and if so, if all sustains were dropped to mute?
                SetStemMuteState(true);
            }
        }

        private void OnKeyStateChange(int key, bool isPressed)
        {
            _trackOverlay.SetKeyHeld(key, isPressed);
            _keysArray.SetPressed(key, isPressed);
            if (isPressed)
            {
                ShowOutOfRangeFlasher(key);
            }
        }

        private void ShowOutOfRangeFlasher(int key)
        {
            var currentRange = _rangeShifts[_rangeShiftIndex-1];

            var (minimumKeyInRange, maximumKeyInRange) = _minAndMaxKeysInRange;

            if (!Engine.IsCodaActive) // We still award points for out-of-range hits during a BRE, so don't discourage them
            {
                if (key < minimumKeyInRange)
                {
                    _leftOutOfRangeTween.Restart();
                }
                else if (key > maximumKeyInRange)
                {

                    _rightOutOfRangeTween.Restart();
                }
            }
        }

        private void RangeShiftTo(in RangeShift shift, double timeLength = -1)
        {
            if (timeLength < 0)
            {
                timeLength = shift.TimeLength;
            }

            _isOffsetChanging = true;

            _offsetStartTime = shift.Time;
            _offsetEndTime = shift.Time + timeLength;

            _previousOffset = _currentOffset;

            // We need to get the offset relative to the 0th key (as that's the base)
            _targetOffset = _keysArray.GetKeyX(0) - _keysArray.GetKeyX(shift.Key);

            _currentIndex = shift.Key;
        }

        public float GetNoteX(int index)
        {
            return _keysArray.GetKeyX(index) + _currentOffset;
        }

        protected override void UpdateVisuals(double visualTime)
        {
            base.UpdateVisuals(visualTime);
            UpdatePhrases(visualTime);
            UpdateRange(visualTime);
            UpdateCodaVisuals(visualTime);
        }

        private void UpdateCodaVisuals(double visualTime)
        {
            if (Engine.IsCodaActive)
            {
                for (var i = 0; i < BRELanes.Length; i++)
                {
                    var mostRecentTime = _breLaneIndexToMostRecentTime[i];
                    var normalizedTimeSinceLastHit = CodaSection.GetNormalizedTimeSinceLastHit(visualTime, mostRecentTime);
                    BRELanes[i].SetEmissionColor(normalizedTimeSinceLastHit);
                }
            }
        }

        protected override void ResetVisuals()
        {
            base.ResetVisuals();

            _chordBarPool.ReturnAllObjects();
        }

        private void UpdatePhrases(double visualTime)
        {
            while (_rangeShiftIndex < _rangeShifts.Count && _rangeShifts[_rangeShiftIndex].Time <= visualTime)
            {
                var rangeShift = _rangeShifts[_rangeShiftIndex];

                const double rangeShiftTime = 0.25;
                RangeShiftTo(rangeShift, rangeShiftTime);

                _rangeShiftIndex++;
            }

            while (_shiftIndicatorIndex < _shiftIndicators.Count
                && _shiftIndicators[_shiftIndicatorIndex].Time <= visualTime + SpawnTimeOffset)
            {
                var shiftIndicator = _shiftIndicators[_shiftIndicatorIndex];

                // Skip this frame if the pool is full
                if (!_shiftIndicatorPool.CanSpawnAmount(1))
                {
                    break;
                }

                var poolable = _shiftIndicatorPool.TakeWithoutEnabling();
                if (poolable == null)
                {
                    YargLogger.LogWarning("Attempted to spawn shift indicator, but it's at its cap!");
                    break;
                }

                YargLogger.LogDebug("Shift indicator spawned!");

                ((ProKeysShiftIndicatorElement) poolable).RangeShiftIndicator = shiftIndicator;
                poolable.EnableFromPool();

                _shiftIndicatorIndex++;
            }
        }

        private void UpdateRange(double visualTime)
        {
            if (!_isOffsetChanging)
            {
                return;
            }

            float changePercent = (float) YargMath.InverseLerpD(_offsetStartTime, _offsetEndTime, visualTime);

            // Because the range shift is called when resetting practice mode, the start time
            // will be that of the previous section causing the real time to be less than the start time.
            // In that case, just complete the range shift immediately.
            if (visualTime < _offsetStartTime)
            {
                changePercent = 1f;
            }

            if (changePercent >= 1f)
            {
                // If the change has finished, stop!
                _isOffsetChanging = false;
                _currentOffset = _targetOffset;
            }
            else
            {
                _currentOffset = Mathf.Lerp(_previousOffset, _targetOffset, changePercent);
            }

            // Update the visuals with the new offsets

            var keysTransform = _keysArray.transform;
            keysTransform.localPosition = keysTransform.localPosition.WithX(_currentOffset);

            var overlayTransform = _trackOverlay.transform;
            overlayTransform.localPosition = overlayTransform.localPosition.WithX(_currentOffset);

            foreach (var note in NotePool.AllSpawned)
            {
                (note as ProKeysNoteElement)?.UpdateXPosition();
            }

            foreach (var bar in _chordBarPool.AllSpawned)
            {
                (bar as ProKeysChordBarElement)?.UpdateXPosition();
            }

            foreach (var lane in LanePool.AllSpawned)
            {
                (lane as LaneElement)?.OffsetXPosition(_currentOffset);
            }
        }

        public override void SetStemMuteState(bool muted)
        {
            if (IsStemMuted != muted)
            {
                GameManager.ChangeStemMuteState(SongStem.Keys, muted);
                IsStemMuted = muted;
            }
        }

        protected override void InitializeSpawnedNote(IPoolable poolable, ProKeysNote note)
        {
            ((ProKeysNoteElement) poolable).NoteRef = note;
        }

        protected override void InitializeSpawnedLane(LaneElement lane, ProKeysNote note)
        {
            int noteIndex = note.LaneNote % 12;
            int octaveIndex = note.LaneNote / 12;

            // Get the group index (two groups per octave)
            int group = octaveIndex * 2 + (ProKeysUtilities.IsLowerHalfKey(noteIndex) ? 0 : 1);

            lane.SetAppearance(Player.Profile.CurrentInstrument, note.LaneNote, _keysArray.GetKeyX(note.LaneNote), Player.ColorProfile.ProKeys.GetOverlayColor(group).ToUnityColor());
            lane.OffsetXPosition(_currentOffset);
        }

        protected override void InitializeBRELane(LaneElement lane, int index)
        {
            int noteIndex = index % 12;
            int octaveIndex = index / 12;

            int group = octaveIndex * 2 + (ProKeysUtilities.IsLowerHalfKey(noteIndex) ? 0 : 1);

            lane.SetAppearance(Player.Profile.CurrentInstrument, index, _keysArray.GetKeyX(index), Player.ColorProfile.ProKeys.GetOverlayColor(group).ToUnityColor());
            lane.OffsetXPosition(_currentOffset);
        }

        protected override void ModifyLaneFromNote(LaneElement lane, ProKeysNote note)
        {
            if (note.IsTrill && note.NextNote != null)
            {
                // Trills between adjacent white and black keys should have a single, wider lane
                int leftKey = Math.Min(note.Key, note.NextNote.Key);
                int rightKey = Math.Max(note.Key, note.NextNote.Key);

                bool keysAreSameType = ProKeysUtilities.IsBlackKey(leftKey % 12) == ProKeysUtilities.IsBlackKey(rightKey % 12);

                if (!keysAreSameType && rightKey - leftKey == 1)
                {
                    lane.SetIndexRange(leftKey, rightKey);

                    var leftKeyPosition = _keysArray.GetKeyX(leftKey);
                    var rightKeyPosition = _keysArray.GetKeyX(rightKey);

                    lane.SetXPosition(leftKeyPosition + (rightKeyPosition - leftKeyPosition) / 2);
                    lane.MultiplyScale(1.75f);

                    return;
                }
                else if (keysAreSameType && rightKey - leftKey <= 2)
                {
                    // Lanes have enough space to be separate, but are still touching, adjust size to prevent clipping
                    lane.MultiplyScale(0.9f);
                }
            }

            if (ProKeysUtilities.IsWhiteKey(note.Key % 12))
            {
                // White notes are slightly wider than the lane
                lane.MultiplyScale(1.25f);
            }
        }

        protected override void RescaleLanesForBRE()
        {
            // Unused because we have to change the scale for each lane individually, so we handle it in StartBRE directly
        }

        private void OnLaneHit(int key)
        {
            var (minimumKeyInRange, maximumKeyInRange) = _minAndMaxKeysInRange;

            if (minimumKeyInRange <= key && key <= maximumKeyInRange)
            {
                _keysArray.PlayHitAnimation(key);
            }

            var breLaneIndex = _actionToBreLaneIndex[key];
            _breLaneIndexToMostRecentTime[breLaneIndex] = GameManager.VisualTime;
        }

        protected Dictionary<int, int> GetLaneIndexes(int leftmostKey)
        {
            return leftmostKey switch
            {
                ProKeysUtilities.LOW_C => LANE_INDEXES_C3_TO_E4,
                ProKeysUtilities.LOW_D => LANE_INDEXES_D3_TO_F4,
                ProKeysUtilities.LOW_E => LANE_INDEXES_E3_TO_G4,
                ProKeysUtilities.LOW_F => LANE_INDEXES_F3_TO_A4,
                ProKeysUtilities.LOW_G => LANE_INDEXES_G3_TO_B4,
                ProKeysUtilities.LOW_A => LANE_INDEXES_A3_TO_C5,
                _ => throw new ArgumentOutOfRangeException($"Impossible Pro Keys range starting from key {_currentIndex}")
            };
        }

        protected override void OnCodaStart(CodaSection coda)
        {
            base.OnCodaStart(coda);
            CurrentCoda.OnLaneHit += OnLaneHit;
            CurrentCoda.SetLaneIndexes(GetLaneIndexes(_currentIndex));

            for (var i = 0; i < MAX_TOTAL_BRE_LANES; i++)
            {
                _breLaneIndexToMostRecentTime[i] = 0;
            }

            _keysArray.SetBreMode(true);
        }

        protected override void OnCodaEnd(CodaSection coda)
        {
            base.OnCodaEnd(coda);
            CurrentCoda.OnLaneHit -= OnLaneHit;
            _keysArray.SetBreMode(false);
        }

        protected override void StartBRE(double timeStart, double timeEnd)
        {
            _breLaneParameters = GetLaneParameters(timeStart);
            BRELanes = new LaneElement[_breLaneParameters.Count];

            _actionToBreLaneIndex = GetLaneIndexes(GetLeftmostWhiteKeyAtTime(timeStart));

            if (!LanePool.CanSpawnAmount(BRELanes.Length))
            {
                return;
            }

            for (int i = 0; i < BRELanes.Length; i++)
            {
                var newLane = (LaneElement) LanePool.TakeWithoutEnabling();
                if (newLane == null)
                {
                    YargLogger.LogWarning("Attempted to spawn BRE lane, but it's at its cap!");
                    return;
                }

                newLane.SetTimeRange(timeStart, timeEnd);

                var laneParameters = _breLaneParameters[i];

                InitializeBRELane(newLane, laneParameters.CenterKey);
                newLane.MultiplyScale(laneParameters.Width);
                newLane.MultiplyScale(0.95f);
                newLane.EnableFromPool();

                newLane.SetEmissionColor(0);

                BRELanes[i] = newLane;
            }
        }

        protected override void OnNoteSpawned(ProKeysNote parentNote)
        {
            base.OnNoteSpawned(parentNote);

            if (parentNote.WasHit || parentNote.ChildNotes.Count <= 0)
            {
                return;
            }

            if (!_chordBarPool.CanSpawnAmount(1))
            {
                return;
            }

            var poolable = _chordBarPool.KeyedTakeWithoutEnabling(parentNote);
            if (poolable == null)
            {
                YargLogger.LogWarning("Attempted to spawn shift indicator, but it's at its cap!");
                return;
            }

            ((ProKeysChordBarElement) poolable).NoteRef = parentNote;
            poolable.EnableFromPool();
        }

        protected override bool InterceptInput(ref GameInput input)
        {
            var action = input.GetAction<ProKeysAction>();

            // Ignore SP in practice mode
            if (action == ProKeysAction.StarPower && IsStarPowerDisabledForPractice) return true;

            return false;
        }

        private void GetRangeShifts()
        {
            // Get the range shifts from the phrases

            _rangeShifts = NoteTrack.Phrases
                .Where(phrase => phrase.Type is >= PhraseType.ProKeys_RangeShift0 and <= PhraseType.ProKeys_RangeShift5)
                .Select(phrase =>
                {
                    return new RangeShift
                    {
                        Time = phrase.Time,
                        TimeLength = phrase.TimeLength,

                        Tick = phrase.Tick,
                        TickLength = phrase.TickLength,

                        Key = phrase.Type switch
                        {
                            PhraseType.ProKeys_RangeShift0 => 0,
                            PhraseType.ProKeys_RangeShift1 => 2,
                            PhraseType.ProKeys_RangeShift2 => 4,
                            PhraseType.ProKeys_RangeShift3 => 5,
                            PhraseType.ProKeys_RangeShift4 => 7,
                            PhraseType.ProKeys_RangeShift5 => 9,
                            _                              => throw new Exception("Unreachable")
                        }
                    };
                })
                .ToList();

            if (_rangeShifts.Count == 0)
            {
                YargLogger.LogWarning("No range shifts found in chart. Defaulting to 0.");
                _rangeShifts.Add(RangeShift.Default);
            }

            // Get the range shift change indicator times based on the strong beatlines

            var beatlines = Beatlines
                .Where(i => i.Type is BeatlineType.Measure or BeatlineType.Strong)
                .ToList();

            _shiftIndicators.Clear();
            int lastShiftKey = 0;
            int beatlineIndex = 0;

            foreach (var shift in _rangeShifts)
            {
                if (shift.Key == lastShiftKey)
                {
                    continue;
                }

                var shiftLeft = shift.Key > lastShiftKey;
                lastShiftKey = shift.Key;

                // Look for the closest beatline index. Since the range shifts are
                // in order, we can just continuously look for the correct beatline
                for (; beatlineIndex < beatlines.Count; beatlineIndex++)
                {
                    if (beatlines[beatlineIndex].Time > shift.Time)
                    {
                        break;
                    }
                }

                // Add the indicators before the range shift
                for (int i = SHIFT_INDICATOR_MEASURES_BEFORE; i >= 1; i--)
                {
                    var realIndex = beatlineIndex - i;

                    // If the indicator is before any measures, skip
                    if (realIndex < 0)
                    {
                        break;
                    }

                    _shiftIndicators.Add(new RangeShiftIndicator
                    {
                        Time = beatlines[realIndex].Time,
                        LeftSide = shiftLeft
                    });
                }
            }
        }

        public override (ReplayFrame Frame, ReplayStats Stats) ConstructReplayData()
        {
            var frame = new ReplayFrame(Player.Profile, EngineParams, Engine.EngineStats, ReplayInputs.ToArray());
            return (frame, Engine.EngineStats.ConstructReplayStats(Player.Profile.Name, Player.IsReplay));
        }

        protected override void FinishDestruction()
        {
            _leftOutOfRangeTween?.Kill();
            _rightOutOfRangeTween?.Kill();
            base.FinishDestruction();
        }

        private struct LaneParameters
        {
            public int   LeftKey;
            public int   CenterKey;
            public int   Width;
        }

        private static readonly int[] ColorStartKeys = { 0, 5, 12, 17, 24 };

        private int GetLeftmostWhiteKey()
        {
            if (ProKeysUtilities.IsWhiteKey(_currentIndex % 12))
            {
                return _currentIndex;
            }

            return _currentIndex + 1;
        }

        private int GetLeftmostWhiteKeyAtTime(double time)
        {
            // Work backwards since BREs are almost always in the last range
            for (int i = _rangeShifts.Count - 1; i >= 0; i--)
            {
                if (_rangeShifts[i].Time <= time)
                {
                    return _rangeShifts[i].Key;
                }
            }

            return _rangeShifts[0].Key;
        }

        private List<LaneParameters> GetLaneParameters(double breStartTime)
        {
            int leftmost = GetLeftmostWhiteKeyAtTime(breStartTime);

            return leftmost switch
            {
                ProKeysUtilities.LOW_C => LANE_PARAMETERS_C3_TO_E4,
                ProKeysUtilities.LOW_D => LANE_PARAMETERS_D3_TO_F4,
                ProKeysUtilities.LOW_E => LANE_PARAMETERS_E3_TO_G4,
                ProKeysUtilities.LOW_F => LANE_PARAMETERS_F3_TO_A4,
                ProKeysUtilities.LOW_G => LANE_PARAMETERS_G3_TO_B4,
                ProKeysUtilities.LOW_A => LANE_PARAMETERS_A3_TO_C5,
                _ => throw new ArgumentOutOfRangeException($"Impossible Pro Keys range starting from key {leftmost}")
            };
        }

        private static LaneParameters YELLOW_LANE_PARAMETERS = new() { LeftKey = ProKeysUtilities.LOW_F, CenterKey = ProKeysUtilities.LOW_G_SHARP, Width = 4 };
        private static LaneParameters BLUE_LANE_PARAMETERS = new() { LeftKey = ProKeysUtilities.MIDDLE_C, CenterKey = ProKeysUtilities.HIGH_D, Width = 3 };
        private static LaneParameters GREEN_LANE_PARAMETERS = new() { LeftKey = ProKeysUtilities.HIGH_F, CenterKey = ProKeysUtilities.HIGH_G_SHARP, Width = 4 };

        private static List<LaneParameters> LANE_PARAMETERS_C3_TO_E4 = new()
        {
            new() { LeftKey = ProKeysUtilities.LOW_C,       CenterKey = ProKeysUtilities.LOW_D,         Width = 3 }, // Red
            YELLOW_LANE_PARAMETERS,
            BLUE_LANE_PARAMETERS
        };

        private static List<LaneParameters> LANE_PARAMETERS_D3_TO_F4 = new()
        {
            new() { LeftKey = ProKeysUtilities.LOW_C,       CenterKey = ProKeysUtilities.LOW_D_SHARP,   Width = 2 }, // Part of red
            YELLOW_LANE_PARAMETERS,
            BLUE_LANE_PARAMETERS,
            new() { LeftKey = ProKeysUtilities.HIGH_F,      CenterKey = ProKeysUtilities.HIGH_F,        Width = 1 } // Part of green
        };

        private static List<LaneParameters> LANE_PARAMETERS_E3_TO_G4 = new()
        {
            new() { LeftKey = ProKeysUtilities.LOW_C,       CenterKey = ProKeysUtilities.LOW_E,         Width = 1 }, // Part of red
            YELLOW_LANE_PARAMETERS,
            BLUE_LANE_PARAMETERS,
            new() { LeftKey = ProKeysUtilities.HIGH_F,      CenterKey = ProKeysUtilities.HIGH_F_SHARP,  Width = 2 } // Part of green
        };

        private static List<LaneParameters> LANE_PARAMETERS_F3_TO_A4 = new()
        {
            YELLOW_LANE_PARAMETERS,
            BLUE_LANE_PARAMETERS,
            new() { LeftKey = ProKeysUtilities.HIGH_F,      CenterKey = ProKeysUtilities.HIGH_G,        Width = 3 } // Part of green
        };

        private static List<LaneParameters> LANE_PARAMETERS_G3_TO_B4 = new()
        {
            new() { LeftKey = ProKeysUtilities.LOW_F,       CenterKey = ProKeysUtilities.LOW_A,         Width = 3 }, // Part of yellow
            BLUE_LANE_PARAMETERS,
            GREEN_LANE_PARAMETERS
        };

        private static List<LaneParameters> LANE_PARAMETERS_A3_TO_C5 = new()
        {
            new() { LeftKey = ProKeysUtilities.LOW_F,       CenterKey = ProKeysUtilities.LOW_A_SHARP,   Width = 2 }, // Part of yellow
            BLUE_LANE_PARAMETERS,
            GREEN_LANE_PARAMETERS,
            new() { LeftKey = ProKeysUtilities.HIGH_C,      CenterKey = ProKeysUtilities.HIGH_C,        Width = 1 }, // Orange
        };

        private static Dictionary<int, int> LANE_INDEXES_C3_TO_E4 = new()
        {
            { ProKeysUtilities.LOW_C,           0 }, // Red
            { ProKeysUtilities.LOW_C_SHARP,     0 }, // Red
            { ProKeysUtilities.LOW_D,           0 }, // Red
            { ProKeysUtilities.LOW_D_SHARP,     0 }, // Red
            { ProKeysUtilities.LOW_E,           0 }, // Red
            { ProKeysUtilities.LOW_F,           1 }, // Yellow
            { ProKeysUtilities.LOW_F_SHARP,     1 }, // Yellow
            { ProKeysUtilities.LOW_G,           1 }, // Yellow
            { ProKeysUtilities.LOW_G_SHARP,     1 }, // Yellow
            { ProKeysUtilities.LOW_A,           1 }, // Yellow
            { ProKeysUtilities.LOW_A_SHARP,     1 }, // Yellow
            { ProKeysUtilities.LOW_B,           1 }, // Yellow
            { ProKeysUtilities.MIDDLE_C,        2 }, // Blue
            { ProKeysUtilities.HIGH_C_SHARP,    2 }, // Blue
            { ProKeysUtilities.HIGH_D,          2 }, // Blue
            { ProKeysUtilities.HIGH_D_SHARP,    2 }, // Blue
            { ProKeysUtilities.HIGH_E,          2 }, // Blue
            { ProKeysUtilities.HIGH_F,          2 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_F_SHARP,    0 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_G,          1 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_G_SHARP,    2 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_A,          0 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_A_SHARP,    1 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_B,          2 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_C,          0 }, // Out of range; distribute
        };

        private static Dictionary<int, int> LANE_INDEXES_D3_TO_F4 = new()
        {
            { ProKeysUtilities.LOW_C,           0 }, // Out of range; distribute
            { ProKeysUtilities.LOW_C_SHARP,     1 }, // Out of range; distribute
            { ProKeysUtilities.LOW_D,           0 }, // Red
            { ProKeysUtilities.LOW_D_SHARP,     0 }, // Red
            { ProKeysUtilities.LOW_E,           0 }, // Red
            { ProKeysUtilities.LOW_F,           1 }, // Yellow
            { ProKeysUtilities.LOW_F_SHARP,     1 }, // Yellow
            { ProKeysUtilities.LOW_G,           1 }, // Yellow
            { ProKeysUtilities.LOW_G_SHARP,     1 }, // Yellow
            { ProKeysUtilities.LOW_A,           1 }, // Yellow
            { ProKeysUtilities.LOW_A_SHARP,     1 }, // Yellow
            { ProKeysUtilities.LOW_B,           1 }, // Yellow
            { ProKeysUtilities.MIDDLE_C,        2 }, // Blue
            { ProKeysUtilities.HIGH_C_SHARP,    2 }, // Blue
            { ProKeysUtilities.HIGH_D,          2 }, // Blue
            { ProKeysUtilities.HIGH_D_SHARP,    2 }, // Blue
            { ProKeysUtilities.HIGH_E,          2 }, // Blue
            { ProKeysUtilities.HIGH_F,          3 }, // Green
            { ProKeysUtilities.HIGH_F_SHARP,    2 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_G,          3 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_G_SHARP,    0 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_A,          1 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_A_SHARP,    2 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_B,          3 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_C,          0 }, // Out of range; distribute
        };

        private static Dictionary<int, int> LANE_INDEXES_E3_TO_G4 = new()
        {
            { ProKeysUtilities.LOW_C,           0 }, // Out of range; distribute
            { ProKeysUtilities.LOW_C_SHARP,     1 }, // Out of range; distribute
            { ProKeysUtilities.LOW_D,           2 }, // Out of range; distribute
            { ProKeysUtilities.LOW_D_SHARP,     3 }, // Out of range; distribute
            { ProKeysUtilities.LOW_E,           0 }, // Red
            { ProKeysUtilities.LOW_F,           1 }, // Yellow
            { ProKeysUtilities.LOW_F_SHARP,     1 }, // Yellow
            { ProKeysUtilities.LOW_G,           1 }, // Yellow
            { ProKeysUtilities.LOW_G_SHARP,     1 }, // Yellow
            { ProKeysUtilities.LOW_A,           1 }, // Yellow
            { ProKeysUtilities.LOW_A_SHARP,     1 }, // Yellow
            { ProKeysUtilities.LOW_B,           1 }, // Yellow
            { ProKeysUtilities.MIDDLE_C,        2 }, // Blue
            { ProKeysUtilities.HIGH_C_SHARP,    2 }, // Blue
            { ProKeysUtilities.HIGH_D,          2 }, // Blue
            { ProKeysUtilities.HIGH_D_SHARP,    2 }, // Blue
            { ProKeysUtilities.HIGH_E,          2 }, // Blue
            { ProKeysUtilities.HIGH_F,          3 }, // Green
            { ProKeysUtilities.HIGH_F_SHARP,    3 }, // Green
            { ProKeysUtilities.HIGH_G,          3 }, // Green
            { ProKeysUtilities.HIGH_G_SHARP,    0 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_A,          1 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_A_SHARP,    2 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_B,          3 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_C,          0 }, // Out of range; distribute
        };

        private static Dictionary<int, int> LANE_INDEXES_F3_TO_A4 = new()
        {
            { ProKeysUtilities.LOW_C,           0 }, // Out of range; distribute
            { ProKeysUtilities.LOW_C_SHARP,     1 }, // Out of range; distribute
            { ProKeysUtilities.LOW_D,           2 }, // Out of range; distribute
            { ProKeysUtilities.LOW_D_SHARP,     0 }, // Out of range; distribute
            { ProKeysUtilities.LOW_E,           1 }, // Out of range; distribute
            { ProKeysUtilities.LOW_F,           0 }, // Yellow
            { ProKeysUtilities.LOW_F_SHARP,     0 }, // Yellow
            { ProKeysUtilities.LOW_G,           0 }, // Yellow
            { ProKeysUtilities.LOW_G_SHARP,     0 }, // Yellow
            { ProKeysUtilities.LOW_A,           0 }, // Yellow
            { ProKeysUtilities.LOW_A_SHARP,     0 }, // Yellow
            { ProKeysUtilities.LOW_B,           0 }, // Yellow
            { ProKeysUtilities.MIDDLE_C,        1 }, // Blue
            { ProKeysUtilities.HIGH_C_SHARP,    1 }, // Blue
            { ProKeysUtilities.HIGH_D,          1 }, // Blue
            { ProKeysUtilities.HIGH_D_SHARP,    1 }, // Blue
            { ProKeysUtilities.HIGH_E,          1 }, // Blue
            { ProKeysUtilities.HIGH_F,          2 }, // Green
            { ProKeysUtilities.HIGH_F_SHARP,    2 }, // Green
            { ProKeysUtilities.HIGH_G,          2 }, // Green
            { ProKeysUtilities.HIGH_G_SHARP,    2 }, // Green
            { ProKeysUtilities.HIGH_A,          2 }, // Green
            { ProKeysUtilities.HIGH_A_SHARP,    1 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_B,          2 }, // Out of range; distribute
            { ProKeysUtilities.HIGH_C,          0 }, // Out of range; distribute
        };

        private static Dictionary<int, int> LANE_INDEXES_G3_TO_B4 = new()
        {
            { ProKeysUtilities.LOW_C,           0 }, // Out of range; distribute
            { ProKeysUtilities.LOW_C_SHARP,     1 }, // Out of range; distribute
            { ProKeysUtilities.LOW_D,           2 }, // Out of range; distribute
            { ProKeysUtilities.LOW_D_SHARP,     0 }, // Out of range; distribute
            { ProKeysUtilities.LOW_E,           1 }, // Out of range; distribute
            { ProKeysUtilities.LOW_F,           2 }, // Out of range; distribute
            { ProKeysUtilities.LOW_F_SHARP,     0 }, // Out of range; distribute
            { ProKeysUtilities.LOW_G,           0 }, // Yellow
            { ProKeysUtilities.LOW_G_SHARP,     0 }, // Yellow
            { ProKeysUtilities.LOW_A,           0 }, // Yellow
            { ProKeysUtilities.LOW_A_SHARP,     0 }, // Yellow
            { ProKeysUtilities.LOW_B,           0 }, // Yellow
            { ProKeysUtilities.MIDDLE_C,        1 }, // Blue
            { ProKeysUtilities.HIGH_C_SHARP,    1 }, // Blue
            { ProKeysUtilities.HIGH_D,          1 }, // Blue
            { ProKeysUtilities.HIGH_D_SHARP,    1 }, // Blue
            { ProKeysUtilities.HIGH_E,          1 }, // Blue
            { ProKeysUtilities.HIGH_F,          2 }, // Green
            { ProKeysUtilities.HIGH_F_SHARP,    2 }, // Green
            { ProKeysUtilities.HIGH_G,          2 }, // Green
            { ProKeysUtilities.HIGH_G_SHARP,    2 }, // Green
            { ProKeysUtilities.HIGH_A,          2 }, // Green
            { ProKeysUtilities.HIGH_A_SHARP,    2 }, // Green
            { ProKeysUtilities.HIGH_B,          2 }, // Green
            { ProKeysUtilities.HIGH_C,          0 }, // Out of range; distribute
        };

        private static Dictionary<int, int> LANE_INDEXES_A3_TO_C5 = new()
        {
            { ProKeysUtilities.LOW_C,           0 }, // Out of range; distribute
            { ProKeysUtilities.LOW_C_SHARP,     1 }, // Out of range; distribute
            { ProKeysUtilities.LOW_D,           2 }, // Out of range; distribute
            { ProKeysUtilities.LOW_D_SHARP,     3 }, // Out of range; distribute
            { ProKeysUtilities.LOW_E,           0 }, // Out of range; distribute
            { ProKeysUtilities.LOW_F,           1 }, // Out of range; distribute
            { ProKeysUtilities.LOW_F_SHARP,     2 }, // Out of range; distribute
            { ProKeysUtilities.LOW_G,           3 }, // Out of range; distribute
            { ProKeysUtilities.LOW_G_SHARP,     0 }, // Out of range; distribute
            { ProKeysUtilities.LOW_A,           0 }, // Yellow
            { ProKeysUtilities.LOW_A_SHARP,     0 }, // Yellow
            { ProKeysUtilities.LOW_B,           0 }, // Yellow
            { ProKeysUtilities.MIDDLE_C,        1 }, // Blue
            { ProKeysUtilities.HIGH_C_SHARP,    1 }, // Blue
            { ProKeysUtilities.HIGH_D,          1 }, // Blue
            { ProKeysUtilities.HIGH_D_SHARP,    1 }, // Blue
            { ProKeysUtilities.HIGH_E,          1 }, // Blue
            { ProKeysUtilities.HIGH_F,          2 }, // Green
            { ProKeysUtilities.HIGH_F_SHARP,    2 }, // Green
            { ProKeysUtilities.HIGH_G,          2 }, // Green
            { ProKeysUtilities.HIGH_G_SHARP,    2 }, // Green
            { ProKeysUtilities.HIGH_A,          2 }, // Green
            { ProKeysUtilities.HIGH_A_SHARP,    2 }, // Green
            { ProKeysUtilities.HIGH_B,          2 }, // Green
            { ProKeysUtilities.HIGH_C,          3 }, // Orange
        };
    }
}
