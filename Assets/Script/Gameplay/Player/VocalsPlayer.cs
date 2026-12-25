using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Vocals;
using YARG.Core.Engine.Vocals.Engines;
using YARG.Core.Input;
using YARG.Core.Replays;
using YARG.Gameplay.HUD;
using YARG.Gameplay.Visuals;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Input;
using YARG.Player;
using YARG.Settings;

namespace YARG.Gameplay.Player
{
    public class VocalsPlayer : BasePlayer
    {
        public VocalsEngineParameters EngineParams { get; private set; }
        public VocalsEngine           Engine       { get; private set; }

        public override BaseEngine BaseEngine => Engine;

        [SerializeField]
        private GameObject _needleVisualContainer;
        [SerializeField]
        private MeshRenderer _needleRenderer;
        [SerializeField]
        private Transform _needleTransform;
        [SerializeField]
        private ParticleGroup _hittingParticleGroup;

        private sealed class NeedleState
        {
            public VocalNeedleView View;
            public VocalNote Target;
            public VocalNote DisplayTarget;
            public double? LastSing;
            public double? LastHit;
            public int DisplayPart;
            public VocalsEngine Source;
            public void SetTarget(VocalNote note) => Target = note;
        }

        private readonly List<NeedleState> _needles = new();
        private readonly List<int> _needleIds = new();
        private readonly List<AsyncOperationHandle<Material>> _needleMaterials = new();
        private Instrument _chartSource;
        private int _micCount = 1;
        private List<SerializedMic> _microphoneSlots;
        public static int GetLiveMicrophoneCount(YargPlayer player, SongChart chart, VocalChartSelection selection)
        {
            if (!player.Profile.IsBot)
            {
                return System.Math.Max(1, player.DeviceInfo.Microphones.Count + player.DeviceInfo.UnresolvedMicrophones.Count);
            }

            int slots = 1;
            var parts = chart.GetVocalsTrack(selection.ToSourceInstrument()).Parts;
            for (int part = 0; part < parts.Count; part++)
            {
                // Retain the original target ordinals for the bot slots.
                if (parts[part].NotePhrases.Count > 0)
                {
                    slots = part + 1;
                }
            }
            return slots;
        }

        public override bool ShouldUpdateInputsOnResume => false;

        protected override float[] StarMultiplierThresholds { get; set; } =
        {
            0.05f, 0.11f, 0.19f, 0.46f, 0.77f, 1.06f
        };

        private InstrumentDifficulty<VocalNote> NoteTrack { get; set; }

        public override int NotesPassed =>
            NoteTrack.Notes.Take(Engine.NoteIndex).Count(phrase => !phrase.IsPercussionPhrase);

        private MicInputContext _inputContext;

        private VocalNote _lastTargetNote;
        private double?   _lastHitTime;
        private double?   _lastSingTime;
        private double    _previousStarPowerPercent;
        private bool      _hotStartChecked;
        private bool      _newHighScoreShown;
        private Color _partColor;
        private Color[] _harmonyColors;

        private VocalsPlayerHUD _hud;
        private VocalPercussionTrack _percussionTrack;
        private bool _shouldHideNeedle;
        private bool _handlesCountdown;
        private List<VocalsPart> _allVocalParts;
        private List<VocalsPart> _originalAllVocalParts;
        private readonly Dictionary<(uint Tick, uint TickEnd), VocalNote> _percussionNoteLookup = new();

        private int _phraseIndex = -1;

        private const int NEEDLES_COUNT = 7;

        private SongChart _chart;

