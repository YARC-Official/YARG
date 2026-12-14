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
using YARG.Menu.DifficultySelect;
using YARG.Menu.Persistent;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    internal enum SeatingChange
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
        private SongContext _song = SongContext.NONE;

        public OvershellSession()
        {
            _microphones = new OvershellMicrophones(_seats.All);
        }

        public IReadOnlyList<CardModel> Seats => _seats.All;
        public OvershellMicrophones Microphones => _microphones;
        public SongEntry CurrentSong => _song.CurrentSong;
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
        public event Action FocusChanged;
        public event Action BandStatusChanged;
        public event Action<BandChange, CardModel> BandChanged;
        public event Action<CardModel> CardReset;

        public void OpenForSong(SongContext song)
        {
            Close();
            _song = song;
            PlayerSelectionRules.CollectSongInstruments(song.CurrentSong, song.Songs, _instruments);
            Open(SessionState.Song);
        }

        public void OpenEverywhere()
        {
            Close();
            _song = SongContext.NONE;
            _instruments.Clear();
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
            _microphones.CloseAll();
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
                CardReset?.Invoke(card);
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
            var rules = Rules;
            if (!rules.CanPickInstrument(card, instrument))
            {
                return false;
            }

            var profile = card.Player.Profile;
            if (instrument == Instrument.PartyVocals)
            {
                bool isLeader = rules.VocalChartLeader(card) == card;
                if (!chart.HasValue || !rules.CanPlayVocalChart(chart.Value) ||
                    (!isLeader && rules.LeaderChartPreference(card) != chart.Value))
                {
                    return false;
                }

                if (isLeader)
                {
                    profile.PartyVocalsChartPreference = chart.Value;
                }
            }
            else
            {
                PlayerSelectionRules.PickInstrument(profile, instrument, _instruments);
            }

            if (!ProfileSettingsCatalog.IsEngineAllowed(profile.GameMode, profile.EnginePreset))
            {
                profile.EnginePreset = EnginePreset.Default.Id;
            }

            GameModeSwitch.AnnouncePartChanged(profile);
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

        public void SetDifficulty(CardModel card, Difficulty difficulty)
        {
            EditProfile(card, profile =>
            {
                profile.CurrentDifficulty = difficulty;
                profile.DifficultyFallback = difficulty;
            });
        }

        public void EditProfile(CardModel card, Action<YargProfile> edit)
        {
            var profile = card.Player.Profile;
            edit(profile);
            PlayerContainer.NotifyProfileChanged(profile);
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

        public void UpdateMicrophoneListening(CardModel card)
        {
            bool changed = card.Screen == CardScreen.Microphones
                ? _microphones.StartListening(card)
                : _microphones.StopListening(card);
            if (changed)
            {
                BandChanged?.Invoke(BandChange.MicrophoneListeners, card);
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
                bool lostMicrophone = seat != null && seat.IsReady &&
                    seat.Player.Profile.GameMode == GameMode.Vocals && seat.Player.IsMissingMicrophone;
                if (lostMicrophone)
                {
                    seat.SetReadiness(CardReadiness.Open);
                }
            }

            BandChanged?.Invoke(BandChange.Microphones, null);
            NotifyBandStatusChanged();
        }

        private void RefreshVocalCards(CardModel changed)
        {
            var rules = Rules;
            foreach (var seat in _seats)
            {
                bool blockedVocalist = seat != null && seat != changed && seat.IsReady &&
                    seat.Player.Profile.GameMode == GameMode.Vocals && rules.GetReadyBlocker(seat).HasValue;
                if (blockedVocalist)
                {
                    seat.SetReadiness(CardReadiness.Open);
                }
            }

            BandChanged?.Invoke(BandChange.Vocals, changed);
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

        public bool CanMoveCard(CardModel card, int direction) => _seats.CanMove(card, direction);

        public bool MoveCard(CardModel card, int direction)
        {
            if (!_seats.TryMove(card, direction))
            {
                return false;
            }

            SyncSeating(SeatingChange.Moved);
            BandChanged?.Invoke(BandChange.Seats, card);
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
            if (!Rules.IsChoosable(card, profile) || !TrySwapProfile(card, profile))
            {
                BandChanged?.Invoke(BandChange.Profiles, null);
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
            BandChanged?.Invoke(BandChange.Profiles, card);
            PlayerContainer.SaveProfiles();
            return true;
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

        public CardModel CardFor(YargPlayer player)
        {
            if (player == null)
            {
                return IsEverywhere ? null : FocusedCard;
            }

            return FindCard(player);
        }

        private CardModel FindCard(YargPlayer player) => _seats.Find(card => card != null && card.Player == player);

        public void MarkStartingSong()
        {
            _state = SessionState.SongStarting;
            var rules = Rules;
            foreach (var card in _seats)
            {
                if (card != null)
                {
                    card.Player.SittingOut = rules.IsSittingOut(card);
                }
            }

            var vocalLeader = rules.BandVocalLeader();
            if (vocalLeader != null)
            {
                PlayerSelectionRules.ShareVocalModifiers(vocalLeader.Player, _seats.PlayersInSeatOrder());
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

            SyncSeating(SeatingChange.Opened);
        }

        private bool TrySwapProfile(CardModel card, YargProfile profile)
        {
            if (profile == card.Player.Profile)
            {
                return true;
            }

            var holder = _seats.Find(seat => seat != null && seat != card && seat.Player.Profile == profile);
            if (!PlayerJoiner.CanTakeProfile(profile, holder?.Player))
            {
                return false;
            }

            if (holder == null)
            {
                _joiner.SwapProfile(card, profile);
            }
            else
            {
                StealProfile(card, holder, profile);
            }

            return true;
        }

        private void StealProfile(CardModel card, CardModel holder, YargProfile profile)
        {
            var previousProfile = card.Player.Profile;
            var cardLiveDevice = _joiner.LiveDevice(card);
            var holderLiveDevice = _joiner.LiveDevice(holder);
            bool holderStaysSeated = !holder.Player.Profile.IsBot && !holder.Player.IsReplay;

            _joiner.DisposePlayer(holder.Player);
            _joiner.DisposePlayer(card.Player);
            _joiner.AttachJoin(
                card: card,
                profile: profile,
                live: cardLiveDevice,
                joinDevice: cardLiveDevice ?? card.JoinDevice);

            if (!holderStaysSeated)
            {
                _seats.Remove(holder);
                return;
            }

            _joiner.AttachJoin(
                card: holder,
                profile: previousProfile,
                live: holderLiveDevice,
                joinDevice: holderLiveDevice ?? holder.JoinDevice);
            CardReset?.Invoke(holder);
        }

        private void SyncSeating(SeatingChange change)
        {
            if (!IsOpen)
            {
                return;
            }

            PlayerContainer.SetPlayerOrder(_seats.PlayersInSeatOrder());
            _seats.Settle();
            if (_microphones.ForgetUnseatedListeners())
            {
                BandChanged?.Invoke(BandChange.MicrophoneListeners, null);
            }

            SeatingChanged?.Invoke(change);
            if (!IsEverywhere && change != SeatingChange.Opened)
            {
                RefreshVocalCards(null);
            }

            BandStatusChanged?.Invoke();
        }

        public bool IsSpareSeat(int seatIndex) => _seats.IsSpareSeat(seatIndex);
    }
}
