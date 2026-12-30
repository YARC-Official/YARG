using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Drums.Engines;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Core.Parsing;
using YARG.Core.Replays;
using YARG.Gameplay.HUD;
using YARG.Gameplay.Visuals;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Menu.HighwayConfiguration;
using YARG.Player;
using YARG.Settings;
using YARG.Themes;
using static YARG.Core.Game.ColorProfile;

namespace YARG.Gameplay.Player
{
    public class DrumsPlayer : TrackPlayer<DrumsEngine, DrumNote>
    {
        private const float DRUM_PAD_FLASH_HOLD_DURATION = 0.2f;
        // Only used for Circular's kick animation (see AnimateFret/PlayKickFretAnimation call
        // sites below) - short enough to read as a quick instant flash rather than a held burn.
        private const float KICK_BUTTON_BURST_DURATION = 0.06f;
        // How long every button's own light-up stays on for a kick hit (see
        // FlashAllButtonsForKick) - matches the ring pulse's own duration (KICK_BUTTON_BURST_DURATION
        // * 2) instead of the much longer DRUM_PAD_FLASH_HOLD_DURATION used for a regular
        // tom/cymbal hit's own light, so all of the kick's effects (jump, flame burst, ring
        // pulse, button light) read as one cohesive, similarly-timed flash instead of the light
        // visibly outlasting the rest.
        private const float KICK_BUTTON_FLASH_HOLD_DURATION = KICK_BUTTON_BURST_DURATION * 2f;
        private static readonly Fret.AnimType[] AnimTypes = (Fret.AnimType[]) Enum.GetValues(typeof(Fret.AnimType));

        // Key is a FourLaneDrumPad or FiveLaneDrumPad
        private Dictionary<int, HighwayOrderingInfo> _highwayOrdering = new();

        // Cached once at init so per-hit kick handling doesn't need to re-check the preset.
        // Drives Circular-only kick animation/flash differences (see FinishInitialization and
        // the AnimateFret/PlayKickFretAnimation call sites below).
        private bool _isCircularTheme;

        // The highway ordering is indexed by pad, so we need a special value for dedicated-lane double kicks, since those are
        // indistinguishable from 1x kicks by pad number
        public const int DOUBLE_KICK_FRET_INDEX = int.MaxValue;

        private float FRET_ARRAY_PADDING_CORRECTION => 0.97f * 5 / LaneCount;

        private int _kick;
        private int _wildcard;

        private bool _yellowCymbalHasLane = false;
        private bool _blueCymbalHasLane = false;
        private bool _greenCymbalHasLane = false;

        private SongStem _lastStem = SongStem.Drums1;

        private readonly Dictionary<SongStem, bool> _stemMuteStates = new()
        {
            { SongStem.Drums1, false },
            { SongStem.Drums2, false },
            { SongStem.Drums3, false },
            { SongStem.Drums4, false },
        };

        private DrumsEngine.FreestyleFill _currentFill;

        // we need to separate the BRE lanes from the freestyle fill lanes since they could be on the track at the same time
        private LaneElement[] _fillLanes;

        private bool _isFillSkipped;
        private bool _isFillHighlighted;
        private bool _isFillGemSpawned;
        private bool _isFillPlaying;
        private bool _isFillMuted;

        public int NumberOfDedicatedKickLanes { get; private set; } = 0;
        public override int NotesPassed => base.NotesPassed - Engine.FreestyleNoteCount;

        public int CenteredPosition => (LaneCount - 1) / 2;

        public float NoteScaleFactor = 1f;
        private float _baselineLaneCount => _fiveLaneMode ? 5f : 4f;

        // When an action happens, we'll use this to determine which _actionToMostRecentTime entry to update
        // This is often 1:1, but non-split 4L maps multiple actions to the shared lanes
        private Dictionary<DrumsAction, DrumsBreLaneIndex> _actionToBreLaneIndex = new();

        // When a BRE lane element needs to know how bright it should be, it'll use this table to get the right BRE lane index
        private Dictionary<int, DrumsBreLaneIndex> _highwayOrderingIndexToBreLaneIndex = new();

        // Record of the most recent time that each BRE lane has been lit up by any of the actions that map to it
        private Dictionary<DrumsBreLaneIndex, double> _breLaneIndexToMostRecentTime = new();

        private int DrumsActionToPad(DrumsAction action)
        {
            if (_fiveLaneMode)
            {
                return action switch
                {
                    DrumsAction.Kick => (int) FiveLaneDrumPad.Kick,
                    DrumsAction.RedDrum => (int) FiveLaneDrumPad.Red,
                    DrumsAction.YellowCymbal => (int) FiveLaneDrumPad.Yellow,
                    DrumsAction.BlueDrum => (int) FiveLaneDrumPad.Blue,
                    DrumsAction.OrangeCymbal => (int) FiveLaneDrumPad.Orange,
                    DrumsAction.GreenDrum => (int) FiveLaneDrumPad.Green,
                    DrumsAction.WildcardPad => (int) FiveLaneDrumPad.Kick,
                    _ => throw new ArgumentOutOfRangeException(nameof(action))
                };
            }

            return action switch
                {
                    DrumsAction.Kick =>         (int) FourLaneDrumPad.Kick,
                    DrumsAction.RedDrum =>      (int) FourLaneDrumPad.RedDrum,
                    DrumsAction.YellowDrum =>   (int) FourLaneDrumPad.YellowDrum,
                    DrumsAction.BlueDrum =>     (int) FourLaneDrumPad.BlueDrum,
                    DrumsAction.GreenDrum =>    (int) FourLaneDrumPad.GreenDrum,
                    DrumsAction.YellowCymbal => (int) (_yellowCymbalHasLane ? FourLaneDrumPad.YellowCymbal : FourLaneDrumPad.YellowDrum),
                    DrumsAction.BlueCymbal =>   (int) (_blueCymbalHasLane ? FourLaneDrumPad.BlueCymbal : FourLaneDrumPad.BlueDrum),
                    DrumsAction.GreenCymbal =>  (int) (_greenCymbalHasLane ? FourLaneDrumPad.GreenCymbal : FourLaneDrumPad.GreenDrum),
                    DrumsAction.WildcardPad =>  (int)FourLaneDrumPad.Kick,
                    _ => throw new ArgumentOutOfRangeException(nameof(action))
                };
        }

        public HighwayOrderingInfo GetHighwayOrderingInfo(int pad)
        {
            if (_highwayOrdering.TryGetValue(pad, out var info))
            {
                return info;
            }

            return new HighwayOrderingInfo(-1, pad);
        }

        public static Dictionary<int, int> DEFAULT_FOUR_LANE_HIGHWAY_ORDERING = new()
        {
            { (int)FourLaneDrumPad.RedDrum,       0 },
            { (int)FourLaneDrumPad.YellowDrum,    1 },
            { (int)FourLaneDrumPad.YellowCymbal,  1 },
            { (int)FourLaneDrumPad.BlueDrum,      2 },
            { (int)FourLaneDrumPad.BlueCymbal,    2 },
            { (int)FourLaneDrumPad.GreenDrum,     3 },
            { (int)FourLaneDrumPad.GreenCymbal,   3 }
        };

        public static Dictionary<int, int> DEFAULT_FIVE_LANE_HIGHWAY_ORDERING = new()
        {
            { (int)FiveLaneDrumPad.Red,       0 },
            { (int)FiveLaneDrumPad.Yellow,    1 },
            { (int)FiveLaneDrumPad.Blue,      2 },
            { (int)FiveLaneDrumPad.Orange,    3 },
            { (int)FiveLaneDrumPad.Green,     4 }
        };

        public DrumsEngineParameters EngineParams { get; private set; }

        [Header("Drums Specific")]
        [SerializeField]
        private bool _fiveLaneMode;
        [SerializeField]
        private FretArray _fretArray;
        [SerializeField]
        private KickFretFlash _kickFretFlash;

        // Only created/used for Circular - see FinishInitialization.
        private KickRingPulse   _kickRingPulse;
        private float           _kickRingMaxRadius;