        public void Initialize(int index, int vocalIndex, YargPlayer player, SongChart chart,
            VocalsPlayerHUD hud, VocalPercussionTrack percussionTrack, int? lastHighScore, float trackSpeed)
        {
            if (IsInitialized)
            {
                return;
            }

            base.Initialize(index, player, chart, lastHighScore);

            var session = player.VocalSession;
            _chart = chart;
            _chartSource = session.SourceInstrument;
            _micCount = session.MicCount;
            bool isHarmony = _chartSource == Instrument.Harmony;
            int partIndex = session.EffectiveSelection.GetHarmonyPartIndex() ?? 0;
            _partColor = player.ColorProfile.Vocals.GetPartColor(partIndex, isHarmony).ToUnityColor();
            var sharedTrack = GameManager.VocalTrack;
            sharedTrack.AssignPartColor(player);
            if (isHarmony)
            {
                _harmonyColors = sharedTrack.Colors;
                if (sharedTrack.SourceInstrument != _chartSource)
                {
                    _harmonyColors = new Color[sharedTrack.Colors.Length];
                    for (int part = 0; part < _harmonyColors.Length; part++)
                        _harmonyColors[part] = player.ColorProfile.Vocals.GetPartColor(part, true).ToUnityColor();
                }
            }

            if (!player.IsReplay && !player.Profile.IsBot)
            {
                _microphoneSlots = player.DeviceInfo.Microphones.Select(mic => mic.Serialize())
                    .Concat(player.DeviceInfo.UnresolvedMicrophones).ToList();
            }
            var needleIndex = (vocalIndex % NEEDLES_COUNT) + 1;
            InitializeNeedles(needleIndex, trackSpeed);
            _handlesCountdown = vocalIndex == 0;

            _phraseIndex = -1;
            _previousStarPowerPercent = 0.0;

            // Initialize player specific vocal visuals

            hud.Initialize(player.EnginePreset);
            _hud = hud;

            _percussionTrack = percussionTrack;
            Engine = CreateEngine();
            HitWarmup = PrewarmHitAsync();
            percussionTrack.Initialize(NoteTrack.Notes);
            RebuildPercussionNoteLookup();

            bool[] connectedSlots = null;
            if (_microphoneSlots?.Count > 0)
            {
                connectedSlots = new bool[_micCount];
                // Session slots contain connected bindings first, then unresolved bindings.
                // A name match cannot distinguish two microphones of the same model.
                for (int mic = 0; mic < player.DeviceInfo.Microphones.Count; mic++)
                    connectedSlots[mic] = true;
            }
            _hud.ShowPlayerName(player, _needleIds, connectedSlots);

            // Create and start an input context for the mics
            if (!Player.IsReplay && (player.DeviceInfo.Microphones.Count > 0 || _microphoneSlots?.Count > 0))
            {
                _inputContext = new MicInputContext(player.DeviceInfo.Microphones, GameManager, true, _microphoneSlots);
                _inputContext.Start();
            }

            if (_chartSource == Instrument.Harmony && Engine is PartyVocalsCoordinatorEngine coordinator)
            {
                // Capture full-song membership once. Practice engines have filtered parts.
                var availableParts = new bool[coordinator.PartCount];
                for (int part = 0; part < availableParts.Length; part++)
                    availableParts[part] = coordinator.PartHasContent(part);
                _hud.InitializeHarmonyMeters(availableParts, _harmonyColors);
            }

            if (GameManager.IsPractice)
            {
                Engine.SetSpeed(GameManager.SongSpeed >= 1 ? GameManager.SongSpeed : 1);
            }
            else
            {
                Engine.SetSpeed(GameManager.SongSpeed);
            }

        }

        internal UniTask HitWarmup { get; private set; }

