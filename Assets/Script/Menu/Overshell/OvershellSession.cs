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
    /// What changed the seated columns, so views know how to animate the new layout.
    /// </summary>
    internal enum ColumnsChange
    {
        /// <summary>Nobody joined, left, or moved, such as a focus, ready, or submenu change.</summary>
        None,
        /// <summary>A player joined from a join slot.</summary>
        Joined,
        /// <summary>A player added outside the overshell was seated.</summary>
        Added,
        /// <summary>A player left or cancelled their join.</summary>
        Left,
        /// <summary>A column swapped places with its neighbour.</summary>
        Moved,
        /// <summary>A column switched to another profile.</summary>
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
    /// Views react to <see cref="ColumnsChanged"/> and each column's rebuild requests. Device presses are queued
    /// and joined on the next <see cref="StartPendingJoins"/> rather than inside the input callback.
    /// <see cref="ProfilePickerColumn"/> is the profile picker shown in an empty slot when every free profile is in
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

        public IReadOnlyList<OvershellColumnModel> Slots => _seating.Slots;
        public IReadOnlyList<Instrument> Instruments => _instruments;
        public SongEntry CurrentSong { get; private set; }
        public OvershellColumnModel ProfilePickerColumn { get; private set; }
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

        public OvershellColumnModel FocusedColumn => _seating.FocusedColumn;

        private bool IsJoinBlocked => !CanClickCards || IsFull || ProfilePickerColumn != null;
        private static bool IsDialogShowing => DialogManager.Instance.IsDialogShowing;

        public event Action<ColumnsChange> ColumnsChanged;

        public void Open(List<SongEntry> songs, SongEntry currentSong, bool isCareer, bool isEverywhere,
            Func<bool> canEngage)
        {
            _songs = songs;
            CurrentSong = currentSong;
            _isCareer = isCareer;
            _mode = isEverywhere ? SessionMode.Everywhere : SessionMode.DifficultySelect;
            _canEngage = canEngage;
            IsHidden = false;
            IsStartingSong = false;
            ProfilePickerColumn = null;
            _pendingJoins.Clear();

            if (!isEverywhere)
            {
                MaxHarmonyPartCount = PlayerSelectionRules.GetMaxHarmonyPartCount(currentSong, _songs);
                PlayerSelectionRules.CollectSongInstruments(currentSong, _songs, _instruments);
            }

            var columns = new List<OvershellColumnModel>(PlayerContainer.Players.Count);
            foreach (var player in PlayerContainer.Players)
            {
                columns.Add(new OvershellColumnModel { Player = player });
            }

            _seating.SeatColumns(columns);
            foreach (var column in columns)
            {
                InitializeColumnForMode(column);
            }

            SyncColumnsAndSlots();
        }

        public void Close()
        {
            if (!IsOpen)
            {
                return;
            }

            _mode = SessionMode.Closed;
            ProfilePickerColumn = null;
            _pendingJoins.Clear();
            _joiner.ReleaseAll();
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

            ProfilePickerColumn = null;
            _pendingJoins.Clear();
            bool cancelledAnyJoin = CancelOrCollapseExpandedColumns();
            var change = cancelledAnyJoin ? ColumnsChange.Left : ColumnsChange.None;
            SyncColumnsAndSlots(change);
            return true;
        }

        public string GetInstrumentBlocker(OvershellColumnModel column, Instrument instrument, out GameMode mode)
        {
            _otherInstrumentBuffer.Clear();
            foreach (var otherColumn in _seating.Slots)
            {
                bool isOtherColumn = otherColumn != null && otherColumn != column;
                if (isOtherColumn && otherColumn.HasChosenInstrument)
                {
                    _otherInstrumentBuffer.Add(otherColumn.Player.Profile.CurrentInstrument);
                }
            }

            return PlayerSelectionRules.GetInstrumentBlocker(CurrentSong, column.Player,
                instrument, _otherInstrumentBuffer, out mode, _modeBuffer);
        }

        public bool CloseToCollapsed(OvershellColumnModel column)
        {
            bool canClose = IsEverywhere && column.IsExpanded;
            if (!canClose)
            {
                return false;
            }

            ResetForEverywhere(column);
            return true;
        }

        public void PushView(OvershellColumnModel column, ColumnState state, string focusKey = null,
            string settingTitle = null, List<SettingOption> settingOptions = null)
        {
            column.Push(state, focusKey, settingTitle, settingOptions);
            ShowChangedScreen(column);
        }

        public bool PopView(OvershellColumnModel column)
        {
            if (!column.Pop())
            {
                return false;
            }

            ShowChangedScreen(column);
            return true;
        }

        public void OpenInstrumentPicker(OvershellColumnModel column, bool canCancel)
        {
            if (column.IsLocked)
            {
                return;
            }

            column.Unready();
            if (canCancel)
            {
                PushView(column, ColumnState.Instrument, nameof(ColumnState.Instrument));
            }
            else
            {
                SetRootState(column, ColumnState.Instrument);
            }
        }

        public bool PickInstrument(OvershellColumnModel column, Instrument instrument)
        {
            if (GetInstrumentBlocker(column, instrument, out var mode) != null)
            {
                column.RequestRebuild();
                return false;
            }

            var profile = column.Player.Profile;
            bool sameMode = profile.GameMode == mode;
            SetGameMode(column.Player, mode);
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

            CollectOptions(column);
            column.Unready();
            column.MissingDevice = MissingDevice.None;
            SetRootState(column, ColumnState.Main);
            return true;
        }

        public void ConfirmDifficulty(OvershellColumnModel column, Difficulty difficulty)
        {
            var profile = column.Player.Profile;
            profile.CurrentDifficulty = difficulty;
            profile.DifficultyFallback = difficulty;
            SetRootState(column, ColumnState.Main);
        }

        public void CycleHarmonyPart(OvershellColumnModel column)
        {
            var profile = column.Player.Profile;
            profile.HarmonyIndex = (byte) ((profile.HarmonyIndex + 1) % MaxHarmonyPartCount);
            column.RequestRebuild();
        }

        public void ChangeInputMode(OvershellColumnModel column, GameMode mode)
        {
            var profile = column.Player.Profile;
            if (profile.GameMode == mode)
            {
                return;
            }

            SetGameMode(column.Player, mode);
            ProfileSettingsCatalog.ApplyGameModeDefaults(profile, mode);
            if (!IsEverywhere)
            {
                TryAutoSelectInstrument(column);
                CollectOptions(column);
            }

            FiltersMenu.ResetIntensityFiltersForProfile(profile);
        }

        public bool ToggleReady(OvershellColumnModel column)
        {
            column.MissingDevice = column.IsReady ? MissingDevice.None : FindMissingDevice(column.Player);
            if (column.MissingDevice != MissingDevice.None)
            {
                column.RequestRebuild();
                return false;
            }

            column.Readiness = column.IsReady ? ColumnReadiness.Open : ColumnReadiness.Ready;
            SyncColumnsAndSlots();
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
                SyncColumnsAndSlots(ColumnsChange.Joined);
            }
        }

        public bool FocusColumn(OvershellColumnModel column)
        {
            if (!_seating.Focus(column))
            {
                return false;
            }

            SyncColumnsAndSlots();
            return true;
        }

        public bool MoveFocus(int direction)
        {
            if (!_seating.MoveFocus(direction))
            {
                return false;
            }

            SyncColumnsAndSlots();
            return true;
        }

        public bool CanMoveColumn(OvershellColumnModel column, int direction)
        {
            return _seating.CanMove(column, direction);
        }

        public bool MoveColumn(OvershellColumnModel column, int direction)
        {
            if (!_seating.CanMove(column, direction))
            {
                return false;
            }

            _seating.Move(column, direction);
            SyncColumnsAndSlots(ColumnsChange.Moved);
            PlayerContainer.SaveProfiles();

            foreach (var otherColumn in _seating.Slots)
            {
                bool isOtherColumn = otherColumn != null && otherColumn != column;
                if (isOtherColumn && otherColumn.State == ColumnState.Position)
                {
                    otherColumn.RequestRebuild();
                }
            }

            return true;
        }

        public bool TryStartJoinWithoutDevice(int slotIndex, out bool needsProfilePicker)
        {
            needsProfilePicker = false;

            bool canJoin = !IsJoinBlocked && _seating.IsEmptySlot(slotIndex);
            if (!canJoin)
            {
                return false;
            }

            var profile = PlayerJoiner.FindAvailableProfile();
            if (profile == null)
            {
                ProfilePickerColumn = new OvershellColumnModel();
                ProfilePickerColumn.SetRoot(ColumnState.ProfilePicker);
                needsProfilePicker = true;
                return false;
            }

            if (!_joiner.TryJoinWithoutDevice(profile, out var player))
            {
                return false;
            }

            InsertJoiningColumn(player, slotIndex);
            SyncColumnsAndSlots(ColumnsChange.Joined);
            return true;
        }

        public void CloseProfilePicker()
        {
            if (ProfilePickerColumn == null)
            {
                return;
            }

            ProfilePickerColumn = null;
            SyncColumnsAndSlots();
        }

        public bool TryJoinWithChosenProfile(int slotIndex, YargProfile profile)
        {
            ProfilePickerColumn = null;

            bool canJoin = !IsJoinBlocked && _seating.IsEmptySlot(slotIndex);
            if (!canJoin || !_joiner.TryAttachWithoutDevice(profile, out var player))
            {
                SyncColumnsAndSlots();
                return false;
            }

            var column = CreateColumn(player);
            _seating.Insert(column, slotIndex);
            SyncColumnsAndSlots(ColumnsChange.Joined);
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

        public bool ChooseJoinProfile(OvershellColumnModel column, YargProfile profile)
        {
            bool wasJoining = column.IsJoining;
            bool isSameProfile = profile == column.Player.Profile;
            if (isSameProfile && !wasJoining)
            {
                return PopView(column);
            }

            if (!isSameProfile && !TrySwitchProfile(column, profile))
            {
                return false;
            }

            if (wasJoining)
            {
                _joiner.ForgetJoin(column.Player);
            }

            SyncGameModeToController(column.Player);
            InitializeColumnForMode(column);

            SyncColumnsAndSlots(ColumnsChange.ProfileChanged);
            PlayerContainer.SaveProfiles();
            BindingsContainer.SaveBindings();
            return true;
        }

        public void Disconnect(OvershellColumnModel column)
        {
            ReleasePlayer(column);
            RemoveColumn(column);
        }

        public void AddExternalPlayer(YargPlayer player)
        {
            bool isAlreadySeated = FindColumn(player) != null;
            if (_joiner.IsSuppressingPlayerEvents || isAlreadySeated)
            {
                return;
            }

            var column = CreateColumn(player);
            _seating.Insert(column, targetSlotIndex: -1);
            SyncColumnsAndSlots(ColumnsChange.Added);
        }

        public void RemoveExternalPlayer(YargPlayer player)
        {
            _seating.ForgetSeat(player);
            if (_joiner.IsSuppressingPlayerEvents)
            {
                return;
            }

            var removed = FindColumn(player);
            if (removed != null)
            {
                RemoveColumn(removed);
            }
        }

        public bool AnyEverywhereColumnOpen()
        {
            foreach (var column in _seating.Slots)
            {
                bool isOpenColumn = column != null && column.IsExpanded;
                if (!isOpenColumn)
                {
                    continue;
                }

                if (IsSittingOut(column))
                {
                    continue;
                }

                if (column.Player.DeviceInfo.HasControllerAssigned)
                {
                    return true;
                }
            }

            return false;
        }

        public OvershellColumnModel ColumnFor(YargPlayer player)
        {
            return player == null ? FocusedColumn : FindColumn(player);
        }

        public OvershellColumnModel FindColumn(YargPlayer player)
        {
            return _seating.Find(player);
        }

        public void MarkStartingSong()
        {
            IsStartingSong = true;
            var players = new List<YargPlayer>(_seating.OccupiedCount);
            YargPlayer vocalLeader = null;
            foreach (var column in _seating.Slots)
            {
                if (column == null)
                {
                    continue;
                }

                var player = column.Player;
                player.SittingOut = IsSittingOut(column);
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
            foreach (var column in _seating.Slots)
            {
                if (column == null)
                {
                    continue;
                }

                if (HasAnythingToConfirm(column))
                {
                    anyConfirmable = true;
                }

                if (!IsDecided(column))
                {
                    allDecided = false;
                }
                else if (!IsSittingOut(column))
                {
                    readyPlayerCount++;
                }
            }

            bool isEveryoneReady = allDecided && readyPlayerCount > 0;
            bool isNobodyPlaying = allDecided && readyPlayerCount == 0;
            bool isGreenDisabled = !anyConfirmable;
            return new BandStatus(isEveryoneReady, isNobodyPlaying, isGreenDisabled);
        }

        private bool TrySwitchProfile(OvershellColumnModel column, YargProfile profile)
        {
            var displacedColumn = FindColumnByProfile(profile);
            if (displacedColumn != null)
            {
                VacateColumn(displacedColumn);
            }

            var oldPlayer = column.Player;
            bool attached = column.IsJoining
                ? _joiner.TryReattachProfile(oldPlayer, profile, out var newPlayer)
                : _joiner.TrySwapProfile(oldPlayer, profile, out newPlayer);
            if (attached)
            {
                column.Player = newPlayer;
                return true;
            }

            if (newPlayer == null)
            {
                RemoveColumn(column);
                return false;
            }

            column.Player = newPlayer;
            column.RequestRebuild();
            SyncColumnsAndSlots(ColumnsChange.ProfileChanged);
            return false;
        }

        private OvershellColumnModel FindColumnByProfile(YargProfile profile)
        {
            foreach (var column in _seating.Slots)
            {
                bool isUsingProfile = column != null && column.Player.Profile == profile;
                if (isUsingProfile)
                {
                    return column;
                }
            }

            return null;
        }

        private void VacateColumn(OvershellColumnModel column)
        {
            bool isBot = column.Player.Profile.IsBot;
            var device = PlayerJoiner.GetPrimaryController(column.Player);
            ReleasePlayer(column);

            if (!isBot && _joiner.TryJoinTemporary(device, out var tempPlayer))
            {
                column.Player = tempPlayer;
                column.ResetReadiness(ColumnReadiness.Open);
                column.SetRoot(ColumnState.ProfilePicker);
                column.RequestRebuild();
                return;
            }

            Unseat(column);
        }

        private void ReleasePlayer(OvershellColumnModel column)
        {
            if (column.IsJoining)
            {
                _joiner.ReleaseJoin(column.Player);
            }
            else
            {
                _joiner.DisposePlayer(column.Player);
            }
        }

        private void SyncColumnsAndSlots(ColumnsChange change = ColumnsChange.None)
        {
            if (!IsOpen)
            {
                return;
            }

            var playerOrder = new List<YargPlayer>(_seating.OccupiedCount);
            bool anyJoining = false;
            foreach (var column in _seating.Slots)
            {
                if (column == null)
                {
                    continue;
                }

                playerOrder.Add(column.Player);
                if (column.IsJoining)
                {
                    anyJoining = true;
                }
            }

            PlayerContainer.SetPlayerOrder(playerOrder);
            bool keepEmptyJoinSlot = !anyJoining;
            _seating.Settle(keepEmptyJoinSlot);
            ColumnsChanged?.Invoke(change);
        }

        private bool CancelOrCollapseExpandedColumns()
        {
            var cancelledJoins = new List<OvershellColumnModel>();
            foreach (var column in _seating.Slots)
            {
                if (column == null)
                {
                    continue;
                }

                if (column.IsJoining)
                {
                    cancelledJoins.Add(column);
                }
                else if (column.IsExpanded)
                {
                    ResetForEverywhere(column);
                    column.RequestRebuild();
                }
            }

            foreach (var column in cancelledJoins)
            {
                _joiner.ReleaseJoin(column.Player);
                Unseat(column);
            }

            return cancelledJoins.Count > 0;
        }

        private bool IsSittingOut(OvershellColumnModel column)
        {
            bool isInstrumentMissingPlayable = column.State == ColumnState.Instrument && !HasPlayableInstrument(column);
            return column.State == ColumnState.SittingOut || isInstrumentMissingPlayable;
        }

        private bool IsDecided(OvershellColumnModel column)
        {
            bool isReadyOnMain = column.State == ColumnState.Main && column.IsReady;
            return IsSittingOut(column) || isReadyOnMain;
        }

        private bool HasPlayableInstrument(OvershellColumnModel column)
        {
            foreach (var instrument in _instruments)
            {
                if (GetInstrumentBlocker(column, instrument, out _) == null)
                {
                    return true;
                }
            }

            return false;
        }

        private bool HasAnythingToConfirm(OvershellColumnModel column)
        {
            bool isOnNoInstruments = column.State == ColumnState.Instrument && !HasPlayableInstrument(column);
            bool isStuckOnNoInstruments = isOnNoInstruments && column.Depth > 0;
            bool isLockedSittingOut = column.State == ColumnState.SittingOut && column.IsLocked;
            return !isStuckOnNoInstruments && !isLockedSittingOut;
        }

        private void ResetForEverywhere(OvershellColumnModel column)
        {
            column.ResetReadiness(ColumnReadiness.Collapsed);
            column.SetRoot(ColumnState.Main);
        }

        private void InitializeForSong(OvershellColumnModel column)
        {
            var profile = column.Player.Profile;
            profile.RestoreSavedModifiers();
            column.ResetReadiness(ColumnReadiness.Open);

            if (_isCareer && profile.IsBot)
            {
                column.IsLocked = true;
                column.SetRoot(ColumnState.SittingOut);
                return;
            }

            if (TryAutoSelectInstrument(column))
            {
                CollectOptions(column);
                column.SetRoot(ColumnState.Main);
                return;
            }

            column.SetRoot(ColumnState.Instrument);
        }

        private void InitializeColumnForMode(OvershellColumnModel column)
        {
            if (IsEverywhere)
            {
                ResetForEverywhere(column);
            }
            else
            {
                InitializeForSong(column);
            }
        }

        private OvershellColumnModel CreateColumn(YargPlayer player)
        {
            var column = new OvershellColumnModel { Player = player };
            InitializeColumnForMode(column);
            return column;
        }

        private void SetRootState(OvershellColumnModel column, ColumnState state)
        {
            column.SetRoot(state);
            ShowChangedScreen(column);
        }

        private void ShowChangedScreen(OvershellColumnModel column)
        {
            column.ClearManualCollapse();
            column.RequestRebuild();
            SyncColumnsAndSlots();
        }

        private void RemoveColumn(OvershellColumnModel column)
        {
            Unseat(column);
            SyncColumnsAndSlots(ColumnsChange.Left);
        }

        private void Unseat(OvershellColumnModel column)
        {
            _seating.Remove(column);
            _joiner.ForgetJoin(column.Player);
        }

        private void CollectOptions(OvershellColumnModel column)
        {
            var profile = column.Player.Profile;
            column.ExcusableModifiers = PlayerSelectionRules.CollectPossibleModifiers(profile, column.Modifiers);
            PlayerSelectionRules.CollectPossibleDifficulties(profile, _songs, column.Difficulties);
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

            InsertJoiningColumn(player, targetSlotIndex: -1);
            return true;
        }

        private void InsertJoiningColumn(YargPlayer player, int targetSlotIndex)
        {
            var column = new OvershellColumnModel { Player = player };
            column.SetRoot(ColumnState.ProfilePicker);
            _seating.Insert(column, targetSlotIndex);
        }

        private bool TryAutoSelectInstrument(OvershellColumnModel column)
        {
            var profile = column.Player.Profile;
            foreach (var candidate in new[] { profile.PreferredInstrument, profile.CurrentInstrument })
            {
                if (!_instruments.Contains(candidate))
                {
                    continue;
                }

                if (GetInstrumentBlocker(column, candidate, out var mode) != null)
                {
                    continue;
                }

                bool modeChanged = profile.GameMode != mode;
                SetGameMode(column.Player, mode);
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
