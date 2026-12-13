using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Core.Song;
using YARG.Gameplay.Visuals;
using YARG.Input;
using YARG.Input.Bindings;
using YARG.Localization;
using YARG.Menu.DifficultySelect;
using YARG.Menu.Filters;
using YARG.Menu.Persistent;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    internal enum SeatingChange
    {
        None,
        Joined,
        Added,
        Left,
        Moved,
        ProfileChanged,
    }

    /// <summary>
    /// Whether the band can start the song, and what the Confirm prompt shows.
    /// </summary>
    internal readonly struct BandStatus
    {
        public readonly bool IsEveryoneReady;
        public readonly bool IsGreenDisabled;

        public BandStatus(bool isEveryoneReady, bool isGreenDisabled)
        {
            IsEveryoneReady = isEveryoneReady;
            IsGreenDisabled = isGreenDisabled;
        }
    }

    internal enum ReadyBlockerPlace
    {
        TopLabel,
        InstrumentRow,
        MicrophonesRow,
    }

    /// <summary>
    /// Why a card cannot ready, and where that reason belongs on the card.
    /// </summary>
    internal readonly struct ReadyBlocker
    {
        public readonly string Text;
        public readonly ReadyBlockerPlace Place;

        public ReadyBlocker(string text, ReadyBlockerPlace place)
        {
            Text = text;
            Place = place;
        }
    }

    /// <summary>
    /// The song a song-mode Overshell is setting up: the chosen song, the song set it was picked from
    /// (more than one for setlists), and whether this is a career run.
    /// </summary>
    public sealed class SongContext
    {
        public readonly IReadOnlyList<SongEntry> Songs;
        public readonly SongEntry CurrentSong;
        public readonly bool IsCareer;

        public SongContext(IReadOnlyList<SongEntry> songs, SongEntry currentSong, bool isCareer)
        {
            Songs = songs;
            CurrentSong = currentSong;
            IsCareer = isCareer;
        }
    }

    /// <summary>
    /// Owns band seating, joining/leaving coordination, and song/instrument/readiness rules.
    /// </summary>
    internal sealed class OvershellSession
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

        private readonly PlayerJoiner _joiner = new();
        private readonly OvershellMicrophones _microphones;
        private readonly OvershellSeats _seats = new();
        private readonly List<InputDevice> _pendingJoins = new();
        private readonly List<Instrument> _instruments = new();

        private SessionState _state;

        /// <summary>The song being set up in song mode; null in menu-strip mode.</summary>
        private SongContext _song;

        public OvershellSession()
        {
            _microphones = new OvershellMicrophones(_seats.All);
        }

        public IReadOnlyList<CardModel> Seats => _seats.All;
        public IReadOnlyList<Instrument> Instruments => _instruments;
        public OvershellMicrophones Microphones => _microphones;
        public SongEntry CurrentSong => _song?.CurrentSong;
        public CardModel FocusedCard { get; private set; }
        public bool IsStartingSong => _state == SessionState.SongStarting;
        public bool IsHidden => _state == SessionState.EverywhereHidden;

        public bool IsOpen => _state != SessionState.Closed;
        public bool IsEverywhere => _state is SessionState.Everywhere or SessionState.EverywhereHidden;
        public bool IsShowingCards => _state is SessionState.Song or SessionState.Everywhere;
        public bool IsFull => PlayerContainer.Players.Count >= MAX_PLAYERS;
        public bool CanClickCards => !IsStartingSong && !IsHidden && !DialogManager.Instance.IsDialogShowing;

        private bool IsJoinBlocked => !CanClickCards || IsFull;

        /// <summary>The rules as they stand right now; a fresh value each time, so it never goes stale.</summary>
        private OvershellRules Rules => new(_song, IsEverywhere, _instruments, _seats);

        public event Action<SeatingChange> SeatingChanged;
        public event Action BandStatusChanged;
        public event Action<CardModel> CardChanged;

        public void OpenForSong(SongContext song)
        {
            _song = song;
            PlayerSelectionRules.CollectSongInstruments(song.CurrentSong, song.Songs, _instruments);
            Open(SessionState.Song);
        }

        public void OpenEverywhere()
        {
            _song = null;
            Open(SessionState.Everywhere);
        }

        public void Close()
        {
            if (!IsOpen)
            {
                return;
            }

            _state = SessionState.Closed;
            _pendingJoins.Clear();
            foreach (var card in _seats)
            {
                if (card != null && card.IsJoining)
                {
                    _joiner.CancelJoin(card);
                }
            }

            _seats.Clear();
            FocusedCard = null;
        }

        public bool SetHidden(bool hidden)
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
            _pendingJoins.Clear();
            var cancelled = new List<CardModel>();
            var collapsed = new List<CardModel>();
            foreach (var card in _seats)
            {
                if (card == null)
                {
                    continue;
                }

                if (card.IsJoining)
                {
                    cancelled.Add(card);
                }
                else if (card.IsExpanded)
                {
                    card.Reset(CardReadiness.Collapsed, CardPhase.Playing);
                    collapsed.Add(card);
                }
            }

            CancelJoins(cancelled);
            foreach (var card in collapsed)
            {
                CardChanged?.Invoke(card);
            }
        }

        private void CancelJoins(List<CardModel> joining)
        {
            foreach (var card in joining)
            {
                _joiner.CancelJoin(card);
                Unseat(card);
            }

            if (joining.Count > 0)
            {
                SyncSeating(SeatingChange.Left);
            }
        }

        public bool CanPickInstrument(CardModel card, Instrument instrument) => Rules.CanPickInstrument(card, instrument);

        public bool CanGetMicrophone(CardModel card) => OvershellRules.CanGetMicrophone(card);

        public CardModel VocalChartLeader(CardModel card) => Rules.VocalChartLeader(card);

        public bool CanPlayVocalChart(PartyVocalsChartPreference preference) => Rules.CanPlayVocalChart(preference);

        public bool CanReadyVocals(CardModel card) => Rules.CanReadyVocals(card);

        public void NotifyBandStatusChanged()
        {
            if (IsOpen)
            {
                BandStatusChanged?.Invoke();
            }
        }

        public bool PickInstrument(CardModel card, Instrument instrument, PartyVocalsChartPreference? chart = null)
        {
            if (!CanPickInstrument(card, instrument))
            {
                return false;
            }

            if (instrument == Instrument.PartyVocals)
            {
                var leader = VocalChartLeader(card);
                if (!chart.HasValue || !CanPlayVocalChart(chart.Value) ||
                    (leader != card && leader.Player.Profile.PartyVocalsChartPreference != chart.Value))
                    return false;
            }

            var profile = card.Player.Profile;
            if (profile.GameMode != GameMode.Vocals)
            {
                card.ModeBeforeVocals = null;
            }

            if (!ProfileSettingsCatalog.IsEngineAllowed(profile.GameMode, profile.EnginePreset))
            {
                profile.EnginePreset = EnginePreset.Default.Id;
            }

            if (instrument == Instrument.PartyVocals)
            {
                if (VocalChartLeader(card) == card)
                    profile.PartyVocalsChartPreference = chart.Value;
            }
            else
            {
                PlayerSelectionRules.PickInstrument(profile, instrument, _instruments);
            }
            FiltersMenu.ResetIntensityFiltersForProfile(profile);
            PlayerContainer.NotifyProfileChanged(profile);

            CollectOptionsAndPlay(card);
            RefreshVocalCards(card);
            NotifyBandStatusChanged();
            return true;
        }

        public void ChangeInputMode(CardModel card, GameMode mode)
        {
            var profile = card.Player.Profile;
            if (profile.GameMode == mode)
            {
                return;
            }

            RememberModeBeforeVocals(card, mode);
            SetGameMode(card.Player, mode);
            ProfileSettingsCatalog.ApplyGameModeDefaults(profile, mode);

            if (!IsEverywhere)
            {
                if (TryAutoSelectInstrument(card) || card.Player.IsMissingMicrophone)
                {
                    CollectOptions(card);
                }
                else if (card.HasChosenInstrument)
                {
                    OpenInstrumentChoice(card);
                }
            }

            FiltersMenu.ResetIntensityFiltersForProfile(profile);
            if (!IsEverywhere)
            {
                RefreshVocalCards(card);
            }
        }

        public void FinishMicrophoneSetup(CardModel card)
        {
            var fallback = card.ModeBeforeVocals;
            card.ModeBeforeVocals = null;
            if (card.Player.Profile.GameMode != GameMode.Vocals)
            {
                return;
            }

            if (!card.Player.DeviceInfo.HasMicrophoneAssigned && fallback.HasValue)
            {
                ReturnFromVocals(card, fallback.Value);
            }
            else if (!IsEverywhere)
            {
                bool autoSelected = TryAutoSelectInstrument(card);
                if (card.Phase == CardPhase.NeedsMicrophone)
                {
                    CollectOptionsAndPlay(card);
                }
                else if (autoSelected)
                {
                    CollectOptions(card);
                }
            }

            if (!IsEverywhere)
            {
                RefreshVocalCards(card);
            }

            NotifyBandStatusChanged();
        }

        public void RemoveMicrophone(CardModel card, MicDevice device)
        {
            _microphones.Remove(card.Player, device);
            SaveMicrophoneChange();
        }

        public void RemoveMissingMicrophone(CardModel card, SerializedMic saved)
        {
            card.Player.DeviceInfo.RemoveMicrophone(saved);
            SaveMicrophoneChange();
        }

        public void TickMicrophones()
        {
            if (_microphones.Tick())
            {
                SaveMicrophoneChange();
            }
        }

        public void StartMicrophoneListening(CardModel card)
        {
            if (_microphones.StartListening(card))
            {
                RefreshOtherMicrophoneScreens(card);
            }
        }

        public void StopMicrophoneListening(CardModel card)
        {
            if (_microphones.StopListening(card))
            {
                RefreshOtherMicrophoneScreens(card);
            }
        }

        public void OnConnectedMicrophonesChanged()
        {
            _microphones.Sync();
            RefreshMicrophoneCards();
        }

        private void SaveMicrophoneChange()
        {
            BindingsContainer.SaveBindings();
            RefreshMicrophoneCards();
        }

        private void RefreshMicrophoneCards()
        {
            foreach (var seat in _seats)
            {
                if (seat == null)
                {
                    continue;
                }

                bool isVocalist = seat.Player.Profile.GameMode == GameMode.Vocals;
                if (isVocalist && seat.IsReady && seat.Player.IsMissingMicrophone)
                {
                    seat.SetReadiness(CardReadiness.Open);
                }

                if (isVocalist || seat.Screen == CardScreen.Microphones)
                {
                    CardChanged?.Invoke(seat);
                }
            }

            NotifyBandStatusChanged();
        }

        private void RefreshOtherMicrophoneScreens(CardModel card)
        {
            foreach (var seat in _seats)
            {
                if (seat != null && seat != card && seat.Screen == CardScreen.Microphones)
                {
                    CardChanged?.Invoke(seat);
                }
            }
        }

        private static void RememberModeBeforeVocals(CardModel card, GameMode mode)
        {
            var profile = card.Player.Profile;
            if (mode == GameMode.Vocals && profile.GameMode != GameMode.Vocals)
            {
                card.ModeBeforeVocals = new VocalsFallback(profile.GameMode, profile.CurrentInstrument);
            }
            else if (mode != GameMode.Vocals)
            {
                card.ModeBeforeVocals = null;
            }
        }

        private void ReturnFromVocals(CardModel card, VocalsFallback fallback)
        {
            var profile = card.Player.Profile;
            SetGameMode(card.Player, fallback.Mode);
            ProfileSettingsCatalog.ApplyGameModeDefaults(profile, fallback.Mode);
            profile.CurrentInstrument = fallback.Instrument;
            FiltersMenu.ResetIntensityFiltersForProfile(profile);
            if (IsEverywhere)
            {
                return;
            }

            if (TryAutoSelectInstrument(card))
            {
                CollectOptionsAndPlay(card);
            }
            else
            {
                OpenInstrumentChoice(card);
            }
        }

        private void RefreshVocalCards(CardModel changed)
        {
            foreach (var seat in _seats)
            {
                if (seat == null || seat == changed) continue;
                bool vocalist = seat.HasChosenInstrument && seat.Player.Profile.GameMode == GameMode.Vocals;
                if (!vocalist && seat.Screen != CardScreen.Instrument) continue;
                if (vocalist && seat.IsReady && !CanReadyVocals(seat)) seat.SetReadiness(CardReadiness.Open);
                CardChanged?.Invoke(seat);
            }
        }

        public bool CanReady(CardModel card) => !GetReadyBlocker(card).HasValue;

        public ReadyBlocker? GetReadyBlocker(CardModel card) => Rules.GetReadyBlocker(card);

        /// <summary>Opens a collapsed card's main screen again (it stays not ready).</summary>
        public void ExpandCard(CardModel card)
        {
            if (card.Readiness == CardReadiness.Collapsed)
            {
                card.SetReadiness(CardReadiness.Open);
            }
        }

        /// <summary>Folds an everywhere-mode card back to its collapsed playing state.</summary>
        public void CollapseCard(CardModel card)
        {
            card.Reset(CardReadiness.Collapsed, CardPhase.Playing);
        }

        /// <summary>Takes back a ready card's readiness without announcing a band status change.</summary>
        public void ClearReady(CardModel card)
        {
            if (card.IsReady)
            {
                card.SetReadiness(CardReadiness.Open);
            }
        }

        public bool ToggleReady(CardModel card)
        {
            if (card.IsReady)
            {
                card.SetReadiness(CardReadiness.Open);
            }
            else
            {
                if (!CanReady(card))
                {
                    return false;
                }

                card.SetReadiness(CardReadiness.Ready);
            }

            NotifyBandStatusChanged();
            return true;
        }

        public void QueuePendingJoin(InputDevice device)
        {
            if (IsJoinBlocked)
            {
                return;
            }

            if (_pendingJoins.Contains(device))
            {
                return;
            }

            if (IgnoredDevices.IsIgnored(device))
            {
                return;
            }

            _pendingJoins.Add(device);
        }

        public void IgnoreDevice(CardModel card)
        {
            IgnoredDevices.Ignore(card.Join.Device);
            Disconnect(card);
        }

        public void StartPendingJoins()
        {
            bool anyJoined = false;
            foreach (var device in _pendingJoins)
            {
                if (IsJoinBlocked)
                {
                    break;
                }

                if (PlayerContainer.IsControllerTaken(device))
                {
                    continue;
                }

                var card = _joiner.JoinWithDevice(device);
                if (card != null)
                {
                    AddSeat(card);
                    anyJoined = true;
                }
            }

            _pendingJoins.Clear();
            if (anyJoined)
            {
                SyncSeating(SeatingChange.Joined);
            }
        }

        public void FocusCard(CardModel card)
        {
            if (card == FocusedCard || !_seats.Contains(card))
            {
                return;
            }

            FocusedCard = card;
            SeatingChanged?.Invoke(SeatingChange.None);
        }

        public void MoveFocus(int direction)
        {
            var next = _seats.NearestCard(_seats.IndexOf(FocusedCard) + direction, direction);
            if (next == null)
            {
                return;
            }

            FocusedCard = next;
            SeatingChanged?.Invoke(SeatingChange.None);
        }

        public bool CanMoveCard(CardModel card, int direction) => _seats.CanMove(card, direction);

        public bool MoveCard(CardModel card, int direction)
        {
            if (!CanMoveCard(card, direction))
            {
                return false;
            }

            _seats.Move(card, direction);

            SyncSeating(SeatingChange.Moved);
            foreach (var seat in _seats)
            {
                if (seat != null && seat != card && seat.Screen == CardScreen.Position)
                {
                    CardChanged?.Invoke(seat);
                }
            }

            PlayerContainer.SaveProfiles();
            return true;
        }

        public void JoinAtSeat(int seatIndex)
        {
            if (IsJoinBlocked || !_seats.IsEmptySeat(seatIndex))
            {
                return;
            }

            var freeProfile = PlayerContainer.Profiles
                .Where(p => !PlayerContainer.IsProfileTaken(p))
                .OrderBy(p => p.IsBot)
                .ThenByDescending(p => p.LastUsed)
                .FirstOrDefault();

            var card = freeProfile == null
                ? _joiner.JoinWithNewProfile()
                : _joiner.JoinWithoutDevice(freeProfile);
            if (card == null)
            {
                return;
            }

            FocusedCard ??= card;
            _seats.Sit(seatIndex, card);
            SyncSeating(SeatingChange.Joined);
        }

        public IEnumerable<YargProfile> ChoosableProfilesFor(CardModel chooser) =>
            PlayerContainer.Profiles.Where(profile => IsChoosable(chooser, profile));

        private bool IsChoosable(CardModel chooser, YargProfile profile)
        {
            foreach (var seat in _seats)
            {
                if (seat == null || seat == chooser)
                {
                    continue;
                }

                bool createdForJoin = seat.Join.CreatedProfile == profile;
                bool heldByController = !seat.IsJoining && seat.Player.Profile == profile &&
                    seat.Player.DeviceInfo.HasControllerAssigned;
                if (createdForJoin || heldByController)
                {
                    return false;
                }
            }

            return true;
        }

        public bool ChooseProfile(CardModel card, YargProfile profile)
        {
            if (!IsChoosable(card, profile))
            {
                RefreshProfilePickers(changed: null);
                return false;
            }

            if (profile != card.Player.Profile && !TrySwapProfile(card, profile))
            {
                return false;
            }

            if (!profile.IsBot)
            {
                profile.ClaimProfile();
            }

            SyncGameModeToController(card.Player);
            if (IsControllerlessClickJoin(card))
            {
                StartOnVocals(card);
            }
            else
            {
                InitializeCardForMode(card);
            }

            SyncSeating(SeatingChange.ProfileChanged);
            RefreshProfilePickers(card);
            PlayerContainer.SaveProfiles();
            BindingsContainer.SaveBindings();
            return true;
        }

        private void RefreshProfilePickers(CardModel changed)
        {
            foreach (var seat in _seats)
            {
                if (seat != null && seat != changed && seat.IsJoining)
                {
                    CardChanged?.Invoke(seat);
                }
            }
        }

        public void Disconnect(CardModel card)
        {
            ReleasePlayer(card);
            Unseat(card);
            SyncSeating(SeatingChange.Left);
        }

        public void AddExternalPlayer(YargPlayer player)
        {
            if (_joiner.IsSuppressingPlayerEvents || FindCard(player) != null)
            {
                return;
            }

            var card = new CardModel(player);
            InitializeCardForMode(card);
            AddSeat(card);
            SyncSeating(SeatingChange.Added);
        }

        public void RemoveExternalPlayer(YargPlayer player)
        {
            OvershellSeats.Forget(player);
            if (_joiner.IsSuppressingPlayerEvents)
            {
                return;
            }

            var removed = FindCard(player);
            if (removed != null)
            {
                Unseat(removed);
                SyncSeating(SeatingChange.Left);
            }
        }

        public bool IsLocked(CardModel card) => Rules.IsLocked(card);

        public bool AnyEverywhereCardOpen()
        {
            foreach (var card in _seats)
            {
                if (card != null && card.IsExpanded && !Rules.IsSittingOut(card) && card.Player.DeviceInfo.HasControllerAssigned)
                {
                    return true;
                }
            }

            return false;
        }

        public CardModel CardFor(YargPlayer player) => player == null ? FocusedCard : FindCard(player);

        public CardModel FindCard(YargPlayer player)
        {
            foreach (var card in _seats)
            {
                if (card?.Player == player)
                {
                    return card;
                }
            }

            return null;
        }

        public void MarkStartingSong()
        {
            _state = SessionState.SongStarting;
            var players = new List<YargPlayer>(_seats.OccupiedCount);
            YargPlayer vocalLeader = null;
            foreach (var card in _seats)
            {
                if (card == null)
                {
                    continue;
                }

                var player = card.Player;
                player.SittingOut = Rules.IsSittingOut(card);
                players.Add(player);
                if (vocalLeader == null && !player.IsReplay && !player.SittingOut && player.Profile.GameMode == GameMode.Vocals)
                {
                    vocalLeader = player;
                }
            }

            if (vocalLeader != null)
            {
                PlayerSelectionRules.ShareVocalModifiers(vocalLeader, players);
            }
        }

        public BandStatus GetStatus() => Rules.GetStatus();

        private void Open(SessionState state)
        {
            _state = state;
            _pendingJoins.Clear();

            var cards = new List<CardModel>(PlayerContainer.Players.Count);
            foreach (var player in PlayerContainer.Players)
            {
                cards.Add(new CardModel(player));
            }

            _seats.SeatAll(cards);
            foreach (var card in cards)
            {
                InitializeCardForMode(card);
            }

            FocusedCard = _seats.NearestCard(0, 1);
            SyncSeating();
        }

        private bool TrySwapProfile(CardModel card, YargProfile profile)
        {
            var holder = _seats.Find(seat => seat?.Player.Profile == profile);
            if (holder != null)
            {
                VacateCard(holder);
            }

            if (_joiner.TrySwapProfile(card, profile))
            {
                return true;
            }

            Unseat(card);
            SyncSeating(SeatingChange.Left);
            return false;
        }

        private void VacateCard(CardModel card)
        {
            bool wasJoining = card.IsJoining;
            var device = _joiner.LiveDevice(card);
            ReleasePlayer(card);

            if (wasJoining && _joiner.TryRejoinWithNewProfile(card, device))
            {
                CardChanged?.Invoke(card);
                return;
            }

            Unseat(card);
        }

        private void ReleasePlayer(CardModel card)
        {
            if (card.IsJoining)
            {
                _joiner.CancelJoin(card);
            }
            else
            {
                _joiner.DisposePlayer(card.Player);
            }
        }

        private void SyncSeating(SeatingChange change = SeatingChange.None)
        {
            if (!IsOpen)
            {
                return;
            }

            var playerOrder = new List<YargPlayer>(_seats.OccupiedCount);
            bool anyJoining = false;
            foreach (var card in _seats)
            {
                if (card == null)
                {
                    continue;
                }

                playerOrder.Add(card.Player);
                if (card.IsJoining)
                {
                    anyJoining = true;
                }
            }

            PlayerContainer.SetPlayerOrder(playerOrder);
            _seats.Settle(anyJoining);

            SeatingChanged?.Invoke(change);
            if (_state is SessionState.Song or SessionState.SongStarting && change != SeatingChange.None)
            {
                RefreshVocalCards(null);
            }
            BandStatusChanged?.Invoke();
        }

        public bool IsSpareSeat(int seatIndex) => _seats.IsSpareSeat(seatIndex);

        private void AddSeat(CardModel card)
        {
            FocusedCard ??= card;
            _seats.Add(card);
        }

        private void InitializeCardForMode(CardModel card)
        {
            if (IsEverywhere)
            {
                card.Reset(CardReadiness.Collapsed, CardPhase.Playing);
                return;
            }

            card.Player.Profile.RestoreSavedModifiers();
            if (IsLocked(card))
            {
                card.Reset(CardReadiness.Open, CardPhase.SittingOut);
                return;
            }

            if (TryAutoSelectInstrument(card))
            {
                CollectOptionsAndPlay(card);
                return;
            }

            if (card.Player.IsMissingMicrophone && _instruments.Contains(Instrument.PartyVocals))
            {
                card.Reset(CardReadiness.Open, CardPhase.NeedsMicrophone);
                return;
            }

            OpenInstrumentChoice(card);
        }

        private void OpenInstrumentChoice(CardModel card)
        {
            if (Rules.HasPickableInstrument(card))
            {
                card.Reset(CardReadiness.Open, CardPhase.PickingInstrument);
                return;
            }

            CollectOptionsAndPlay(card);
        }

        private void Unseat(CardModel card)
        {
            int index = _seats.Remove(card);
            if (index >= 0 && card == FocusedCard)
            {
                FocusedCard = _seats.NearestCard(index + 1, 1) ?? _seats.NearestCard(index - 1, -1);
            }
        }

        private void CollectOptions(CardModel card)
        {
            var profile = card.Player.Profile;
            card.ExcusableModifiers = PlayerSelectionRules.CollectPossibleModifiers(profile, card.Modifiers);
            PlayerSelectionRules.CollectPossibleDifficulties(profile, _song?.Songs, card.Difficulties);
        }

        private void CollectOptionsAndPlay(CardModel card)
        {
            CollectOptions(card);
            card.Reset(CardReadiness.Open, CardPhase.Playing);
        }

        private bool TryAutoSelectInstrument(CardModel card)
        {
            var profile = card.Player.Profile;
            foreach (var candidate in new[] { profile.PreferredInstrument, profile.CurrentInstrument })
            {
                if (!_instruments.Contains(candidate) || !Rules.CanPickInstrument(
                        card: card,
                        instrument: candidate,
                        canGetMicrophone: false))
                {
                    continue;
                }

                profile.CurrentInstrument = candidate;
                return true;
            }

            return false;
        }

        private static void SyncGameModeToController(YargPlayer player)
        {
            var profile = player.Profile;
            var deviceInfo = player.DeviceInfo;
            if (profile.IsBot || !deviceInfo.HasControllerAssigned || deviceInfo.HasGameplayBindingsForMode(profile.GameMode) ||
                (profile.GameMode == GameMode.Vocals && deviceInfo.HasMicrophoneAssigned))
            {
                return;
            }

            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                if (mode == GameMode.Vocals || !deviceInfo.HasGameplayBindingsForMode(mode))
                {
                    continue;
                }

                SetGameMode(player, mode);
                ProfileSettingsCatalog.ApplyGameModeDefaults(profile, mode);
                FiltersMenu.ResetIntensityFiltersForProfile(profile);
                return;
            }
        }

        private static bool IsControllerlessClickJoin(CardModel card)
        {
            var player = card.Player;
            return card.Join.Device == null && !player.Profile.IsBot && !player.DeviceInfo.HasControllerAssigned;
        }

        private void StartOnVocals(CardModel card)
        {
            var profile = card.Player.Profile;
            SetGameMode(card.Player, GameMode.Vocals);
            ProfileSettingsCatalog.ApplyGameModeDefaults(profile, GameMode.Vocals);
            FiltersMenu.ResetIntensityFiltersForProfile(profile);
            if (IsEverywhere)
            {
                InitializeCardForMode(card);
                return;
            }

            profile.RestoreSavedModifiers();
            CollectOptionsAndPlay(card);
            RefreshVocalCards(card);
        }

        private static void SetGameMode(YargPlayer player, GameMode mode)
        {
            var profile = player.Profile;
            if (profile.GameMode == mode)
            {
                return;
            }

            if (mode == GameMode.Vocals)
                VocalProfileMigration.SelectVocals(profile);
            else
                profile.GameMode = mode;
            player.DeviceInfo.RefreshGameMode();
            PlayerContainer.NotifyProfileChanged(profile);
        }
    }
}