        private async UniTask PrewarmHitAsync()
        {
            if (_needles.Count == 0 || NoteTrack.Notes.Count == 0) return;

            // Score one isolated pitched note. Never advance the chart or register this
            // engine with the band, microphone, replay or scoring callbacks.
            uint beat = SyncTrack.Resolution;
            double time = SyncTrack.TickToTime(beat);
            double length = SyncTrack.TickToTime(2 * beat) - time;
            var lyric = new VocalNote(60, 0, VocalNoteType.Lyric, time, length, beat, beat);
            var phrase = new VocalNote(NoteFlags.None, false, time, length, beat, beat);
            phrase.AddChildNote(lyric);
            var track = new InstrumentDifficulty<VocalNote>(Instrument.Vocals, Difficulty.Expert);
            track.Notes.Add(phrase);
            VocalsEngine warmup;
            if (Engine is PartyVocalsCoordinatorEngine)
            {
                var part = new VocalsPart(false, new() { new VocalsPhrase(time, length, beat, beat, phrase, new()) },
                    new(), new(), new(), new());
                warmup = new PartyVocalsCoordinatorEngine(track, new[] { part }, SyncTrack, EngineParams, true, 1);
            }
            else
            {
                warmup = new YargVocalsEngine(track, SyncTrack, EngineParams, true);
            }

            warmup.Update(time);
            warmup.Update(time + length / 4);

            // Render the needle for one loading frame, then clear particles and pose.
            var view = _needles[0].View;
            try
            {
                view.Update(lyric, lyric.Pitch, true, true, GetNeedleColor(Player.Profile.HarmonyIndex),
                    GameManager, EngineParams, false);
                await UniTask.WaitForEndOfFrame();
            }
            finally
            {
                if (this != null) view.Reset();
            }
        }

        protected override void FinishDestruction()
        {
            DetachPartyPhraseHandler();
            _inputContext?.Stop();
            DetachNeedleSources();
            foreach (var handle in _needleMaterials) Addressables.Release(handle);
            _needleMaterials.Clear();
        }

        protected override void OnMenuInput(YargPlayer _, ref GameInput input)
        {
            if (input.Action != (int) MenuAction.Start || !input.Button || !GameManager.CanPause)
            {
                return;
            }

            GameManager.TogglePause();
        }

        protected VocalsEngine CreateEngine()
        {
            DetachPartyPhraseHandler();
            DetachNeedleSources();
            var session = Player.VocalSession;
            var parameters = Player.IsReplay
                ? (VocalsEngineParameters) Player.EngineParameterOverride
                : Player.EnginePreset.Vocals.Create(StarMultiplierThresholds, SoloBonusStarMultiplierThresholds,
                    Player.Profile.CurrentDifficulty, MicDevice.UPDATES_PER_SECOND,
                    SettingsManager.Settings.VoiceActivatedVocalStarPower.Value,
                    partyVocalsMicCount: session.MicCount, partyVocalsChartSource: session.SourceInstrument);

            var construction = _allVocalParts == null
                ? VocalEngineFactory.Create(_chart, Player.Profile, session, parameters, VocalEngineConsumer.Gameplay)
                : VocalEngineFactory.CreateFromParts(SyncTrack, Player.Profile, session, parameters,
                    _allVocalParts, VocalEngineConsumer.Gameplay);
            var engine = construction.Engine;
            NoteTrack = construction.PrimaryTrack;
            _allVocalParts = construction.Parts.ToList();
            _originalAllVocalParts ??= _allVocalParts.Select(part => part.Clone()).ToList();
            EngineParams = (VocalsEngineParameters) engine.BaseParameters;
            HitWindow = EngineParams.HitWindow;
            EngineContainer = GameManager.EngineManager.Register(
                engine: engine,
                instrumentDifficulty: construction.RegistrationTrack,
                harmonyIndex: construction.RegistrationIndex,
                chart: _chart,
                rockMeterPreset: Player.RockMeterPreset,
                engineTimeOffset: InputCalibration);

            if (engine is PartyVocalsCoordinatorEngine coordinator)
                coordinator.OnPartyVocalsPhrase += OnPartyVocalsPhrase;

            engine.OnComboIncrement += OnComboIncrement;
            engine.OnComboReset += OnComboReset;

            engine.OnStarPowerPhraseHit += _ => OnStarPowerPhraseHit();
            engine.OnStarPowerStatus += OnStarPowerStatus;
            engine.OnStarPowerReady += OnStarPowerReady;

            engine.OnTargetNoteChanged += (note) =>
            {
                _lastTargetNote = note;
            };

            engine.OnPhraseHit += (percent, fullPoints, isLastPhrase) =>
            {
                if (!fullPoints)
                {
                    IsFc = false;
                }

                LastCombo = Combo;

                ShowTextNotifications(isLastPhrase);

                // Order is important here. ShowVocalPhraseResult() will skip showing AWESOME! if other, more important notifications are already showing.
                // The party event follows this callback. Keep streak/FC priority here,
                // but let its authoritative grade supply successful phrase feedback.
                _hud.ShowPhraseHit(percent, Combo,
                    engine is not PartyVocalsCoordinatorEngine || !fullPoints);
            };

            engine.OnNoteHit += (_, note) =>
            {
                if (note.IsPercussion && _percussionNoteLookup.TryGetValue(
                        (note.Tick, note.TickEnd), out var visualNote))
                {
                    _percussionTrack.HitPercussionNote(visualNote);
                }
            };

            engine.OnNoteMissed += (_, note) =>
            {
                if (note.IsVocalPhrase)
                {
                    if (LastCombo >= 2)
                    {
                        GlobalAudioHandler.PlaySoundEffect(SfxSample.NoteMiss);
                    }

                    LastCombo = Combo;
                    _hud.SetFullCombo(false);
                }
            };

            engine.OnSing += (singing) =>
            {
                _lastSingTime = singing
                    ? GameManager.InputTime
                    : null;
            };

            engine.OnHit += (hitting) =>
            {
                _lastHitTime = hitting
                    ? GameManager.InputTime
                    : null;
            };

            if (_handlesCountdown)
            {
                if (Player.Profile.CurrentInstrument == Instrument.Vocals)
                {
                    engine.BuildCountdownsFromSelectedPart();
                }
                else
                {
                    var countdownParts = session.ScoreInstrument == Instrument.Harmony
                        ? GameManager.VocalTrack.OriginalVocalsTrack.Parts
                        : _allVocalParts;
                    engine.BuildCountdownsFromAllParts(countdownParts);
                }

                engine.OnCountdownChange += (countdownLength, endTime) =>
                {
                    GameManager.VocalTrack.UpdateCountdown(countdownLength, endTime);
                };
            }

            if (engine is PartyVocalsCoordinatorEngine party)
            {
                for (int mic = 0; mic < _needles.Count; mic++)
                {
                    var needle = _needles[mic];
                    needle.Source = party.SubEngines[mic];
                    needle.Source.OnTargetNoteChanged += needle.SetTarget;
                }
            }
            return engine;
        }

