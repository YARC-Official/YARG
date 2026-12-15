using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Core.Song;
using YARG.Audio.BASS;
using YARG.Gameplay.Visuals;
using YARG.Input;
using YARG.Input.Bindings;
using YARG.Menu.DifficultySelect;
using YARG.Menu.Persistent;
using YARG.Menu.ProfileList;
using YARG.Player;
using YARG.Settings;

namespace YARG.Menu.Overshell
{
    internal enum StripMode
    {
        MenuStrip,
        Song,
    }

    internal enum SeatChange
    {
        Opened,
        Joined,
        Added,
        Left,
        Moved,
        ProfileChanged,
    }

    /// <summary>
    /// Something about the band that other cards may show: which mics are connected or held, which card is adding
    /// mics, the vocal leader and chart, which profiles can be chosen, or where cards sit. Each card decides whether it
    /// shows what changed.
    /// </summary>
    internal enum BandChange
    {
        Microphones,
        MicrophoneListeners,
        Vocals,
        Profiles,
        Seats,
    }

    /// <summary>
    /// Owns band seating, joining/leaving coordination, and song/instrument/readiness rules. Modes: Closed, Song
    /// and SongStarting (song mode), or Everywhere and EverywhereHidden (menu-strip mode); <see cref="IsShowingCards"/>
    /// is Song or Everywhere, while <see cref="IsEverywhere"/> also covers hidden. The rule accessors
    /// (<see cref="InstrumentRules"/>, <see cref="ReadyRules"/>, <see cref="ProfileRules"/>) are rebuilt on each
    /// access over the live seat list. Event contract: the private refresh helpers publish
    /// <see cref="CardContentChanged"/> per affected card only; whichever caller changed the band then fires
    /// <see cref="BandStatusChanged"/> itself, or it arrives via <see cref="SyncSeating"/>.
    /// </summary>
    internal sealed class StripSession : IDisposable
    {
        public const int MAX_PLAYERS = HighwayCameraRendering.MAX_MATRICES;

        /// <summary>Song and SongStarting are song mode; Everywhere and EverywhereHidden are menu-strip mode.</summary>
        private enum SessionState
        {
            Closed,
            Song,
            SongStarting,
            Everywhere,
            EverywhereHidden,
        }

        private readonly PlayerJoiner _joiner;
        private readonly MicMeterService _microphones;
        private readonly Seating _seats = new();
        private SongSetup _songSession = SongSetup.None;

        private readonly List<CardState> _syncedListeningCards = new();
        private bool _ambientMetering;

        private Func<CardState, CardHandler> _handlerLookup;

        private SessionState _state;

        private int _dataVersion;

        public StripSession()
        {
            _joiner = new PlayerJoiner(_seats);
            _microphones = new MicMeterService(_seats);
            _microphones.TapResolved += ApplyMicTap;
        }

        public void RegisterHandlerLookup(Func<CardState, CardHandler> lookup) => _handlerLookup = lookup;

        public CardHandler GetHandler(CardState card) => _handlerLookup?.Invoke(card);

        public void HandleRowAction(RowAction action) => GetHandler(action.Card)?.HandleRowAction(action);

        public bool DispatchKey(CardState card, KeyAction key, bool isRepeat = false) =>
            GetHandler(card)?.HandleKey(key, isRepeat) ?? false;

        public StripMode Mode => _state is SessionState.Song or SessionState.SongStarting
            ? StripMode.Song
            : StripMode.MenuStrip;

        public bool IsInputBlocked() =>
            IsSongStarting || IsHidden || DialogManager.Instance.IsDialogShowing;

        public bool BandCanStart => ReadyRules.CanStart();

        public bool ConfirmEnabled => ReadyRules.ConfirmEnabled();

        public InputInfo GetInputInfo()
        {
            var entries = new List<InputInfoEntry>();
            foreach (var card in _seats)
            {
                if (card == null)
                {
                    continue;
                }

                var profile = card.Player.Profile;
                entries.Add(new InputInfoEntry(
                    player: card.Player,
                    card: card,
                    canControlOvershell: profile.CanControlOvershell,
                    canControlMenus: profile.CanControlMenus,
                    isExpanded: card.IsExpanded,
                    phase: card.Phase,
                    topScreen: card.Screen,
                    isReady: card.IsReady,
                    isAtTopLevel: card.IsAtTopLevel,
                    isFocused: card == _seats.Focused));
            }

            return new InputInfo(
                mode: Mode,
                isBlocked: IsInputBlocked(),
                hasKeyboardProfile: PlayerContainer.HasConnectedKeyboardProfile(),
                anyExpandedControllerCard: InstrumentRules.AnyControllerCardOpen(),
                entries: entries);
        }

