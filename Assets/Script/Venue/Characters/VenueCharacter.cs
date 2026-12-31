using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.Serialization;
using UniVRM10;
using YARG.Core.Chart;
using YARG.Core.Chart.Events;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Venue.Characters.Rigging;
using AnimationTrigger = YARG.Venue.Characters.CharacterManager.AnimationTrigger;
using CharacterStateType = YARG.Core.Chart.Events.CharacterState.CharacterStateType;
using AnimationType = YARG.Core.Chart.AnimationEvent.AnimationType;
using HandMapType = YARG.Core.Chart.Events.HandMap.HandMapType;
using StrumMapType = YARG.Core.Chart.Events.StrumMap.StrumMapType;

#if UNITY_EDITOR
using System.Reflection;
using UnityEditor;
using UnityEditor.Animations;
#endif

namespace YARG.Venue.Characters
{
    [RequireComponent(typeof(Animator))]
    public partial class VenueCharacter : MonoBehaviour
    {
        public enum CharacterType
        {
            Bass,
            Guitar,
            Drums,
            Vocals,
            Keys,
        }

        public static CharacterType? CharacterTypeFromPerformer(Performer performer)
        {
            return performer switch
            {
                Performer.Bass     => CharacterType.Bass,
                Performer.Guitar   => CharacterType.Guitar,
                Performer.Drums    => CharacterType.Drums,
                Performer.Vocals   => CharacterType.Vocals,
                Performer.Keyboard => CharacterType.Keys,
                _                  => null
            };
        }

        public static Performer PerformerFromCharacterType(CharacterType characterType)
        {
            return characterType switch
            {
                CharacterType.Bass   => Performer.Bass,
                CharacterType.Guitar => Performer.Guitar,
                CharacterType.Drums  => Performer.Drums,
                CharacterType.Vocals => Performer.Vocals,
                CharacterType.Keys   => Performer.Keyboard,
                _                    => Performer.None
            };
        }

        [Tooltip("This only needs to be set if you are building the character into a venue.\n\nIt is handled automatically for .yargchar exports.")]
        [SerializeField]
        protected CharacterManager _characterManager;

        [SerializeField]
        public CharacterType Type;
        [SerializeField]
        public VocalGender CharacterGender = VocalGender.Unspecified;

        [SerializeField]
        protected int _actionsPerAnimationCycle;

        [Space]

        [SerializeField]
        private bool _enableAnimationStates;
        [SerializeField]
        private string _idleAnimationName;
        [SerializeField]
        private string _playingAnimationName;
        [SerializeField]
        protected int _framesToFirstHit;
        [Space]
        [SerializeField]
        private List<string> _strumUpStates = new();
        [SerializeField]
        [HideInInspector]
        public AnimationDictionary LayerStates;

        [FormerlySerializedAs("_animationStates")]
        [SerializeField]
        public AnimationStateMap AnimationStates;

        [Space]
        [Header("Drums")]
        [Tooltip("Lets YARG move the hands, head and torso between drum hits.\n\nTurn it off to play the drum animations exactly as they were made.")]
        [SerializeField]
        private bool _smoothDrumAnimations = true;

        public bool SmoothDrumAnimations => _smoothDrumAnimations;

        [Space]
        [Header("Instrument Attach Points (Optional)")]
        [Tooltip("Optional per-instrument attach point overrides authored on this character prefab. " +
                 "Leave empty (or uncheck Enabled) to use YARG's default procedural placement heuristics.")]
        [SerializeField]
        private List<InstrumentAttachPoint> _instrumentAttachPoints = new();

        public IReadOnlyList<InstrumentAttachPoint> InstrumentAttachPoints => _instrumentAttachPoints;