        private void DetachPartyPhraseHandler()
        {
            if (Engine is PartyVocalsCoordinatorEngine coordinator)
                coordinator.OnPartyVocalsPhrase -= OnPartyVocalsPhrase;
        }

        private void OnPartyVocalsPhrase(PhraseGrade grade, IReadOnlyList<PartyPartResult> parts, bool isLastPhrase)
        {
            _hud.ShowPartyVocalsGrade(grade, Combo);
        }

        protected override void ResetVisuals()
        {
            _lastTargetNote = null;
            _lastSingTime = null;
            _lastHitTime = null;
            foreach (var needle in _needles)
            {
                needle.Target = null;
                needle.DisplayTarget = null;
                needle.LastSing = null;
                needle.LastHit = null;
                needle.View.Reset();
            }
            _hud.SetFullCombo(IsFc);
            _hud.ResetHarmonyMeters();
        }

        public override void ResetPracticeSection()
        {
            Engine.Reset(true);
            TotalNotes = BaseStats.TotalNotes;

            if (NoteTrack.Notes.Count > 0)
            {
                NoteTrack.Notes[0].OverridePreviousNote();
                NoteTrack.Notes[^1].OverrideNextNote();
            }

            _phraseIndex = -1;
            _percussionTrack.Initialize(NoteTrack.Notes);
            RebuildPercussionNoteLookup();

            base.ResetPracticeSection();
        }

        public override void SetReplayTime(double time)
        {
            _phraseIndex = -1;
            SetPercussionMode(show: false);
            _percussionTrack.Initialize(NoteTrack.Notes);

            base.SetReplayTime(time);
        }

        public override void Rewind(double visualTime)
        {
            foreach (var needle in _needles) needle.View.Stop();
        }

        public override void PostRewind(double visualTime)
        {
            ResetVisuals();
            UpdateVisuals(visualTime);
        }