        // The same ring pulse shape, squashed inward/expanded outward instead of front/back -
        // see KickRingPulse.ConfigureAsSidePulse - positioned just past the row's leftmost and
        // rightmost buttons. Synchronized with the main ring pulse (triggered from the same
        // PlayKickFlash call, same duration) so they all read as one cohesive kick flash rather
        // than separate effects.
        private KickRingPulse[] _kickSidePulses;
        private float           _kickSidePulseMaxRadius;

        public override bool ShouldUpdateInputsOnResume => false;

        protected override float[] StarMultiplierThresholds { get; set; } =
        {
            0.06f, 0.12f, 0.2f, 0.45f, 0.75f, 1.09f
        };

        private int[] _drumSoundEffectRoundRobin = new int[8];
        private float _drumSoundEffectAccentThreshold;

        private Dictionary<Fret.AnimType, Dictionary<int, float>> _animTypeToPadToLastPressedDelta = new();
        // Drives every pad's own inner light-up on a correct hit (tom/cymbal/kick alike, any
        // theme) - see ZeroOutHitTime/UpdateFretArray.
        private Dictionary<int, float> _padToLastPressedTimeDelta = new();
        // Tracked separately from the per-note hit delta above so Circular's whole-kit kick
        // flash (FlashAllButtonsForKick) can hold for its own shorter duration (matching the
        // kick's other, already-short effects - see KICK_BUTTON_FLASH_HOLD_DURATION) without
        // changing how long a regular tom/cymbal hit's own light stays on.
        private Dictionary<int, float> _padToLastKickFlashTimeDelta = new();
        // Tracked separately again for a genuine overhit's own dim light-up (see
        // Fret.SetOverhitPressed) - a standalone one-shot timer doesn't work here since
        // UpdateFretArray unconditionally re-sets every fret's light every frame, so overhit
        // has to be tracked the same continuous way as the two deltas above to not get
        // immediately stomped back off.
        private Dictionary<int, float> _padToLastOverhitTimeDelta = new();
        // How long an overhit's dim light-up stays on for - deliberately its own single value
        // (not reusing DRUM_PAD_FLASH_HOLD_DURATION/KICK_BUTTON_FLASH_HOLD_DURATION) since both
        // the single-pad (tom/cymbal) and whole-kit (kick) overhit cases share this same
        // dictionary/threshold.
        private const float OVERHIT_LIGHT_HOLD_DURATION = 0.15f;


        public override void Initialize(int index, YargPlayer player, SongChart chart, TrackView trackView, StemMixer mixer,
            int? currentHighScore)
        {
            // Before we do anything, see if we're in five lane mode or not
            _fiveLaneMode = player.Profile.CurrentInstrument == Instrument.FiveLaneDrums;
            _kick = _fiveLaneMode ? (int) FiveLaneDrumPad.Kick : (int) FourLaneDrumPad.Kick;
            _wildcard = _fiveLaneMode ? (int) FiveLaneDrumPad.Wildcard : (int) FourLaneDrumPad.Wildcard;
            base.Initialize(index, player, chart, trackView, mixer, currentHighScore);
            _lastStem = GetLastAvailableDrumStem(mixer);
        }

        private static SongStem GetLastAvailableDrumStem(StemMixer mixer)
        {
            if (mixer[SongStem.Drums4] != null)
            {
                return SongStem.Drums4;
            }

            if (mixer[SongStem.Drums3] != null)
            {
                return SongStem.Drums3;
            }

            if (mixer[SongStem.Drums2] != null)
            {
                return SongStem.Drums2;
            }

            return SongStem.Drums1;
        }

        protected override InstrumentDifficulty<DrumNote> GetNotes(SongChart chart)
        {
            var track = chart.GetDrumsTrack(Player.Profile.CurrentInstrument).Clone();
            var instrumentDifficulty = track.GetDifficulty(Player.Profile.CurrentDifficulty);
            return instrumentDifficulty;
        }

        protected override DrumsEngine CreateEngine()
        {
            var mode = Player.Profile.CurrentInstrument switch
            {
                Instrument.ProDrums      => DrumsEngineParameters.DrumMode.ProFourLane,
                Instrument.FourLaneDrums => DrumsEngineParameters.DrumMode.NonProFourLane,
                Instrument.FiveLaneDrums => DrumsEngineParameters.DrumMode.FiveLane,
                _                        => throw new Exception("Unreachable.")
            };

            if (!Player.IsReplay)
            {
                // Create the engine params from the engine preset
                EngineParams = Player.EnginePreset.Drums.Create(StarMultiplierThresholds, SoloBonusStarMultiplierThresholds, mode);
            }
            else
            {
                // Otherwise, get from the replay
                EngineParams = (DrumsEngineParameters) Player.EngineParameterOverride;
            }

            if (EngineContainer != null)
            {
                GameManager.EngineManager.Unregister(EngineContainer);
                EngineContainer = null;
            }

            var engine = new YargDrumsEngine(NoteTrack, SyncTrack, EngineParams, Player.Profile.IsBot, Player.Profile.GameMode is GameMode.EliteDrums);
            EngineContainer = GameManager.EngineManager.Register(
                engine: engine,
                instrumentDifficulty: NoteTrack,
                chart: Chart,
                rockMeterPreset: Player.RockMeterPreset,
                engineTimeOffset: InputCalibration);

            HitWindow = EngineParams.HitWindow;

            // Calculating drum sound effect accent threshold based on the engine's ghost velocity threshold
            _drumSoundEffectAccentThreshold = EngineParams.VelocityThreshold * 2;
            if (_drumSoundEffectAccentThreshold > 0.8f)
            {
                _drumSoundEffectAccentThreshold = EngineParams.VelocityThreshold + ((1 - EngineParams.VelocityThreshold) / 2);
            }

            engine.OnNoteHit += OnNoteHit;
            engine.OnNoteMissed += OnNoteMissed;
            engine.OnOverhit += OnOverhit;

            engine.OnSoloStart += OnSoloStart;
            engine.OnSoloEnd += OnSoloEnd;

            engine.OnCodaStart += OnCodaStart;
            engine.OnCodaEnd += OnCodaEnd;

            engine.OnStarPowerPhraseHit += OnStarPowerPhraseHit;
            engine.OnStarPowerPhraseMissed += OnStarPowerPhraseMissed;
            engine.OnStarPowerStatus += OnStarPowerStatus;
            engine.OnStarPowerReady += OnStarPowerReady;

            engine.OnCountdownChange += OnCountdownChange;

            engine.OnPadHit += OnPadHit;

            EngineContainer.OnHappinessNearFail += OnHappinessNearFail;
            EngineContainer.OnHappinessOverFail += OnHappinessOverFail;

            return engine;
        }