        /// <summary>
        /// The attach-point slot an author starts with for a character type.
        /// </summary>
        public static InstrumentAttachSlot DefaultAttachSlotForCharacterType(CharacterType characterType) => characterType switch
        {
            CharacterType.Bass   => InstrumentAttachSlot.Bass,
            CharacterType.Guitar => InstrumentAttachSlot.Guitar,
            CharacterType.Drums  => InstrumentAttachSlot.DrumSeat,
            CharacterType.Vocals => InstrumentAttachSlot.VocalsMic,
            CharacterType.Keys   => InstrumentAttachSlot.Keys,
            _                    => InstrumentAttachSlot.Guitar,
        };

#if UNITY_EDITOR
        [ContextMenu("Export Character")]
        public void ExportCharacterPackage()
        {
            string prefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(this);
            if (string.IsNullOrEmpty(prefabPath))
            {
                prefabPath = AssetDatabase.GetAssetPath(this);
            }

            if (string.IsNullOrEmpty(prefabPath) ||
                !prefabPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                Debug.LogError("Export Character: '" + name +
                               "' is not part of a saved prefab asset. Save it as a prefab first.", this);
                return;
            }

            // We have to use reflection here because of the assembly boundary
            System.Type windowType = System.Type.GetType("YARG.Editor.CharacterExportWindow, Assembly-CSharp-Editor");
            MethodInfo show = windowType?.GetMethod("ShowWindowForPrefab",
                BindingFlags.Public | BindingFlags.Static);

            if (show == null)
            {
                Debug.LogError("Export Character: the character export window could not be found.", this);
                return;
            }

            show.Invoke(null, new object[] { prefabPath });
        }
#endif


        private Dictionary<string, List<string>> _layerStates;

        private bool _ikActive;
        private Transform _leftHandObject;

        private HashSet<string> _availableLayers     = new();
        private HashSet<string> _availableParameters = new();

        private int _idleAnimationHash;
        private int _playingAnimationHash;
        private int _kickAnimationHash;

        private RuntimeAnimatorController _animatorController;
        protected Animator _animator;

        private float _animationLength;
        private float _animationSpeed;
        private int   _speedAdjustmentHash;
        private int   _unclampedSpeedAdjustmentHash;

        private bool _isAnimating;

        private string _currentLeftHandPosition = "";

        private List<int> _strumUpHashes = new();

        #nullable enable
        private Dictionary<string, Transform?> _ikTargets = new();
        #nullable disable

        [NonSerialized]
        public float TimeToFirstHit = 0.0f;

        private AnimationState _animationState;
        private HandMapType    _handMap;
        private StrumMapType   _strumMap;

        private bool _inhibitHandShape;
        private bool _isBend;
        private bool _handDown;

        private AnimationStateType? _delayedTriggerState;
        private float               _delayedTriggerTime;

        private bool _alwaysBend => _handMap == HandMapType.AllBend;


        private bool _hasAdvancedAnimations;
        private bool _hasSlap;
        private bool _hasPick;

        private bool _hasAnimationController;

        protected Vrm10Instance VrmInstance;

        [NonSerialized]
        public AnimationStateType CurrentGenericState;

        public HandMapType CurrentHandMap => _handMap;
        public StrumMapType CurrentStrumMap => _strumMap;

        [NonSerialized]
        public AnimationStateType CurrentHandPosition;

        [NonSerialized]
        public bool HatIsOpen;

        [NonSerialized]
        public  bool HasRng = false;
        [NonSerialized]
        public int CurrentRng;
        [NonSerialized]
        public int RngAtLastTransition;
        protected int  _rngHash;

        private bool _nextStrumUp;

        public int ActionsPerAnimationCycle
        {
            get => _actionsPerAnimationCycle;
            set => _actionsPerAnimationCycle = value;
        }

        public int FramesToFirstHit
        {
            get => _framesToFirstHit;
            set => _framesToFirstHit = value;
        }

        public void CopyAnimationSetup(VenueCharacter other)
        {
            _actionsPerAnimationCycle = other._actionsPerAnimationCycle;
            _enableAnimationStates = other._enableAnimationStates;
            _idleAnimationName = other._idleAnimationName;
            _playingAnimationName = other._playingAnimationName;
            _framesToFirstHit = other._framesToFirstHit;
            LayerStates = other.LayerStates;
            AnimationStates = other.AnimationStates;
            _smoothDrumAnimations &= other._smoothDrumAnimations;
        }

        public IInstrumentIKDriver    IKDriver      { get; set; }
        public CharacterRigController RigController { get; set; }

