using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Song;
using YARG.Gameplay.Visuals;
using YARG.Input.Bindings;
using YARG.Menu.DifficultySelect;
using YARG.Menu.Filters;
using YARG.Menu.Persistent;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    internal enum CardScreen
    {
        ProfilePicker,
        BotPicker,
        Main,
        Difficulty,
        Instrument,
        Adjustments,
        Modifiers,
        Accessibility,
        OpenLane,
        SittingOut,
        Position,
        Settings,
        SettingOptions,
    }

    internal enum MissingDevice
    {
        None,
        Microphone,
        Controller,
    }

    internal enum CardReadiness
    {
        Open,
        Collapsed,
        Ready,
    }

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
    /// A selectable choice in a band card's generic setting-options submenu.
    /// </summary>
    internal readonly struct SettingOption
    {
        public readonly string Label;
        public readonly bool IsCurrent;
        public readonly Action Pick;

        public SettingOption(string label, bool isCurrent, Action pick)
        {
            Label = label;
            IsCurrent = isCurrent;
            Pick = pick;
        }
    }

    /// <summary>
    /// Whether the band can start the song, and what the footer and Confirm prompt show.
    /// </summary>
    internal readonly struct BandStatus
    {
        public readonly bool IsEveryoneReady;
        public readonly bool IsNobodyPlaying;
        public readonly bool IsGreenDisabled;

        public BandStatus(bool isEveryoneReady, bool isNobodyPlaying, bool isGreenDisabled)
        {
            IsEveryoneReady = isEveryoneReady;
            IsNobodyPlaying = isNobodyPlaying;
            IsGreenDisabled = isGreenDisabled;
        }
    }

    /// <summary>
    /// Per-card state: player, readiness, screen history stack, and song option caches.
    /// </summary>
    internal sealed class CardModel
    {
        private readonly struct ScreenEntry
        {
            public readonly CardScreen Screen;
            public readonly string FocusKey;
            public readonly string SettingTitle;
            public readonly List<SettingOption> SettingOptions;

            public ScreenEntry(CardScreen screen, string focusKey, string settingTitle,
                List<SettingOption> settingOptions)
            {
                Screen = screen;
                FocusKey = focusKey;
                SettingTitle = settingTitle;
                SettingOptions = settingOptions;
            }
        }

        private readonly Stack<ScreenEntry> _history = new();
        private ScreenEntry _current;

        public YargPlayer Player { get; set; }
        public CardReadiness Readiness { get; set; }
        public bool IsLocked { get; set; }
        public MissingDevice MissingDevice { get; set; }
        public List<Modifier> Modifiers { get; } = new();
        public Modifier ExcusableModifiers { get; set; }
        public List<Difficulty> Difficulties { get; } = new();

        public CardScreen Screen => _current.Screen;
        public int Depth => _history.Count;
        public string SettingTitle => _current.SettingTitle;
        public List<SettingOption> SettingOptions => _current.SettingOptions;
        public string RestoreFocusKey => _current.FocusKey;

        public bool IsJoining => Screen == CardScreen.ProfilePicker && Depth == 0;
        public bool IsReady => Readiness == CardReadiness.Ready;
        public bool IsCollapsed => Screen == CardScreen.Main && Readiness != CardReadiness.Open;
        public bool IsExpanded => !IsCollapsed;

        public bool IsAtTopLevel => Screen switch
        {
            CardScreen.Main       => !IsReady,
            CardScreen.SittingOut => true,
            CardScreen.Instrument => Depth == 0,
            _                      => false,
        };

        public bool HasChosenInstrument => Screen switch
        {
            CardScreen.ProfilePicker => false,
            CardScreen.BotPicker     => false,
            CardScreen.SittingOut    => false,
            CardScreen.Instrument    => Depth > 0 && _history.Peek().Screen == CardScreen.Main,
            _                         => true,
        };

        public event Action RebuildRequested;

        public void RequestRebuild() => RebuildRequested?.Invoke();

        public void ResetReadiness(CardReadiness readiness)
        {
            Readiness = readiness;
            MissingDevice = MissingDevice.None;
            IsLocked = false;
        }

        public void SetRoot(CardScreen screen)
        {
            _history.Clear();
            _current = new ScreenEntry(screen, null, null, null);
        }

        public void Push(CardScreen screen, string focusKey, string settingTitle,
            List<SettingOption> settingOptions)
        {
            _history.Push(new ScreenEntry(_current.Screen, focusKey, _current.SettingTitle, _current.SettingOptions));
            _current = new ScreenEntry(screen, null, settingTitle, settingOptions);
        }

        public bool Pop()
        {
            if (_history.Count == 0)
            {
                return false;
            }

            _current = _history.Pop();
            return true;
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
        private readonly List<CardModel> _seats = new();
        private readonly List<InputDevice> _pendingJoins = new();
        private readonly List<Instrument> _instruments = new();
        private readonly List<GameMode> _modeBuffer = new();
        private readonly List<Instrument> _otherInstrumentBuffer = new();

        private SessionMode _mode;
        private Func<bool> _canEngage;
        private IReadOnlyList<SongEntry> _songs;
        private bool _isCareer;

        public IReadOnlyList<CardModel> Seats => _seats;
        public IReadOnlyList<Instrument> Instruments => _instruments;
        public SongEntry CurrentSong { get; private set; }
        public CardModel ProfilePickerCard { get; private set; }
        public CardModel FocusedCard { get; private set; }
        public int MaxHarmonyPartCount { get; private set; }
        public bool IsStartingSong { get; private set; }
        public bool IsHidden { get; private set; }

        public bool IsOpen => _mode != SessionMode.Closed;
        public bool IsEverywhere => _mode == SessionMode.Everywhere;
        public bool IsFull => PlayerContainer.Players.Count >= MAX_PLAYERS;
        public bool CanEngage => _canEngage != null && _canEngage();

        public bool CanClickCards => !IsStartingSong && !DialogManager.Instance.IsDialogShowing &&
            (!IsEverywhere || (!IsHidden && CanEngage));

        private bool IsJoinBlocked => !CanClickCards || IsFull || ProfilePickerCard != null;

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

        public void OpenForSong(List<SongEntry> songs, SongEntry currentSong, bool isCareer)
        {
            _songs = songs;
            CurrentSong = currentSong;
            _isCareer = isCareer;
            _canEngage = null;
            MaxHarmonyPartCount = PlayerSelectionRules.GetMaxHarmonyPartCount(currentSong, songs);
            PlayerSelectionRules.CollectSongInstruments(currentSong, songs, _instruments);
            Open(SessionMode.DifficultySelect);
        }

        public void OpenEverywhere(Func<bool> canEngage)
        {
            _songs = null;
            CurrentSong = null;
            _isCareer = false;
            _canEngage = canEngage;
            Open(SessionMode.Everywhere);
        }

        public void Close()
        {
            if (!IsOpen)
            {
                return;
            }

            _mode = SessionMode.Closed;
            ProfilePickerCard = null;
            _pendingJoins.Clear();
            _joiner.CancelAll();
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

            ProfilePickerCard = null;
            _pendingJoins.Clear();
            var cancelled = new List<CardModel>();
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
                    card.ResetReadiness(CardReadiness.Collapsed);
                    card.SetRoot(CardScreen.Main);
                    card.RequestRebuild();
                }
            }

            foreach (var card in cancelled)
            {
                _joiner.CancelJoin(card.Player);
                Unseat(card);
            }

            SyncSeating(cancelled.Count > 0 ? SeatingChange.Left : SeatingChange.None);
            return true;
        }

        public string GetInstrumentBlocker(CardModel card, Instrument instrument, out GameMode mode)
        {
            _otherInstrumentBuffer.Clear();
            foreach (var other in _seats)
            {
                if (other != null && other != card && other.HasChosenInstrument)
                {
                    _otherInstrumentBuffer.Add(other.Player.Profile.CurrentInstrument);
                }
            }

            return PlayerSelectionRules.GetInstrumentBlocker(CurrentSong, card.Player,
                instrument, _otherInstrumentBuffer, out mode, _modeBuffer);
        }

        public bool CloseToCollapsed(CardModel card)
        {
            if (!IsEverywhere || !card.IsExpanded)
            {
                return false;
            }

            card.ResetReadiness(CardReadiness.Collapsed);
            card.SetRoot(CardScreen.Main);
            return true;
        }

        public void PushScreen(CardModel card, CardScreen screen, string focusKey = null,
            string settingTitle = null, List<SettingOption> settingOptions = null)
        {
            card.Push(screen, focusKey, settingTitle, settingOptions);
            ShowChangedScreen(card);
        }

        public bool PopScreen(CardModel card)
        {
            if (!card.Pop())
            {
                return false;
            }

            ShowChangedScreen(card);
            return true;
        }

        public void OpenInstrumentPicker(CardModel card)
        {
            if (card.IsLocked)
            {
                return;
            }

            if (card.IsReady)
            {
                card.Readiness = CardReadiness.Open;
            }

            PushScreen(card, CardScreen.Instrument, nameof(CardScreen.Instrument));
        }

        public bool PickInstrument(CardModel card, Instrument instrument)
        {
            if (GetInstrumentBlocker(card, instrument, out var mode) != null)
            {
                card.RequestRebuild();
                return false;
            }

            var profile = card.Player.Profile;
            bool sameMode = profile.GameMode == mode;
            SetGameMode(card.Player, mode);
            if (!ProfileSettingsCatalog.IsEngineAllowed(mode, profile.EnginePreset))
            {
                profile.EnginePreset = EnginePreset.Default.Id;
            }

            PlayerSelectionRules.PickInstrument(profile, instrument, _instruments, MaxHarmonyPartCount);
            FiltersMenu.ResetIntensityFiltersForProfile(profile);
            if (sameMode)
            {
                PlayerContainer.NotifyProfileChanged(profile);
            }

            CollectOptions(card);
            card.Readiness = CardReadiness.Open;
            card.MissingDevice = MissingDevice.None;
            card.SetRoot(CardScreen.Main);
            ShowChangedScreen(card);
            return true;
        }

        public void ConfirmDifficulty(CardModel card, Difficulty difficulty)
        {
            var profile = card.Player.Profile;
            profile.CurrentDifficulty = difficulty;
            profile.DifficultyFallback = difficulty;
            card.SetRoot(CardScreen.Main);
            ShowChangedScreen(card);
        }

        public void CycleHarmonyPart(CardModel card)
        {
            var profile = card.Player.Profile;
            profile.HarmonyIndex = (byte) ((profile.HarmonyIndex + 1) % MaxHarmonyPartCount);
            card.RequestRebuild();
        }

        public void ChangeInputMode(CardModel card, GameMode mode)
        {
            var profile = card.Player.Profile;
            if (profile.GameMode == mode)
            {
                return;
            }

            SetGameMode(card.Player, mode);
            ProfileSettingsCatalog.ApplyGameModeDefaults(profile, mode);
            if (!IsEverywhere)
            {
                TryAutoSelectInstrument(card);
                CollectOptions(card);
            }

            FiltersMenu.ResetIntensityFiltersForProfile(profile);
        }

        public bool ToggleReady(CardModel card)
        {
            card.MissingDevice = card.IsReady
                ? MissingDevice.None
                : card.Player.IsMissingMicrophone ? MissingDevice.Microphone
                : card.Player.IsMissingController ? MissingDevice.Controller : MissingDevice.None;

            if (card.MissingDevice != MissingDevice.None)
            {
                card.RequestRebuild();
                return false;
            }

            card.Readiness = card.IsReady ? CardReadiness.Open : CardReadiness.Ready;
            SyncSeating();
            return true;
        }

        public void QueuePendingJoin(InputDevice device)
        {
            if (!IsJoinBlocked && !_pendingJoins.Contains(device))
            {
                _pendingJoins.Add(device);
            }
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

                if (!PlayerContainer.IsControllerTaken(device) && _joiner.TryJoinWithDevice(device, out var player))
                {
                    var card = new CardModel { Player = player };
                    card.SetRoot(CardScreen.ProfilePicker);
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

        public bool FocusCard(CardModel card)
        {
            if (card == FocusedCard || !_seats.Contains(card))
            {
                return false;
            }

            FocusedCard = card;
            SyncSeating();
            return true;
        }

        public bool MoveFocus(int direction)
        {
            var next = NearestCard(_seats.IndexOf(FocusedCard) + direction, direction);
            if (next == null)
            {
                return false;
            }

            FocusedCard = next;
            SyncSeating();
            return true;
        }

        public bool CanMoveCard(CardModel card, int direction)
        {
            int index = _seats.IndexOf(card);
            return index >= 0 && index + direction >= 0 && index + direction < _seats.Count;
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
            PlayerContainer.SaveProfiles();

            foreach (var other in _seats)
            {
                if (other != null && other != card && other.Screen == CardScreen.Position)
                {
                    other.RequestRebuild();
                }
            }

            return true;
        }

        public bool TryStartJoinWithoutDevice(int seatIndex, out bool needsProfilePicker)
        {
            needsProfilePicker = false;
            if (IsJoinBlocked || !IsEmptySeat(seatIndex))
            {
                return false;
            }

            var profile = PlayerContainer.Profiles
                .Where(p => !PlayerContainer.IsProfileTaken(p))
                .OrderBy(p => p.IsBot)
                .ThenByDescending(p => p.LastUsed)
                .FirstOrDefault();

            if (profile == null)
            {
                ProfilePickerCard = new CardModel();
                ProfilePickerCard.SetRoot(CardScreen.ProfilePicker);
                needsProfilePicker = true;
                return false;
            }

            if (!_joiner.TryJoinWithoutDevice(profile, out var player))
            {
                return false;
            }

            var card = new CardModel { Player = player };
            card.SetRoot(CardScreen.ProfilePicker);
            InsertCard(card, seatIndex);
            SyncSeating(SeatingChange.Joined);
            return true;
        }

        public void CloseProfilePicker()
        {
            if (ProfilePickerCard == null)
            {
                return;
            }

            ProfilePickerCard = null;
            SyncSeating();
        }

        public bool TryJoinWithChosenProfile(int seatIndex, YargProfile profile)
        {
            ProfilePickerCard = null;
            if (IsJoinBlocked || !IsEmptySeat(seatIndex) || !_joiner.TryAttachWithoutDevice(profile, out var player))
            {
                SyncSeating();
                return false;
            }

            var card = new CardModel { Player = player };
            InitializeCardForMode(card);
            InsertCard(card, seatIndex);
            SyncSeating(SeatingChange.Joined);
            PlayerContainer.SaveProfiles();
            BindingsContainer.SaveBindings();
            return true;
        }

        public void CollectChoosableProfiles(List<YargProfile> people, List<YargProfile> bots)
        {
            people.Clear();
            bots.Clear();
            foreach (var profile in PlayerContainer.Profiles)
            {
                if (!_joiner.IsTemporaryProfile(profile))
                {
                    (profile.IsBot ? bots : people).Add(profile);
                }
            }
        }

        public bool ChooseJoinProfile(CardModel card, YargProfile profile)
        {
            bool wasJoining = card.IsJoining;
            bool isSameProfile = profile == card.Player.Profile;
            if (isSameProfile && !wasJoining)
            {
                return PopScreen(card);
            }

            if (!isSameProfile && !TrySwitchProfile(card, profile))
            {
                return false;
            }

            if (wasJoining)
            {
                _joiner.ForgetJoin(card.Player);
            }

            SyncGameModeToController(card.Player);
            InitializeCardForMode(card);
            SyncSeating(SeatingChange.ProfileChanged);
            PlayerContainer.SaveProfiles();
            BindingsContainer.SaveBindings();
            return true;
        }

        public void Disconnect(CardModel card)
        {
            if (card.IsJoining)
            {
                _joiner.CancelJoin(card.Player);
            }
            else
            {
                _joiner.DisposePlayer(card.Player);
            }

            Unseat(card);
            SyncSeating(SeatingChange.Left);
        }

        public void AddExternalPlayer(YargPlayer player)
        {
            if (_joiner.IsSuppressingPlayerEvents || FindCard(player) != null)
            {
                return;
            }

            var card = new CardModel { Player = player };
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
                if (vocalLeader == null && !player.SittingOut && player.Profile.GameMode == GameMode.Vocals)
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
            if (IsEverywhere)
            {
                return default;
            }

            int readyCount = 0;
            bool allDecided = OccupiedCount > 0;
            bool anyConfirmable = false;
            foreach (var card in _seats)
            {
                if (card == null)
                {
                    continue;
                }

                bool stuckOnNoInstruments = card.Screen == CardScreen.Instrument && !HasPlayableInstrument(card) && card.Depth > 0;
                bool lockedSittingOut = card.Screen == CardScreen.SittingOut && card.IsLocked;
                if (!stuckOnNoInstruments && !lockedSittingOut)
                {
                    anyConfirmable = true;
                }

                if (!IsSittingOut(card) && !(card.Screen == CardScreen.Main && card.IsReady))
                {
                    allDecided = false;
                }
                else if (!IsSittingOut(card))
                {
                    readyCount++;
                }
            }

            return new BandStatus(allDecided && readyCount > 0, allDecided && readyCount == 0, !anyConfirmable);
        }

        private void Open(SessionMode mode)
        {
            _mode = mode;
            IsHidden = false;
            IsStartingSong = false;
            ProfilePickerCard = null;
            _pendingJoins.Clear();

            var cards = new List<CardModel>(PlayerContainer.Players.Count);
            foreach (var player in PlayerContainer.Players)
            {
                cards.Add(new CardModel { Player = player });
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

        private bool TrySwitchProfile(CardModel card, YargProfile profile)
        {
            foreach (var seat in _seats)
            {
                if (seat != null && seat.Player.Profile == profile)
                {
                    VacateCard(seat);
                    break;
                }
            }

            var oldPlayer = card.Player;
            bool attached = card.IsJoining
                ? _joiner.TrySwapJoiningProfile(oldPlayer, profile, out var newPlayer)
                : _joiner.TrySwapSeatedProfile(oldPlayer, profile, out newPlayer);
            if (attached)
            {
                card.Player = newPlayer;
                return true;
            }

            if (newPlayer == null)
            {
                Unseat(card);
                SyncSeating(SeatingChange.Left);
                return false;
            }

            card.Player = newPlayer;
            card.RequestRebuild();
            SyncSeating(SeatingChange.ProfileChanged);
            return false;
        }

        private void VacateCard(CardModel card)
        {
            bool isBot = card.Player.Profile.IsBot;
            var device = PlayerJoiner.GetPrimaryController(card.Player);
            if (card.IsJoining)
            {
                _joiner.CancelJoin(card.Player);
            }
            else
            {
                _joiner.DisposePlayer(card.Player);
            }

            if (!isBot && _joiner.TryJoinTemporary(device, out var tempPlayer))
            {
                card.Player = tempPlayer;
                card.ResetReadiness(CardReadiness.Open);
                card.SetRoot(CardScreen.ProfilePicker);
                card.RequestRebuild();
                return;
            }

            Unseat(card);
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
        }

        private bool IsEmptySeat(int seatIndex) => seatIndex >= 0 && seatIndex < _seats.Count && _seats[seatIndex] == null;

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

        private void InsertCard(CardModel card, int seatIndex)
        {
            if (!IsEmptySeat(seatIndex))
            {
                AddSeat(card);
                return;
            }

            FocusedCard ??= card;
            _seats[seatIndex] = card;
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
        }

        private bool IsSittingOut(CardModel card)
        {
            return card.Screen == CardScreen.SittingOut ||
                (card.Screen == CardScreen.Instrument && !HasPlayableInstrument(card));
        }

        private bool HasPlayableInstrument(CardModel card)
        {
            foreach (var instrument in _instruments)
            {
                if (GetInstrumentBlocker(card, instrument, out _) == null)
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
                card.ResetReadiness(CardReadiness.Collapsed);
                card.SetRoot(CardScreen.Main);
                return;
            }

            var profile = card.Player.Profile;
            profile.RestoreSavedModifiers();
            card.ResetReadiness(CardReadiness.Open);

            if (_isCareer && profile.IsBot)
            {
                card.IsLocked = true;
                card.SetRoot(CardScreen.SittingOut);
                return;
            }

            if (TryAutoSelectInstrument(card))
            {
                CollectOptions(card);
                card.SetRoot(CardScreen.Main);
                return;
            }

            card.SetRoot(CardScreen.Instrument);
        }

        private void ShowChangedScreen(CardModel card)
        {
            if (card.Readiness == CardReadiness.Collapsed)
            {
                card.Readiness = CardReadiness.Open;
            }

            card.RequestRebuild();
            SyncSeating();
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

                if (OccupiedCount - 1 < MIN_SEATS)
                {
                    _seats[index] = null;
                }
                else
                {
                    _seats.RemoveAt(index);
                }
            }

            _joiner.ForgetJoin(card.Player);
        }

        private void CollectOptions(CardModel card)
        {
            var profile = card.Player.Profile;
            card.ExcusableModifiers = PlayerSelectionRules.CollectPossibleModifiers(profile, card.Modifiers);
            PlayerSelectionRules.CollectPossibleDifficulties(profile, _songs, card.Difficulties);
        }

        private bool TryAutoSelectInstrument(CardModel card)
        {
            var profile = card.Player.Profile;
            foreach (var candidate in new[] { profile.PreferredInstrument, profile.CurrentInstrument })
            {
                if (!_instruments.Contains(candidate) || GetInstrumentBlocker(card, candidate, out var mode) != null)
                {
                    continue;
                }

                bool modeChanged = profile.GameMode != mode;
                SetGameMode(card.Player, mode);
                profile.CurrentInstrument = candidate;
                profile.ResolveHarmonyIndex(MaxHarmonyPartCount);
                if (modeChanged)
                {
                    FiltersMenu.ResetIntensityFiltersForProfile(profile);
                }

                return true;
            }

            return false;
        }

        private static void SyncGameModeToController(YargPlayer player)
        {
            var profile = player.Profile;
            var deviceInfo = player.DeviceInfo;
            if (profile.IsBot || !deviceInfo.HasControllerAssigned || deviceInfo.HasGameplayBindingsForMode(profile.GameMode))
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

        private static void SetGameMode(YargPlayer player, GameMode mode)
        {
            var profile = player.Profile;
            if (profile.GameMode == mode)
            {
                return;
            }

            profile.GameMode = mode;
            player.DeviceInfo.RefreshGameMode();
            PlayerContainer.NotifyProfileChanged(profile);
        }
    }
}