        protected override void FinishInitialization()
        {
            // Get the proper info for four/five lane
            IFretColorProvider colors = !_fiveLaneMode
                ? Player.ColorProfile.FourLaneDrums
                : Player.ColorProfile.FiveLaneDrums;


            var kickFretPrefab = _fiveLaneMode ? ThemeManager.Instance.CreateKickFretPrefabFromTheme(Player.ThemePreset, VisualStyle.FiveLaneDrums) :
                ThemeManager.Instance.CreateKickFretPrefabFromTheme(Player.ThemePreset, VisualStyle.FourLaneDrums);

            MakeHighwayOrdering();

            _fretArray.Initialize(
                _highwayOrdering,
                LaneCount,
                kickFretPrefab,
                colors,
                Player.ThemePreset,
                _fiveLaneMode ? VisualStyle.FiveLaneDrums : VisualStyle.FourLaneDrums
            );

            // Particle 0 is always kick fret
            _kickFretFlash.Initialize(colors.GetParticleColor(0).ToUnityColor());

            _isCircularTheme = Player.ThemePreset.AssetBundleThemePath == "Themes/Circular";

            // Circular doesn't use the Rectangular-authored kick flash beam at all - that mesh
            // lives deep inside an unrelated nested prefab whose local space has no reliable
            // relationship to the button row's, which made correctly positioning/sizing it here
            // impossible to get right blind (no Editor access to verify). Instead, hide it and
            // spawn a small ring pulse as a direct child of the Fret Array transform, whose
            // coordinate frame already IS the buttons' real one (frets themselves are parented
            // under it with only a local X offset), guaranteeing correct placement with no
            // guessing.
            if (_isCircularTheme)
            {
                _kickFretFlash.gameObject.SetActive(false);

                var buttonBounds = _fretArray.GetFretButtonWorldBounds();
                // Shrunk down from the full half-row-width (0.5f) - the back pulse was reading
                // as too large/noticeable at that reach.
                _kickRingMaxRadius = buttonBounds.size.x * 0.4f;

                var ringObject = new GameObject("KickRingPulse");
                ringObject.transform.SetParent(_fretArray.transform, worldPositionStays: false);
                ringObject.transform.localPosition = Vector3.zero;
                ringObject.transform.localRotation = Quaternion.identity;

                _kickRingPulse = ringObject.AddComponent<KickRingPulse>();
                // Dimmed below the side pulses' own default brightness (see KickRingPulse's
                // brightnessMultiplier param) - this central back pulse was reading as too
                // prominent on its own.
                _kickRingPulse.Initialize(_fretArray.GetHitEffectTemplateMaterial(), colors.GetParticleColor(0).ToUnityColor(), brightnessMultiplier: 1.1f);

                // Sized off a single button's own width rather than the whole row (like the main
                // ring pulse above), so each side pulse reads as a small, local accent beside its
                // own edge button instead of something as large as the central pulse.
                var singleButtonWidth = buttonBounds.size.x / LaneCount;
                _kickSidePulseMaxRadius = singleButtonWidth * 0.6f;

                _kickSidePulses = new[]
                {
                    CreateKickSidePulse("KickSidePulseLeft", buttonBounds.min.x, outwardSign: -1f, colors),
                    CreateKickSidePulse("KickSidePulseRight", buttonBounds.max.x, outwardSign: 1f, colors),
                };
            }

            // Initialize drum activation notes
            NoteTrack.SetDrumActivationFlags(Player.Profile.StarPowerActivationType);
            Notes = NoteTrack.Notes;

            // Set up drum fill lead-ups
            SetDrumFillEffects();

            // Initialize hit timestamps
            InitializeHitTimes();

            // Initialize animation types
            InitializeAnimTypes();

            BRELanes = new LaneElement[LaneCount];

            base.FinishInitialization();
            DefineLaneScale();
        }

        protected override void ResetDifficulty(double time)
        {
            Engine.ReplaceChart(NoteTrack);
            ResetFreestyleFill();
            _fretArray.ResetAll();
            base.ResetDifficulty(time);
        }

        public override void ResetPracticeSection()
        {
            base.ResetPracticeSection();
            _fretArray.ResetAll();
        }

        protected override void ResetLastHitTimes()
        {
            foreach (var breLaneIndex in _highwayOrderingIndexToBreLaneIndex.Values)
            {
                _breLaneIndexToMostRecentTime[breLaneIndex] = 0;
            }
        }

        private void SetDrumFillEffects()
        {
            int checkpoint = 0;
            var pairedFillIndexes = new HashSet<int>();

            // Find activation gems
            foreach (var chord in Notes)
            {
                DrumNote rightmostNote = chord.ParentOrSelf;
                bool foundStarpower = false;

                // Check for SP activation note
                foreach (var note in chord.AllNotes)
                {
                    if (note.IsStarPowerActivator)
                    {
                        if (note.Pad > rightmostNote.Pad)
                        {
                            rightmostNote = note;
                        }
                        foundStarpower = true;
                    }
                }

                if (!foundStarpower)
                {
                    continue;
                }

                var highwayOrderingIndex = rightmostNote.IsDoubleKick ? DOUBLE_KICK_FRET_INDEX : rightmostNote.Pad;

                var fillLanePosition = GetHighwayOrderingInfo(highwayOrderingIndex).Position;

                int candidateIndex = -1;

                // Find the drum fill immediately before this note
                for (var i = checkpoint; i < _trackEffects.Count; i++)
                {
                    if (_trackEffects[i].EffectType != TrackEffectType.DrumFill)
                    {
                        continue;
                    }

                    var effect = _trackEffects[i];

                    if (effect.TimeEnd <= chord.Time)
                    {
                        candidateIndex = i;
                    }
                    else
                    {
                        break;
                    }
                }

                if (candidateIndex != -1)
                {
                    _trackEffects[candidateIndex].FillLanePosition = fillLanePosition;
                    _trackEffects[candidateIndex].TotalLanes = LaneCount;
                    pairedFillIndexes.Add(candidateIndex);
                    checkpoint = candidateIndex;

                    // Also make sure that the fill effect actually extends to the note
                    if (_trackEffects[candidateIndex].TimeEnd < chord.TimeEnd)
                    {
                        TrackEffect.ExtendEffect(candidateIndex, chord.TimeEnd, NoteSpeed, ref _trackEffects);
                    }
                }
            }

            // Remove fills that are not paired with a note
            for (var i = _trackEffects.Count - 1; i >= 0; i--)
            {
                if (_trackEffects[i].EffectType == TrackEffectType.DrumFill && !pairedFillIndexes.Contains(i))
                {
                    _trackEffects.RemoveAt(i);
                }
            }
        }

        public override void SetStemMuteState(bool muted)
        {
            SetDrumStemMuteState(SongStem.Drums1, muted);
            SetDrumStemMuteState(SongStem.Drums2, muted);
            SetDrumStemMuteState(SongStem.Drums3, muted);
            SetDrumStemMuteState(SongStem.Drums4, muted);
        }

        private void SetDrumStemMuteState(SongStem stem, bool muted)
        {
            if (_isFillMuted)
            {
                return;
            }

            if (_stemMuteStates.TryGetValue(stem, out var isMuted) && isMuted != muted)
            {
                GameManager.ChangeStemMuteState(stem, muted);
                _stemMuteStates[stem] = muted;
                IsStemMuted = AreAllStemsMuted();
            }
        }

        private void SetFillMuteState(bool muted)
        {
            if (_isFillMuted == muted)
            {
                return;
            }

            if (muted)
            {
                SetStemMuteState(false);
            }

            _isFillMuted = muted;
            foreach (var stem in _stemMuteStates.Keys)
            {
                GameManager.ChangeStemMuteState(stem, muted, ignoreSetting: true);
            }
        }

        private bool AreAllStemsMuted()
        {
            foreach (var muteState in _stemMuteStates)
            {
                if (!muteState.Value)
                {
                    return false;
                }
            }

            return true;
        }

        private SongStem GetStem(DrumStem drumStem)
        {
            var songStem = drumStem switch
            {
                DrumStem.Kick  => SongStem.Drums1,
                DrumStem.Snare => SongStem.Drums2,
                DrumStem.Toms  => SongStem.Drums3,
                DrumStem.Else  => SongStem.Drums4,
                _              => throw new ArgumentOutOfRangeException()
            };
            return songStem > _lastStem ? _lastStem : songStem;
        }

        public override void SetStarPowerFX(bool active)
        {
            GameManager.ChangeStemReverbState(SongStem.Drums1, active);
            GameManager.ChangeStemReverbState(SongStem.Drums2, active);
            GameManager.ChangeStemReverbState(SongStem.Drums3, active);
            GameManager.ChangeStemReverbState(SongStem.Drums4, active);
        }

        public override void ChangeDifficulty(Difficulty difficulty)
        {
            base.ChangeDifficulty(difficulty);
            NoteTrack.SetDrumActivationFlags(Player.Profile.StarPowerActivationType);
            Notes = NoteTrack.Notes;

            TrackView.ClosePlayerMenu();
        }

        protected override void ResetVisuals()
        {
            ResetFreestyleFill();

            base.ResetVisuals();

            _fretArray.ResetAll();
        }

        protected override void InitializeSpawnedNote(IPoolable poolable, DrumNote note)
        {
            ((DrumsNoteElement) poolable).NoteRef = note;
        }