        /// <summary>
        /// Looks up an enabled, valid authored attach point for <paramref name="slot"/> on this character.
        /// When <paramref name="allowFallback"/> is true, <see cref="InstrumentAttachSlot.Bass"/> falls back to
        /// <see cref="InstrumentAttachSlot.Guitar"/> if no enabled Bass attach point is configured.
        /// </summary>
        public bool TryGetInstrumentAttachPoint(
            InstrumentAttachSlot slot,
            out InstrumentAttachPoint attachPoint,
            bool allowFallback = true)
        {
            if (TryFindValidAttachPoint(slot, out attachPoint))
            {
                return true;
            }

            if (allowFallback && slot == InstrumentAttachSlot.Bass)
            {
                return TryFindValidAttachPoint(InstrumentAttachSlot.Guitar, out attachPoint);
            }

            attachPoint = default;
            return false;
        }

        private bool TryFindValidAttachPoint(InstrumentAttachSlot slot, out InstrumentAttachPoint attachPoint)
        {
            if (_instrumentAttachPoints != null)
            {
                for (int i = 0; i < _instrumentAttachPoints.Count; i++)
                {
                    var entry = _instrumentAttachPoints[i];
                    if (!entry.Enabled || entry.Slot != slot || entry.Point == null)
                    {
                        continue;
                    }

                    if (!entry.Point.IsChildOf(transform))
                    {
                        // Explicit type arguments disambiguate the 3-string overload from the [CallerFilePath] overload.
                        YargLogger.LogFormatWarning<InstrumentAttachSlot, string, string>(
                            "Ignoring {0} attach point '{1}' on character '{2}' because it is not a child of the character.",
                            slot,
                            entry.Point.name,
                            name);
                        continue;
                    }

                    attachPoint = entry;
                    return true;
                }
            }

            attachPoint = default;
            return false;
        }

        protected virtual void OnValidate()
        {
            if (_instrumentAttachPoints == null)
            {
                return;
            }

            for (int i = 0; i < _instrumentAttachPoints.Count; i++)
            {
                var entry = _instrumentAttachPoints[i];
                bool changed = entry.NormalizeIfUninitialized();
                if (entry.Scale <= 0f)
                {
                    entry.Scale = 1f;
                    changed = true;
                }

                if (changed)
                {
                    _instrumentAttachPoints[i] = entry;
                }
            }
        }

        public virtual void Initialize(CharacterManager characterManager, bool isCustom = false)
        {
            _characterManager = characterManager;
            _animator = GetComponent<Animator>();
            _animatorController = _animator.runtimeAnimatorController;

            _hasAnimationController = _animatorController != null;

            _layerStates = LayerStates.ToDictionary();

            if (_layerStates == null || _layerStates.Count == 0)
            {
                _layerStates = BuildEditorVenueLayerStates();
            }

            PopulateAnimationData();
            CheckAdvancedAnimations();

            // Get the available animations so we don't try to call ones the venue author didn't implement
            if (_hasAnimationController)
            {
                foreach (var animation in _animatorController.animationClips)
                {
                    _availableAnimations.Add(animation.name);
                }
            }
            else
            {
                YargLogger.LogWarning("No animation controller found for character type {Type}");
                _availableAnimations.Clear();
            }

            foreach (var state in _strumUpStates)
            {
                _strumUpHashes.Add(Animator.StringToHash(state));
            }

            if (_hasAnimationController && _animatorController.animationClips.Length > 0)
            {
                var clip = _animatorController.animationClips[0];
                _animationLength = clip.length;
                TimeToFirstHit = _framesToFirstHit / clip.frameRate;
            }
            else
            {
                // Arbitrary default
                TimeToFirstHit = 0.1f;
            }

            _speedAdjustmentHash = Animator.StringToHash("SpeedAdjustment");
            _unclampedSpeedAdjustmentHash = Animator.StringToHash("UnclampedSpeedAdjustment");

            if (_enableAnimationStates) {
                _idleAnimationHash = Animator.StringToHash(_idleAnimationName);
                _playingAnimationHash = Animator.StringToHash(_playingAnimationName);
            }

            GetPositionHashes();
            GetIKTargets();
        }

        public void InitializeDrumIK(IReadOnlyList<YARG.Core.Chart.AnimationEvent> drumEvents,
            IReadOnlyList<CharacterState> characterStates)
        {
            if (!_smoothDrumAnimations || !_hasAdvancedAnimations || IKDriver != null)
            {
                return;
            }

            IKDriver = new DrumIKDriver(drumEvents, characterStates);
            IKDriver.Initialize(this, RigController, null);
        }

