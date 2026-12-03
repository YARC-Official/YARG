using System;
using System.Collections.Generic;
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
    /// <summary>
    /// What changed the seated cards, so views know how to animate the new layout.
    /// </summary>
    internal enum SeatingChange
    {
        /// <summary>Nobody joined, left, or moved, such as a focus, ready, or submenu change.</summary>
        None,
        /// <summary>A player joined from a join slot.</summary>
        Joined,
        /// <summary>A player added outside the overshell was seated.</summary>
        Added,
        /// <summary>A player left or cancelled their join.</summary>
        Left,
        /// <summary>A card swapped places with its neighbour.</summary>
        Moved,
        /// <summary>A card switched to another profile.</summary>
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
    /// Owns who is in the overshell and the rules for joining, leaving, readying up, and picking instruments.
    /// Views react to <see cref="SeatingChanged"/> and each card's rebuild requests. Device presses are queued
    /// and joined on the next <see cref="StartPendingJoins"/> rather than inside the input callback.
    /// <see cref="ProfilePickerCard"/> is the profile picker shown in an empty seat when every free profile is in
    /// use; joins are blocked while it is open. The everywhere overshell never starts a song.
    /// </summary>
    internal sealed class OvershellSession
    {
        public const int MAX_PLAYERS = HighwayCameraRendering.MAX_MATRICES;

        private enum SessionMode
        {
            Closed,
            DifficultySelect,
            Everywhere,
        }

        private readonly PlayerJoiner _joiner = new();
        private readonly Seating _seating = new();
        private readonly List<InputDevice> _pendingJoins = new();
        private readonly List<Instrument> _instruments = new();
        private readonly List<GameMode> _modeBuffer = new();
        private readonly List<Instrument> _otherInstrumentBuffer = new();

        private SessionMode _mode;
        private Func<bool> _canEngage;
        private IReadOnlyList<SongEntry> _songs;
        private bool _isCareer;

        public IReadOnlyList<CardModel> Seats => _seating.Seats;
        public IReadOnlyList<Instrument> Instruments => _instruments;
        public SongEntry CurrentSong { get; private set; }
        public CardModel ProfilePickerCard { get; private set; }
        public int MaxHarmonyPartCount { get; private set; }
        public bool IsStartingSong { get; private set; }

        public bool IsOpen => _mode != SessionMode.Closed;
        public bool IsEverywhere => _mode == SessionMode.Everywhere;
        public bool IsHidden { get; private set; }

        public bool IsFull => PlayerContainer.Players.Count >= MAX_PLAYERS;
        public bool CanEngage => _canEngage != null && _canEngage();

        public bool CanClickCards
        {
            get
            {
                if (IsStartingSong || IsDialogShowing)
                {
                    return false;
                }

                bool isEverywhereEngaged = !IsHidden && CanEngage;
                return !IsEverywhere || isEverywhereEngaged;
            }
        }

        public CardModel FocusedCard => _seating.FocusedCard;

        private bool IsJoinBlocked => !CanClickCards || IsFull || ProfilePickerCard != null;
        private static bool IsDialogShowing => DialogManager.Instance.IsDialogShowing;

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

            _seating.SeatCards(cards);
            foreach (var card in cards)
            {
                InitializeCardForMode(card);
            }

            SyncSeating();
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
            _seating.Clear();
        }

        public bool SetHidden(bool hidden)
        {
            bool isUnchanged = hidden == IsHidden;
            if (!IsEverywhere || isUnchanged)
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
            bool cancelledAnyJoin = CancelOrCollapseExpandedCards();
            var change = cancelledAnyJoin ? SeatingChange.Left : SeatingChange.None;
            SyncSeating(change);
            return true;
        }

        public string GetInstrumentBlocker(CardModel card, Instrument instrument, out GameMode mode)
        {
            _otherInstrumentBuffer.Clear();
            foreach (var otherCard in _seating.Seats)
            {
                bool isOtherCard = otherCard != null && otherCard != card;
                if (isOtherCard && otherCard.HasChosenInstrument)
                {
                    _otherInstrumentBuffer.Add(otherCard.Player.Profile.CurrentInstrument);
                }
            }

            return PlayerSelectionRules.GetInstrumentBlocker(CurrentSong, card.Player,
                instrument, _otherInstrumentBuffer, out mode, _modeBuffer);
        }

        public bool CloseToCollapsed(CardModel card)
        {
            bool canClose = IsEverywhere && card.IsExpanded;
            if (!canClose)
            {
                return false;
            }

            ResetForEverywhere(card);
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

            card.Unready();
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
            card.Unready();
            card.MissingDevice = MissingDevice.None;
            SetRootScreen(card, CardScreen.Main);
            return true;
        }

        public void ConfirmDifficulty(CardModel card, Difficulty difficulty)
        {
            var profile = card.Player.Profile;
            profile.CurrentDifficulty = difficulty;
            profile.DifficultyFallback = difficulty;
            SetRootScreen(card, CardScreen.Main);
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
            bool canQueue = !IsJoinBlocked && !_pendingJoins.Contains(device);
            if (canQueue)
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

                if (TryStartJoinWithDevice(device))
                {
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
            if (!_seating.Focus(card))
            {
                return false;
            }

            SyncSeating();
            return true;
        }

        public bool MoveFocus(int direction)
        {
            if (!_seating.MoveFocus(direction))
            {
                return false;
            }

            SyncSeating();
            return true;
        }

        public bool CanMoveCard(CardModel card, int direction)
        {
            return _seating.CanMove(card, direction);
        }

        public bool MoveCard(CardModel card, int direction)
        {
            if (!_seating.CanMove(card, direction))
            {
                return false;
            }

            _seating.Move(card, direction);
            SyncSeating(SeatingChange.Moved);
            PlayerContainer.SaveProfiles();

            foreach (var otherCard in _seating.Seats)
            {
                bool isOtherCard = otherCard != null && otherCard != card;
                if (isOtherCard && otherCard.Screen == CardScreen.Position)
                {
                    otherCard.RequestRebuild();
                }
            }

            return true;
        }

        public bool TryStartJoinWithoutDevice(int seatIndex, out bool needsProfilePicker)
        {
            needsProfilePicker = false;

            bool canJoin = !IsJoinBlocked && _seating.IsEmptySeat(seatIndex);
            if (!canJoin)
            {
                return false;
            }

            var profile = PlayerJoiner.FindAvailableProfile();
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

            var card = CreateJoiningCard(player);
            _seating.Insert(card, seatIndex);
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

            bool canJoin = !IsJoinBlocked && _seating.IsEmptySeat(seatIndex);
            if (!canJoin || !_joiner.TryAttachWithoutDevice(profile, out var player))
            {
                SyncSeating();
                return false;
            }

            var card = CreateCard(player);
            _seating.Insert(card, seatIndex);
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
                if (_joiner.IsTemporaryProfile(profile))
                {
                    continue;
                }

                var destination = profile.IsBot ? bots : people;
                destination.Add(profile);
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
            ReleasePlayer(card);
            RemoveCard(card);
        }

        public void AddExternalPlayer(YargPlayer player)
        {
            bool isAlreadySeated = FindCard(player) != null;
            if (_joiner.IsSuppressingPlayerEvents || isAlreadySeated)
            {
                return;
            }

            var card = CreateCard(player);
            _seating.Add(card);
            SyncSeating(SeatingChange.Added);
        }

        public void RemoveExternalPlayer(YargPlayer player)
        {
            _seating.ForgetSeat(player);
            if (_joiner.IsSuppressingPlayerEvents)
            {
                return;
            }

            var removed = FindCard(player);
            if (removed != null)
            {
                RemoveCard(removed);
            }
        }

        public bool AnyEverywhereCardOpen()
        {
            foreach (var card in _seating.Seats)
            {
                bool isOpenCard = card != null && card.IsExpanded;
                if (!isOpenCard)
                {
                    continue;
                }

                if (IsSittingOut(card))
                {
                    continue;
                }

                if (card.Player.DeviceInfo.HasControllerAssigned)
                {
                    return true;
                }
            }

            return false;
        }

        public CardModel CardFor(YargPlayer player)
        {
            return player == null ? FocusedCard : FindCard(player);
        }

        public CardModel FindCard(YargPlayer player)
        {
            return _seating.Find(player);
        }

        public void MarkStartingSong()
        {
            IsStartingSong = true;
            var players = new List<YargPlayer>(_seating.OccupiedCount);
            YargPlayer vocalLeader = null;
            foreach (var card in _seating.Seats)
            {
                if (card == null)
                {
                    continue;
                }

                var player = card.Player;
                player.SittingOut = IsSittingOut(card);
                players.Add(player);
                bool isActiveVocalist = !player.SittingOut && player.Profile.GameMode == GameMode.Vocals;
                if (vocalLeader == null && isActiveVocalist)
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

            int readyPlayerCount = 0;
            bool allDecided = _seating.OccupiedCount > 0;
            bool anyConfirmable = false;
            foreach (var card in _seating.Seats)
            {
                if (card == null)
                {
                    continue;
                }

                if (HasAnythingToConfirm(card))
                {
                    anyConfirmable = true;
                }

                if (!IsDecided(card))
                {
                    allDecided = false;
                }
                else if (!IsSittingOut(card))
                {
                    readyPlayerCount++;
                }
            }

            bool isEveryoneReady = allDecided && readyPlayerCount > 0;
            bool isNobodyPlaying = allDecided && readyPlayerCount == 0;
            bool isGreenDisabled = !anyConfirmable;
            return new BandStatus(isEveryoneReady, isNobodyPlaying, isGreenDisabled);
        }

        private bool TrySwitchProfile(CardModel card, YargProfile profile)
        {
            var displacedCard = FindCardByProfile(profile);
            if (displacedCard != null)
            {
                VacateCard(displacedCard);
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
                RemoveCard(card);
                return false;
            }

            card.Player = newPlayer;
            card.RequestRebuild();
            SyncSeating(SeatingChange.ProfileChanged);
            return false;
        }

        private CardModel FindCardByProfile(YargProfile profile)
        {
            foreach (var card in _seating.Seats)
            {
                bool isUsingProfile = card != null && card.Player.Profile == profile;
                if (isUsingProfile)
                {
                    return card;
                }
            }

            return null;
        }

        private void VacateCard(CardModel card)
        {
            bool isBot = card.Player.Profile.IsBot;
            var device = PlayerJoiner.GetPrimaryController(card.Player);
            ReleasePlayer(card);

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

            var playerOrder = new List<YargPlayer>(_seating.OccupiedCount);
            foreach (var card in _seating.Seats)
            {
                if (card != null)
                {
                    playerOrder.Add(card.Player);
                }
            }

            PlayerContainer.SetPlayerOrder(playerOrder);
            _seating.RefreshSeats();
            SeatingChanged?.Invoke(change);
        }

        private bool CancelOrCollapseExpandedCards()
        {
            var cancelledJoins = new List<CardModel>();
            foreach (var card in _seating.Seats)
            {
                if (card == null)
                {
                    continue;
                }

                if (card.IsJoining)
                {
                    cancelledJoins.Add(card);
                }
                else if (card.IsExpanded)
                {
                    ResetForEverywhere(card);
                    card.RequestRebuild();
                }
            }

            foreach (var card in cancelledJoins)
            {
                _joiner.CancelJoin(card.Player);
                Unseat(card);
            }

            return cancelledJoins.Count > 0;
        }

        private bool IsSittingOut(CardModel card)
        {
            bool isInstrumentMissingPlayable = card.Screen == CardScreen.Instrument && !HasPlayableInstrument(card);
            return card.Screen == CardScreen.SittingOut || isInstrumentMissingPlayable;
        }

        private bool IsDecided(CardModel card)
        {
            bool isReadyOnMain = card.Screen == CardScreen.Main && card.IsReady;
            return IsSittingOut(card) || isReadyOnMain;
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

        private bool HasAnythingToConfirm(CardModel card)
        {
            bool isOnNoInstruments = card.Screen == CardScreen.Instrument && !HasPlayableInstrument(card);
            bool isStuckOnNoInstruments = isOnNoInstruments && card.Depth > 0;
            bool isLockedSittingOut = card.Screen == CardScreen.SittingOut && card.IsLocked;
            return !isStuckOnNoInstruments && !isLockedSittingOut;
        }

        private void ResetForEverywhere(CardModel card)
        {
            card.ResetReadiness(CardReadiness.Collapsed);
            card.SetRoot(CardScreen.Main);
        }

        private void InitializeForSong(CardModel card)
        {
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

        private void InitializeCardForMode(CardModel card)
        {
            if (IsEverywhere)
            {
                ResetForEverywhere(card);
            }
            else
            {
                InitializeForSong(card);
            }
        }

        private CardModel CreateCard(YargPlayer player)
        {
            var card = new CardModel { Player = player };
            InitializeCardForMode(card);
            return card;
        }

        private void SetRootScreen(CardModel card, CardScreen screen)
        {
            card.SetRoot(screen);
            ShowChangedScreen(card);
        }

        private void ShowChangedScreen(CardModel card)
        {
            card.ClearManualCollapse();
            card.RequestRebuild();
            SyncSeating();
        }

        private void RemoveCard(CardModel card)
        {
            Unseat(card);
            SyncSeating(SeatingChange.Left);
        }

        private void Unseat(CardModel card)
        {
            _seating.Remove(card);
            _joiner.ForgetJoin(card.Player);
        }

        private void CollectOptions(CardModel card)
        {
            var profile = card.Player.Profile;
            card.ExcusableModifiers = PlayerSelectionRules.CollectPossibleModifiers(profile, card.Modifiers);
            PlayerSelectionRules.CollectPossibleDifficulties(profile, _songs, card.Difficulties);
        }

        private bool TryStartJoinWithDevice(InputDevice device)
        {
            if (PlayerContainer.IsControllerTaken(device))
            {
                return false;
            }

            if (!_joiner.TryJoinWithDevice(device, out var player))
            {
                return false;
            }

            var card = CreateJoiningCard(player);
            _seating.Add(card);
            return true;
        }

        private static CardModel CreateJoiningCard(YargPlayer player)
        {
            var card = new CardModel { Player = player };
            card.SetRoot(CardScreen.ProfilePicker);
            return card;
        }

        private bool TryAutoSelectInstrument(CardModel card)
        {
            var profile = card.Player.Profile;
            foreach (var candidate in new[] { profile.PreferredInstrument, profile.CurrentInstrument })
            {
                if (!_instruments.Contains(candidate))
                {
                    continue;
                }

                if (GetInstrumentBlocker(card, candidate, out var mode) != null)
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

            if (player.IsMissingController)
            {
                return MissingDevice.Controller;
            }

            return MissingDevice.None;
        }

        private static void SyncGameModeToController(YargPlayer player)
        {
            var profile = player.Profile;
            var deviceInfo = player.DeviceInfo;
            if (profile.IsBot || !deviceInfo.HasControllerAssigned)
            {
                return;
            }

            if (deviceInfo.HasGameplayBindingsForMode(profile.GameMode))
            {
                return;
            }

            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                if (mode == GameMode.Vocals)
                {
                    continue;
                }

                if (deviceInfo.HasGameplayBindingsForMode(mode))
                {
                    SetGameMode(player, mode);
                    ProfileSettingsCatalog.ApplyGameModeDefaults(profile, mode);
                    FiltersMenu.ResetIntensityFiltersForProfile(profile);
                    return;
                }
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