        public void ResyncMicrophones() => _microphones.Resync(BuildMetering());

        public void ApplyMicTap(TapEvent tap)
        {
            if (tap.Claim is MicClaim.FreeClaimed or MicClaim.HeldTaken)
            {
                SaveMicrophoneChange();
            }
        }

        public void SetAmbientMetering(bool active)
        {
            if (_ambientMetering == active)
            {
                return;
            }

            _ambientMetering = active;
            _microphones.Resync(BuildMetering());
        }

        private MicMetering BuildMetering()
        {
            var tapOwner = FirstListeningCard();
            var mode = tapOwner != null
                ? MicMode.Listening
                : _ambientMetering ? MicMode.Ambient : MicMode.Closed;
            var wantedHeld = new List<BassMicDevice>();
            if (mode == MicMode.Listening)
            {
                foreach (var player in PlayerContainer.Players)
                {
                    if (!player.IsReplay)
                    {
                        CollectHeldDevices(player, wantedHeld);
                    }
                }
            }
            else if (mode == MicMode.Ambient)
            {
                foreach (var player in _seats.PlayersInSeatOrder())
                {
                    if (player.DeviceInfo != null && !player.IsReplay)
                    {
                        CollectHeldDevices(player, wantedHeld);
                    }
                }
            }

            var wantedFree = mode == MicMode.Listening
                ? FindFreeInputs()
                : new List<InputDeviceInfo>();
            return new MicMetering(
                mode: mode,
                tapOwner: tapOwner,
                wantedHeld: wantedHeld,
                wantedFree: wantedFree,
                sensitivityDb: SettingsManager.Settings.MicrophoneSensitivity.Value,
                monitoringLevel: SettingsManager.Settings.VocalMonitoring.Value);
        }

        private CardState FirstListeningCard()
        {
            foreach (var seat in _seats)
            {
                if (seat != null && seat.IsOnMicrophonesScreen)
                {
                    return seat;
                }
            }

            return null;
        }

        private List<CardState> ListeningCards()
        {
            var listeningCards = new List<CardState>();
            foreach (var seat in _seats)
            {
                if (seat != null && seat.IsOnMicrophonesScreen)
                {
                    listeningCards.Add(seat);
                }
            }

            return listeningCards;
        }

        private static void CollectHeldDevices(YargPlayer player, List<BassMicDevice> heldDevices)
        {
            foreach (var mic in player.DeviceInfo.Microphones.OfType<BassMicDevice>())
            {
                if (!ContainsChannel(heldDevices, mic))
                {
                    heldDevices.Add(mic);
                }
            }
        }

        private static bool ContainsChannel(List<BassMicDevice> devices, BassMicDevice target)
        {
            foreach (var device in devices)
            {
                if (device.IsSameChannel(target))
                {
                    return true;
                }
            }

            return false;
        }

        private static List<InputDeviceInfo> FindFreeInputs()
        {
            var free = MicrophoneWatcher.Connected.Where(IsFreeInput).ToList();
            var withoutSoundServer = free.Where(info => !BassMicManager.IsSoundServerInput(info)).ToList();
            return withoutSoundServer.Count > 0 ? withoutSoundServer : free;
        }

        private static bool IsFreeInput(InputDeviceInfo info)
        {
            PlayerContainer.GetMicrophoneUser(info, false, out var live);
            return live == null;
        }

        public IReadOnlyList<CardState> Seats => _seats.All;
        public IReadOnlyList<CardState> Cards => _seats.OccupiedCards();
        public MicMeterService Microphones => _microphones;
        public SongChoice Song => _songSession.Song;
        public SongEntry CurrentSong => _songSession.Song.CurrentSong;
        public CardState FocusedCard => _seats.Focused;
        public bool IsSongStarting => _state == SessionState.SongStarting;
        public bool IsHidden => _state == SessionState.EverywhereHidden;