        private void CheckAdvancedAnimations()
        {
            bool allFound = true;

            string[] requiredGuitar =
            {
                "StrumUp",
                "StrumDown",
                "HandPositionOne",
                "HandPositionTwo",
                "HandPositionThree",
                "HandPositionFour",
                "HandPositionFive",
                "HandPositionSix",
                "HandPositionSeven",
                "HandPositionEight"
            };

            // For guitar/bass, we require strumup/strumdown and some hand positions
            // TODO: Make this check for animations and not just states
            if (Type == CharacterType.Guitar || Type == CharacterType.Bass)
            {
                foreach (var name in requiredGuitar)
                {
                    if (!_animationEvents.TryGet(name, out var info))
                    {
                        allFound = false;
                        break;
                    }
                }

                _hasAdvancedAnimations = allFound;
                return;
            }

            string[] requiredDrums =
            {
                "Kick",
                "HihatLeft",
                "HihatRight",
                "Tom1Left",
                "Tom1Right",
                "Tom2Left",
                "Tom2Right",
                "FloorTomLeft",
                "FloorTomRight",
                "RideLeft",
                "RideRight",
            };

            // For drums, we require the full suite, minus soft/hard variants (but we don't actually check the ones with variants)
            if (Type == CharacterType.Drums)
            {
                foreach (var name in requiredDrums)
                {
                    if (!_animationEvents.TryGet(name, out var info))
                    {
                        allFound = false;
                        break;
                    }
                }
                _hasAdvancedAnimations = allFound;
                return;
            }

            // TODO: Add check for vocals/keys when we actually support those

            _hasAdvancedAnimations = false;
        }

        protected virtual void Update()
        {
            if (_delayedTriggerTime > 0)
            {
                _delayedTriggerTime -= Time.deltaTime;
                if (_delayedTriggerTime <= 0 && _delayedTriggerState.HasValue)
                {
                    SetTrigger(_delayedTriggerState.Value);
                    _delayedTriggerTime = 0f;
                    _delayedTriggerState = null;
                }
            }

            IKDriver?.Tick(Time.deltaTime, _characterManager != null ? _characterManager.VisualTime : 0.0);
        }

        public virtual void OnTimeReset()
        {
            CancelDelayedTrigger();
            IKDriver?.Reset();
        }

        protected virtual void OnDestroy()
        {
            IKDriver?.Dispose();
            IKDriver = null;
        }

        private void GetIKTargets()
        {
            switch (Type)
            {
                case CharacterType.Guitar:
                    GetGuitarIKTargets();
                    break;
                case CharacterType.Drums:
                    GetDrumsIKTargets();
                    break;
            }
        }

        private void GetDrumsIKTargets()
        {

        }

        private void GetGuitarIKTargets()
        {
            string[] positions =
            {
                "HandPositionOne",
                "HandPositionTwo",
                "HandPositionThree",
                "HandPositionFour",
                "HandPositionFive",
                "HandPositionSix",
                "HandPositionSeven",
                "HandPositionEight",
                "HandPositionNine",
                "HandPositionTen",
                "HandPositionEleven",
                "HandPositionTwelve",
                "HandPositionThirteen",
                "HandPositionFourteen",
                "HandPositionFifteen",
                "HandPositionSixteen"
            };

            foreach (var transform in GetComponentsInChildren<Transform>())
            {
                if (transform.name.Contains("HandPosition"))
                {
                    _ikTargets.Add(transform.name, transform);
                }
            }

            if (_ikTargets.Count > 0)
            {
                _ikActive = true;
            }
        }

        private void GetPositionHashes()
        {
            string[] positions =
            {
                "HandPositionOne",
                "HandPositionTwo",
                "HandPositionThree",
                "HandPositionFour",
                "HandPositionFive",
                "HandPositionSix",
                "HandPositionSeven",
                "HandPositionEight",
                "HandPositionNine",
                "HandPositionTen",
                "HandPositionEleven",
                "HandPositionTwelve",
                "HandPositionThirteen",
                "HandPositionFourteen",
                "HandPositionFifteen",
                "HandPositionSixteen"
            };

            foreach (var position in positions)
            {
                _leftHandPositionHashes.Add(position, Animator.StringToHash(position));
            }
        }

        private void HandleStrumMap(StrumMapType strumMap)
        {
            // Strum map is only valid for bass
            if (Type != CharacterType.Bass)
            {
                return;
            }

            _strumMap = strumMap;

            YargLogger.LogDebug($"Strum map {strumMap} set");
        }