        protected override void UpdateInputs(double time)
        {
            if (Engine is PartyVocalsCoordinatorEngine coordinator) coordinator.ResetMicSangFlags();
            // Push all inputs from mic
            if (!Player.IsReplay && _inputContext != null)
            {
                foreach (var input in _inputContext.GetInputsFromMic())
                {
                    var i = input;
                    OnGameInput(ref i);
                }
            }

            base.UpdateInputs(time);
        }

        private Color GetNeedleColor(int harmonyIndex)
        {
            return _harmonyColors != null && Engine is PartyVocalsCoordinatorEngine
                ? _harmonyColors[Mathf.Clamp(harmonyIndex, 0, _harmonyColors.Length - 1)]
                : _partColor;
        }

        private bool IsInThreshold(double currentTime, double? lastTime)
        {
            if (lastTime is null)
            {
                return false;
            }

            return currentTime - lastTime.Value <= 1f / EngineParams.ApproximateVocalFps + 0.05;
        }

        protected override void UpdateVisuals(double visualTime)
        {
            UpdatePercussionPhrase(visualTime);
            UpdateSingNeedle();

            // Get combo meter fill
            float fill = 0f;
            if (Engine.PhraseTicksTotal != null && Engine.PhraseTicksTotal.Value != 0)
            {
                fill = (float) (Engine.PhraseTicksHit / Engine.PhraseTicksTotal.Value);
                fill /= (float) EngineParams.PhraseHitPercent;
            }

            // In multiplayer, don't double the score multiplier in the strikeline element
            // Otherwise, it looks like the band multiplier applies on top of the score multiplier
            var engineStats = Engine.EngineStats;
            int displayMultiplier = GameManager.TotalPlayers > 1 && engineStats.IsStarPowerActive
                ? engineStats.ScoreMultiplier / 2
                : engineStats.ScoreMultiplier;

            if (_chartSource == Instrument.Harmony && Engine is PartyVocalsCoordinatorEngine coordinator)
            {
                double beatPhase = GameManager.BeatEventHandler.Visual.StrongBeat.CurrentPercentage;
                for (int part = 0; part < coordinator.PartCount; part++)
                {
                    var state = HarmonyMeterPresentation.Evaluate(
                        coordinator.PartInCurrentPhrase(part), coordinator.PartInNextPhrase(part),
                        coordinator.CurrentPhraseProgress, coordinator.CanonicalMeters[part],
                        coordinator.AwesomeThreshold, beatPhase);
                    _hud.UpdateHarmonyMeter(part, state, _harmonyColors[part]);
                }
            }

            // Update HUD
            _hud.UpdateInfo(fill, displayMultiplier,
                (float) Engine.GetStarPowerBarAmount(), Engine.EngineStats.IsStarPowerActive);
        }

        protected override void OnStarPowerReady()
        {
            base.OnStarPowerReady();
            _hud.ShowNotification(TextNotificationType.StarPowerReady);
        }

        private void ShowTextNotifications(bool isLastPhrase)
        {
            if (SettingsManager.Settings.DisableTextNotifications.Value)
            {
                return;
            }

            var isStarPowerActive = Engine.EngineStats.IsStarPowerActive;
            _previousStarPowerPercent = Engine.GetStarPowerBarAmount();

            var isMaxMultiplier = Engine.EngineStats.ScoreMultiplier == (isStarPowerActive ? 8 : 4);

            if (!_hotStartChecked && isMaxMultiplier && IsFc)
            {
                _hud.ShowNotification(TextNotificationType.HotStart);
                _hotStartChecked = true;
            }

            if (LastHighScore != null && !_newHighScoreShown && Score > LastHighScore)
            {
                _hud.ShowNotification(TextNotificationType.NewHighScore);
                _newHighScoreShown = true;
            }

            if (!isLastPhrase)
            {
                return;
            }
            if (IsFc)
            {
                _hud.ShowNotification(TextNotificationType.FullCombo);
            }
            else if (isMaxMultiplier)
            {
                _hud.ShowNotification(TextNotificationType.StrongFinish);
            }
        }

