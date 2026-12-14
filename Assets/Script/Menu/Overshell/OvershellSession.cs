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
    /// Owns band seating, joining/leaving coordination, and song/instrument/readiness rules. Modes: Closed, Song
    /// and SongStarting (song mode), or Everywhere and EverywhereHidden (menu-strip mode); <see cref="IsShowingCards"/>
    /// is Song or Everywhere, while <see cref="IsEverywhere"/> also covers hidden. <see cref="Rules"/> is a snapshot
    /// struct over the live seat list, rebuilt on each access. Event contract: the private refresh helpers fire
    /// <see cref="BandChanged"/> only; whichever caller changed the band then fires
    /// <see cref="BandStatusChanged"/> itself, or it arrives via <see cref="SyncSeating"/>.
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

        private readonly PlayerJoiner _joiner;
        private readonly OvershellMicrophones _microphones;
        private readonly OvershellSeats _seats = new();
        private SongSession _songSession = SongSession.None;

        private SessionState _state;

        public OvershellSession()
        {
            _joiner = new PlayerJoiner(_seats);
            _microphones = new OvershellMicrophones(_seats);
        }

        public IReadOnlyList<CardModel> Seats => _seats.All;
        public OvershellMicrophones Microphones => _microphones;
        public SongEntry CurrentSong => _songSession.Song.CurrentSong;
        public CardModel FocusedCard => _seats.Focused;
        public bool IsStartingSong => _state == SessionState.SongStarting;
        public bool IsHidden => _state == SessionState.EverywhereHidden;

        public bool IsOpen => _state != SessionState.Closed;
        public bool IsEverywhere => _state is SessionState.Everywhere or SessionState.EverywhereHidden;
        public bool IsShowingCards => _state is SessionState.Song or SessionState.Everywhere;
        public bool IsFull => PlayerContainer.Players.Count >= MAX_PLAYERS;
        public bool CanClickCards => !IsStartingSong && !IsHidden && !DialogManager.Instance.IsDialogShowing;

        private bool IsJoinBlocked => !CanClickCards || IsFull;

        public OvershellRules Rules => new(_songSession.Song, IsEverywhere, _songSession.Instruments, _seats);

        public event Action<SeatingChange> SeatingChanged;
        public event Action FocusChanged;
        public event Action BandStatusChanged;
        public event Action<BandChange, CardModel> BandChanged;
        public event Action<CardModel> CardReset;

        public void OpenForSong(SongContext song)
        {
            Close();
            var instruments = new List<Instrument>();
            PlayerSelectionRules.CollectSongInstruments(song.CurrentSong, song.Songs, instruments);
            _songSession = SongSession.ForSong(song, instruments);
            Open(SessionState.Song);
        }

        public void OpenEverywhere()
        {
            Close();
            _songSession = SongSession.None;
            Open(SessionState.Everywhere);
        }

        public void Close()
        {
            if (!IsOpen)
            {
                return;
            }

            _state = SessionState.Closed;
            _songSession = SongSession.None;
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
                bool isVocalChartLeader = rules.VocalChartLeader(card) == card;
                if (!chart.HasValue || !rules.CanPlayVocalChart(chart.Value) ||
                    (!isVocalChartLeader && rules.LeaderChartPreference(card) != chart.Value))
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
            CardInitializer.CollectOptionsAndPlay(card, rules);
            ClearBlockedVocalReadiness(card);
            NotifyBandStatusChanged();
            return true;
        }

        public void ChangeInputMode(CardModel card, GameMode mode)
        {
            if (!GameModeSwitch.Switch(card.Player, mode))
            {
                return;
            }

            if (!IsEverywhere)
            {
                if (CardInitializer.TryAutoSelectInstrument(card, Rules))
                {
                    CardInitializer.CollectOptions(card, Rules);
                }
                else if (card.HasChosenInstrument)
                {
                    CardInitializer.OpenInstrumentChoice(card, Rules);
                }
            }

            GameModeSwitch.AnnouncePartChanged(card.Player.Profile);
            ClearBlockedVocalReadinessIfSongMode(card);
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
            PlayerContainer.SaveProfiles();
        }

        public void FinishMicrophoneSetup(CardModel card)
        {
            if (card.Player.Profile.GameMode != GameMode.Vocals)
            {
                return;
            }

            if (!IsEverywhere && CardInitializer.TryAutoSelectInstrument(card, Rules))
            {
                CardInitializer.CollectOptions(card, Rules);
            }

            ClearBlockedVocalReadinessIfSongMode(card);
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

        private void ClearBlockedVocalReadinessIfSongMode(CardModel changed)
        {
            if (!IsEverywhere)
            {
                ClearBlockedVocalReadiness(changed);
            }
        }

        private void ClearBlockedVocalReadiness(CardModel changed)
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

                if (Rules.GetReadyBlocker(seat).HasValue)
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
            bool choosable = Rules.IsChoosable(card, profile);
            CardModel displacedHolder = null;
            bool swapped = choosable && _joiner.TrySwapProfile(card, profile, out displacedHolder);
            if (displacedHolder != null)
            {
                CardReset?.Invoke(displacedHolder);
            }

            if (!choosable || !swapped)
            {
                BandChanged?.Invoke(BandChange.Profiles, null);
                return false;
            }

            if (!profile.IsBot)
            {
                profile.ClaimProfile();
            }

            if (CardInitializer.StartWithChosenProfile(card, Rules))
            {
                ClearBlockedVocalReadinessIfSongMode(card);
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
            CardInitializer.Initialize(card, Rules);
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
            if (player != null)
            {
                return FindCard(player);
            }

            return IsEverywhere ? null : FocusedCard;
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
                CardInitializer.Initialize(card, Rules);
            }

            SyncSeating(SeatingChange.Opened);
        }

        private void SyncSeating(SeatingChange change)
        {
            if (!IsOpen)
            {
                return;
            }

            PlayerContainer.SetPlayerOrder(_seats.PlayersInSeatOrder());
            _seats.Settle();
            SyncMicrophoneListening();

            SeatingChanged?.Invoke(change);
            ClearBlockedVocalReadinessAfterSeating(change);

            NotifyBandStatusChanged();
        }

        private void ClearBlockedVocalReadinessAfterSeating(SeatingChange change)
        {
            if (!IsEverywhere && change != SeatingChange.Opened)
            {
                ClearBlockedVocalReadiness(null);
            }
        }

        public bool IsSpareSeat(int seatIndex) => _seats.IsSpareSeat(seatIndex);
    }
}