        public bool IsOpen => _state != SessionState.Closed;
        public bool IsEverywhere => _state is SessionState.Everywhere or SessionState.EverywhereHidden;
        public bool IsShowingCards => _state is SessionState.Song or SessionState.Everywhere;
        public bool IsFull => PlayerContainer.Players.Count >= MAX_PLAYERS;
        public bool CanClickCards => !IsSongStarting && !IsHidden && !DialogManager.Instance.IsDialogShowing;

        private bool IsJoinBlocked => !CanClickCards || IsFull;

        public InstrumentRules InstrumentRules => new(_songSession.Song, IsEverywhere, _songSession.Instruments, _seats);

        public ReadyRules ReadyRules => new(_songSession.Song, IsEverywhere, _songSession.Instruments, _seats);

        public ProfileRules ProfileRules => new(_seats);

        public event Action<SeatArrangement> SeatingChanged;
        public event Action FocusChanged;
        public event Action BandStatusChanged;
        public event Action<CardState> CardContentChanged;
        public event Action<CardState> CardReset;

        public void OpenSong(SongChoice song)
        {
            Close();
            _songSession = SongSetup.ForSong(
                song: song,
                instruments: InstrumentRules.CollectSongInstruments(song));
            Open(SessionState.Song);
        }

        public void OpenMenuStrip()
        {
            Close();
            _songSession = SongSetup.None;
            Open(SessionState.Everywhere);
        }

        public void Close()
        {
            if (!IsOpen)
            {
                return;
            }

            _state = SessionState.Closed;
            _songSession = SongSetup.None;
            _joiner.ClearPendingJoins();
            foreach (var card in _seats.Joining)
            {
                _joiner.DisposePlayer(card.Player);
            }

            _seats.Clear();
            _microphones.StopMetering();
        }

        public void Dispose()
        {
            _microphones.TapResolved -= ApplyMicTap;
            Close();
        }

        public bool Hide() => SetHidden(hidden: true);

        public bool Unhide() => SetHidden(hidden: false);

        private bool SetHidden(bool hidden)
        {
            if (!IsEverywhere || hidden == IsHidden)
            {
                return false;
            }

            _state = hidden ? SessionState.EverywhereHidden : SessionState.Everywhere;
            if (hidden)
            {
                PutAwayCards();
            }

            return true;
        }

        /// <summary>Hiding the strip drops pending joins, cancels joining cards and collapses open ones.</summary>
        private void PutAwayCards()
        {
            _joiner.ClearPendingJoins();
            var cancelled = _seats.Joining.ToList();
            var collapsed = _seats.CollapseExpanded();
            CancelJoins(cancelled);
            foreach (var card in collapsed)
            {
                CardReset?.Invoke(card);
            }
        }

        private void CancelJoins(List<CardState> joining)
        {
            foreach (var card in joining)
            {
                _joiner.DisposePlayer(card.Player);
                _seats.Remove(card);
            }

            if (joining.Count > 0)
            {
                SyncSeating(SeatChange.Left, hadRemoval: true);
            }
        }

        private void NotifyBandChange(BandChange change, CardState source)
        {
            foreach (var card in _seats)
            {
                if (card != null && CardReactsToBandChange(card, change, source))
                {
                    CardContentChanged?.Invoke(card);
                }
            }
        }

        private static bool CardReactsToBandChange(CardState card, BandChange change, CardState source)
        {
            if (card == source)
            {
                return false;
            }

            var profile = card.Player.Profile;
            return change switch
            {
                BandChange.Microphones         => profile.GameMode == GameMode.Vocals || card.IsOnMicrophonesScreen,
                BandChange.MicrophoneListeners => card.IsOnMicrophonesScreen,
                BandChange.Vocals              => IsVocalistOrPicking(card, profile),
                BandChange.Profiles            => card.IsJoining,
                BandChange.Seats               => card.Screen == Screen.Position,
                _                              => throw new ArgumentOutOfRangeException(nameof(change), change, null),
            };
        }

        private static bool IsVocalistOrPicking(CardState card, YargProfile profile)
        {
            bool vocalist = card.HasChosenInstrument && profile.GameMode == GameMode.Vocals;
            return vocalist || card.Screen == Screen.Instrument;
        }

        public void NotifyBandStatusChanged()
        {
            if (IsOpen)
            {
                BandStatusChanged?.Invoke();
            }
        }

