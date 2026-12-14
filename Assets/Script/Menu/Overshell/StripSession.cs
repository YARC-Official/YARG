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
    /// access over the live seat list. Event contract: the private refresh helpers fire
    /// <see cref="BandChanged"/> only; whichever caller changed the band then fires
    /// <see cref="BandStatusChanged"/> itself, or it arrives via <see cref="SyncSeating"/>.
    /// </summary>
    internal sealed class StripSession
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

        private SessionState _state;

        private int _dataVersion;

        public StripSession()
        {
            _joiner = new PlayerJoiner(_seats);
            _microphones = new MicMeterService(_seats);
        }

        public IReadOnlyList<CardState> Seats => _seats.All;
        public MicMeterService Microphones => _microphones;
        public SongEntry CurrentSong => _songSession.Song.CurrentSong;
        public CardState FocusedCard => _seats.Focused;
        public bool IsStartingSong => _state == SessionState.SongStarting;
        public bool IsHidden => _state == SessionState.EverywhereHidden;

        public bool IsOpen => _state != SessionState.Closed;
        public bool IsEverywhere => _state is SessionState.Everywhere or SessionState.EverywhereHidden;
        public bool IsShowingCards => _state is SessionState.Song or SessionState.Everywhere;
        public bool IsFull => PlayerContainer.Players.Count >= MAX_PLAYERS;
        public bool CanClickCards => !IsStartingSong && !IsHidden && !DialogManager.Instance.IsDialogShowing;

        private bool IsJoinBlocked => !CanClickCards || IsFull;

        public InstrumentRules InstrumentRules => new(_songSession.Song, IsEverywhere, _songSession.Instruments, _seats);

        public ReadyRules ReadyRules => new(_songSession.Song, IsEverywhere, _songSession.Instruments, _seats);

        public ProfileRules ProfileRules => new(_seats);

        public event Action<SeatChange> SeatingChanged;
        public event Action FocusChanged;
        public event Action BandStatusChanged;
        public event Action<BandChange, CardState> BandChanged;
        public event Action<CardState> CardReset;

        public void OpenSong(SongChoice song)
        {
            Close();
            var instruments = new List<Instrument>();
            PlayerSelectionRules.CollectSongInstruments(song.CurrentSong, song.Songs, instruments);
            _songSession = SongSetup.ForSong(song, instruments);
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
            _microphones.CloseAll();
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
                SyncSeating(SeatChange.Left);
            }
        }

        public void NotifyBandStatusChanged()
        {
            if (IsOpen)
            {
                BandStatusChanged?.Invoke();
            }
        }

        public bool PickInstrument(CardState card, Instrument instrument, PartyVocalsChartPreference? chart = null)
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

            GameModeSwitch.AnnouncePartChanged(profile);
            BumpDataVersion();
            CardInitializer.CollectOptionsAndPlay(card, rules);
            ClearBlockedVocalReadiness(card);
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

            GameModeSwitch.AnnouncePartChanged(card.Player.Profile);
            ClearBlockedVocalReadinessIfSongMode(card);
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
            var profile = card.Player.Profile;
            edit(profile);
            PlayerContainer.NotifyProfileChanged(profile);
            PlayerContainer.SaveProfiles();
            BumpDataVersion();
        }

        public CardInfo InfoFor(CardState card) =>
            new(card, _dataVersion, _seats.CanMove(card, -1), _seats.CanMove(card, 1));

        private void BumpDataVersion() => _dataVersion++;

        public void FinishMicrophoneSetup(CardState card)
        {
            if (card.Player.Profile.GameMode != GameMode.Vocals)
            {
                return;
            }

            if (!IsEverywhere && CardInitializer.TryAutoSelectInstrument(card, InstrumentRules))
            {
                CardInitializer.CollectOptions(card, InstrumentRules);
            }

            ClearBlockedVocalReadinessIfSongMode(card);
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
            if (_microphones.Tick(deltaSeconds))
            {
                SaveMicrophoneChange();
            }
        }

        public void SyncMicrophoneListening()
        {
            if (_microphones.SyncListening())
            {
                BandChanged?.Invoke(BandChange.MicrophoneListeners, null);
            }
        }

        public void OnConnectedMicrophonesChanged()
        {
            _microphones.Sync();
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

            BandChanged?.Invoke(BandChange.Microphones, null);
            NotifyBandStatusChanged();
        }

        private void ClearBlockedVocalReadinessIfSongMode(CardState changed)
        {
            if (!IsEverywhere)
            {
                ClearBlockedVocalReadiness(changed);
            }
        }

        private void ClearBlockedVocalReadiness(CardState changed)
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

            BandChanged?.Invoke(BandChange.Vocals, changed);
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
            Disconnect(card);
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

        public bool CanMoveCard(CardState card, int direction) => _seats.CanMove(card, direction);

        public bool MoveCard(CardState card, int direction)
        {
            if (!_seats.TryMove(card, direction))
            {
                return false;
            }

            SyncSeating(SeatChange.Moved);
            BandChanged?.Invoke(BandChange.Seats, card);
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
            var outcome = ProfileRules.ProfilePickFor(InfoFor(card), profile);
            if (outcome == ProfilePickOutcome.Failed)
            {
                BandChanged?.Invoke(BandChange.Profiles, null);
                return false;
            }

            bool swapped = _joiner.TrySwapProfile(card, profile, out var displacedHolder);
            if (displacedHolder != null)
            {
                CardReset?.Invoke(displacedHolder);
            }

            if (!swapped)
            {
                BandChanged?.Invoke(BandChange.Profiles, null);
                return false;
            }

            if (!profile.IsBot)
            {
                profile.ClaimProfile();
            }

            if (CardInitializer.StartWithChosenProfile(card, InstrumentRules))
            {
                ClearBlockedVocalReadinessIfSongMode(card);
            }

            SyncSeating(SeatChange.ProfileChanged);
            BandChanged?.Invoke(BandChange.Profiles, card);
            PlayerContainer.SaveProfiles();
            return true;
        }

        public void Disconnect(CardState card)
        {
            _joiner.DisposePlayer(card.Player);
            _seats.Remove(card);
            SyncSeating(SeatChange.Left);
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
                SyncSeating(SeatChange.Left);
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

            var vocalLeader = InstrumentRules.VocalLeader();
            if (vocalLeader != null)
            {
                PlayerSelectionRules.ShareVocalModifiers(vocalLeader.Player, _seats.PlayersInSeatOrder());
            }
        }

        public void CancelSongStart()
        {
            if (IsStartingSong)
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

        private void SyncSeating(SeatChange change)
        {
            if (!IsOpen)
            {
                return;
            }

            PlayerContainer.SetPlayerOrder(_seats.PlayersInSeatOrder());
            _seats.Settle();
            SyncMicrophoneListening();
            BumpDataVersion();

            SeatingChanged?.Invoke(change);
            ClearBlockedVocalReadinessAfterSeating(change);

            NotifyBandStatusChanged();
        }

        private void ClearBlockedVocalReadinessAfterSeating(SeatChange change)
        {
            if (!IsEverywhere && change != SeatChange.Opened)
            {
                ClearBlockedVocalReadiness(null);
            }
        }

        public bool IsSpareSeat(int seatIndex) => _seats.IsSpareSeat(seatIndex);
    }
}