        private void HandleCharacterState(CharacterStateType characterState)
        {
            SetTrigger(characterState);
        }

        private void HandleHandMap(HandMapType handMap)
        {
            // Hand map is only valid for guitar and bass
            if (Type is not (CharacterType.Guitar or CharacterType.Bass))
            {
                return;
            }

            if (handMap != _handMap)
            {
                _inhibitHandShape = false;
                _handMap = handMap;
                var trigger = GetAnimationStateForHandMap(handMap);
                // If this is a forced chord shape, we have to set the inhibit flag
                switch (handMap)
                {
                    case HandMapType.ChordA:
                    case HandMapType.ChordC:
                    case HandMapType.ChordD:
                    case HandMapType.DropD:
                    case HandMapType.DropD2:
                        _inhibitHandShape = true;
                        break;
                }

                if (trigger.HasValue)
                {
                    SetTrigger(trigger.Value);
                }

                if (handMap == HandMapType.Default)
                {
                    YargLogger.LogDebug("Default hand shape triggered");
                }
            }
        }

        public void OnAnimationEvent(AnimationTrigger animation)
        {
            switch (animation.Type)
            {
                case CharacterManager.TriggerType.AnimationState:
                    HandleCharacterState(animation.State);
                    break;
                case CharacterManager.TriggerType.HandMap:
                    HandleHandMap(animation.HandMap);
                    break;
                case CharacterManager.TriggerType.StrumMap:
                    HandleStrumMap(animation.StrumMap);
                    break;
            }
        }

        public void OnAnimationEvent(AnimationType animation)
        {
            // Hand position must reach the IK driver even when the controller has no HandPosition states
            if (TryGetLeftHandFretIndex(animation, out var fretIndex))
            {
                CurrentHandPosition = AnimationStateType.LeftHandPosition1 + (fretIndex - 1);
                IKDriver?.OnLeftHandPositionChanged(fretIndex);
            }

            if (_animationEvents.TryGet(animation, out var animInfo))
            {
                // YargLogger.LogDebug($"Animation {animInfo} triggered");
                SetTrigger(animInfo);
                return;
            }

            YargLogger.LogTrace($"Animation {animation} not found for character type {Type}");
        }

        private static bool TryGetLeftHandFretIndex(AnimationType animation, out int fretIndex)
        {
            if (animation is >= AnimationType.LeftHandPosition1 and <= AnimationType.LeftHandPosition20)
            {
                fretIndex = animation - AnimationType.LeftHandPosition1 + 1;
                return true;
            }

            fretIndex = 0;
            return false;
        }

        public void OnDrumAnimation(YARG.Core.Chart.AnimationEvent animEvent)
        {
            IKDriver?.OnDrumEvent(animEvent.Type, animEvent.Time, (float) animEvent.TimeLength);
            OnDrumAnimation(animEvent.Type);
        }

        public void OnDrumAnimation(AnimationType animation)
        {
            animation = ReplaceMissingSoftHitWithHardHit(animation);
            AnimationStateType? animState = animation switch
            {
                AnimationType.Kick => AnimationStateType.Kick,
                AnimationType.OpenHiHat => AnimationStateType.OpenHiHat,
                AnimationType.CloseHiHat => AnimationStateType.CloseHiHat,
                AnimationType.HihatLeftHand => AnimationStateType.HihatLeftHand,
                AnimationType.HihatRightHand => AnimationStateType.HihatRightHand,
                AnimationType.SnareLhHard => AnimationStateType.SnareLhHard,
                AnimationType.SnareRhHard => AnimationStateType.SnareRhHard,
                AnimationType.SnareLhSoft => AnimationStateType.SnareLhSoft,
                AnimationType.SnareRhSoft => AnimationStateType.SnareRhSoft,
                AnimationType.Crash1LhHard => AnimationStateType.Crash1LhHard,
                AnimationType.Crash1LhSoft => AnimationStateType.Crash1LhSoft,
                AnimationType.Crash1RhHard => AnimationStateType.Crash1RhHard,
                AnimationType.Crash1RhSoft => AnimationStateType.Crash1RhSoft,
                AnimationType.Crash2LhHard => AnimationStateType.Crash2LhHard,
                AnimationType.Crash2LhSoft => AnimationStateType.Crash2LhSoft,
                AnimationType.Crash2RhHard => AnimationStateType.Crash2RhHard,
                AnimationType.Crash2RhSoft => AnimationStateType.Crash2RhSoft,
                AnimationType.RideLh => AnimationStateType.RideLh,
                AnimationType.RideRh => AnimationStateType.RideRh,
                AnimationType.Tom1LeftHand => AnimationStateType.Tom1LeftHand,
                AnimationType.Tom1RightHand => AnimationStateType.Tom1RightHand,
                AnimationType.Tom2LeftHand => AnimationStateType.Tom2LeftHand,
                AnimationType.Tom2RightHand => AnimationStateType.Tom2RightHand,
                AnimationType.FloorTomLeftHand => AnimationStateType.FloorTomLeftHand,
                AnimationType.FloorTomRightHand => AnimationStateType.FloorTomRightHand,
                _ => null
            };

            if (animation is AnimationType.OpenHiHat or AnimationType.CloseHiHat)
            {
                HatIsOpen = animation == AnimationType.OpenHiHat;
            }

            if (animState.HasValue)
            {
                SetTrigger(animState.Value);
            }

        }