        public bool ApplyInstrumentPick(CardState card, Instrument instrument, PartyVocalsChartPreference? chart = null)
        {
            var rules = InstrumentRules;
            if (!rules.IsPickable(InfoFor(card), instrument))
            {
                return false;
            }

            var profile = card.Player.Profile;
            if (instrument == Instrument.PartyVocals)
            {
                bool isVocalChartLeader = rules.VocalLeaderFor(InfoFor(card)) == card;
                if (!chart.HasValue || !rules.CanPlayVocalChart(chart.Value) ||
                    (!isVocalChartLeader && rules.LeaderChartPreference(InfoFor(card)) != chart.Value))
                {
                    return false;
                }

                if (isVocalChartLeader)
                {
                    profile.PartyVocalsChartPreference = chart.Value;
                }
            }
            else
            {
                PlayerSelectionRules.PickInstrument(profile, instrument, _songSession.Instruments);
            }

            if (!ProfileSettingsCatalog.IsEngineAllowed(profile.GameMode, profile.EnginePreset))
            {
                profile.EnginePreset = EnginePreset.Default.Id;
            }

            AnnouncePartChange(card);
            BumpDataVersion();
            CardInitializer.CollectOptionsAndPlay(card, rules);
            UnreadyBlockedVocalists(card);
            NotifyBandStatusChanged();
            return true;
        }

        public void ChangeInputMode(CardState card, GameMode mode)
        {
            if (!GameModeSwitch.Switch(card.Player, mode))
            {
                return;
            }

            BumpDataVersion();

            if (!IsEverywhere)
            {
                if (CardInitializer.TryAutoSelectInstrument(card, InstrumentRules))
                {
                    CardInitializer.CollectOptions(card, InstrumentRules);
                }
                else if (card.HasChosenInstrument)
                {
                    CardInitializer.OpenInstrumentChoice(card, InstrumentRules);
                }
            }

            AnnouncePartChange(card);
            UnreadyBlockedVocalistsIfSongMode(card);
        }

        public void SetDifficulty(CardState card, Difficulty difficulty)
        {
            EditProfile(card, profile =>
            {
                profile.CurrentDifficulty = difficulty;
                profile.DifficultyFallback = difficulty;
            });
        }

        public void EditProfile(CardState card, Action<YargProfile> edit)
        {
            edit(card.Player.Profile);
            SaveCardProfile(card.Player.Profile);
        }

        public void SaveCardProfile(YargProfile profile)
        {
            PlayerContainer.NotifyProfileChanged(profile);
            PlayerContainer.SaveProfiles();
            BumpDataVersion();
        }

        public void AnnouncePartChange(CardState card) =>
            GameModeSwitch.AnnouncePartChanged(card.Player.Profile);

        public CardInfo InfoFor(CardState card) =>
            new(
                card: card,
                dataVersion: _dataVersion,
                canMoveLeft: _seats.CanMove(card, -1),
                canMoveRight: _seats.CanMove(card, 1),
                song: _songSession.Song,
                songInstruments: _songSession.Instruments,
                microphones: MicrophoneInfo.Of(card.Player));

        private List<CardInfo> InfoForSeatedCards()
        {
            var infos = new List<CardInfo>();
            foreach (var seat in _seats)
            {
                if (seat != null)
                {
                    infos.Add(InfoFor(seat));
                }
            }

            return infos;
        }

        private void BumpDataVersion() => _dataVersion++;

        public void FinishMicSetup(CardState card)
        {
            if (card.Player.Profile.GameMode != GameMode.Vocals)
            {
                return;
            }

            if (!IsEverywhere && CardInitializer.TryAutoSelectInstrument(card, InstrumentRules))
            {
                CardInitializer.CollectOptions(card, InstrumentRules);
            }

            UnreadyBlockedVocalistsIfSongMode(card);
            NotifyBandStatusChanged();
        }

        public void RemoveMicrophone(CardState card, MicDevice device)
        {
            _microphones.Remove(card.Player, device);
            SaveMicrophoneChange();
        }

        public void RemoveMissingMicrophone(CardState card, SerializedMic saved)
        {
            card.Player.DeviceInfo.RemoveMicrophone(saved);
            SaveMicrophoneChange();
        }

        public void TickMicrophones(float deltaSeconds)
        {
            _microphones.Tick(deltaSeconds, BuildMetering());
        }