        private void InitializeNeedles(int firstMaterial, float trackSpeed)
        {
            transform.localPosition = Vector3.zero;
            // Clone only the visual subtree; the profile still owns one player and HUD.
            var originalRoot = _hittingParticleGroup.transform.parent;
            for (int mic = 0; mic < _micCount; mic++)
            {
                var root = mic == 0 ? originalRoot : Instantiate(originalRoot, transform);
                var renderer = mic == 0 ? _needleRenderer : FindClonedTransform(_needleRenderer.transform, originalRoot, root).GetComponent<MeshRenderer>();
                var model = renderer.gameObject;
                var rotation = mic == 0 ? _needleTransform : FindClonedTransform(_needleTransform, originalRoot, root);
                var particles = mic == 0 ? _hittingParticleGroup : FindClonedTransform(_hittingParticleGroup.transform, originalRoot, root).GetComponent<ParticleGroup>();
                var needleId = (firstMaterial - 1 + mic) % NEEDLES_COUNT + 1;
                _needleIds.Add(needleId);
                var material = Addressables.LoadAssetAsync<Material>($"VocalNeedle/{needleId}");
                _needleMaterials.Add(material);
                renderer.sharedMaterial = material.WaitForCompletion();
                foreach (var system in particles.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var main = system.main;
                    var speed = main.startSpeed;
                    speed.constant *= mic == 0 ? trackSpeed : 1f;
                    main.startSpeed = speed;
                }
                _needles.Add(new NeedleState
                {
                    View = new VocalNeedleView(root, model, renderer, rotation, particles,
                        GetNeedleColor(Player.Profile.HarmonyIndex))
                });
            }
        }

        private static Transform FindClonedTransform(Transform original, Transform originalRoot, Transform cloneRoot)
        {
            var path = new Stack<int>();
            for (var current = original; current != originalRoot; current = current.parent)
                path.Push(current.GetSiblingIndex());
            while (path.Count > 0) cloneRoot = cloneRoot.GetChild(path.Pop());
            return cloneRoot;
        }

        private void DetachNeedleSources()
        {
            foreach (var needle in _needles)
            {
                if (needle.Source != null) needle.Source.OnTargetNoteChanged -= needle.SetTarget;
                needle.Source = null;
                needle.Target = null;
                needle.DisplayTarget = null;
                needle.LastSing = null;
                needle.LastHit = null;
            }
        }

        private void UpdateSingNeedle()
        {
            for (int mic = 0; mic < _needles.Count; mic++)
            {
                var needle = _needles[mic];
                float pitch = Engine.PitchSang;
                int part = Player.Profile.HarmonyIndex;
                var target = _lastTargetNote;
                bool singing = IsInThreshold(GameManager.InputTime, _lastSingTime);
                bool hitting = IsInThreshold(GameManager.InputTime, _lastHitTime);
                if (Engine is PartyVocalsCoordinatorEngine party)
                {
                    if (party.DidMicSingThisTick(mic)) needle.LastSing = GameManager.InputTime;
                    int matchedPart = party.GetMicDisplayPart(mic);
                    if (matchedPart >= 0)
                    {
                        needle.LastHit = GameManager.InputTime;
                        needle.DisplayPart = matchedPart;
                        needle.DisplayTarget = party.GetMicDisplayNote(mic);
                    }
                    else if (party.DidMicSingThisTick(mic))
                    {
                        needle.LastHit = null;
                    }
                    singing = IsInThreshold(GameManager.InputTime, needle.LastSing);
                    hitting = IsInThreshold(GameManager.InputTime, needle.LastHit);
                    pitch = party.GetMicPitch(mic);
                    part = needle.DisplayPart;
                    target = hitting ? needle.DisplayTarget ?? needle.Target : needle.Target;
                }
                needle.View.Update(target, pitch, singing, hitting, GetNeedleColor(part), GameManager, EngineParams, _shouldHideNeedle);
            }
        }