        public virtual void OnChartEvent(ChartEvent e)
        {
            if (e is GuitarNote gNote)
            {
                // Handle alternate strums for bass
                if (Type == CharacterType.Bass && _hasSlap && _strumMap == StrumMapType.SlapBass)
                {
                    // Just trigger slap and return
                    SetTrigger(AnimationStateType.Slap);
                    return;
                }

                bool strumUp;

                // Which layer has strum down?
                if (_animationEvents.TryGet(AnimationStateType.StrumDown, out var strumDownEvent))
                {
                    // Figure out which way to strum...I guess by looking at which state we're currently in?
                    // TODO: Handle the case where the state exists in more than one layer
                    var currentState = _animator.GetCurrentAnimatorStateInfo(strumDownEvent[0].Layer);

                    strumUp = false;
                    if (!_animationEvents.TryGet(currentState.shortNameHash, out var currentStateInfo))
                    {
                        foreach (var hash in _strumUpHashes)
                        {
                            if (currentState.shortNameHash == hash)
                            {
                                strumUp = true;
                                break;
                            }
                        }
                    }
                    else if (currentStateInfo.Type == AnimationStateType.StrumDown)
                    {
                        strumUp = true;
                    }

                    if (strumUp)
                    {
                        SetTrigger(AnimationStateType.StrumUp);
                    }
                    else
                    {
                        SetTrigger(AnimationStateType.StrumDown);
                    }
                }
                else
                {
                    // No strum states in the controller, so just alternate
                    strumUp = _nextStrumUp;
                }

                _nextStrumUp = !strumUp;

                IKDriver?.OnGuitarNote(gNote, strumUp);
                SetHandAnimationForNote(gNote);
            }

            if (e is Note<ProKeysNote>)
            {

            }
        }