        public void SyncMicrophoneListening()
        {
            var listeningCards = ListeningCards();
            bool changed = !listeningCards.SequenceEqual(_syncedListeningCards);
            if (!changed)
            {
                return;
            }

            _syncedListeningCards.Clear();
            _syncedListeningCards.AddRange(listeningCards);
            _microphones.Resync(BuildMetering());
            NotifyBandChange(BandChange.MicrophoneListeners, null);
        }

        public void HandleMicDevicesChanged()
        {
            ResyncMicrophones();
            RefreshMicrophoneCards();
            BumpDataVersion();
        }

        private void SaveMicrophoneChange()
        {
            BindingsContainer.SaveBindings();
            RefreshMicrophoneCards();
            BumpDataVersion();
        }

        private void RefreshMicrophoneCards()
        {
            foreach (var seat in _seats)
            {
                bool lostMicrophone = seat != null && seat.IsReady &&
                    seat.Player.Profile.GameMode == GameMode.Vocals && seat.Player.IsMissingMicrophone;
                if (lostMicrophone)
                {
                    seat.SetReadiness(Readiness.Open);
                }
            }

            NotifyBandChange(BandChange.Microphones, null);
            NotifyBandStatusChanged();
        }

        private void UnreadyBlockedVocalistsIfSongMode(CardState changed)
        {
            if (!IsEverywhere)
            {
                UnreadyBlockedVocalists(changed);
            }
        }

        public void UnreadyBlockedVocalists(CardState changed)
        {
            foreach (var seat in _seats)
            {
                if (seat == null || seat == changed || !seat.IsReady)
                {
                    continue;
                }

                if (seat.Player.Profile.GameMode != GameMode.Vocals)
                {
                    continue;
                }

                if (ReadyRules.ReadyIsBlocked(InfoFor(seat)))
                {
                    seat.SetReadiness(Readiness.Open);
                }
            }

            NotifyBandChange(BandChange.Vocals, changed);
        }

        public bool ToggleReady(CardState card)
        {
            if (!card.ToggleReady(canReady: ReadyRules.CanToggleReady(InfoFor(card))))
            {
                return false;
            }

            NotifyBandStatusChanged();
            return true;
        }

        public void EnqueueDeviceJoin(InputDevice device)
        {
            if (IsJoinBlocked)
            {
                return;
            }

            _joiner.QueuePendingJoin(device);
        }

        public void IgnoreDevice(CardState card)
        {
            IgnoredDevices.Ignore(card.JoinDevice);
            DropOut(card);
        }

        public void Tick(float deltaSeconds)
        {
            ProcessJoinQueue();
            TickMicrophones(deltaSeconds);
        }

        public void ProcessJoinQueue()
        {
            var joined = _joiner.JoinPendingDevices(CanClickCards);
            if (joined == null)
            {
                return;
            }

            _seats.AddAll(joined);
            SyncSeating(SeatChange.Joined);
        }

        public void FocusCard(CardState card)
        {
            if (_seats.Focus(card))
            {
                FocusChanged?.Invoke();
            }
        }

        public void MoveFocus(int direction)
        {
            if (_seats.MoveFocus(direction))
            {
                FocusChanged?.Invoke();
            }
        }

        public bool CanMoveSeat(CardState card, int direction) => _seats.CanMove(card, direction);

        public bool MoveSeat(CardState card, int direction)
        {
            if (!_seats.TryMove(card, direction))
            {
                return false;
            }

            SyncSeating(SeatChange.Moved);
            NotifyBandChange(BandChange.Seats, card);
            PlayerContainer.SaveProfiles();
            return true;
        }

        public void ClickSeatJoin(int seatIndex)
        {
            if (IsJoinBlocked || !_seats.IsEmptySeat(seatIndex))
            {
                return;
            }

            var card = _joiner.JoinWithFreeProfile();
            if (card == null)
            {
                return;
            }

            _seats.Sit(seatIndex, card);
            SyncSeating(SeatChange.Joined);
        }

        public bool ChooseProfile(CardState card, YargProfile profile)
        {
            var pick = ProfileRules.ProfilePickFor(
                picker: InfoFor(card),
                cards: InfoForSeatedCards(),
                target: profile);
            var outcome = pick.Outcome;
            if (outcome == ProfilePickOutcome.Failed)
            {
                NotifyBandChange(BandChange.Profiles, null);
                return false;
            }

            bool swapped = _joiner.TrySwapProfile(card, profile, out var displacedHolder);
            if (displacedHolder != null)
            {
                CardReset?.Invoke(displacedHolder);
            }

            if (!swapped)
            {
                NotifyBandChange(BandChange.Profiles, null);
                return false;
            }

            if (!profile.IsBot)
            {
                profile.ClaimProfile();
            }

            if (CardInitializer.StartWithChosenProfile(card, InstrumentRules))
            {
                UnreadyBlockedVocalistsIfSongMode(card);
            }

            SyncSeating(SeatChange.ProfileChanged, hadRemoval: outcome == ProfilePickOutcome.HolderLeaves);
            NotifyBandChange(BandChange.Profiles, card);
            PlayerContainer.SaveProfiles();
            return true;
        }