        protected override void SpawnLanesFromNote(DrumNote parentNote)
        {
            // Handle hand lanes; the rest of this override is specifically for kick lanes
            base.SpawnLanesFromNote(parentNote);

            if (!Engine.BaseParameters.EnableLanes)
            {
                return;
            }

            if (!LanePool.CanSpawnAmount(NumberOfDedicatedKickLanes))
            {
                return;
            }

            DrumNote kickLaneStart = null;
            foreach (var childNote in parentNote.AllNotes)
            {
                if (childNote.IsKickLaneStart)
                {
                    kickLaneStart = childNote;
                    break;
                }
            }

            if (kickLaneStart is not null)
            {
                DrumNote kickLaneEnd = kickLaneStart;
                var noteRef = parentNote.NextNote;

                while (noteRef is not null)
                {
                    var containsKickLaneEnd = false;

                    foreach (var childNote in noteRef.AllNotes)
                    {
                        if (childNote.IsKickLane)
                        {
                            kickLaneEnd = childNote;
                        }

                        if (childNote.IsKickLaneEnd)
                        {
                            containsKickLaneEnd = true;
                        }
                    }

                    if (containsKickLaneEnd)
                    {
                        break;
                    }

                    noteRef = noteRef.NextNote;
                }

                if (kickLaneEnd is not null)
                {
                    var newLane = (LaneElement)LanePool.TakeWithoutEnabling();
                    newLane.SetTimeRange(kickLaneStart.Time, kickLaneEnd.Time);
                    InitializeSpawnedLane(newLane, kickLaneStart);
                    ModifyLaneFromNote(newLane, kickLaneStart);

                    if (NumberOfDedicatedKickLanes == 2)
                    {
                        var newDoubleKickLane = (LaneElement) LanePool.TakeWithoutEnabling();
                        newDoubleKickLane.SetTimeRange(kickLaneStart.Time, kickLaneEnd.Time);

                        var doubleKickHighwayOrderingInfo = _highwayOrdering[DOUBLE_KICK_FRET_INDEX];
                        var doubleKickPosition = doubleKickHighwayOrderingInfo.Position;
                        var doubleKickColor = (_fiveLaneMode ?
                            Player.ColorProfile.FiveLaneDrums.GetNoteColor(doubleKickHighwayOrderingInfo.ColorIndex) :
                            Player.ColorProfile.FourLaneDrums.GetNoteColor(doubleKickHighwayOrderingInfo.ColorIndex)
                        ).ToUnityColor();

                        newDoubleKickLane.SetAppearance(
                            Player.Profile.CurrentInstrument,
                            DOUBLE_KICK_FRET_INDEX,
                            doubleKickPosition,
                            LaneCount,
                            doubleKickColor
                        );

                        newDoubleKickLane.MultiplyScale(FRET_ARRAY_PADDING_CORRECTION);
                        newDoubleKickLane.EnableFromPool();
                    }

                    newLane.EnableFromPool();
                }
            }
        }

        protected override void InitializeSpawnedLane(LaneElement lane, DrumNote note)
        {
            HighwayOrderingInfo highwayOrderingInfo;

            if (!_highwayOrdering.ContainsKey(note.Pad))
            {
                highwayOrderingInfo = new(CenteredPosition, note.Pad);
            }
            else
            {
                highwayOrderingInfo = _highwayOrdering[note.Pad];
            }

            var laneColor = (_fiveLaneMode ?
                Player.ColorProfile.FiveLaneDrums.GetNoteColor(highwayOrderingInfo.ColorIndex) :
                Player.ColorProfile.FourLaneDrums.GetNoteColor(highwayOrderingInfo.ColorIndex)
            ).ToUnityColor();

            lane.SetAppearance(
                Player.Profile.CurrentInstrument,
                note.LaneNote,
                highwayOrderingInfo.Position,
                LaneCount,
                laneColor
            );

        }

        protected override void InitializeBRELane(LaneElement lane, int laneIndex)
        {
            int highwayIndex = -1;
            HighwayOrderingInfo highwayOrderingInfo = default;

            foreach ((int index, var info) in _highwayOrdering)
            {
                if (laneIndex == info.Position)
                {
                    highwayIndex = index;
                    highwayOrderingInfo = info;
                    break;
                }
            }

            if (highwayIndex == -1)
            {
                YargLogger.LogError("Unable to find highway index for lane index " + laneIndex + " in drums player.");
                return;
            }

            var laneColor = (_fiveLaneMode ?
                    Player.ColorProfile.FiveLaneDrums.GetNoteColor(highwayOrderingInfo.ColorIndex) :
                    Player.ColorProfile.FourLaneDrums.GetNoteColor(highwayOrderingInfo.ColorIndex)
                ).ToUnityColor();

            lane.SetAppearance(
                Player.Profile.CurrentInstrument,
                highwayIndex,
                highwayOrderingInfo.Position,
                LaneCount,
                laneColor
            );
        }

        protected override void ModifyLaneFromNote(LaneElement lane, DrumNote note)
        {

            if (note.Pad == _wildcard)
            {
                lane.ToggleFullWidth(true);
            }
            else if (note.Pad == _kick && NumberOfDedicatedKickLanes == 0)
            {
                lane.ToggleFullWidth(true);
            }
            else
            {
                // Adjust width of lane, correcting slightly for padding in fret array
                lane.MultiplyScale(FRET_ARRAY_PADDING_CORRECTION);
            }
        }

        protected override void RescaleLanesForBRE()
        {
            LaneElement.DefineLaneScale(Player.Profile.CurrentInstrument, LaneCount);
        }

        protected override void OnNoteHit(int index, DrumNote note)
        {
            base.OnNoteHit(index, note);
            OnNoteHitOrMissed(note);

            // Remember that drums treat each note separately

            (NotePool.GetByKey(note) as DrumsNoteElement)?.HitNote();

            // The AnimType doesn't actually matter here
            // We handle the animation in OnPadHit instead

            int animationIndex;
            if (note.IsDoubleKick && NumberOfDedicatedKickLanes is 2)
            {
                animationIndex = DOUBLE_KICK_FRET_INDEX;
            }
            else
            {
                animationIndex = note.Pad;
            }

            AnimateFret(animationIndex, Fret.AnimType.CorrectNormal);
        }

        protected override void OnNoteMissed(int index, DrumNote note)
        {
            base.OnNoteMissed(index, note);
            OnNoteHitOrMissed(note);

            // Remember that drums treat each note separately

            (NotePool.GetByKey(note) as DrumsNoteElement)?.MissNote();

            // Intentionally no fret visual here. "Miss" in this codebase's terms (per the user)
            // means pressing the wrong pad (an overhit - see OnPadHit), not a charted note
            // silently passing by unhit - that passthrough case (this method) should have no
            // button movement at all.
        }

        private void OnNoteHitOrMissed(DrumNote note)
        {
            if (Player.Profile.CurrentDifficulty == Difficulty.Easy)
            {
                // easy charts typically don't have kick + 'else' notes together, so unmute the kick when we see an 'else' note and vice versa
                var kickStem = GetStem(DrumStem.Kick);
                var tomsStem = GetStem(DrumStem.Toms);
                var elseStem = GetStem(DrumStem.Else);
                if (kickStem != elseStem)
                {
                    switch (note.Stem)
                    {
                        case DrumStem.Kick:
                            SetDrumStemMuteState(elseStem, false);
                            SetDrumStemMuteState(tomsStem, false);
                            break;
                        case DrumStem.Toms:
                        case DrumStem.Else:
                            SetDrumStemMuteState(kickStem, false);
                            break;
                    }
                }
            }
        }

        protected override void UpdateMuteState(DrumNote note, bool isMuted)
        {
            if (Player.Profile.CurrentDifficulty == Difficulty.Beginner)
            {
                SetStemMuteState(isMuted);
            }
            else if (Player.Profile.CurrentInstrument == Instrument.FourLaneDrums &&
                note.Stem is DrumStem.Toms or DrumStem.Else)
            {
                // Standard pads combine tom and cymbal audio, including Red notes moved by disco.
                SetDrumStemMuteState(GetStem(DrumStem.Toms), isMuted);
                SetDrumStemMuteState(GetStem(DrumStem.Else), isMuted);
            }
            else
            {
                SetDrumStemMuteState(GetStem(note.Stem), isMuted);
            }
        }

        protected override void OnStarPowerPhraseHit()
        {
            base.OnStarPowerPhraseHit();

            foreach (var note in NotePool.AllSpawned)
            {
                (note as DrumsNoteElement)?.OnStarPowerUpdated();
            }
        }

        protected override void OnStarPowerPhraseMissed()
        {
            foreach (var note in NotePool.AllSpawned)
            {
                (note as DrumsNoteElement)?.OnStarPowerUpdated();
            }
        }

