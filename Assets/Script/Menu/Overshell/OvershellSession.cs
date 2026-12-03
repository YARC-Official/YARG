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

        private SessionMode _mode;
        private IReadOnlyList<SongEntry> _songs;
        private bool _isCareer;

        public IReadOnlyList<CardModel> Seats => _seats;
        public IReadOnlyList<Instrument> Instruments => _instruments;
        public SongEntry CurrentSong { get; private set; }
        public CardModel FocusedCard { get; private set; }
        public int MaxHarmonyPartCount { get; private set; }
        public bool IsStartingSong { get; private set; }
        public bool IsHidden { get; private set; }

        public bool IsOpen => _mode != SessionMode.Closed;
        public bool IsEverywhere => _mode == SessionMode.Everywhere;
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

        public void OpenForSong(List<SongEntry> songs, SongEntry currentSong, bool isCareer)
        {
            _songs = songs;
            CurrentSong = currentSong;
            _isCareer = isCareer;
            MaxHarmonyPartCount = PlayerSelectionRules.GetMaxHarmonyPartCount(currentSong, songs);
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
                else if (TryCollapse(card))
                {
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

        public bool CanPickInstrument(CardModel card, Instrument instrument, out GameMode mode)
        {
            var otherInstruments = new List<Instrument>();
            foreach (var other in _seats)
            {
                if (other != null && other != card && other.HasChosenInstrument)
                {
                    otherInstruments.Add(other.Player.Profile.CurrentInstrument);
                }
            }

            return PlayerSelectionRules.CanPickInstrument(
                song: CurrentSong,
                player: card.Player,
                instrument: instrument,
                otherChosenInstruments: otherInstruments,
                mode: out mode);
        }

        public bool TryExpand(CardModel card)
        {
            if (card.Screen != CardScreen.Main || card.Readiness != CardReadiness.Collapsed)
            {
                return false;
            }

            card.Readiness = CardReadiness.Open;
            return true;
        }

        public bool TryCollapse(CardModel card)
        {
            if (!IsEverywhere || !card.IsExpanded || card.IsJoining)
            {
                return false;
            }

            card.Reset(CardReadiness.Collapsed, CardPhase.Playing);
            return true;
        }

        public void PushScreen(CardModel card, CardScreen screen, string focusKey)
        {
            card.Push(screen, focusKey);
            ShowChangedScreen(card);
        }

        public void PopScreen(CardModel card)
        {
            if (card.Pop())
            {
                ShowChangedScreen(card);
            }
        }

        public void OpenInstrumentPicker(CardModel card)
        {
            if (IsLocked(card))
            {
                return;
            }

            if (card.IsReady)
            {
                card.Readiness = CardReadiness.Open;
            }

            PushScreen(card, CardScreen.Instrument, nameof(CardScreen.Instrument));
        }

        public void PickInstrument(CardModel card, Instrument instrument)
        {
            if (!CanPickInstrument(card, instrument, out var mode))
            {
                card.RequestRebuild();
                return;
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
            card.Reset(CardReadiness.Open, CardPhase.Playing);
            ShowChangedScreen(card);
        }

        public void ConfirmDifficulty(CardModel card, Difficulty difficulty)
        {
            var profile = card.Player.Profile;
            profile.CurrentDifficulty = difficulty;
            profile.DifficultyFallback = difficulty;
            card.ReturnHome();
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
            card.MissingDevice = card.IsReady ? MissingDevice.None : FindMissingDevice(card.Player);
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
                    AddSeat(new CardModel(player, CardPhase.Joining));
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
            SyncSeating();
        }

        public void MoveFocus(int direction)
        {
            var next = NearestCard(_seats.IndexOf(FocusedCard) + direction, direction);
            if (next == null)
            {
                return;
            }

            FocusedCard = next;
            SyncSeating();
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

            foreach (var seat in _seats)
            {
                if (seat?.Screen == CardScreen.Position)
                {
                    seat.RequestRebuild();
                }
            }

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

            bool joined = freeProfile == null
                ? _joiner.TryJoinTemporary(device: null, out var player)
                : _joiner.TryJoinWithoutDevice(freeProfile, out player);
            if (!joined)
            {
                return;
            }

            var card = new CardModel(player, CardPhase.Joining);
            FocusedCard ??= card;
            _seats[seatIndex] = card;
            SyncSeating(SeatingChange.Joined);
        }

        public IEnumerable<YargProfile> ChoosableProfiles =>
            PlayerContainer.Profiles.Where(profile => !_joiner.IsTemporaryProfile(profile));

        public bool ChooseProfile(CardModel card, YargProfile profile)
        {
            if (profile == card.Player.Profile)
            {
                _joiner.ForgetJoin(card.Player);
            }
            else if (!TrySwapProfile(card, profile))
            {
                return false;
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

            var card = new CardModel(player, CardPhase.Playing);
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

                if (card.Screen == CardScreen.Main && card.IsReady)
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
                isNobodyPlaying: allDecided && !anyReady,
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
                cards.Add(new CardModel(player, CardPhase.Joining));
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
            var holder = _seats.Find(seat => seat?.Player.Profile == profile);
            if (holder != null)
            {
                VacateCard(holder);
            }

            if (_joiner.TrySwapJoiningProfile(card.Player, profile, out var player))
            {
                card.Player = player;
                return true;
            }

            Unseat(card);
            SyncSeating(SeatingChange.Left);
            return false;
        }

        private void VacateCard(CardModel card)
        {
            bool isBot = card.Player.Profile.IsBot;
            var controllers = card.Player.DeviceInfo.Controllers;
            var device = controllers.Count > 0 ? controllers[0] : null;
            ReleasePlayer(card);

            if (!isBot && _joiner.TryJoinTemporary(device, out var tempPlayer))
            {
                card.Player = tempPlayer;
                card.Reset(CardReadiness.Open, CardPhase.Joining);
                card.RequestRebuild();
                return;
            }

            Unseat(card);
        }

        private void ReleasePlayer(CardModel card)
        {
            if (card.IsJoining)
            {
                _joiner.CancelJoin(card.Player);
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
                if (CanPickInstrument(card, instrument, out _))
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
                CollectOptions(card);
                card.Reset(CardReadiness.Open, CardPhase.Playing);
                return;
            }

            card.Reset(CardReadiness.Open, CardPhase.PickingInstrument);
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
                if (!_instruments.Contains(candidate) || !CanPickInstrument(card, candidate, out var mode))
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

        private static MissingDevice FindMissingDevice(YargPlayer player)
        {
            if (player.IsMissingMicrophone)
            {
                return MissingDevice.Microphone;
            }

            return player.IsMissingController ? MissingDevice.Controller : MissingDevice.None;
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