        private void SetHandAnimationForNote(GuitarNote gNote)
        {
            int lowestFret = 5;
            bool openGreen = _handMap is HandMapType.DropD or HandMapType.DropD2;
            bool useChordShape =
                (gNote.IsChord && (!_inhibitHandShape || (Type != CharacterType.Guitar && Type != CharacterType.Bass)) &&
                    _handMap != HandMapType.NoChords) || _handMap == HandMapType.AllChords;
            bool isSustain = gNote.IsSustain;
            float sustainLength = (float) gNote.TimeLength;

            if (_inhibitHandShape && (Type == CharacterType.Guitar || Type == CharacterType.Bass) && (_handMap != HandMapType.DropD && _handMap != HandMapType.DropD2))
            {
                return;
            }

            // TODO: Get the length of each animation rather than hardcoding the sustainLength value
            if (_alwaysBend)
            {
                sustainLength = 0.333f;
            }

            // Just for testing
            if (Type == CharacterType.Vocals || Type == CharacterType.Drums || Type == CharacterType.Keys)
            {
                return;
            }

            // Cancel any delayed trigger since we're either changing hand shapes or just received a new note
            CancelDelayedTrigger();

            // Shift hand positions based on whether the note is a chord or not and the position of the lowest note
            if (useChordShape)
            {
                // Find the note with the lowest fret, and if any are sustains, consider this a sustain chord
                foreach (var child in gNote.AllNotes)
                {
                    if (child.IsSustain)
                    {
                        isSustain = true;
                        sustainLength = Math.Max(sustainLength, (float) child.TimeLength);
                    }
                    if (child.Fret < lowestFret)
                    {
                        lowestFret = child.Fret;
                    }
                }

                if (HandleDropD(isSustain, sustainLength))
                {
                    return;
                }

                if (lowestFret < 3)
                {
                    if (isSustain || _alwaysBend)
                    {
                        if (_currentChordShape == ChordShape.ChordLowVibrato)
                        {
                            return;
                        }

                        // Trigger chord low vibrato hand shape
                        SetTrigger(AnimationStateType.LhChordLowVibrato);
                        SetDelayedTrigger(AnimationStateType.LhChordLow, sustainLength);
                    }
                    else
                    {
                        if (_currentChordShape == ChordShape.ChordLow)
                        {
                            return;
                        }

                        // Trigger chord low hand shape
                        SetTrigger(AnimationStateType.LhChordLow);
                        _currentChordShape = ChordShape.ChordLow;
                    }
                }
                else
                {
                    if (isSustain || _alwaysBend)
                    {
                        if (_currentChordShape == ChordShape.ChordHighVibrato)
                        {
                            return;
                        }

                        // Trigger chord high vibrato hand shape
                        SetTrigger(AnimationStateType.LhChordHighVibrato);
                        _currentChordShape = ChordShape.ChordHighVibrato;
                        SetDelayedTrigger(AnimationStateType.LhChordHigh, sustainLength);
                    }
                    else
                    {
                        if (_currentChordShape == ChordShape.ChordHigh)
                        {
                            return;
                        }

                        // Trigger chord high hand shape
                        SetTrigger(AnimationStateType.LhChordHigh);
                        _currentChordShape = ChordShape.ChordHigh;
                    }
                }
            }
            else if (gNote.Fret != (int)FiveFretGuitarFret.Open && !(openGreen && gNote.Fret == (int)FiveFretGuitarFret.Green))
            {
                if (HandleDropD(isSustain, sustainLength))
                {
                    return;
                }

                if (gNote.Fret < 3)
                {
                    if (isSustain || _alwaysBend)
                    {
                        if (_currentChordShape == ChordShape.ChordLowVibrato)
                        {
                            return;
                        }

                        // Trigger single note low vibrato hand shape
                        SetTrigger(AnimationStateType.LhSingleLowVibrato);
                        _currentChordShape = ChordShape.ChordLowVibrato;
                        SetDelayedTrigger(AnimationStateType.LhSingleLow, sustainLength);
                    }
                    else
                    {
                        if (_currentChordShape == ChordShape.SingleLow)
                        {
                            return;
                        }

                        // Trigger single note low hand shape
                        SetTrigger(AnimationStateType.LhSingleLow);
                        _currentChordShape = ChordShape.SingleLow;
                    }
                }
                else
                {
                    if (isSustain || _alwaysBend)
                    {
                        if (_currentChordShape == ChordShape.SingleHighVibrato)
                        {
                            return;
                        }

                        // Trigger single note high vibrato hand shape
                        SetTrigger(AnimationStateType.LhSingleHighVibrato);
                        _currentChordShape = ChordShape.SingleHighVibrato;
                        SetDelayedTrigger(AnimationStateType.LhSingleHigh, sustainLength);
                    }
                    else
                    {


                        if (_currentChordShape == ChordShape.SingleHigh)
                        {
                            return;
                        }

                        // Trigger single note high hand shape
                        SetTrigger(AnimationStateType.LhSingleHigh);
                        _currentChordShape = ChordShape.SingleHigh;
                    }
                }
            }
            else
            {
                // We either have an open note or we have green and are using a map that uses open fingering for green
                // HandleDropD(isSustain, sustainLength);

                if (_handMap == HandMapType.DropD || _handMap == HandMapType.DropD2)
                {
                    if (_currentChordShape == ChordShape.DropDOpen)
                    {
                        return;
                    }

                    SetTrigger(AnimationStateType.LhDropDOpen);
                    _currentChordShape = ChordShape.DropDOpen;
                    return;
                }

                if (_currentChordShape == ChordShape.OpenChord)
                {
                    return;
                }
                // Trigger open hand shape
                SetTrigger(AnimationStateType.LhOpenChord);
                _currentChordShape = ChordShape.OpenChord;
            }
        }