        private void UpdatePercussionPhrase(double time)
        {
            // Prevent the HUD from hiding too quickly
            if (time < 0)
            {
                return;
            }

            while (ShouldAdvancePhraseIndex(time))
            {
                _phraseIndex++;

                // We've reached the end. No need to continue.
                if (_phraseIndex >= NoteTrack.Notes.Count)
                {
                    SetPercussionMode(false);
                    return;
                }

                var phrase = NoteTrack.Notes[_phraseIndex];
                SetPercussionMode(HasPercussion(phrase));
            }
        }

        private bool ShouldAdvancePhraseIndex(double time)
        {
            // Since phrases start at the note, and not sometime before it, use
            // the end times of phrases instead (where the phrase lines are). Problem
            // with this is that we still gotta account for the first phrase, so use
            // an index of -1 for that.
            bool beforeFirstPhrase = _phraseIndex == -1;
            if (beforeFirstPhrase)
            {
                // Track has no notes. Bail early.
                if (NoteTrack.Notes.Count <= 0)
                {
                    return false;
                }

                var firstPhrase = NoteTrack.Notes[0];
                var firstPhraseHasStarted = firstPhrase.Time <= time;
                return firstPhraseHasStarted || HasPercussion(firstPhrase);
            }

            bool atTheEndOfTrack = _phraseIndex >= NoteTrack.Notes.Count;
            if (atTheEndOfTrack)
            {
                return false;
            }

            var currentPhrase = NoteTrack.Notes[_phraseIndex];
            return currentPhrase.TimeEnd <= time;
        }

        private void SetPercussionMode(bool show)
        {
            _hud.SetHUDShowing(!show);
            _percussionTrack.ShowPercussionFret(show);
            _shouldHideNeedle = show;
        }

        private static bool HasPercussion(VocalNote phrase)
        {
            foreach (var note in phrase.ChildNotes)
            {
                if (note.IsPercussion)
                {
                    return true;
                }
            }

            return false;
        }

        public override void SetPracticeSection(uint start, uint end)
        {
            _allVocalParts = _originalAllVocalParts.Select(part =>
            {
                var sectionPart = part.Clone();
                sectionPart.NotePhrases.RemoveAll(phrase =>
                {
                    var note = phrase.PhraseParentNote;
                    bool startsInSection = note.Tick >= start && note.Tick < end;
                    bool notesFitInSection = note.ChildNotes.Count > 0 &&
                        note.ChildNotes.All(child => child.Tick >= start && child.TotalTickEnd <= end);
                    return !startsInSection && !notesFitInSection;
                });
                return sectionPart;
            }).ToList();

            _phraseIndex = -1;

            // Removed by EngineManager
            EngineContainer = null;

            Engine = CreateEngine();
            Engine.SetSpeed(GameManager.SongSpeed >= 1 ? GameManager.SongSpeed : 1);
            ResetPracticeSection();
        }

        private void RebuildPercussionNoteLookup()
        {
            _percussionNoteLookup.Clear();
            foreach (var phrase in NoteTrack.Notes)
            {
                foreach (var note in phrase.ChildNotes)
                {
                    if (note.IsPercussion)
                    {
                        _percussionNoteLookup[(note.Tick, note.TickEnd)] = note;
                    }
                }
            }
        }

        public override void SetStemMuteState(bool muted)
        {
            // Vocals has no stem muting
        }

        protected override bool InterceptInput(ref GameInput input)
        {
            var minimumTime = System.Math.Max(BaseEngine.LastQueuedInputTime, BaseEngine.CurrentTime);
            if (input.Time < minimumTime)
            {
                input = new GameInput(minimumTime, input.Action, input.Integer);
            }

            return false;
        }

        public override (ReplayFrame Frame, ReplayStats Stats) ConstructReplayData()
        {
            var profile = Player.IsReplay ? Player.RecordedFrame.Profile : Player.Profile;
            var frame = VocalReplayFrameWriter.Create(profile, EngineParams, Engine.EngineStats, ReplayInputs.ToArray(),
                Player.VocalSession);
            return (frame, Engine.EngineStats.ConstructReplayStats(Player.Profile.Name, Player.IsReplay));
        }
    }
}
