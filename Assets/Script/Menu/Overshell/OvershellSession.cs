using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Song;
using YARG.Gameplay.Visuals;
using YARG.Menu.DifficultySelect;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Input device a column needs before it can ready up.
    /// </summary>
    internal enum MissingDevice
    {
        None,
        Microphone,
        Controller,
    }

    /// <summary>
    /// Whether a column's main screen is open, folded down by the player, or folded because the player is ready.
    /// </summary>
    internal enum ColumnReadiness
    {
        Open,
        Collapsed,
        Ready,
    }

    /// <summary>
    /// One player's column in the overshell: who it belongs to, which screen it shows, and its ready state.
    /// </summary>
    internal sealed class OvershellColumnModel
    {
        public YargPlayer Player { get; set; }
        public ColumnViewStack ViewStack { get; } = new();

        public ColumnReadiness Readiness { get; set; }
        public bool IsLocked { get; set; }
        public MissingDevice MissingDevice { get; set; }

        public List<Modifier> Modifiers { get; } = new();
        public Modifier ExcusableModifiers { get; set; }
        public List<Difficulty> Difficulties { get; } = new();

        public ColumnState State => ViewStack.State;
        public bool IsJoining => State == ColumnState.ProfilePicker && ViewStack.Depth == 0;
        public bool IsReady => Readiness == ColumnReadiness.Ready;
        public bool IsCollapsed => State == ColumnState.Main && Readiness != ColumnReadiness.Open;
        public bool IsExpanded => !IsCollapsed;
        public bool IsAtTopLevel => ViewStack.IsAtTopLevel(IsReady);
        public bool HasChosenInstrument => ViewStack.HasChosenInstrument();

        /// <summary>
        /// Unreadies and unlocks the column and clears its missing device warning.
        /// </summary>
        public void ResetReadiness(bool isManuallyCollapsed)
        {
            Readiness = isManuallyCollapsed ? ColumnReadiness.Collapsed : ColumnReadiness.Open;
            MissingDevice = MissingDevice.None;
            IsLocked = false;
        }

        /// <summary>
        /// Unreadies the column, leaving a folded-down column folded.
        /// </summary>
        public void Unready()
        {
            if (IsReady)
            {
                Readiness = ColumnReadiness.Open;
            }
        }

        /// <summary>
        /// Opens a column the player folded down, leaving a ready column ready.
        /// </summary>
        public void ClearManualCollapse()
        {
            if (Readiness == ColumnReadiness.Collapsed)
            {
                Readiness = ColumnReadiness.Open;
            }
        }

        /// <summary>
        /// Raised when this column's screen needs to be built again.
        /// </summary>
        public event Action RebuildRequested;

        /// <summary>
        /// Asks the column's card to rebuild its current screen.
        /// </summary>
        public void RequestRebuild() => RebuildRequested?.Invoke();
    }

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
    /// Owns who is in the overshell and the rules for joining, leaving, readying up, and picking instruments.
    /// Views react to <see cref="ColumnsChanged"/> and each column's rebuild requests.
    /// </summary>
    internal sealed class OvershellSession
    {
        public const int MAX_PLAYERS = HighwayCameraRendering.MAX_MATRICES;

        private readonly PlayerJoiner _joiner = new();
        private readonly Seating _seating = new();
        private readonly List<InputDevice> _pendingJoins = new();
        private readonly List<Instrument> _instruments = new();
        private readonly List<GameMode> _modeBuffer = new();
        private readonly List<Instrument> _otherInstrumentBuffer = new();
        private readonly List<OvershellColumnModel> _cancelledJoinBuffer = new();

        private Func<bool> _canEngage;
        private Func<bool> _isDialogShowing;
        private Action<bool> _onSaveRequested;
        private Action<YargProfile> _onInstrumentChanged;
        private IReadOnlyList<SongEntry> _songs;
        private bool _isCareer;

        public IReadOnlyList<OvershellColumnModel> Slots => _seating.Slots;
        public IReadOnlyList<Instrument> Instruments => _instruments;
        public SongEntry CurrentSong { get; private set; }

        /// <summary>
        /// The profile picker shown in an empty slot when every free profile is in use, or null when it is closed.
        /// Joins are blocked while it is open.
        /// </summary>
        public OvershellColumnModel ProfilePickerColumn { get; private set; }
        public int MaxHarmonyPartCount { get; private set; }

        public bool IsOpen { get; private set; }
        public bool IsEverywhere { get; private set; }
        public bool IsHidden { get; private set; }
        public bool IsStartingSong { get; private set; }

        /// <summary>
        /// True when every column has readied up or sits out and at least one player is ready, so the song can
        /// start. Recomputed on every sync.
        /// </summary>
        public bool IsEveryoneReady { get; private set; }

        public int FocusIndex => _seating.FocusedColumnIndex;
        public bool IsNobodyPlaying { get; private set; }
        public bool IsGreenDisabled { get; private set; }

        public bool IsFull => PlayerContainer.Players.Count >= MAX_PLAYERS;
        public bool IsSuppressingPlayerEvents => _joiner.IsSuppressingPlayerEvents;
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

        private bool IsJoinBlocked => !CanClickCards || IsFull || IsProfilePickerOpen;
        private bool IsDialogShowing => _isDialogShowing != null && _isDialogShowing();
        private bool IsProfilePickerOpen => ProfilePickerColumn != null;

        /// <summary>
        /// Raised after the seated columns, focus, or band status change, with what changed the seated columns.
        /// </summary>
        public event Action<ColumnsChange> ColumnsChanged;

        /// <summary>
        /// Starts a session for the given songs, or for the everywhere overshell when <paramref name="isEverywhere"/> is set, and seats every connected player.
        /// <paramref name="onInstrumentChanged"/> runs after a player's instrument or game mode changes.
        /// </summary>
        public void Open(List<SongEntry> songs, SongEntry currentSong, bool isCareer, bool isEverywhere,
            Func<bool> canEngage, Func<bool> isDialogShowing = null, Action<bool> onSaveRequested = null,
            Action<YargProfile> onInstrumentChanged = null)
        {
            _songs = songs;
            CurrentSong = currentSong;
            _isCareer = isCareer;
            IsEverywhere = isEverywhere;
            _canEngage = canEngage;
            _isDialogShowing = isDialogShowing;
            _onSaveRequested = onSaveRequested;
            _onInstrumentChanged = onInstrumentChanged;
            IsHidden = false;
            IsOpen = true;
            IsStartingSong = false;
            ProfilePickerColumn = null;
            _pendingJoins.Clear();

            if (!isEverywhere)
            {
                UpdateInstruments();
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

        /// <summary>
        /// Ends the session, cancels any joins in progress, and returns the players whose joins were cancelled.
        /// </summary>
        public List<YargPlayer> Close()
        {
            if (!IsOpen)
            {
                return new List<YargPlayer>();
            }

            IsOpen = false;
            ProfilePickerColumn = null;
            _pendingJoins.Clear();
            var cancelledPlayers = _joiner.SnapshotJoiningPlayers();
            foreach (var player in cancelledPlayers)
            {
                _joiner.ReleaseJoin(player);
            }

            _seating.Clear();
            return cancelledPlayers;
        }

        /// <summary>
        /// Hides or shows the everywhere overshell. Hiding cancels joins in progress, closes the profile picker, and
        /// collapses open columns. Returns false if nothing changed.
        /// </summary>
        public bool SetHidden(bool hidden)
        {
            bool shouldUpdateVisibility = IsOpen && IsEverywhere && hidden != IsHidden;
            if (!shouldUpdateVisibility)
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

        /// <summary>
        /// Returns why the column can't pick <paramref name="instrument"/>, or null if it can, given what the other columns already chose.
        /// </summary>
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

        /// <summary>
        /// Fills <paramref name="destination"/> with every playable (instrument, mode) option for
        /// <paramref name="column"/> on the current song.
        /// </summary>
        public void CollectPlayableInstrumentOptions(OvershellColumnModel column,
            List<PlayableInstrumentOption> destination)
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

            PlayerSelectionRules.CollectPlayableInstrumentOptions(CurrentSong, column.Player,
                _instruments, _otherInstrumentBuffer, destination, _modeBuffer);
        }

        /// <summary>
        /// Opens a manually collapsed main screen. Returns false if the column can't expand.
        /// </summary>
        public bool ExpandColumn(OvershellColumnModel column)
        {
            bool canExpand = column.State == ColumnState.Main && column.Readiness == ColumnReadiness.Collapsed;
            if (!canExpand)
            {
                return false;
            }

            column.Readiness = ColumnReadiness.Open;
            return true;
        }

        /// <summary>
        /// Collapses an open main screen. Returns false if the column can't collapse.
        /// </summary>
        public bool CollapseColumn(OvershellColumnModel column)
        {
            bool canCollapse = column.State == ColumnState.Main && column.Readiness == ColumnReadiness.Open;
            if (!canCollapse)
            {
                return false;
            }

            column.Readiness = ColumnReadiness.Collapsed;
            return true;
        }

        /// <summary>
        /// Leaves any submenu and collapses an everywhere overshell column. Returns false if it can't be closed.
        /// </summary>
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

        /// <summary>
        /// Opens a submenu on the column, remembering <paramref name="focusKey"/> so Back re-selects the row that opened it.
        /// </summary>
        public void PushView(OvershellColumnModel column, ColumnState state, string focusKey = null,
            string settingTitle = null, List<SettingOption> settingOptions = null)
        {
            column.ViewStack.Push(state, focusKey, settingTitle, settingOptions);
            column.ClearManualCollapse();
            column.RequestRebuild();
            SyncColumnsAndSlots();
        }

        /// <summary>
        /// Returns the column to its previous screen. Returns false if it is already on its first screen.
        /// </summary>
        public bool PopView(OvershellColumnModel column)
        {
            if (!column.ViewStack.Pop())
            {
                return false;
            }

            column.ClearManualCollapse();
            column.RequestRebuild();
            SyncColumnsAndSlots();
            return true;
        }

        /// <summary>
        /// Unreadies the column and shows its instrument picker, as a submenu when <paramref name="canCancel"/> is set.
        /// </summary>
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

        /// <summary>
        /// Switches the column to <paramref name="instrument"/> and returns to its main screen. Returns false if the instrument is blocked.
        /// </summary>
        public bool PickInstrument(OvershellColumnModel column, Instrument instrument)
        {
            if (GetInstrumentBlocker(column, instrument, out var mode) != null)
            {
                column.RequestRebuild();
                return false;
            }

            ApplyPickedInstrument(column, instrument, mode);
            return true;
        }

        /// <summary>
        /// Switches the column to <paramref name="instrument"/> in <paramref name="mode"/> and returns to its main
        /// screen. Returns false if the choice is blocked.
        /// </summary>
        public bool PickInstrument(OvershellColumnModel column, Instrument instrument, GameMode mode)
        {
            if (PlayerSelectionRules.IsVocalsInstrument(instrument))
            {
                return PickInstrument(column, instrument);
            }

            if (!column.Player.Profile.IsBot && !PlayerSelectionRules.IsModePlayable(column.Player, mode))
            {
                column.RequestRebuild();
                return false;
            }

            ApplyPickedInstrument(column, instrument, mode);
            return true;
        }

        private void ApplyPickedInstrument(OvershellColumnModel column, Instrument instrument, GameMode mode)
        {
            var profile = column.Player.Profile;
            bool sameMode = profile.GameMode == mode;
            SetGameMode(column.Player, mode);
            if (!ProfileSettingsCatalog.IsEngineAllowed(mode, profile.EnginePreset))
            {
                profile.EnginePreset = EnginePreset.Default.Id;
            }

            PlayerSelectionRules.PickInstrument(profile, instrument, _instruments, MaxHarmonyPartCount);
            _onInstrumentChanged?.Invoke(profile);
            if (sameMode)
            {
                PlayerContainer.NotifyProfileChanged(profile);
            }

            CollectOptions(column);
            column.Unready();
            column.MissingDevice = MissingDevice.None;
            SetRootState(column, ColumnState.Main);
        }

        /// <summary>
        /// Sets the column's difficulty and returns to its main screen.
        /// </summary>
        public void ConfirmDifficulty(OvershellColumnModel column, Difficulty difficulty)
        {
            var profile = column.Player.Profile;
            profile.CurrentDifficulty = difficulty;
            profile.DifficultyFallback = difficulty;
            SetRootState(column, ColumnState.Main);
        }

        /// <summary>
        /// Moves the column to the next harmony part.
        /// </summary>
        public void CycleHarmonyPart(OvershellColumnModel column)
        {
            var profile = column.Player.Profile;
            profile.HarmonyIndex = (byte) ((profile.HarmonyIndex + 1) % MaxHarmonyPartCount);
            column.RequestRebuild();
        }

        /// <summary>
        /// Switches the column's profile to another game mode and applies that mode's defaults.
        /// </summary>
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

            _onInstrumentChanged?.Invoke(profile);
        }

        /// <summary>
        /// Readies or unreadies the column. Returns false, with a warning on the column, if a required device is missing.
        /// </summary>
        public bool ToggleReady(OvershellColumnModel column)
        {
            if (!column.IsReady && !HasRequiredInputDevice(column))
            {
                column.RequestRebuild();
                return false;
            }

            column.MissingDevice = MissingDevice.None;
            column.Readiness = column.IsReady ? ColumnReadiness.Open : ColumnReadiness.Ready;
            SyncColumnsAndSlots();
            return true;
        }

        /// <summary>
        /// Queues a join for an unclaimed device. Presses while joining is blocked are ignored, not swallowed, so the
        /// Input System still tracks the device's state. Always returns false.
        /// </summary>
        public bool QueuePendingJoin(InputDevice device)
        {
            if (IsJoinBlocked)
            {
                return false;
            }

            if (!_pendingJoins.Contains(device))
            {
                _pendingJoins.Add(device);
            }

            return false;
        }

        /// <summary>
        /// Starts every queued join that can still go ahead.
        /// </summary>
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

        /// <summary>
        /// Focuses the column. Returns false if focus did not change.
        /// </summary>
        public bool FocusColumn(OvershellColumnModel column)
        {
            if (!_seating.Focus(column))
            {
                return false;
            }

            SyncColumnsAndSlots();
            return true;
        }

        /// <summary>
        /// Moves focus left or right. Returns false if focus did not change.
        /// </summary>
        public bool MoveFocus(int direction)
        {
            if (!_seating.MoveFocus(direction))
            {
                return false;
            }

            SyncColumnsAndSlots();
            return true;
        }

        /// <summary>
        /// Returns true if the column can swap with its neighbour in the given direction.
        /// </summary>
        public bool CanMoveColumn(OvershellColumnModel column, int direction)
        {
            return _seating.CanMove(column, direction);
        }

        /// <summary>
        /// Swaps the column with its neighbour and saves the new order. Returns false if it can't move.
        /// </summary>
        public bool MoveColumn(OvershellColumnModel column, int direction)
        {
            if (!_seating.CanMove(column, direction))
            {
                return false;
            }

            _seating.Move(column, direction);

            SyncColumnsAndSlots(ColumnsChange.Moved);
            _onSaveRequested?.Invoke(false);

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

        /// <summary>
        /// Starts a mouse join in an empty slot with the best free profile. When every profile is in use, opens
        /// <see cref="ProfilePickerColumn"/> instead and sets <paramref name="needsProfilePicker"/>.
        /// </summary>
        public bool TryStartJoinWithoutDevice(int slotIndex, out bool needsProfilePicker)
        {
            needsProfilePicker = false;

            if (IsJoinBlocked || !_seating.IsEmptySlot(slotIndex))
            {
                return false;
            }

            var profile = PlayerJoiner.FindAvailableProfile();
            if (profile == null)
            {
                ProfilePickerColumn = new OvershellColumnModel();
                ProfilePickerColumn.ViewStack.SetRoot(ColumnState.ProfilePicker);
                needsProfilePicker = true;
                return false;
            }

            if (!_joiner.TryAttachWithoutDevice(profile, out var player, out var join))
            {
                return false;
            }

            InsertJoiningColumn(player, join, slotIndex);
            SyncColumnsAndSlots(ColumnsChange.Joined);
            return true;
        }

        /// <summary>
        /// Closes the in-use profile picker without joining.
        /// </summary>
        public void CloseProfilePicker()
        {
            if (!IsProfilePickerOpen)
            {
                return;
            }

            ProfilePickerColumn = null;
            SyncColumnsAndSlots();
        }

        /// <summary>
        /// Closes the in-use profile picker and seats a player with the chosen profile in an empty slot.
        /// </summary>
        public bool TryJoinWithChosenProfile(int slotIndex, YargProfile profile)
        {
            ProfilePickerColumn = null;

            bool canJoin = !IsJoinBlocked && _seating.IsEmptySlot(slotIndex);
            if (!canJoin || !_joiner.TryAttachWithoutDevice(profile, out var player, out _))
            {
                SyncColumnsAndSlots();
                return false;
            }

            var column = CreateColumn(player);
            _seating.Insert(column, slotIndex);
            SyncColumnsAndSlots(ColumnsChange.Joined);
            _onSaveRequested?.Invoke(true);
            return true;
        }

        /// <summary>
        /// Fills <paramref name="people"/> and <paramref name="bots"/> with the saved profiles a column can pick,
        /// skipping the temporary profiles created for unfinished joins.
        /// </summary>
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

        /// <summary>
        /// Finishes a join or switches an active column to <paramref name="profile"/>, vacating any other column
        /// currently using that profile so its controller stays in place to pick another profile or drop out.
        /// </summary>
        public bool ChooseJoinProfile(OvershellColumnModel column, YargProfile profile)
        {
            bool wasJoining = column.IsJoining;
            bool isSameProfile = profile == column.Player.Profile;
            if (isSameProfile && !wasJoining)
            {
                return PopView(column);
            }

            if (!isSameProfile && !TrySwitchProfile(column, profile, wasJoining))
            {
                return false;
            }

            if (wasJoining)
            {
                _joiner.CompleteJoin(column.Player);
            }

            SyncGameModeToController(column.Player);
            InitializeColumnForMode(column);

            SyncColumnsAndSlots(ColumnsChange.ProfileChanged);
            _onSaveRequested?.Invoke(true);
            return true;
        }

        /// <summary>
        /// Gives the column a player for <paramref name="profile"/>, vacating any other column using it. On
        /// failure the column keeps its restored player or is removed, and this returns false.
        /// </summary>
        private bool TrySwitchProfile(OvershellColumnModel column, YargProfile profile, bool wasJoining)
        {
            var displacedColumn = FindColumnByProfile(profile);
            if (displacedColumn != null)
            {
                VacateColumn(displacedColumn);
            }

            var oldPlayer = column.Player;
            bool attached = wasJoining
                ? _joiner.TryReattachProfile(oldPlayer, profile, out var newPlayer)
                : _joiner.TrySwapProfile(oldPlayer, profile, out newPlayer);
            if (!attached)
            {
                RestoreOrRemoveColumn(column, newPlayer);
                return false;
            }

            column.Player = newPlayer;
            return true;
        }

        /// <summary>
        /// Keeps the column with the player recreated after a failed profile swap, or removes it if there is none.
        /// </summary>
        private void RestoreOrRemoveColumn(OvershellColumnModel column, YargPlayer restoredPlayer)
        {
            if (restoredPlayer == null)
            {
                RemoveColumn(column);
                return;
            }

            column.Player = restoredPlayer;
            column.RequestRebuild();
            SyncColumnsAndSlots(ColumnsChange.ProfileChanged);
        }

        private OvershellColumnModel FindColumnByProfile(YargProfile profile)
        {
            foreach (var slot in _seating.Slots)
            {
                bool isUsingProfile = slot?.Player != null && slot.Player.Profile == profile;
                if (isUsingProfile)
                {
                    return slot;
                }
            }

            return null;
        }

        private void VacateColumn(OvershellColumnModel column)
        {
            bool isBot = column.Player.Profile.IsBot;
            var device = PlayerJoiner.GetPrimaryController(column.Player);
            if (column.IsJoining)
            {
                _joiner.ReleaseJoin(column.Player);
            }
            else
            {
                _joiner.DisposePlayer(column.Player);
            }

            if (!isBot && _joiner.TryAttachTemporary(device, out var tempPlayer, out var join))
            {
                column.Player = tempPlayer;
                column.ResetReadiness(isManuallyCollapsed: false);
                column.ViewStack.SetRoot(ColumnState.ProfilePicker);
                _joiner.TrackJoin(tempPlayer, join);
                column.RequestRebuild();
                return;
            }

            _seating.Remove(column);
            _joiner.UntrackJoin(column.Player);
        }

        /// <summary>
        /// Removes the column's player from the band.
        /// </summary>
        public void Disconnect(OvershellColumnModel column)
        {
            if (column.IsJoining)
            {
                ReleaseJoinAndRemove(column);
                return;
            }

            _joiner.DisposePlayer(column.Player);
            RemoveColumn(column);
        }

        /// <summary>
        /// Seats a player that was added outside the overshell.
        /// </summary>
        public void AddExternalPlayer(YargPlayer player)
        {
            var model = CreateColumn(player);
            _seating.Insert(model, targetSlotIndex: -1);
            SyncColumnsAndSlots(ColumnsChange.Added);
        }

        /// <summary>
        /// Removes the column of a player that was removed outside the overshell.
        /// </summary>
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

        /// <summary>
        /// Pushes the seat order to the player list, settles empty join slots, updates the band status, and raises <see cref="ColumnsChanged"/>.
        /// </summary>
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
            ComputeStatus();
            ColumnsChanged?.Invoke(change);
        }

        /// <summary>
        /// Returns true if any controller player has an everywhere column open.
        /// </summary>
        public bool AnyEverywhereColumnOpen()
        {
            foreach (var column in _seating.Slots)
            {
                if (column == null)
                {
                    continue;
                }

                bool hasActiveControllerColumn = column.IsExpanded
                    && !IsSittingOut(column)
                    && column.Player.DeviceInfo.HasControllerAssigned;
                if (hasActiveControllerColumn)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Returns the player's column, or the focused column for shared input.
        /// </summary>
        public OvershellColumnModel ColumnFor(YargPlayer player)
        {
            return player == null ? FocusedColumn : FindColumn(player);
        }

        /// <summary>
        /// Returns the player's column, or null.
        /// </summary>
        public OvershellColumnModel FindColumn(YargPlayer player)
        {
            return _seating.Find(player);
        }

        /// <summary>
        /// Marks the song as starting, records who sits out, and shares the lead singer's vocal modifiers.
        /// </summary>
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

                column.Player.SittingOut = IsSittingOut(column);
                players.Add(column.Player);
                bool isActiveVocalist = !column.Player.SittingOut
                    && column.Player.Profile.GameMode == GameMode.Vocals;
                if (vocalLeader == null && isActiveVocalist)
                {
                    vocalLeader = column.Player;
                }
            }

            if (vocalLeader != null)
            {
                PlayerSelectionRules.ShareVocalModifiers(vocalLeader, players);
            }
        }

        /// <summary>
        /// Cancels every join in progress and collapses every open column. Returns true if any join was cancelled.
        /// </summary>
        private bool CancelOrCollapseExpandedColumns()
        {
            _cancelledJoinBuffer.Clear();
            foreach (var column in _seating.Slots)
            {
                if (column == null)
                {
                    continue;
                }

                if (column.IsJoining)
                {
                    _cancelledJoinBuffer.Add(column);
                }
                else if (column.IsExpanded)
                {
                    ResetForEverywhere(column);
                    column.RequestRebuild();
                }
            }

            foreach (var column in _cancelledJoinBuffer)
            {
                _joiner.ReleaseJoin(column.Player);
                _seating.Remove(column);
                _joiner.UntrackJoin(column.Player);
            }

            return _cancelledJoinBuffer.Count > 0;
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

        private void ResetForEverywhere(OvershellColumnModel column)
        {
            column.ResetReadiness(isManuallyCollapsed: true);
            column.ViewStack.SetRoot(ColumnState.Main);
        }

        private void InitializeForSong(OvershellColumnModel column)
        {
            column.Player.Profile.RestoreSavedModifiers();
            column.ResetReadiness(isManuallyCollapsed: false);

            if (_isCareer && column.Player.Profile.IsBot)
            {
                column.IsLocked = true;
                column.ViewStack.SetRoot(ColumnState.SittingOut);
                return;
            }

            if (TryAutoSelectInstrument(column))
            {
                CollectOptions(column);
                column.ViewStack.SetRoot(ColumnState.Main);
                return;
            }

            column.ViewStack.SetRoot(ColumnState.Instrument);
        }

        private void SetRootState(OvershellColumnModel column, ColumnState state)
        {
            column.ViewStack.SetRoot(state);
            column.ClearManualCollapse();
            column.RequestRebuild();
            SyncColumnsAndSlots();
        }

        private void ReleaseJoinAndRemove(OvershellColumnModel column)
        {
            _joiner.ReleaseJoin(column.Player);
            RemoveColumn(column);
        }

        private void RemoveColumn(OvershellColumnModel column)
        {
            _seating.Remove(column);
            _joiner.UntrackJoin(column.Player);
            SyncColumnsAndSlots(ColumnsChange.Left);
        }

        private void CollectOptions(OvershellColumnModel column)
        {
            column.ExcusableModifiers =
                PlayerSelectionRules.CollectPossibleModifiers(column.Player.Profile, column.Modifiers);
            PlayerSelectionRules.CollectPossibleDifficulties(column.Player.Profile, _songs, column.Difficulties);
        }

        private OvershellColumnModel CreateColumn(YargPlayer player)
        {
            var column = new OvershellColumnModel { Player = player };
            InitializeColumnForMode(column);
            return column;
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

        private static bool HasRequiredInputDevice(OvershellColumnModel column)
        {
            if (column.Player.IsMissingMicrophone)
            {
                column.MissingDevice = MissingDevice.Microphone;
                return false;
            }

            if (column.Player.IsMissingController)
            {
                column.MissingDevice = MissingDevice.Controller;
                return false;
            }

            return true;
        }

        private bool TryStartJoinWithDevice(InputDevice device)
        {
            if (PlayerContainer.IsControllerTaken(device))
            {
                return false;
            }

            if (!_joiner.TryAttachWithDevice(device, out var player, out var join))
            {
                return false;
            }

            InsertJoiningColumn(player, join, targetSlotIndex: -1);
            return true;
        }

        private void InsertJoiningColumn(YargPlayer player, PlayerJoiner.PendingJoin join, int targetSlotIndex)
        {
            var model = new OvershellColumnModel { Player = player };
            model.ViewStack.SetRoot(ColumnState.ProfilePicker);

            _seating.Insert(model, targetSlotIndex);
            _joiner.TrackJoin(player, join);
        }

        private void ComputeStatus()
        {
            if (IsEverywhere)
            {
                IsNobodyPlaying = false;
                IsEveryoneReady = false;
                IsGreenDisabled = false;
                return;
            }

            int columnCount = _seating.OccupiedCount;
            int readyPlayerCount = 0;
            bool allDecided = columnCount > 0;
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

            IsNobodyPlaying = allDecided && readyPlayerCount == 0;
            IsEveryoneReady = allDecided && readyPlayerCount > 0;
            IsGreenDisabled = !anyConfirmable;
        }

        /// <summary>
        /// False when the column's card only shows a message, such as no playable instruments or a locked sit out.
        /// </summary>
        private bool HasAnythingToConfirm(OvershellColumnModel column)
        {
            bool isOnNoInstruments = column.State == ColumnState.Instrument && !HasPlayableInstrument(column);
            bool isInSubmenu = column.ViewStack.Depth > 0;
            bool isStuckOnNoInstruments = isOnNoInstruments && isInSubmenu;
            bool isLockedSittingOut = column.State == ColumnState.SittingOut && column.IsLocked;
            return !isStuckOnNoInstruments && !isLockedSittingOut;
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
                    _onInstrumentChanged?.Invoke(profile);
                }

                return true;
            }

            return false;
        }

        private bool SyncGameModeToController(YargPlayer player)
        {
            var profile = player.Profile;
            if (profile.IsBot || !player.DeviceInfo.HasControllerAssigned)
            {
                return false;
            }

            if (player.DeviceInfo.HasGameplayBindingsForMode(profile.GameMode))
            {
                return false;
            }

            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                if (mode != GameMode.Vocals && player.DeviceInfo.HasGameplayBindingsForMode(mode))
                {
                    SetGameMode(player, mode);
                    ProfileSettingsCatalog.ApplyGameModeDefaults(profile, mode);
                    _onInstrumentChanged?.Invoke(profile);
                    return true;
                }
            }

            return false;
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

        private void UpdateInstruments()
        {
            var song = CurrentSong;
            MaxHarmonyPartCount = PlayerSelectionRules.GetMaxHarmonyPartCount(song, _songs);
            PlayerSelectionRules.CollectSongInstruments(song, _songs, _instruments);
        }
    }
}
