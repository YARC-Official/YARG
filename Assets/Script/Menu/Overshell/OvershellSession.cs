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
        public CardModel FocusedCard => _seats.Focused;
        public bool IsStartingSong => _state == SessionState.SongStarting;
        public bool IsHidden => _state == SessionState.EverywhereHidden;

        public bool IsOpen => _state != SessionState.Closed;
        public bool IsEverywhere => _state is SessionState.Everywhere or SessionState.EverywhereHidden;
        public bool IsShowingCards => _state is SessionState.Song or SessionState.Everywhere;
        public bool IsFull => PlayerContainer.Players.Count >= MAX_PLAYERS;
        public bool CanClickCards => !IsStartingSong && !IsHidden && !DialogManager.Instance.IsDialogShowing;

        private bool IsJoinBlocked => !CanClickCards || IsFull;

        /// <summary>The rules as they stand right now; a fresh value each time, so it never goes stale.</summary>
        public OvershellRules Rules => new(_song, IsEverywhere, _instruments, _seats);

        private CardPhaseRouter Router => new(Rules);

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
            _joiner.ClearPendingJoins();
            foreach (var card in _seats.Joining)
            {
                _joiner.DisposePlayer(card.Player);
            }

            _seats.Clear();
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
            _joiner.ClearPendingJoins();
            var cancelled = _seats.Joining.ToList();
            var collapsed = _seats.CollapseExpanded();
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
                _joiner.DisposePlayer(card.Player);
                _seats.Remove(card);
            }

            if (joining.Count > 0)
            {
                SyncSeating(SeatingChange.Left);
            }
        }

        public void NotifyBandStatusChanged()
        {
            if (IsOpen)
            {
                BandStatusChanged?.Invoke();
            }
        }

        public bool PickInstrument(CardModel card, Instrument instrument, PartyVocalsChartPreference? chart = null)
        {
            if (!Rules.CanPickInstrument(card, instrument))
            {
                return false;
            }

            if (instrument == Instrument.PartyVocals)
            {
                var leader = Rules.VocalChartLeader(card);
                if (!chart.HasValue || !Rules.CanPlayVocalChart(chart.Value) ||
                    (leader != card && leader.Player.Profile.PartyVocalsChartPreference != chart.Value))
                    return false;
            }

            var profile = card.Player.Profile;
            card.RememberModeBeforeVocals(profile.GameMode);

            if (!ProfileSettingsCatalog.IsEngineAllowed(profile.GameMode, profile.EnginePreset))
            {
                profile.EnginePreset = EnginePreset.Default.Id;
            }

            if (instrument == Instrument.PartyVocals)
            {
                if (Rules.VocalChartLeader(card) == card)
                    profile.PartyVocalsChartPreference = chart.Value;
            }
            else
            {
                PlayerSelectionRules.PickInstrument(profile, instrument, _instruments);
            }
            FiltersMenu.ResetIntensityFiltersForProfile(profile);
            PlayerContainer.NotifyProfileChanged(profile);

            Router.CollectOptionsAndPlay(card);
            RefreshVocalCards(card);
            NotifyBandStatusChanged();
            return true;
        }

        public void ChangeInputMode(CardModel card, GameMode mode)
        {
            if (Router.ChangeInputMode(card, mode) && !IsEverywhere)
            {
                RefreshVocalCards(card);
            }
        }

        public void FinishMicrophoneSetup(CardModel card)
        {
            if (!Router.FinishMicrophoneSetup(card))
            {
                return;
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
            foreach (var seat in _seats.OthersOnScreen(card, CardScreen.Microphones))
            {
                CardChanged?.Invoke(seat);
            }
        }

        private void RefreshVocalCards(CardModel changed)
        {
            foreach (var seat in _seats)
            {
                if (seat == null || seat == changed) continue;
                bool vocalist = seat.HasChosenInstrument && seat.Player.Profile.GameMode == GameMode.Vocals;
                if (!vocalist && seat.Screen != CardScreen.Instrument) continue;
                if (vocalist && seat.IsReady && !Rules.CanReadyVocals(seat)) seat.SetReadiness(CardReadiness.Open);
                CardChanged?.Invoke(seat);
            }
        }

        public bool ToggleReady(CardModel card)
        {
            if (!card.ToggleReady(canReady: card.IsReady || !Rules.GetReadyBlocker(card).HasValue))
            {
                return false;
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

            _joiner.QueuePendingJoin(device);
        }

        public void IgnoreDevice(CardModel card)
        {
            IgnoredDevices.Ignore(card.JoinDevice);
            Disconnect(card);
        }

        public void StartPendingJoins()
        {
            var joined = _joiner.JoinPendingDevices(CanClickCards);
            if (joined == null)
            {
                return;
            }

            _seats.AddAll(joined);
            SyncSeating(SeatingChange.Joined);
        }

        public void FocusCard(CardModel card)
        {
            if (_seats.Focus(card))
            {
                SeatingChanged?.Invoke(SeatingChange.None);
            }
        }

        public void MoveFocus(int direction)
        {
            if (_seats.MoveFocus(direction))
            {
                SeatingChanged?.Invoke(SeatingChange.None);
            }
        }

        public bool CanMoveCard(CardModel card, int direction) => _seats.CanMove(card, direction);

        public bool MoveCard(CardModel card, int direction)
        {
            if (!_seats.TryMove(card, direction))
            {
                return false;
            }

            SyncSeating(SeatingChange.Moved);
            foreach (var seat in _seats.OthersOnScreen(card, CardScreen.Position))
            {
                CardChanged?.Invoke(seat);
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

            var card = _joiner.JoinWithFreeProfile();
            if (card == null)
            {
                return;
            }

            _seats.Sit(seatIndex, card);
            SyncSeating(SeatingChange.Joined);
        }

        public bool ChooseProfile(CardModel card, YargProfile profile)
        {
            if (!Rules.IsChoosable(card, profile))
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

            if (Router.StartWithChosenProfile(card) && !IsEverywhere)
            {
                RefreshVocalCards(card);
            }

            SyncSeating(SeatingChange.ProfileChanged);
            RefreshProfilePickers(card);
            PlayerContainer.SaveProfiles();
            BindingsContainer.SaveBindings();
            return true;
        }

        private void RefreshProfilePickers(CardModel changed)
        {
            foreach (var seat in _seats.OthersJoining(changed))
            {
                CardChanged?.Invoke(seat);
            }
        }

        public void Disconnect(CardModel card)
        {
            _joiner.DisposePlayer(card.Player);
            _seats.Remove(card);
            SyncSeating(SeatingChange.Left);
        }

        public void AddExternalPlayer(YargPlayer player)
        {
            if (_joiner.IsSuppressingPlayerEvents || FindCard(player) != null)
            {
                return;
            }

            var card = new CardModel(player);
            Router.Initialize(card);
            _seats.Add(card);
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
                _seats.Remove(removed);
                SyncSeating(SeatingChange.Left);
            }
        }

        public CardModel CardFor(YargPlayer player) => player == null ? FocusedCard : FindCard(player);

        public CardModel FindCard(YargPlayer player) => _seats.Find(card => card?.Player == player);

        public void MarkStartingSong()
        {
            _state = SessionState.SongStarting;
            foreach (var card in _seats)
            {
                if (card != null)
                {
                    card.Player.SittingOut = Rules.IsSittingOut(card);
                }
            }

            var players = _seats.PlayersInSeatOrder();
            var vocalLeader = players.FirstOrDefault(player =>
                !player.IsReplay && !player.SittingOut && player.Profile.GameMode == GameMode.Vocals);
            if (vocalLeader != null)
            {
                PlayerSelectionRules.ShareVocalModifiers(vocalLeader, players);
            }
        }

        private void Open(SessionState state)
        {
            _state = state;
            _joiner.ClearPendingJoins();

            var cards = new List<CardModel>(PlayerContainer.Players.Count);
            foreach (var player in PlayerContainer.Players)
            {
                cards.Add(new CardModel(player));
            }

            _seats.SeatAll(cards);
            foreach (var card in cards)
            {
                Router.Initialize(card);
            }

            SyncSeating();
        }

        private bool TrySwapProfile(CardModel card, YargProfile profile)
        {
            var holder = _seats.Find(seat => seat != null && seat != card && seat.Player.Profile == profile);
            bool swapped = holder == null
                ? _joiner.TrySwapProfile(card, profile)
                : TryStealProfile(card, holder, profile);
            if (swapped)
            {
                return true;
            }

            _seats.Remove(card);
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

            bool swapped = _joiner.TryAttachJoin(
                card: card,
                profile: profile,
                live: cardLiveDevice,
                joinDevice: cardLiveDevice ?? card.JoinDevice);

            if (holderStaysSeated)
            {
                RejoinHolder(holder, previousProfile, holderLiveDevice);
            }
            else
            {
                _seats.Remove(holder);
            }

            return swapped;
        }

        private void RejoinHolder(CardModel holder, YargProfile previousProfile, InputDevice holderLiveDevice)
        {
            if (_joiner.TryAttachJoin(
                    card: holder,
                    profile: previousProfile,
                    live: holderLiveDevice,
                    joinDevice: holderLiveDevice ?? holder.JoinDevice))
            {
                CardChanged?.Invoke(holder);
            }
            else
            {
                _seats.Remove(holder);
            }
        }

        private void SyncSeating(SeatingChange change = SeatingChange.None)
        {
            if (!IsOpen)
            {
                return;
            }

            PlayerContainer.SetPlayerOrder(_seats.PlayersInSeatOrder());
            _seats.Settle();

            SeatingChanged?.Invoke(change);
            if (_state is SessionState.Song or SessionState.SongStarting && change != SeatingChange.None)
            {
                RefreshVocalCards(null);
            }
            BandStatusChanged?.Invoke();
        }

        public bool IsSpareSeat(int seatIndex) => _seats.IsSpareSeat(seatIndex);
    }
}