        protected override void OnStarPowerStatus(bool status)
        {
            base.OnStarPowerStatus(status);

            foreach (var note in NotePool.AllSpawned)
            {
                (note as DrumsNoteElement)?.OnStarPowerUpdated();
            }
        }

        private void OnLaneHit(int fret)
        {
            fret = DrumsActionToPad((DrumsAction) fret);
            _fretArray.PlayCodaHitAnimation(fret);
        }

        protected override void OnCodaStart(CodaSection coda)
        {
            base.OnCodaStart(coda);
            CurrentCoda.OnLaneHit += OnLaneHit;

            _fretArray.SetBreMode(true);
        }

        protected override void OnCodaEnd(CodaSection coda)
        {
            base.OnCodaEnd(coda);
            CurrentCoda.OnLaneHit -= OnLaneHit;

            _fretArray.SetBreMode(false);
        }


        private void OnPadHit(DrumsAction action, bool wasNoteHit, bool wasNoteHitCorrectly, bool wasOverhitInLane, DrumNoteType type, float velocity)
        {
            // This is done here for drums rather than in-engine because engine doesn't know about pad ordering
            if (Engine.IsCodaActive)
            {
                CurrentCoda.HitLane(GameManager.VisualTime, (int) action);
            }

            // we're either in a BRE or in a freestyle fill (but didn't hit a charted note close to the edge)
            if (Engine.IsCodaActive || (Engine.IsFreestyleActive && !wasNoteHit))
            {
                if (_actionToBreLaneIndex.TryGetValue(action, out var breLaneIndex))
                {
                    _breLaneIndexToMostRecentTime[breLaneIndex] = GameManager.VisualTime;
                }

                if (action is DrumsAction.Kick && Engine.IsFreestyleActive)
                {
                    foreach (var index in _highwayOrderingIndexToBreLaneIndex.Values)
                    {
                        _breLaneIndexToMostRecentTime[index] = GameManager.VisualTime;
                    }
                }
            }

            var kickHasLane = NumberOfDedicatedKickLanes > 0;

            // Update last hit times for fret flashing animation
            if ((action is not DrumsAction.Kick || kickHasLane) && !wasOverhitInLane)
            {
                // Play the correct hit animation based on dynamics
                Fret.AnimType animType = Fret.AnimType.CorrectNormal;

                if (DrumNoteType.Accent == type)
                {
                    animType = wasNoteHitCorrectly ? Fret.AnimType.CorrectHard : Fret.AnimType.TooHard;
                }
                else if (DrumNoteType.Ghost == type)
                {
                    animType = wasNoteHitCorrectly ? Fret.AnimType.CorrectSoft : Fret.AnimType.TooSoft;
                }

                ZeroOutHitTime(action, animType);
            }

            // Skip if a note was hit, because we have different logic for that below
            // Also skip if it was an overhit in a lane, since we only want it to play the AODSFX
            if (wasNoteHit || wasOverhitInLane)
            {
                // If AODSFX is turned on and a note was hit, Play the drum sfx. Without this, drum sfx will only play on misses.
                if (SettingsManager.Settings.AlwaysOnDrumSFX.Value)
                {
                    PlayDrumSoundEffect(action, velocity);
                }
                return;
            }

            bool isDrumFreestyle = IsDrumFreestyle();

            // Figure out wether its a drum freestyle or if AODSFX is enabled
            if (SettingsManager.Settings.AlwaysOnDrumSFX.Value || isDrumFreestyle)
            {
                // Play drum sound effect
                PlayDrumSoundEffect(action, velocity);
            }

            if ((action is not DrumsAction.Kick || kickHasLane) && action is not DrumsAction.WildcardPad)
            {
                if (isDrumFreestyle)
                {
                    AnimateAction(action);

                    // Special case for split-dedicated kicks; we don't know which pedal was used, so animate both
                    if (action is DrumsAction.Kick && NumberOfDedicatedKickLanes is 2)
                    {
                        _fretArray.PlayHitAnimation(DOUBLE_KICK_FRET_INDEX);
                    }
                }
                else if (_isCircularTheme)
                {
                    // Genuine overhit - the player pressed a pad with no note there at all to
                    // hit (as opposed to OnNoteMissed, which fires when an actual charted note
                    // passes by unhit, and intentionally has no visual at all). Show the same
                    // widen/jump movement a hit gets on the pad actually pressed, so the player
                    // gets clear feedback on which pad they hit, but skip the flame burst since
                    // it wasn't a correct hit - instead play the dedicated small MissEffect
                    // particle so the pad still reads as clearly wrong, not just a dimmer hit.
                    // Circular-only - its shared Miss Animator trigger reads as far too subtle
                    // to be worth using here, unlike other themes (see the else branch below).
                    var pad = DrumsActionToPad(action);
                    _fretArray.PlayOverhitAnimation(pad, IsCymbalPad(pad), playParticles: true);
                    _fretArray.PlayDrumJumpBoost(pad);
                    ZeroOutOverhitTime(pad);

                    // Special case for split-dedicated kicks; we don't know which pedal was used, so animate both
                    if (action is DrumsAction.Kick && NumberOfDedicatedKickLanes is 2)
                    {
                        _fretArray.PlayOverhitAnimation(DOUBLE_KICK_FRET_INDEX, isCymbal: false, playParticles: true);
                        _fretArray.PlayDrumJumpBoost(DOUBLE_KICK_FRET_INDEX);
                        ZeroOutOverhitTime(DOUBLE_KICK_FRET_INDEX);
                    }
                }
                else
                {
                    var fret = DrumsActionToPad(action);
                    _fretArray.PlayMissAnimation(fret);

                    // Special case for split-dedicated kicks; we don't know which pedal was used, so animate both
                    if (action is DrumsAction.Kick && NumberOfDedicatedKickLanes is 2)
                    {
                        _fretArray.PlayMissAnimation(DOUBLE_KICK_FRET_INDEX);
                    }
                }
            }

            else
            {
                if (isDrumFreestyle)
                {
                    _fretArray.PlayKickFretAnimation();
                    if (_isCircularTheme)
                    {
                        _fretArray.PlayKickButtonBurst(KICK_BUTTON_BURST_DURATION);
                        FlashAllButtonsForKick();
                    }
                    PlayKickFlash();
                    CameraPositioner.Bounce();
                }
                else
                {
                    // Genuine overhit (wrong timing) - show the kick's own widen/jump movement
                    // only (PlayKickFretAnimation already has no particles attached to it), plus
                    // every regular button's own jump (same movement a correct kick hit gives
                    // them - see PlayKickButtonBurst) and a dim version of the same inner
                    // light-up a correct kick hit gives every button (see
                    // SetPressedImpulse/FlashAllButtonsForKick), but skip the particle burst and
                    // ring pulse - those should only ever represent a correct hit.
                    _fretArray.PlayKickFretAnimation();
                    if (_isCircularTheme)
                    {
                        _fretArray.PlayKickButtonJump();
                        FlashAllButtonsOverhitForKick();
                    }
                }
            }
        }

        protected override bool InterceptInput(ref GameInput input)
        {
            return false;
        }

        private void PlayDrumSoundEffect(DrumsAction action, float velocity)
        {
            // don't replay all drum hit sounds when seeking
            if (GameManager.IsSeekingReplay)
            {
                return;
            }

            int actionIndex = (int) action;

            if (actionIndex == (int) DrumsAction.WildcardPad)
            {
                return;
            }

            double sampleVolume = velocity;

            // Define sample
            int sampleIndex = (int) DrumSfxSample.Vel0Pad0Smp0;
            if (velocity > _drumSoundEffectAccentThreshold)
            {
                sampleIndex = (int) DrumSfxSample.Vel2Pad0Smp0;
            }
            // VelocityThreshold refers to the maximum ghost input velocity
            else if (velocity > EngineParams.VelocityThreshold)
            {
                sampleIndex = (int) DrumSfxSample.Vel1Pad0Smp0;
                // This division is normalizing the volume using _drumSoundEffectAccentThreshold as pseudo "1"
                sampleVolume = velocity / _drumSoundEffectAccentThreshold;
            }
            else
            {
                // This division is normalizing the volume using EngineParams.VelocityThreshold as pseudo "1"
                sampleVolume = velocity / EngineParams.VelocityThreshold;
            }
            sampleIndex += (actionIndex * DrumSampleChannel.ROUND_ROBIN_MAX_INDEX) + _drumSoundEffectRoundRobin[actionIndex];

            // Play Sample
            GlobalAudioHandler.PlayDrumSoundEffect((DrumSfxSample) sampleIndex, sampleVolume);

            // Adjust round-robin
            _drumSoundEffectRoundRobin[actionIndex] += 1;
            if (_drumSoundEffectRoundRobin[actionIndex] == DrumSampleChannel.ROUND_ROBIN_MAX_INDEX)
            {
                _drumSoundEffectRoundRobin[actionIndex] = 0;
            }
        }