        public void DropOut(CardState card)
        {
            _joiner.DisposePlayer(card.Player);
            _seats.Remove(card);
            SyncSeating(SeatChange.Left, hadRemoval: true);
        }

        public void AddExternalPlayer(YargPlayer player)
        {
            if (_joiner.IsSuppressingPlayerEvents || FindCard(player) != null)
            {
                return;
            }

            var card = new CardState(player);
            CardInitializer.Initialize(card, InstrumentRules);
            _seats.Add(card);
            SyncSeating(SeatChange.Added);
        }

        public void RemoveExternalPlayer(YargPlayer player)
        {
            Seating.Forget(player);
            if (_joiner.IsSuppressingPlayerEvents)
            {
                return;
            }

            var removed = FindCard(player);
            if (removed != null)
            {
                _seats.Remove(removed);
                SyncSeating(SeatChange.Left, hadRemoval: true);
            }
        }

        public CardState CardFor(YargPlayer player)
        {
            if (player != null)
            {
                return FindCard(player);
            }

            return IsEverywhere ? null : FocusedCard;
        }

        private CardState FindCard(YargPlayer player) => _seats.Find(card => card != null && card.Player == player);

        public void BeginSongStart()
        {
            _state = SessionState.SongStarting;
        }

        public void CompleteSongStart()
        {
            var ready = ReadyRules;
            foreach (var card in _seats)
            {
                if (card != null)
                {
                    card.Player.SittingOut = ready.IsSittingOut(InfoFor(card));
                }
            }

            var vocalLeader = InstrumentRules.VocalLeader(InfoForSeatedCards());
            if (vocalLeader != null)
            {
                PlayerSelectionRules.ShareVocalModifiers(vocalLeader.Player, _seats.PlayersInSeatOrder());
            }
        }

        public void CancelSongStart()
        {
            if (IsSongStarting)
            {
                _state = SessionState.Song;
            }
        }

        private void Open(SessionState state)
        {
            _state = state;
            _joiner.ClearPendingJoins();

            var cards = new List<CardState>(PlayerContainer.Players.Count);
            foreach (var player in PlayerContainer.Players)
            {
                cards.Add(new CardState(player));
            }

            _seats.SeatAll(cards);
            foreach (var card in cards)
            {
                CardInitializer.Initialize(card, InstrumentRules);
            }

            SyncSeating(SeatChange.Opened);
        }

        private void SyncSeating(SeatChange change, bool hadRemoval = false)
        {
            if (!IsOpen)
            {
                return;
            }

            PlayerContainer.SetPlayerOrder(_seats.PlayersInSeatOrder());
            _seats.Settle();
            SyncMicrophoneListening();
            BumpDataVersion();

            SeatingChanged?.Invoke(BuildArrangement(change, hadRemoval));
            UnreadyBlockedVocalistsAfterSeating(change);

            NotifyBandStatusChanged();
        }

        private SeatArrangement BuildArrangement(SeatChange change, bool hadRemoval)
        {
            var seats = _seats.All;
            var entries = new List<SeatEntry>(seats.Count);
            for (int i = 0; i < seats.Count; i++)
            {
                if (seats[i] != null)
                {
                    entries.Add(new SeatEntry(seats[i], i));
                }
            }

            return _seats.ArrangeSeats(new SeatArrangementInput(
                entries: entries.ToArray(),
                change: change,
                focusCard: _seats.Focused,
                hadRemoval: hadRemoval));
        }

        private void UnreadyBlockedVocalistsAfterSeating(SeatChange change)
        {
            if (!IsEverywhere && change != SeatChange.Opened)
            {
                UnreadyBlockedVocalists(null);
            }
        }

        public bool IsSpareSeat(int seatIndex) => _seats.IsSpareSeat(seatIndex);
    }
}
