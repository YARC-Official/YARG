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
    /// Owns band seating, joining/leaving coordination, and song/instrument/readiness rules.
    /// </summary>
    internal sealed class OvershellSession
    {
        public const int MAX_PLAYERS = HighwayCameraRendering.MAX_MATRICES;
        private const int MIN_SEATS = 4;

        private enum SessionMode
        {
            Closed,
            DifficultySelect,
            Everywhere,
        }

        private static readonly Dictionary<YargPlayer, int> _savedSeats = new();

        private readonly PlayerJoiner _joiner = new();
        private readonly OvershellMicrophones _microphones;
        private readonly List<CardModel> _seats = new();
        private readonly List<InputDevice> _pendingJoins = new();
        private readonly List<Instrument> _instruments = new();

        private SessionMode _mode;
        private IReadOnlyList<SongEntry> _songs;
        private bool _isCareer;

        public OvershellSession()
        {
            _microphones = new OvershellMicrophones(_seats);
        }

        public IReadOnlyList<CardModel> Seats => _seats;
        public IReadOnlyList<Instrument> Instruments => _instruments;
        public OvershellMicrophones Microphones => _microphones;
        public SongEntry CurrentSong { get; private set; }
        public CardModel FocusedCard { get; private set; }
        public bool IsStartingSong { get; private set; }
        public bool IsHidden { get; private set; }

        public bool IsOpen => _mode != SessionMode.Closed;
        public bool IsEverywhere => _mode == SessionMode.Everywhere;
        public bool IsShowingCards => IsOpen && !IsHidden && !IsStartingSong;
        public bool IsFull => PlayerContainer.Players.Count >= MAX_PLAYERS;
        public bool CanClickCards => !IsStartingSong && !IsHidden && !DialogManager.Instance.IsDialogShowing;

        private bool IsJoinBlocked => !CanClickCards || IsFull;

        private int OccupiedCount
        {
            get
            {
                int count = 0;
                foreach (var seat in _seats)
                {
                    if (seat != null)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public event Action<SeatingChange> SeatingChanged;
        public event Action BandStatusChanged;
        public event Action<CardModel> CardChanged;

        public void OpenForSong(List<SongEntry> songs, SongEntry currentSong, bool isCareer)
        {
            _songs = songs;
            CurrentSong = currentSong;
            _isCareer = isCareer;
            PlayerSelectionRules.CollectSongInstruments(currentSong, songs, _instruments);
            Open(SessionMode.DifficultySelect);
        }

        public void OpenEverywhere()
        {
            _songs = null;
            CurrentSong = null;
            _isCareer = false;
            Open(SessionMode.Everywhere);
        }

        public void Close()
        {
            if (!IsOpen)
            {
                return;
            }

            _mode = SessionMode.Closed;
            _pendingJoins.Clear();
            foreach (var card in _seats)
            {
                if (card != null && card.IsJoining)
                {
                    _joiner.DisposePlayer(card.Player);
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

            IsHidden = hidden;
            if (!hidden)
            {
                return true;
            }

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

            foreach (var card in cancelled)
            {
                _joiner.DisposePlayer(card.Player);
                Unseat(card);
            }

            if (cancelled.Count > 0)
            {
                SyncSeating(SeatingChange.Left);
            }

            foreach (var card in collapsed)
            {
                CardChanged?.Invoke(card);
            }
            return true;
        }

        public bool CanPickInstrument(CardModel card, Instrument instrument)
        {
            return CanPickInstrument(
                card: card,
                instrument: instrument,
                canGetMicrophone: CanGetMicrophone(card));
        }

        private bool CanPickInstrument(CardModel card, Instrument instrument, bool canGetMicrophone)
        {
            return PlayerSelectionRules.CanPickInstrument(
                song: CurrentSong,
                player: card.Player,
                instrument: instrument,
                canGetMicrophone: canGetMicrophone);
        }

        public bool CanGetMicrophone(CardModel card)
        {
            return !card.Player.Profile.IsBot && !card.Player.IsReplay && MicrophoneWatcher.Connected.Count > 0;
        }

        // A card choosing vocals takes its place in seat order. Later singers follow the first singer's
        // chart for this session without overwriting their own saved preference.
        public CardModel VocalChartLeader(CardModel card)
        {
            foreach (var seat in _seats)
            {
                if (seat == card) break;
                if (seat != null && seat.HasChosenInstrument && !seat.Player.IsReplay &&
                    seat.Player.Profile.GameMode == GameMode.Vocals && !IsSittingOut(seat))
                    return seat;
            }
            return card;
        }

        public bool CanPlayVocalChart(PartyVocalsChartPreference preference)
            => PlayerSelectionRules.CanPlayVocalChart(_songs, VocalChartSelector.ForPreference(preference));

        public bool CanReadyVocals(CardModel card)
            => IsEverywhere || card.Player.Profile.GameMode != GameMode.Vocals ||
               (!PlayerSelectionRules.ExceedsVocalMicLimit(card.Player) &&
                CanPlayVocalChart(VocalChartLeader(card).Player.Profile.PartyVocalsChartPreference));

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
                    seat.Readiness = CardReadiness.Open;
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
                if (vocalist && seat.IsReady && !CanReadyVocals(seat)) seat.Readiness = CardReadiness.Open;
                CardChanged?.Invoke(seat);
            }
        }

        public bool CanReady(CardModel card) => !GetReadyBlocker(card).HasValue;

        public ReadyBlocker? GetReadyBlocker(CardModel card)
        {
            var player = card.Player;
            if (IsEverywhere || player.IsReplay)
            {
                return null;
            }

            if (player.Profile.GameMode != GameMode.Vocals)
            {
                return HasPlayableInstrument(card)
                    ? null
                    : new ReadyBlocker(
                        text: PlayerSelectionRules.GetNoPlayableInstrumentsText(player),
                        place: ReadyBlockerPlace.TopLabel);
            }

            if (!_instruments.Contains(Instrument.PartyVocals))
            {
                return new ReadyBlocker(
                    text: Localize.Key("Menu.DifficultySelect.Band.NoVocalsPart"),
                    place: ReadyBlockerPlace.TopLabel);
            }

            if (player.IsMissingMicrophone)
            {
                return new ReadyBlocker(
                    text: Localize.Key("Menu.DifficultySelect.Band.NoMicrophone"),
                    place: ReadyBlockerPlace.MicrophonesRow);
            }

            if (PlayerSelectionRules.ExceedsVocalMicLimit(player))
            {
                return new ReadyBlocker(
                    text: Localize.Key("Menu.DifficultySelect.PartyMicLimit"),
                    place: ReadyBlockerPlace.MicrophonesRow);
            }

            return CanPlayVocalChart(VocalChartLeader(card).Player.Profile.PartyVocalsChartPreference)
                ? null
                : new ReadyBlocker(
                    text: Localize.Key("Menu.DifficultySelect.ChartUnavailable"),
                    place: ReadyBlockerPlace.InstrumentRow);
        }

        public bool ToggleReady(CardModel card)
        {
            if (card.IsReady)
            {
                card.Readiness = CardReadiness.Open;
            }
            else
            {
                if (!CanReady(card))
                {
                    return false;
                }

                card.Readiness = CardReadiness.Ready;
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
            IgnoredDevices.Ignore(card.JoinDevice);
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
            var next = NearestCard(_seats.IndexOf(FocusedCard) + direction, direction);
            if (next == null)
            {
                return;
            }

            FocusedCard = next;
            SeatingChanged?.Invoke(SeatingChange.None);
        }

        public bool CanMoveCard(CardModel card, int direction)
        {
            int index = _seats.IndexOf(card);
            if (index < 0)
            {
                return false;
            }

            int to = index + direction;
            bool isInside = to >= 0 && to < _seats.Count;
            return isInside && !IsSpareSeat(to);
        }

        public bool MoveCard(CardModel card, int direction)
        {
            if (!CanMoveCard(card, direction))
            {
                return false;
            }

            int from = _seats.IndexOf(card);
            int to = from + direction;
            (_seats[from], _seats[to]) = (_seats[to], _seats[from]);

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
            if (IsJoinBlocked || !IsEmptySeat(seatIndex))
            {
                return;
            }

            var freeProfile = PlayerContainer.Profiles
                .Where(p => !PlayerContainer.IsProfileTaken(p))
                .OrderBy(p => p.IsBot)
                .ThenByDescending(p => p.LastUsed)
                .FirstOrDefault();
            if (freeProfile == null)
            {
                return;
            }

            var card = _joiner.JoinWithoutDevice(freeProfile);
            if (card == null)
            {
                return;
            }

            FocusedCard ??= card;
            _seats[seatIndex] = card;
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

                if (seat.Player.Profile != profile)
                {
                    continue;
                }

                bool heldByController = !seat.IsJoining && seat.Player.DeviceInfo.HasControllerAssigned;
                if (heldByController)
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
            _joiner.DisposePlayer(card.Player);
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
            _savedSeats.Remove(player);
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

        public bool IsLocked(CardModel card) => _isCareer && card.Player.Profile.IsBot;

        public bool AnyEverywhereCardOpen()
        {
            foreach (var card in _seats)
            {
                if (card != null && card.IsExpanded && !IsSittingOut(card) && card.Player.DeviceInfo.HasControllerAssigned)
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
            IsStartingSong = true;
            var players = new List<YargPlayer>(OccupiedCount);
            YargPlayer vocalLeader = null;
            foreach (var card in _seats)
            {
                if (card == null)
                {
                    continue;
                }

                var player = card.Player;
                player.SittingOut = IsSittingOut(card);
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

        public BandStatus GetStatus()
        {
            bool anyReady = false;
            bool allDecided = OccupiedCount > 0;
            bool anyConfirmable = false;
            foreach (var card in _seats)
            {
                if (card == null)
                {
                    continue;
                }

                bool stuckOnNoInstruments = card.Screen == CardScreen.Instrument && !HasPlayableInstrument(card) && !card.IsAtHome;
                bool lockedSittingOut = card.Screen == CardScreen.SittingOut && IsLocked(card);
                if (!stuckOnNoInstruments && !lockedSittingOut)
                {
                    anyConfirmable = true;
                }

                if (IsSittingOut(card))
                {
                    continue;
                }

                if (card.Screen == CardScreen.Main && card.IsReady && CanReadyVocals(card))
                {
                    anyReady = true;
                }
                else
                {
                    allDecided = false;
                }
            }

            return new BandStatus(
                isEveryoneReady: allDecided && anyReady,
                isGreenDisabled: !anyConfirmable);
        }

        private void Open(SessionMode mode)
        {
            _mode = mode;
            IsHidden = false;
            IsStartingSong = false;
            _pendingJoins.Clear();

            var cards = new List<CardModel>(PlayerContainer.Players.Count);
            foreach (var player in PlayerContainer.Players)
            {
                cards.Add(new CardModel(player));
            }

            _seats.Clear();
            ResizeSeats(Math.Max(MIN_SEATS, cards.Count + 1));

            foreach (var card in cards)
            {
                if (_savedSeats.TryGetValue(card.Player, out int savedIndex) && IsEmptySeat(savedIndex))
                {
                    _seats[savedIndex] = card;
                }
            }

            foreach (var card in cards)
            {
                if (!_seats.Contains(card))
                {
                    _seats[_seats.IndexOf(null)] = card;
                }

                InitializeCardForMode(card);
            }

            FocusedCard = NearestCard(0, 1);
            SyncSeating();
        }

        private bool TrySwapProfile(CardModel card, YargProfile profile)
        {
            var holder = _seats.Find(
                seat => seat != null && seat != card && seat.Player.Profile == profile);

            bool swapped;
            if (holder == null)
            {
                swapped = _joiner.TrySwapProfile(card, profile);
            }
            else
            {
                swapped = TryStealProfile(
                    card: card,
                    holder: holder,
                    profile: profile);
            }

            if (swapped)
            {
                return true;
            }

            Unseat(card);
            SyncSeating(SeatingChange.Left);
            return false;
        }

        private bool TryStealProfile(CardModel card, CardModel holder, YargProfile profile)
        {
            var previousProfile = card.Player.Profile;
            var cardLiveDevice = _joiner.LiveDevice(card);
            var holderLiveDevice = _joiner.LiveDevice(holder);
            bool holderStaysSeated = !holder.Player.Profile.IsBot && !holder.Player.IsReplay;

            _joiner.DisposePlayer(holder.Player);
            _joiner.DisposePlayer(card.Player);

            var cardJoinDevice = cardLiveDevice ?? card.JoinDevice;
            bool swapped = _joiner.TryAttachJoin(
                card: card,
                profile: profile,
                live: cardLiveDevice,
                joinDevice: cardJoinDevice);

            if (holderStaysSeated)
            {
                RejoinHolder(holder, previousProfile, holderLiveDevice);
            }
            else
            {
                Unseat(holder);
            }

            return swapped;
        }

        private void RejoinHolder(CardModel holder, YargProfile previousProfile, InputDevice holderLiveDevice)
        {
            var holderJoinDevice = holderLiveDevice ?? holder.JoinDevice;
            if (_joiner.TryAttachJoin(
                    card: holder,
                    profile: previousProfile,
                    live: holderLiveDevice,
                    joinDevice: holderJoinDevice))
            {
                CardChanged?.Invoke(holder);
            }
            else
            {
                Unseat(holder);
            }
        }

        private void SyncSeating(SeatingChange change = SeatingChange.None)
        {
            if (!IsOpen)
            {
                return;
            }

            var playerOrder = new List<YargPlayer>(OccupiedCount);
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
            ResizeSeats(Math.Max(MIN_SEATS, OccupiedCount + (anyJoining ? 0 : 1)));

            _savedSeats.Clear();
            for (int i = 0; i < _seats.Count; i++)
            {
                if (_seats[i] != null)
                {
                    _savedSeats[_seats[i].Player] = i;
                }
            }

            SeatingChanged?.Invoke(change);
            if (_mode == SessionMode.DifficultySelect && change != SeatingChange.None)
            {
                RefreshVocalCards(null);
            }
            BandStatusChanged?.Invoke();
        }

        private bool IsEmptySeat(int seatIndex) => seatIndex >= 0 && seatIndex < _seats.Count && _seats[seatIndex] == null;

        public bool IsSpareSeat(int seatIndex) => _seats.Count > MIN_SEATS && IsEmptySeat(seatIndex);

        private CardModel NearestCard(int startIndex, int step)
        {
            for (int i = startIndex; i >= 0 && i < _seats.Count; i += step)
            {
                if (_seats[i] != null)
                {
                    return _seats[i];
                }
            }

            return null;
        }

        private void AddSeat(CardModel card)
        {
            FocusedCard ??= card;
            int empty = _seats.IndexOf(null);
            if (empty >= 0)
            {
                _seats[empty] = card;
            }
            else
            {
                _seats.Add(card);
            }
        }

        private void ResizeSeats(int seatCount)
        {
            while (_seats.Count > seatCount)
            {
                int lastEmpty = _seats.LastIndexOf(null);
                if (lastEmpty < 0)
                {
                    break;
                }

                _seats.RemoveAt(lastEmpty);
            }

            while (_seats.Count < seatCount)
            {
                _seats.Add(null);
            }

            MoveSparesToEnd();
        }

        private void MoveSparesToEnd()
        {
            if (_seats.Count <= MIN_SEATS)
            {
                return;
            }

            int spareCount = _seats.RemoveAll(card => card == null);
            for (int i = 0; i < spareCount; i++)
            {
                _seats.Add(null);
            }
        }

        private bool IsSittingOut(CardModel card)
        {
            return card.Screen == CardScreen.SittingOut ||
                (card.Screen == CardScreen.Instrument && !HasPlayableInstrument(card)) ||
                (!IsEverywhere && card.Screen == CardScreen.Main && !HasPickableInstrument(card));
        }

        private bool HasPickableInstrument(CardModel card) =>
            HasAnyInstrument(card, canGetMicrophone: CanGetMicrophone(card));

        private bool HasPlayableInstrument(CardModel card) =>
            HasAnyInstrument(card, canGetMicrophone: false);

        private bool HasAnyInstrument(CardModel card, bool canGetMicrophone)
        {
            foreach (var instrument in _instruments)
            {
                if (CanPickInstrument(
                        card: card,
                        instrument: instrument,
                        canGetMicrophone: canGetMicrophone))
                {
                    return true;
                }
            }

            return false;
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
            if (HasPickableInstrument(card))
            {
                card.Reset(CardReadiness.Open, CardPhase.PickingInstrument);
                return;
            }

            CollectOptionsAndPlay(card);
        }

        private void Unseat(CardModel card)
        {
            int index = _seats.IndexOf(card);
            if (index >= 0)
            {
                if (card == FocusedCard)
                {
                    FocusedCard = NearestCard(index + 1, 1) ?? NearestCard(index - 1, -1);
                }

                _seats[index] = null;
            }
        }

        private void CollectOptions(CardModel card)
        {
            var profile = card.Player.Profile;
            card.ExcusableModifiers = PlayerSelectionRules.CollectPossibleModifiers(profile, card.Modifiers);
            PlayerSelectionRules.CollectPossibleDifficulties(profile, _songs, card.Difficulties);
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
                if (!_instruments.Contains(candidate) || !CanPickInstrument(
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
            return card.JoinDevice == null && !player.Profile.IsBot && !player.DeviceInfo.HasControllerAssigned;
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