        private bool IsDrumFreestyle()
        {
            return Engine.NoteIndex == 0 ||        // Can freestyle before first note is hit/missed
                Engine.NoteIndex >= Notes.Count || // Can freestyle after last note
                Engine.IsWaitCountdownActive ||    // Can freestyle during WaitCountdown
                Engine.IsCodaActive ||             // Can freestyle during Coda
                Engine.IsFreestyleActive;          // Can freestyle during freestyle fill star power activation
        }

        public override (ReplayFrame Frame, ReplayStats Stats) ConstructReplayData()
        {
            var frame = new ReplayFrame(Player.Profile, EngineParams, Engine.EngineStats, ReplayInputs.ToArray());
            return (frame, Engine.EngineStats.ConstructReplayStats(Player.Profile.Name, Player.IsReplay));
        }

        protected override bool IsNoteHidden(DrumNote note)
        {
            return base.IsNoteHidden(note) || Engine.CurrentFill?.Contains(note) == true;
        }

        protected override bool IsEffectHidden(TrackEffect effect)
        {
            // don't show unison highlights if they're overlapping a freestyle fill
            if (Player.Profile.StarPowerActivationType is StarPowerActivationType.Freestyle &&
                effect.EffectType is TrackEffectType.Unison &&
                Notes.Find(i => i.Time >= effect.Time) is { IsStarPower: false })
            {
                return true;
            }

            return false;
        }

        private void UpdateFreestyleFill(double visualTime)
        {
            if (!_isFillSkipped && _currentFill is { IsGemSkipped: true })
            {
                _isFillSkipped = true;
                ReturnHiddenEffects();
            }

            // ignore fills that are already open but not visible yet
            var fill = Engine.CurrentFill;
            if (fill is not null && fill.StartTime > visualTime + SpawnTimeOffset)
            {
                fill = null;
            }

            if (_currentFill != fill)
            {
                ResetFreestyleFill();
                _currentFill = fill;

                if (_currentFill is not null)
                {
                    StartFreestyleFill();
                }
            }

            TotalNotes = Engine.EngineStats.TotalNotes;

            bool isPlaying = IsInFill(visualTime);
            if (_isFillPlaying != isPlaying)
            {
                _isFillPlaying = isPlaying;
                _fretArray.SetBreMode(isPlaying);
            }

            SetFillMuteState(IsActive && IsInFill(GameManager.SongTime));

            // don't update the lanes any more after we're past the fill
            if (_currentFill is null || visualTime >= _currentFill.EndTime)
            {
                return;
            }

            foreach (var (pad, info) in _highwayOrdering)
            {
                if (_fillLanes[info.Position] != null)
                {
                    _fillLanes[info.Position].SetFill(
                        _currentFill.GetLaneFill(pad == DOUBLE_KICK_FRET_INDEX ? 0 : pad));
                }
            }

            if (_currentFill is not { IsFilled: true, Gem: { WasHit: false } })
            {
                return;
            }

            if (!_isFillHighlighted)
            {
                _isFillHighlighted = true;
                HighlightFillGem();
            }

            if (!_isFillGemSpawned &&
                _currentFill.EndTime <= visualTime + SpawnTimeOffset && NotePool.CanSpawnAmount(1))
            {
                _isFillGemSpawned = true;
                SpawnNote(_currentFill.Gem);
                (NotePool.GetByKey(_currentFill.Gem) as DrumsNoteElement)?.GrowIn();
            }
        }

        private bool IsInFill(double time)
        {
            return _currentFill is not null && time >= _currentFill.StartTime && time < _currentFill.EndTime;
        }

        private void StartFreestyleFill()
        {
            foreach (var poolable in NotePool.AllSpawned.ToList())
            {
                if (poolable is DrumsNoteElement element && _currentFill.Contains(element.NoteRef))
                {
                    NotePool.Return(poolable);
                }
            }

            foreach (var poolable in LanePool.AllSpawned.ToList())
            {
                if (poolable is LaneElement lane && lane.ElementTime >= _currentFill.StartTime &&
                    lane.ElementTime <= _currentFill.EndTime)
                {
                    LanePool.Return(poolable);
                }
            }

            ReturnHiddenEffects();

            var breLanes = BRELanes;
            BRELanes = _fillLanes = new LaneElement[LaneCount];
            StartBRE(_currentFill.StartTime, _currentFill.EndTime);
            BRELanes = breLanes;

            // reset the lane width for future drum rolls
            DefineLaneScale();
        }

        private void ReturnHiddenEffects()
        {
            foreach (var poolable in EffectPool.AllSpawned.ToList())
            {
                if (poolable is TrackEffectElement element && IsEffectHidden(element.EffectRef))
                {
                    EffectPool.Return(poolable);
                }
            }
        }

        private void HighlightFillGem()
        {
            if (SettingsManager.Settings.EnableTrackEffects.Value)
            {
                var effect = new TrackEffect(_currentFill.StartTime, _currentFill.EndTime, TrackEffectType.DrumFill)
                {
                    FillLanePosition = GetHighwayOrderingInfo(_currentFill.Gem.Pad).Position,
                    TotalLanes = LaneCount,
                    // track highlight starts off invisible, then fades in
                    Visibility = 0f,
                };
                SpawnEffect(effect, true);
            }
        }

        private void ResetFreestyleFill()
        {
            if (_isFillPlaying)
            {
                _fretArray.SetBreMode(false);
            }

            SetFillMuteState(false);

            _currentFill = null;
            _isFillPlaying = false;
            _isFillSkipped = false;
            _isFillHighlighted = false;
            _isFillGemSpawned = false;
        }

        private void DefineLaneScale()
        {
            LaneElement.DefineLaneScale(Player.Profile.CurrentInstrument, _fiveLaneMode ? 5 : 4);
        }

        protected override void UpdateVisuals(double visualTime)
        {
            UpdateFreestyleFill(visualTime);

            base.UpdateVisuals(visualTime);

            if (Engine.IsCodaActive || _isFillPlaying)
            {
                // Set emission color of BRE lanes depending on time since last hit
                var lanes = Engine.IsCodaActive ? BRELanes : _fillLanes;

                foreach (var (highwayOrderingIndex, breLaneIndex) in _highwayOrderingIndexToBreLaneIndex)
                {
                    var mostRecentTime = _breLaneIndexToMostRecentTime[breLaneIndex];
                    var normalizedTimeSinceLastHit = CodaSection.GetNormalizedTimeSinceLastHit(visualTime, mostRecentTime);
                    if (lanes[highwayOrderingIndex] != null)
                    {
                        lanes[highwayOrderingIndex].SetEmissionColor(normalizedTimeSinceLastHit);
                    }
                }
            }

            UpdateHitTimes();
            UpdateAnimTimes();
            UpdateFretArray();
        }

        private void InitializeHitTimes()
        {
            foreach (var pad in _highwayOrdering.Keys)
            {
                _padToLastPressedTimeDelta[pad] = float.MaxValue;
                _padToLastKickFlashTimeDelta[pad] = float.MaxValue;
                _padToLastOverhitTimeDelta[pad] = float.MaxValue;
            }
        }

        private void InitializeAnimTypes()
        {
            foreach (var animType in AnimTypes)
            {
                _animTypeToPadToLastPressedDelta[animType] = new Dictionary<int, float>();

                foreach (var pad in _highwayOrdering.Keys)
                {
                    _animTypeToPadToLastPressedDelta[animType][pad] = float.MaxValue;
                }
            }
        }