        private bool HandleDropD(bool isSustain, float sustainLength)
        {
            // TODO: Figure out what is different about DropD2 and give it different handling
            if (_handMap == HandMapType.DropD || _handMap == HandMapType.DropD2)
            {
                if (isSustain)
                {
                    if (_currentChordShape == ChordShape.DropDVibrato)
                    {
                        return true;
                    }
                    SetTrigger(AnimationStateType.LhChordDropDVibrato);
                    _currentChordShape = ChordShape.DropDVibrato;
                    SetDelayedTrigger(AnimationStateType.LhChordDropD, sustainLength);
                    return true;
                }

                if (_currentChordShape == ChordShape.DropD)
                {
                    return true;
                }

                // Trigger drop D hand shape
                SetTrigger(AnimationStateType.LhChordDropD);
                _currentChordShape = ChordShape.DropD;
                return true;
            }

            return false;
        }

        public void StopAnimation()
        {
            if (!_enableAnimationStates)
            {
                return;
            }

            _isAnimating = false;
        }

        public void StartAnimation(double secondsPerBeat)
        {
            if (!_enableAnimationStates)
            {
                return;
            }

            _isAnimating = true;

            UpdateTempo(secondsPerBeat);
        }

        public bool IsAnimating()
        {
            return _isAnimating;
        }

        public void TriggerEnd()
        {
            SetTrigger(CharacterStateType.End);
        }

        public void UpdateTempo(double secondsPerBeat)
        {
            // Adjust the speed of the animation based on the song tempo
            if (_actionsPerAnimationCycle == 0 || secondsPerBeat <= 0)
            {
                return;
            }

            var (speed, clampedSpeed) =
                ComputeSpeedAdjustments(_animationLength, _actionsPerAnimationCycle, secondsPerBeat);

            SetFloat(_unclampedSpeedAdjustmentHash, speed);
            _animationSpeed = clampedSpeed;
            SetFloat(_speedAdjustmentHash, clampedSpeed);
        }

        /// <summary>
        /// The animation speed multipliers for a clip length, action count and tempo: the raw beat-matched
        /// speed and the octave-clamped one the runtime actually plays. Shared with the editor tooling so
        /// its tempo preview cannot drift from gameplay.
        /// </summary>
        public static (float RawSpeed, float ClampedSpeed) ComputeSpeedAdjustments(
            float animationLength, int actionsPerAnimationCycle, double secondsPerBeat)
        {
            if (actionsPerAnimationCycle <= 0 || secondsPerBeat <= 0)
            {
                return (1f, 1f);
            }

            // We want one animation cycle per beat (as a multiplier, so if there are 17 actions and 0.4 seconds per beat, we want the animation to complete in 6.8 seconds)
            var secondsPerAction = animationLength / actionsPerAnimationCycle;
            // We want secondsPerAction to match secondsPerBeat
            float speed = (float) (secondsPerAction / secondsPerBeat);

            // Not sure if this will work, but it's worth a try...
            float clampedSpeed = speed;
            if (clampedSpeed >= 1.5)
            {
                clampedSpeed /= 2;
            } else if (clampedSpeed <= 0.6)
            {
                clampedSpeed *= 2;
            }

            return (speed, clampedSpeed);
        }

        private void OnAnimatorIK()
        {
            // Procedural IK is handled by RigBuilder, so don't fight it
            if (!_animator || IKDriver != null)
            {
                return;
            }

            if (!_ikTargets.TryGetValue(_currentLeftHandPosition, out _leftHandObject) || !_ikActive)
            {
                _animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, 0);
                return;
            }

            _animator.SetIKPositionWeight(AvatarIKGoal.LeftHand, 1);
            _animator.SetIKPosition(AvatarIKGoal.LeftHand, _leftHandObject.position);
        }

        private void SetDelayedTrigger(AnimationStateType trigger, float delay)
        {
            _delayedTriggerState = trigger;
            _delayedTriggerTime = delay;
        }

        private void CancelDelayedTrigger()
        {
            _delayedTriggerState = null;
            _delayedTriggerTime = 0;
        }

        public enum BassStrumTypes
        {
            Strum,
            Slap,
            Pick
        }
    }
}