        // i.e., flash this fret by making it seem pressed
        private void ZeroOutHitTime(DrumsAction action, Fret.AnimType animType)
        {
            int pad = DrumsActionToPad(action);
            ZeroOutHitTime(pad, animType);

            // When kicks have split dedicated lanes, zero out both for kick inputs
            if (action is DrumsAction.Kick && NumberOfDedicatedKickLanes == 2)
            {
                ZeroOutHitTime(DOUBLE_KICK_FRET_INDEX, animType);
            }
        }

        // i.e., mark this pad's own accent/anim-type classification, used by GetAnimType for
        // whichever fret ends up lit and by UpdateAccentColorState's accent-color whitening -
        // also zeroes this pad's own inner light-up timer (see _padToLastPressedTimeDelta/
        // UpdateFretArray), restoring every theme's existing per-hit light-up.
        private void ZeroOutHitTime(int pad, Fret.AnimType animType)
        {
            _padToLastPressedTimeDelta[pad] = 0f;
            _animTypeToPadToLastPressedDelta[animType][pad] = 0f;
        }

        // Lights up every regular button's own color/emission the same way a tom/cymbal hit
        // lights up its own button, instead of just that button's own pad. Used alongside
        // PlayKickButtonBurst so Circular's whole-kit kick flash also lights the buttons up, not
        // just jumps/flames them. Uses its own separately-tracked delta/duration (see
        // _padToLastKickFlashTimeDelta/KICK_BUTTON_FLASH_HOLD_DURATION) rather than reusing
        // ZeroOutHitTime, so it neither stretches out to the regular hold duration (which read
        // as too long next to the kick's other, much shorter effects) nor overwrites any pad's
        // own real per-note AnimType classification.
        private void FlashAllButtonsForKick()
        {
            foreach (var pad in _highwayOrdering.Keys)
            {
                _padToLastKickFlashTimeDelta[pad] = 0f;
            }
        }

        // i.e., mark this pad's own dim overhit light-up as just starting - see
        // Fret.SetOverhitPressed/UpdateFretArray. Used for a tom/cymbal overhit (wrong pad).
        private void ZeroOutOverhitTime(int pad)
        {
            _padToLastOverhitTimeDelta[pad] = 0f;
        }

        // Same as ZeroOutOverhitTime, but for every button at once - used for a wrong-timing
        // kick hit, mirroring FlashAllButtonsForKick's own whole-kit behavior.
        private void FlashAllButtonsOverhitForKick()
        {
            foreach (var pad in _highwayOrdering.Keys)
            {
                _padToLastOverhitTimeDelta[pad] = 0f;
            }
        }

        private void UpdateHitTimes()
        {
            foreach (var pad in _highwayOrdering.Keys)
            {
                _padToLastPressedTimeDelta[pad] += Time.deltaTime;
                _padToLastKickFlashTimeDelta[pad] += Time.deltaTime;
                _padToLastOverhitTimeDelta[pad] += Time.deltaTime;
            }
        }

        private void UpdateAnimTimes()
        {
            foreach (var animType in AnimTypes)
            {
                foreach (var pad in _highwayOrdering.Keys)
                {
                    _animTypeToPadToLastPressedDelta[animType][pad] += Time.deltaTime;
                }
            }
        }

        private void UpdateFretArray()
        {
            // For each visual fret...
            for (var i = 0; i < LaneCount; i++)
            {
                // ...find the lowest last-pressed delta among pads that the visual fret
                // represents. Usually there's just one pad for each fret, but tom+cymbal frets
                // have two so we want to take the minimum of those. Only used for non-Circular
                // themes (see the pressed calculation below) - zeroed unconditionally by every
                // theme's own correct hits, but Circular intentionally ignores it.
                var lowestPressedDelta = float.MaxValue;
                // Same idea, but for Circular's whole-kit kick flash (see FlashAllButtonsForKick)
                // - only ever zeroed for Circular, so this stays at float.MaxValue (never holds
                // a fret "pressed") for every other theme.
                var lowestKickFlashDelta = float.MaxValue;
                // Same idea, but for a genuine overhit's own dim light-up (see
                // Fret.SetOverhitPressed/ZeroOutOverhitTime/FlashAllButtonsOverhitForKick).
                var lowestOverhitDelta = float.MaxValue;

                // The fret array's animation functions take pads, so we need to know which pad is relevant for the
                // current visual fret. If there are multiple (shared fret), we can send it either; the fret array
                // forwards shared fret indices to the right fret. If we don't find any pads, we won't call any
                // animations.
                int? padToPress = null;

                foreach (var (pad, highwayOrderingInfo) in _highwayOrdering)
                {
                    // We only care about pads that are mapped to this position
                    if (highwayOrderingInfo.Position == i)
                    {
                        padToPress ??= pad;
                        if (_padToLastPressedTimeDelta[pad] < lowestPressedDelta)
                        {
                            lowestPressedDelta = _padToLastPressedTimeDelta[pad];
                        }
                        if (_padToLastKickFlashTimeDelta[pad] < lowestKickFlashDelta)
                        {
                            lowestKickFlashDelta = _padToLastKickFlashTimeDelta[pad];
                        }
                        if (_padToLastOverhitTimeDelta[pad] < lowestOverhitDelta)
                        {
                            lowestOverhitDelta = _padToLastOverhitTimeDelta[pad];
                        }
                    }
                }

                if (padToPress is not null)
                {
                    // Every non-Circular theme lights a pad up on its own correct hit (tom,
                    // cymbal, or kick alike - restores dev's original behavior). Circular
                    // deliberately opts out of this per-pad light-up in favor of its whole-kit
                    // kick flash only (see FlashAllButtonsForKick) - individual tom/cymbal/kick
                    // hits on Circular still get their own jump/particle animation elsewhere
                    // (see AnimateFret/AnimateAction), just without this additional light up.
                    var pressed = (!_isCircularTheme && lowestPressedDelta < DRUM_PAD_FLASH_HOLD_DURATION) ||
                        lowestKickFlashDelta < KICK_BUTTON_FLASH_HOLD_DURATION;
                    _fretArray.SetPressedImpulse(padToPress.Value, pressed, GetAnimType(padToPress.Value));
                    _fretArray.UpdateAccentColorState(padToPress.Value,
                        _animTypeToPadToLastPressedDelta[Fret.AnimType.CorrectHard][padToPress.Value] <
                        DRUM_PAD_FLASH_HOLD_DURATION);

                    // Circular-only dim overhit light-up (see Fret.SetOverhitPressed) - only
                    // applies when a correct-hit light isn't already active, so a genuine
                    // overhit never dims down an in-progress correct flash.
                    if (_isCircularTheme && !pressed)
                    {
                        var overhitPressed = lowestOverhitDelta < OVERHIT_LIGHT_HOLD_DURATION;
                        _fretArray.SetOverhitPressed(padToPress.Value, overhitPressed);
                    }
                }
            }
        }

        private Fret.AnimType GetAnimType(int fretIdx)
        {
            // Prioritize the length of certain animations
            if (_animTypeToPadToLastPressedDelta[Fret.AnimType.CorrectNormal][fretIdx] < DRUM_PAD_FLASH_HOLD_DURATION)
            {
                return Fret.AnimType.CorrectNormal;
            }

            // Don't hold an accent over a normal note
            if (_animTypeToPadToLastPressedDelta[Fret.AnimType.CorrectHard][fretIdx] < DRUM_PAD_FLASH_HOLD_DURATION)
            {
                return Fret.AnimType.CorrectHard;
            }

            // Don't cut a bright anim short if a ghost is played
            if (_animTypeToPadToLastPressedDelta[Fret.AnimType.CorrectSoft][fretIdx] < DRUM_PAD_FLASH_HOLD_DURATION)
            {
                return Fret.AnimType.CorrectSoft;
            }

            // TODO: Add visuals for wrong amounts of velocity
            return Fret.AnimType.CorrectNormal;
        }


        private void AnimateAction(DrumsAction action)
        {
            var index = DrumsActionToPad(action);

            if (_fiveLaneMode)
            {
                // Only use cymbal animation if the cymbal gems are being used
                if (Player.Profile.UseCymbalModels && action is DrumsAction.YellowCymbal or DrumsAction.OrangeCymbal)
                {
                    _fretArray.PlayCymbalHitAnimation(index);
                }
                else
                {
                    _fretArray.PlayHitAnimation(index);
                }

                // Layers a stronger, code-driven scale "pop" on top of the above (see
                // FretArray.PlayDrumJumpBoost) - Circular's shared Hit/CymbalHit jump clip is
                // too subtle on its own for drums and can't be safely amplified without also
                // affecting guitar.
                if (_isCircularTheme)
                {
                    _fretArray.PlayDrumJumpBoost(index);
                }

                return;
            }

            // Can technically merge this condition with the above, but it's more readable like this
            if (action is DrumsAction.YellowCymbal or DrumsAction.BlueCymbal or DrumsAction.GreenCymbal)
            {
                _fretArray.PlayCymbalHitAnimation(index);
            }
            else
            {
                _fretArray.PlayHitAnimation(index);
            }

            if (_isCircularTheme)
            {
                _fretArray.PlayDrumJumpBoost(index);
            }
        }

        /// <summary>
        /// Plays the kick's own dedicated visual - Rectangular's flash beam, or Circular's ring
        /// pulse, whichever is active for the current theme.
        /// </summary>
        private void PlayKickFlash()
        {
            if (_isCircularTheme)
            {
                _kickRingPulse.PlayPulse(KICK_BUTTON_BURST_DURATION * 2f, _kickRingMaxRadius);

                // Same duration as the main pulse (not its own separately-tunable value) so both
                // read as a single, cohesive flash instead of drifting out of sync with each other.
                foreach (var sidePulse in _kickSidePulses)
                {
                    sidePulse.PlayPulse(KICK_BUTTON_BURST_DURATION * 2f, _kickSidePulseMaxRadius);
                }
            }
            else
            {
                _kickFretFlash.PlayHitAnimation();
            }
        }

        /// <summary>
        /// Creates one of the two side pulses - the same ring-pulse mesh/animation as the main
        /// kick pulse, but squashed inward (toward the row's center) and expanded outward (away
        /// from the highway, past the row's edge) instead of front/back - see
        /// KickRingPulse.ConfigureAsSidePulse. Positioned at the row's own edge
        /// (<paramref name="worldX"/>, with the main ring's own world Y/Z) so it sits flush
        /// against the leftmost/rightmost button rather than overlapping it.
        /// </summary>
        private KickRingPulse CreateKickSidePulse(string name, float worldX, float outwardSign, IFretColorProvider colors)
        {
            var pulseObject = new GameObject(name);
            pulseObject.transform.SetParent(_fretArray.transform, worldPositionStays: false);
            pulseObject.transform.position = new Vector3(worldX, _fretArray.transform.position.y, _fretArray.transform.position.z);
            pulseObject.transform.rotation = _fretArray.transform.rotation;

            var pulse = pulseObject.AddComponent<KickRingPulse>();
            pulse.Initialize(_fretArray.GetHitEffectTemplateMaterial(), colors.GetParticleColor(0).ToUnityColor());
            pulse.ConfigureAsSidePulse(outwardSign);

            return pulse;
        }

        /// <summary>
        /// Whether <paramref name="pad"/> should use the cymbal hit animation (vs. the regular
        /// tom one) - shared between AnimateFret (hits) and OnNoteMissed's Circular-only miss
        /// movement, so both stay perfectly in sync about which pads count as cymbals.
        /// </summary>
        private bool IsCymbalPad(int pad)
        {
            if (_fiveLaneMode)
            {
                // Only use cymbal animation if the cymbal gems are being used
                return Player.Profile.UseCymbalModels && (FiveLaneDrumPad) pad
                    is FiveLaneDrumPad.Yellow
                    or FiveLaneDrumPad.Orange;
            }

            return (FourLaneDrumPad) pad
                is FourLaneDrumPad.YellowCymbal
                or FourLaneDrumPad.BlueCymbal
                or FourLaneDrumPad.GreenCymbal;
        }

        private void AnimateFret(int pad, Fret.AnimType animType)
        {
            // Four and five lane drums have the same kick value
            if ((pad == (int) FourLaneDrumPad.Kick && NumberOfDedicatedKickLanes == 0) || pad == (int)FourLaneDrumPad.Wildcard)
            {
                PlayKickFlash();
                _fretArray.PlayKickFretAnimation();
                if (_isCircularTheme)
                {
                    _fretArray.PlayKickButtonBurst(KICK_BUTTON_BURST_DURATION);
                    FlashAllButtonsForKick();
                }
                CameraPositioner.Bounce();
                return;
            }

            if (IsCymbalPad(pad))
            {
                _fretArray.PlayCymbalHitAnimation(pad);
            }
            else
            {
                _fretArray.PlayHitAnimation(pad);
            }

            if (_isCircularTheme)
            {
                _fretArray.PlayDrumJumpBoost(pad);
            }
        }

        private int ApplyHandednessToPosition(int position)
        {
            if (Player.Profile.LeftyFlip)
            {
                return LaneCount - position - 1;
            }

            return position;
        }

        private void MakeHighwayOrdering()
        {
            var instrument = Player.Profile.CurrentInstrument;

            var ordering = instrument switch
            {
                Instrument.FourLaneDrums => Player.Profile.FourLaneDrumsHighwayOrdering,
                Instrument.ProDrums => Player.Profile.ProDrumsHighwayOrdering,
                Instrument.FiveLaneDrums => Player.Profile.FiveLaneDrumsHighwayOrdering,
                _ => throw new ArgumentOutOfRangeException("Unexpected nondrums instrument")
            };

            // If the player has a dedicated Double Kick lane that's set to Expert+ Only, and isn't playing on Expert+, then the actual amount of lanes is 1 fewer than the size
            // of the provided ordering because that lane is absent.
            LaneCount = ordering.Length - (ordering.Contains(DrumsHighwayItem.Kick2xConditional) && Player.Profile.CurrentDifficulty is not Difficulty.ExpertPlus ? 1 : 0);
            NoteScaleFactor = _baselineLaneCount / LaneCount;

            // Once we've skipped the conditional Double Kick lane (when not present), we'll have an off-by-one relationship between i and the actual intended position
            var skippedPedalAdjustment = 0;
            for (var i = 0; i < ordering.Length; i++)
            {
                var item = ordering[i];

                if (item is DrumsHighwayItem.Kick2xConditional && Player.Profile.CurrentDifficulty is not Difficulty.ExpertPlus)
                {
                    skippedPedalAdjustment = 1;
                    continue;
                }

                var adjustedIndex = i - skippedPedalAdjustment;

                var highwayOrderingInfo = DrumsHighwayItemView.GetHighwayOrderingInfo(item, instrument);

                _highwayOrderingIndexToBreLaneIndex.Add(ApplyHandednessToPosition(adjustedIndex), highwayOrderingInfo.BreLaneIndex);

                switch (item)
                {
                    case DrumsHighwayItem.Kick or DrumsHighwayItem.Kick1x or DrumsHighwayItem.Kick2x or DrumsHighwayItem.Kick2xConditional:
                        NumberOfDedicatedKickLanes++;
                        break;
                    case DrumsHighwayItem.YellowCymbal:
                        _yellowCymbalHasLane = true;
                        break;
                    case DrumsHighwayItem.BlueCymbal:
                        _blueCymbalHasLane = true;
                        break;
                    case DrumsHighwayItem.GreenCymbal:
                        _greenCymbalHasLane = true;
                        break;
                }

                foreach (var highwayOrderingElement in highwayOrderingInfo.Elements)
                {
                    _highwayOrdering[highwayOrderingElement.Pad] = new(
                        ApplyHandednessToPosition(adjustedIndex),
                        DrumsColorHelpers.ApplyHandednessToColor(highwayOrderingElement.ColorIndex, Player.Profile.LeftyFlip, NumberOfDedicatedKickLanes == 2, instrument)
                    );

                    if (!_actionToBreLaneIndex.ContainsKey(highwayOrderingElement.Action)) {
                        _actionToBreLaneIndex.Add(highwayOrderingElement.Action, highwayOrderingInfo.BreLaneIndex);
                    }
                }
            }

            ResetLastHitTimes();
        }

        public enum DrumsBreLaneIndex
        {
            Kick,

            Red,

            Yellow,
            YellowDrum,
            YellowCymbal,

            Blue,
            BlueDrum,
            BlueCymbal,

            Green,
            GreenDrum,
            GreenCymbal,

            Orange
        }
    }
}
