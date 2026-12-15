using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Gameplay.Visuals;
using YARG.Input;
using YARG.Input.Serialization;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    internal enum StripMode
    {
        Closed,
        MenuStrip,
        MenuStripHidden,
        Song,
        SongStarting,
    }

    internal enum SeatChange
    {
        Opened,
        Joined,
        Added,
        Left,
        Moved,
        ProfileChanged,
    }

    internal enum ProfilePickResult
    {
        Free,
        Swap,
        HolderLeaves,
        SameProfile,
        Failed,
    }

    internal enum ReadyBlockerPlace
    {
        TopLabel,
        InstrumentRow,
        MicrophonesRow,
    }

    internal enum CardClassification
    {
        Ready,
        SittingOut,
        LockedSittingOut,
        Stuck,
        Undecided,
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
    /// Which vocal chart one singer effectively gets: their leader's chart after resolution for
    /// this song, whether resolution fell back, and whose chart a follower is following.
    /// </summary>
    internal readonly struct VocalChartInfo
    {
        public readonly Card Leader;
        public readonly bool IsLeader;
        public readonly VocalChartSelection EffectiveChart;
        public readonly bool IsFallback;
        public readonly string FollowingName;
        public readonly bool PlayableEverySong;

        public VocalChartInfo(Card leader, bool isLeader, VocalChartSelection effectiveChart,
            bool isFallback, string followingName, bool playableEverySong)
        {
            Leader = leader;
            IsLeader = isLeader;
            EffectiveChart = effectiveChart;
            IsFallback = isFallback;
            FollowingName = followingName;
            PlayableEverySong = playableEverySong;
        }
    }

    /// <summary>
    /// How a card starts: the phase and readiness it enters, which instrument (if any) was
    /// auto-selected and the options collected for it, and whether it is locked sitting out or
    /// forced to vocals.
    /// </summary>
    internal readonly struct InitialSetup
    {
        public readonly CardPhase Phase;
        public readonly CardReadiness Readiness;
        public readonly Instrument? Instrument;
        public readonly PartyVocalsChartPreference? VocalChart;
        public readonly CardOptions Options;
        public readonly bool IsLockedSittingOut;
        public readonly bool ForceVocals;

        public InitialSetup(CardPhase phase, CardReadiness readiness, Instrument? instrument,
            PartyVocalsChartPreference? vocalChart, CardOptions options, bool isLockedSittingOut,
            bool forceVocals)
        {
            Phase = phase;
            Readiness = readiness;
            Instrument = instrument;
            VocalChart = vocalChart;
            Options = options;
            IsLockedSittingOut = isLockedSittingOut;
            ForceVocals = forceVocals;
        }
    }

    /// <summary>
    /// The band session: seats and focus, joining/leaving and profile swaps, card initialisation,
    /// and the band-wide rules (vocal leader, readiness classification and blockers, who may pick
    /// what). Modes: Closed, Song and SongStarting (song mode), or MenuStrip and
    /// MenuStripHidden (menu-strip mode). Event contract: per-card changes publish `Card.Changed`
    /// only on affected cards; whichever caller changed the band then publishes `CardsChanged`
    /// itself, or it arrives via `SyncSeating`.
    /// </summary>
    internal sealed class Band
    {
        internal const int MIN_SEATS = 4;
        public const int MAX_PLAYERS = HighwayCameraRendering.MAX_MATRICES;

        private enum BandChange
        {
            Microphones,
            MicrophoneListeners,
            Vocals,
            Profiles,
            Seats,
        }

        private readonly BandOutside _outside;
        private readonly OptionRules _rules;
        private readonly List<Card> _seats = new();
        private Card _focused;
        private StripMode _state = StripMode.Closed;
        private SongChoice _songs = SongChoice.NONE;
        internal bool RingTemplateAvailable { get; set; }
        private IReadOnlyList<Instrument> _songInstruments = new Instrument[0];

        public Band(BandOutside outside, OptionRules rules)
        {
            _outside = outside;
            _rules = rules;
        }

        internal BandOutside Outside => _outside;
        internal OptionRules Rules => _rules;
        public SongChoice Songs => _songs;
        public IReadOnlyList<Instrument> SongInstruments => _songInstruments;
        public StripMode State => _state;
        public bool IsOpen => _state != StripMode.Closed;
        public bool IsEverywhere => _state is StripMode.MenuStrip or StripMode.MenuStripHidden;
        public bool IsHidden => _state == StripMode.MenuStripHidden;
        public bool IsShowingCards => _state is StripMode.Song or StripMode.MenuStrip;
        public bool IsSongStarting => _state == StripMode.SongStarting;
        public bool IsFull => _outside.Players.Count >= MAX_PLAYERS;

        public bool CanClickCards =>
            !IsSongStarting && !IsHidden && !_outside.DialogShowing;

        public bool CanAcceptJoins => CanClickCards && !IsFull;

        public IReadOnlyList<Card> CardsInSeatOrder => OccupiedCards();

        public IReadOnlyList<Seat> Seats
        {
            get
            {
                var seats = new List<Seat>(_seats.Count);
                for (int i = 0; i < _seats.Count; i++)
                {
                    seats.Add(new Seat(
                        index: i,
                        card: _seats[i]));
                }

                return seats;
            }
        }

        public int OccupiedCount => _seats.Count(card => card != null);
        public Card FocusedCard => _focused;
        public int FocusSeatIndex => _focused != null ? _seats.IndexOf(_focused) : -1;
        public bool AnyoneJoining => _seats.Exists(card => card != null && card.IsJoining);

        public bool CanStart
        {
            get
            {
                ComputeBand(
                    anyCardReady: out bool anyCardReady,
                    everyOccupiedCardDecided: out bool everyOccupiedCardDecided);
                return everyOccupiedCardDecided && anyCardReady;
            }
        }

        public bool ConfirmEnabled
        {
            get
            {
                foreach (var card in OccupiedCards())
                {
                    var status = ClassificationOf(card);
                    if (status is not (CardClassification.Stuck or CardClassification.LockedSittingOut))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public Card TapOwner
        {
            get
            {
                foreach (var card in _seats)
                {
                    if (card != null && card.IsOnMicrophonesScreen)
                    {
                        return card;
                    }
                }

                return null;
            }
        }

        public event Action<SeatChange, bool> SeatingChanged;
        public event Action CardsChanged;
        public event Action FocusChanged;
        public event Action<Card> CardAdded;
        public event Action<Card> CardRemoved;

        public void Open(SongChoice songs)
        {
            Close();
            _songs = songs;
            _songInstruments = songs.CurrentSong == null
                ? new Instrument[0]
                : _rules.SongInstruments(songs);
            _state = songs.CurrentSong == null ? StripMode.MenuStrip : StripMode.Song;

            var cards = new List<Card>(_outside.Players.Count);
            foreach (var player in _outside.Players)
            {
                cards.Add(new Card(
                    band: this,
                    songs: songs,
                    player: player,
                    joinDevice: null));
            }

            SeatAll(cards);
            foreach (var card in cards)
            {
                Initialize(card);
                CardAdded?.Invoke(card);
            }

            SyncSeating(change: SeatChange.Opened);
        }

        public void Close()
        {
            if (!IsOpen)
            {
                return;
            }

            _state = StripMode.Closed;
            _songs = SongChoice.NONE;
            _songInstruments = new Instrument[0];
            foreach (var card in JoiningCards())
            {
                _outside.DisposePlayer(card.Player);
            }

            _seats.Clear();
            _focused = null;
        }

        public void DisposeAllCards()
        {
            foreach (var card in JoiningCards())
            {
                _outside.DisposePlayer(card.Player);
            }

            _seats.Clear();
            _focused = null;
            _state = StripMode.Closed;
            _songs = SongChoice.NONE;
            _songInstruments = new Instrument[0];
        }

        public bool Hide()
        {
            if (!IsEverywhere || IsHidden)
            {
                return false;
            }

            _state = StripMode.MenuStripHidden;
            PutAwayCards();
            return true;
        }

        public bool Unhide()
        {
            if (!IsEverywhere || !IsHidden)
            {
                return false;
            }

            _state = StripMode.MenuStrip;
            return true;
        }

        public void BeginSongStart() => _state = StripMode.SongStarting;

        public void CancelSongStart()
        {
            if (IsSongStarting)
            {
                _state = StripMode.Song;
            }
        }

        public void FinalizeSongStart()
        {
            foreach (var card in OccupiedCards())
            {
                card.Player.SittingOut = IsSittingOut(card);
            }

            var vocalLeader = FirstSinger();
            if (vocalLeader != null)
            {
                _outside.ShareVocalModifiers(
                    leader: vocalLeader.Player,
                    players: PlayersInSeatOrder());
            }
        }

        public Card AddPlayerCard(YargPlayer player, InputDevice joinDevice)
        {
            var card = new Card(
                band: this,
                songs: _songs,
                player: player,
                joinDevice: joinDevice);
            SeatNewCard(card);
            CardAdded?.Invoke(card);
            return card;
        }

        public bool RemoveCard(Card card, bool forgetRememberedSeat)
        {
            int index = _seats.IndexOf(card);
            if (index < 0)
            {
                return false;
            }

            if (forgetRememberedSeat)
            {
                SeatMemory.Forget(card.Player);
            }

            _seats[index] = null;
            if (card == _focused)
            {
                _focused = NearestCard(
                        startIndex: index + 1,
                        step: 1) ??
                    NearestCard(
                        startIndex: index - 1,
                        step: -1);
            }

            CardRemoved?.Invoke(card);
            return true;
        }

        public void AddExternalPlayer(YargPlayer player)
        {
            if (_outside.SuppressingOwnPlayerChanges || CardFor(player) != null)
            {
                return;
            }

            var card = AddPlayerCard(
                player: player,
                joinDevice: null);
            Initialize(card);
            SyncSeating(change: SeatChange.Added);
        }

        public void RemoveExternalPlayer(YargPlayer player)
        {
            SeatMemory.Forget(player);
            if (_outside.SuppressingOwnPlayerChanges)
            {
                return;
            }

            var removed = CardFor(player);
            if (removed != null)
            {
                RemoveCard(
                    card: removed,
                    forgetRememberedSeat: false);
                SyncSeating(
                    change: SeatChange.Left,
                    hadRemoval: true);
            }
        }

        public Card CardFor(YargPlayer player)
        {
            if (player != null)
            {
                return _seats.Find(card => card != null && card.Player == player);
            }

            return IsEverywhere ? null : _focused;
        }

        public void Initialize(Card card)
        {
            var setup = ChooseInitialSetup(card);
            card.ApplyStart(
                phase: setup.Phase,
                readiness: setup.Readiness,
                options: setup.Options,
                lockedSittingOut: setup.IsLockedSittingOut);
        }

        public ProfilePickResult PickProfile(Card picker, YargProfile target)
        {
            var outcome = ProfilePickOutcomeFor(
                picker: picker,
                target: target);
            if (outcome == ProfilePickResult.Failed)
            {
                NotifyBandChange(
                    change: BandChange.Profiles,
                    source: null);
                return outcome;
            }

            bool swapped = TrySwapProfile(
                card: picker,
                profile: target,
                out var displacedHolder);
            if (displacedHolder != null)
            {
                if (StartWithChosenProfile(displacedHolder))
                {
                    UnreadyBlockedVocalistsIfSongMode(displacedHolder);
                }

                displacedHolder.ResetScreen();
            }

            if (!swapped)
            {
                NotifyBandChange(
                    change: BandChange.Profiles,
                    source: null);
                return ProfilePickResult.Failed;
            }

            if (!target.IsBot)
            {
                target.ClaimProfile();
            }

            if (StartWithChosenProfile(picker))
            {
                UnreadyBlockedVocalistsIfSongMode(picker);
            }

            SyncSeating(
                change: SeatChange.ProfileChanged,
                hadRemoval: outcome == ProfilePickResult.HolderLeaves);
            NotifyBandChange(
                change: BandChange.Profiles,
                source: picker);
            _outside.SaveProfiles();
            return outcome;
        }

        public bool JoinDevice(InputDevice device)
        {
            var profile = DeviceJoinProfile(device);
            if (profile == null)
            {
                return false;
            }

            var player = _outside.CreatePlayer(
                profile: profile,
                resolveDevices: false);
            if (player == null)
            {
                return false;
            }

            _outside.AttachJoinDevice(
                player: player,
                device: device);
            AddPlayerCard(
                player: player,
                joinDevice: device);
            SyncSeating(change: SeatChange.Joined);
            return true;
        }

        public bool ClickJoinSeat(int seatIndex)
        {
            if (!CanAcceptJoins || !IsEmptySeat(seatIndex))
            {
                return false;
            }

            var profile = SeatJoinProfile();
            if (profile == null)
            {
                return false;
            }

            var player = _outside.CreatePlayer(
                profile: profile,
                resolveDevices: true);
            if (player == null)
            {
                return false;
            }

            var card = new Card(
                band: this,
                songs: _songs,
                player: player,
                joinDevice: null);
            card.AttachToProfile(
                player: player,
                joinDevice: null);
            _focused ??= card;
            _seats[seatIndex] = card;
            CardAdded?.Invoke(card);
            SyncSeating(change: SeatChange.Joined);
            return true;
        }

        public bool MoveSeat(Card card, int direction)
        {
            int current = _seats.IndexOf(card);
            int destination = current + direction;
            if (!CanMoveSeat(
                card: card,
                direction: direction))
            {
                return false;
            }

            (_seats[current], _seats[destination]) = (_seats[destination], _seats[current]);
            SyncSeating(change: SeatChange.Moved);
            NotifyBandChange(
                change: BandChange.Seats,
                source: card);
            _outside.SaveProfiles();
            return true;
        }

        public bool CanMoveSeat(Card card, int direction)
        {
            int destination = _seats.IndexOf(card) + direction;
            bool insideRow = destination >= 0 && destination < _seats.Count;
            return insideRow && !IsSpareSeat(destination);
        }

        public void SettleSeats()
        {
            int spareSeatCount = AnyoneJoining ? 0 : 1;
            ResizeSeats(Math.Max(
                MIN_SEATS,
                OccupiedCount + spareSeatCount));
            SeatMemory.Clear();
            for (int i = 0; i < _seats.Count; i++)
            {
                var card = _seats[i];
                if (card != null)
                {
                    SeatMemory.Remember(
                        player: card.Player,
                        seatIndex: i);
                }
            }
        }

        public bool FocusCard(Card card)
        {
            if (card == _focused)
            {
                return false;
            }

            _focused = card;
            FocusChanged?.Invoke();
            return true;
        }

        public bool MoveFocusBy(int delta)
        {
            var next = NearestCard(
                startIndex: _seats.IndexOf(_focused) + delta,
                step: delta);
            if (next == null)
            {
                return false;
            }

            return FocusCard(next);
        }

        public bool IsEmptySeat(int seatIndex) =>
            seatIndex >= 0 && seatIndex < _seats.Count && _seats[seatIndex] == null;

        public bool IsSpareSeat(int seatIndex) =>
            _seats.Count > MIN_SEATS && IsEmptySeat(seatIndex);

        public bool ToggleReady(Card card)
        {
            bool canReady = card.IsReady || !BlockerFor(card).HasValue;
            if (!card.TryToggleReady(canReady: canReady))
            {
                return false;
            }

            PublishCardsChanged();
            return true;
        }

        public bool ApplyInstrumentPick(Card card, Instrument instrument,
            PartyVocalsChartPreference? chart = null)
        {
            if (!_rules.IsPickable(
                card: card,
                instrument: instrument,
                playableOnly: false))
            {
                return false;
            }

            var profile = card.Player.Profile;
            if (instrument == Instrument.PartyVocals)
            {
                bool isVocalChartLeader = LeaderFor(card) == card;
                if (!chart.HasValue ||
                    !_rules.CanPlayChartEverySong(
                        preference: chart.Value,
                        songs: _songs) ||
                    (!isVocalChartLeader && LeaderChartPreference(card) != chart.Value))
                {
                    return false;
                }

                if (isVocalChartLeader)
                {
                    profile.PartyVocalsChartPreference = chart.Value;
                }
            }

            _outside.PickInstrumentOnProfile(
                profile: profile,
                instrument: instrument,
                available: _songInstruments);
            if (!_outside.IsEnginePresetAllowed(
                mode: profile.GameMode,
                enginePresetId: profile.EnginePreset))
            {
                profile.EnginePreset = EnginePreset.Default.Id;
            }

            _outside.AnnouncePartChanged(profile);
            CollectOptionsAndPlay(card);
            UnreadyBlockedVocalists(card);
            PublishCardsChanged();
            return true;
        }

        public void ChangeInputMode(Card card, GameMode mode)
        {
            if (!SwitchMode(
                player: card.Player,
                mode: mode))
            {
                return;
            }

            if (!IsEverywhere)
            {
                if (_rules.AutoSelectedInstrument(card).HasValue)
                {
                    CollectOptions(card);
                }
                else if (card.HasChosenInstrument)
                {
                    OpenInstrumentChoice(card);
                }
            }

            _outside.AnnouncePartChanged(card.Player.Profile);
            UnreadyBlockedVocalistsIfSongMode(card);
        }

        public void SetDifficulty(Card card, Difficulty difficulty)
        {
            EditProfile(
                card: card,
                edit: profile =>
                {
                    profile.CurrentDifficulty = difficulty;
                    profile.DifficultyFallback = difficulty;
                });
        }

        public void EditProfile(Card card, Action<YargProfile> edit)
        {
            edit(card.Player.Profile);
            SaveCardProfile(card.Player.Profile);
        }

        public void FinishMicSetup(Card card)
        {
            if (card.Player.Profile.GameMode != GameMode.Vocals)
            {
                return;
            }

            if (!IsEverywhere && _rules.AutoSelectedInstrument(card).HasValue)
            {
                CollectOptions(card);
            }

            UnreadyBlockedVocalistsIfSongMode(card);
            PublishCardsChanged();
        }

        public void RemoveMicrophone(Card card, MicDevice device)
        {
            _outside.RemoveMic(
                player: card.Player,
                mic: device);
            SaveMicrophoneChange();
        }

        public void RemoveMissingMicrophone(Card card, SerializedMic saved)
        {
            _outside.RemoveSavedMic(
                player: card.Player,
                mic: saved);
            SaveMicrophoneChange();
        }

        public void DropOut(Card card)
        {
            _outside.DisposePlayer(card.Player);
            RemoveCard(
                card: card,
                forgetRememberedSeat: false);
            SyncSeating(
                change: SeatChange.Left,
                hadRemoval: true);
        }

        public void IgnoreDevice(Card card)
        {
            _outside.IgnoreDevice(card.JoinDevice);
            DropOut(card);
        }

        public void ClaimTappedMic(MicDevice mic, bool isDoubleTap)
        {
            _ = mic;
            _ = isDoubleTap;
            SaveMicrophoneChange();
        }

        public void NotifyCardChanged(Card card) => card.Refresh();

        public void PublishCardsChanged()
        {
            if (IsOpen)
            {
                CardsChanged?.Invoke();
            }
        }

        public void SyncMicrophoneListening() => PublishCardsChanged();

        public void NotifyMicrophoneListenersChanged() =>
            NotifyBandChange(
                change: BandChange.MicrophoneListeners,
                source: null);

        public void HandleMicDevicesChanged() => RefreshMicrophoneCards();

        public Card LeaderFor(Card card) => FirstSingerBefore(card) ?? card;

        public bool IsFollowingLeader(Card card) => LeaderFor(card) != card;

        public VocalChartInfo VocalChartFor(Card card)
        {
            var leader = LeaderFor(card);
            var preference = leader.Player.Profile.PartyVocalsChartPreference;
            var requested = _outside.VocalChartForPreference(preference);
            bool isLeader = leader == card;
            if (_songs.CurrentSong == null)
            {
                return new VocalChartInfo(
                    leader: leader,
                    isLeader: isLeader,
                    effectiveChart: requested,
                    isFallback: false,
                    followingName: isLeader ? null : leader.Player.Profile.Name,
                    playableEverySong: false);
            }

            bool resolved = _outside.TryResolveVocalChart(
                song: _songs.CurrentSong,
                requested: requested,
                effective: out var effective);
            return new VocalChartInfo(
                leader: leader,
                isLeader: isLeader,
                effectiveChart: resolved ? effective : requested,
                isFallback: resolved && effective != requested,
                followingName: isLeader ? null : leader.Player.Profile.Name,
                playableEverySong: _rules.CanPlayChartEverySong(
                    preference: preference,
                    songs: _songs));
        }

        public ReadyBlocker? BlockerFor(Card card)
        {
            var player = card.Player;
            if (IsEverywhere || player.IsReplay)
            {
                return null;
            }

            if (player.Profile.GameMode != GameMode.Vocals)
            {
                return _rules.HasPlayableInstrument(card)
                    ? null
                    : new ReadyBlocker(
                        text: _outside.NoPlayableInstrumentsText(player),
                        place: ReadyBlockerPlace.TopLabel);
            }

            if (!_songInstruments.Contains(Instrument.PartyVocals))
            {
                return new ReadyBlocker(
                    text: _outside.Text("Menu.DifficultySelect.Band.NoVocalsPart"),
                    place: ReadyBlockerPlace.TopLabel);
            }

            if (_outside.IsMissingMicrophone(player))
            {
                return new ReadyBlocker(
                    text: _outside.Text("Menu.DifficultySelect.Band.NoMicrophone"),
                    place: ReadyBlockerPlace.MicrophonesRow);
            }

            if (_outside.ExceedsVocalMicLimit(player))
            {
                return new ReadyBlocker(
                    text: _outside.Text("Menu.DifficultySelect.PartyMicLimit"),
                    place: ReadyBlockerPlace.MicrophonesRow);
            }

            return _rules.CanPlayChartEverySong(
                preference: LeaderChartPreference(card),
                songs: _songs)
                ? null
                : new ReadyBlocker(
                    text: _outside.Text("Menu.DifficultySelect.ChartUnavailable"),
                    place: ReadyBlockerPlace.InstrumentRow);
        }

        public CardClassification ClassificationOf(Card card)
        {
            if (card.Screen == ScreenId.SittingOut)
            {
                return IsInstrumentLocked(card)
                    ? CardClassification.LockedSittingOut
                    : CardClassification.SittingOut;
            }

            bool instrumentScreenHasNothingPlayable =
                card.Screen == ScreenId.Instrument && !_rules.HasPlayableInstrument(card);
            if (instrumentScreenHasNothingPlayable)
            {
                return card.IsAtHome ? CardClassification.SittingOut : CardClassification.Stuck;
            }

            bool mainScreenHasNothingPickable =
                !IsEverywhere && card.Screen == ScreenId.Main && !_rules.HasPickableInstrument(card);
            if (mainScreenHasNothingPickable)
            {
                return CardClassification.SittingOut;
            }

            bool isReadyAndUnblocked =
                card.Screen == ScreenId.Main && card.IsReady && !BlockerFor(card).HasValue;
            return isReadyAndUnblocked ? CardClassification.Ready : CardClassification.Undecided;
        }

        public bool CountsAsSittingOut(Card card)
        {
            if (card.Screen == ScreenId.SittingOut)
            {
                return true;
            }

            bool instrumentScreenHasNothingPlayable =
                card.Screen == ScreenId.Instrument && !_rules.HasPlayableInstrument(card);
            if (instrumentScreenHasNothingPlayable)
            {
                return true;
            }

            return !IsEverywhere && card.Screen == ScreenId.Main && !_rules.HasPickableInstrument(card);
        }

        public bool IsSittingOut(Card card) =>
            ClassificationOf(card) is CardClassification.SittingOut
                or CardClassification.Stuck
                or CardClassification.LockedSittingOut;

        public bool IsInstrumentLocked(Card card) =>
            _songs.IsCareer && card.Player.Profile.IsBot;

        public void UnreadyBlockedVocalists(Card changed)
        {
            foreach (var card in _seats)
            {
                if (card == null || card == changed || !card.IsReady)
                {
                    continue;
                }

                if (card.Player.Profile.GameMode != GameMode.Vocals)
                {
                    continue;
                }

                if (BlockerFor(card).HasValue)
                {
                    card.ClearReady();
                }
            }

            NotifyBandChange(
                change: BandChange.Vocals,
                source: changed);
        }

        public bool AnyControllerCardOpen()
        {
            foreach (var card in _seats)
            {
                if (card != null &&
                    card.IsExpanded &&
                    !CountsAsSittingOut(card) &&
                    card.Player.DeviceInfo.HasControllerAssigned)
                {
                    return true;
                }
            }

            return false;
        }

        internal IReadOnlyList<YargProfile> ChoosableProfiles(Card chooser) =>
            _outside.Profiles.Where(profile => IsChoosable(
                chooser: chooser,
                profile: profile)).ToList();

        internal IReadOnlyList<YargProfile> ChoosableBots(Card chooser) =>
            ChoosableProfiles(chooser).Where(profile => profile.IsBot).ToList();

        internal void CollectOptions(Card card) => card.ReplaceOptions(_rules.Collect(card));

        internal void SaveCardProfile(YargProfile profile)
        {
            _outside.NotifyProfileChanged(profile);
            _outside.SaveProfiles();
        }

        private void ComputeBand(out bool anyCardReady, out bool everyOccupiedCardDecided)
        {
            anyCardReady = false;
            var occupied = OccupiedCards();
            everyOccupiedCardDecided = occupied.Count > 0;
            foreach (var card in occupied)
            {
                var status = ClassificationOf(card);
                if (status == CardClassification.Ready)
                {
                    anyCardReady = true;
                }
                else if (status == CardClassification.Undecided)
                {
                    everyOccupiedCardDecided = false;
                }
            }
        }

        private InitialSetup ChooseInitialSetup(Card card)
        {
            var profile = card.Player.Profile;
            bool forceVocals = card.IsControllerlessClickJoin;
            if (IsEverywhere)
            {
                return new InitialSetup(
                    phase: CardPhase.Playing,
                    readiness: CardReadiness.Collapsed,
                    instrument: null,
                    vocalChart: null,
                    options: null,
                    isLockedSittingOut: false,
                    forceVocals: forceVocals);
            }

            profile.RestoreSavedModifiers();
            if (IsInstrumentLocked(card))
            {
                return new InitialSetup(
                    phase: CardPhase.SittingOut,
                    readiness: CardReadiness.Open,
                    instrument: null,
                    vocalChart: null,
                    options: null,
                    isLockedSittingOut: true,
                    forceVocals: forceVocals);
            }

            if (_rules.AutoSelectedInstrument(card) is Instrument autoSelected)
            {
                return new InitialSetup(
                    phase: CardPhase.Playing,
                    readiness: CardReadiness.Open,
                    instrument: autoSelected,
                    vocalChart: autoSelected == Instrument.PartyVocals
                        ? LeaderChartPreference(card)
                        : null,
                    options: _rules.Collect(card),
                    isLockedSittingOut: false,
                    forceVocals: forceVocals);
            }

            if (_rules.HasPickableInstrument(card))
            {
                return new InitialSetup(
                    phase: CardPhase.PickingInstrument,
                    readiness: CardReadiness.Open,
                    instrument: null,
                    vocalChart: null,
                    options: null,
                    isLockedSittingOut: false,
                    forceVocals: forceVocals);
            }

            return new InitialSetup(
                phase: CardPhase.Playing,
                readiness: CardReadiness.Open,
                instrument: profile.CurrentInstrument,
                vocalChart: null,
                options: _rules.Collect(card),
                isLockedSittingOut: false,
                forceVocals: forceVocals);
        }

        private bool StartWithChosenProfile(Card card)
        {
            SyncModeToController(card.Player);
            if (!card.IsControllerlessClickJoin)
            {
                Initialize(card);
                return false;
            }

            SwitchMode(
                player: card.Player,
                mode: GameMode.Vocals);
            _outside.AnnouncePartChanged(card.Player.Profile);
            if (IsEverywhere)
            {
                Initialize(card);
                return true;
            }

            card.Player.Profile.RestoreSavedModifiers();
            CollectOptionsAndPlay(card);
            return true;
        }

        private void CollectOptionsAndPlay(Card card)
        {
            CollectOptions(card);
            card.ApplyStart(
                phase: CardPhase.Playing,
                readiness: CardReadiness.Open,
                options: null,
                lockedSittingOut: false);
        }

        private void OpenInstrumentChoice(Card card)
        {
            if (_rules.HasPickableInstrument(card))
            {
                card.ApplyStart(
                    phase: CardPhase.PickingInstrument,
                    readiness: CardReadiness.Open,
                    options: null,
                    lockedSittingOut: false);
                return;
            }

            CollectOptionsAndPlay(card);
        }

        private bool SwitchMode(YargPlayer player, GameMode mode)
        {
            var profile = player.Profile;
            if (profile.GameMode == mode)
            {
                return false;
            }

            _outside.ApplyModeDefaults(
                profile: profile,
                mode: mode);
            player.DeviceInfo.RefreshGameMode();
            return true;
        }

        private void SyncModeToController(YargPlayer player)
        {
            if (!NeedsControllerMode(player))
            {
                return;
            }

            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                if (mode == GameMode.Vocals)
                {
                    continue;
                }

                if (!player.DeviceInfo.HasGameplayBindingsForMode(mode))
                {
                    continue;
                }

                SwitchMode(
                    player: player,
                    mode: mode);
                _outside.AnnouncePartChanged(player.Profile);
                return;
            }
        }

        private static bool NeedsControllerMode(YargPlayer player)
        {
            var profile = player.Profile;
            var deviceInfo = player.DeviceInfo;
            if (profile.IsBot || !deviceInfo.HasControllerAssigned)
            {
                return false;
            }

            if (deviceInfo.HasGameplayBindingsForMode(profile.GameMode))
            {
                return false;
            }

            bool vocalWithMic = profile.GameMode == GameMode.Vocals && deviceInfo.HasMicrophoneAssigned;
            return !vocalWithMic;
        }

        private ProfilePickResult ProfilePickOutcomeFor(Card picker, YargProfile target)
        {
            if (target == picker.Player.Profile)
            {
                return ProfilePickResult.SameProfile;
            }

            if (!IsChoosable(
                chooser: picker,
                profile: target))
            {
                return ProfilePickResult.Failed;
            }

            var holder = FindHolder(
                picker: picker,
                target: target);
            if (!CanTakeProfile(
                profile: target,
                holder: holder?.Player))
            {
                return ProfilePickResult.Failed;
            }

            if (holder == null)
            {
                return ProfilePickResult.Free;
            }

            bool holderLeaves = holder.Player.Profile.IsBot || holder.Player.IsReplay;
            return holderLeaves ? ProfilePickResult.HolderLeaves : ProfilePickResult.Swap;
        }

        private bool IsChoosable(Card chooser, YargProfile profile)
        {
            foreach (var seat in _seats)
            {
                if (seat == null || seat == chooser)
                {
                    continue;
                }

                bool heldByController =
                    !seat.IsJoining &&
                    seat.Player.Profile == profile &&
                    seat.Player.DeviceInfo.HasControllerAssigned;
                if (heldByController)
                {
                    return false;
                }
            }

            return true;
        }

        private bool CanTakeProfile(YargProfile profile, YargPlayer holder)
        {
            bool isFree = ! _outside.IsProfileTaken(profile) ||
                (holder != null && holder.Profile == profile);
            return _outside.Profiles.Contains(profile) && isFree;
        }

        private Card FindHolder(Card picker, YargProfile target) =>
            _seats.Find(card => card != null && card != picker && card.Player.Profile == target);

        private bool TrySwapProfile(Card card, YargProfile profile, out Card displacedHolder)
        {
            displacedHolder = null;
            if (profile == card.Player.Profile)
            {
                return true;
            }

            var holder = FindHolder(
                picker: card,
                target: profile);
            if (!CanTakeProfile(
                profile: profile,
                holder: holder?.Player))
            {
                return false;
            }

            if (holder == null)
            {
                SwapProfile(
                    card: card,
                    profile: profile);
            }
            else
            {
                displacedHolder = StealProfile(
                    picker: card,
                    holder: holder,
                    target: profile);
            }

            return true;
        }

        private void SwapProfile(Card card, YargProfile profile)
        {
            var live = LiveDevice(card);
            _outside.DisposePlayer(card.Player);
            AttachJoin(
                card: card,
                profile: profile,
                liveDevice: live,
                joinDevice: EffectiveJoinDevice(
                    card: card,
                    live: live));
        }

        private Card StealProfile(Card picker, Card holder, YargProfile target)
        {
            var pickerPreviousProfile = picker.Player.Profile;
            var pickerLiveDevice = LiveDevice(picker);
            var holderLiveDevice = LiveDevice(holder);
            bool holderStaysSeated = !holder.Player.Profile.IsBot && !holder.Player.IsReplay;

            _outside.DisposePlayer(holder.Player);
            _outside.DisposePlayer(picker.Player);
            AttachJoin(
                card: picker,
                profile: target,
                liveDevice: pickerLiveDevice,
                joinDevice: EffectiveJoinDevice(
                    card: picker,
                    live: pickerLiveDevice));
            if (!holderStaysSeated)
            {
                RemoveCard(
                    card: holder,
                    forgetRememberedSeat: false);
                return null;
            }

            AttachJoin(
                card: holder,
                profile: pickerPreviousProfile,
                liveDevice: holderLiveDevice,
                joinDevice: EffectiveJoinDevice(
                    card: holder,
                    live: holderLiveDevice));
            return holder;
        }

        private void AttachJoin(Card card, YargProfile profile, InputDevice liveDevice, InputDevice joinDevice)
        {
            var player = _outside.CreatePlayer(
                profile: profile,
                resolveDevices: liveDevice == null);
            if (player == null)
            {
                return;
            }

            _outside.AttachJoinDevice(
                player: player,
                device: liveDevice);
            if (liveDevice == null && joinDevice != null)
            {
                player.DeviceInfo.RememberDropped(joinDevice);
            }

            card.AttachToProfile(
                player: player,
                joinDevice: joinDevice);
        }

        private InputDevice LiveDevice(Card card)
        {
            var controllers = card.Player.DeviceInfo.Controllers;
            var joinedBy = card.JoinDevice;
            if (joinedBy == null)
            {
                foreach (var controller in controllers)
                {
                    return controller;
                }

                return null;
            }

            var serialized = joinedBy.Serialize();
            foreach (var controller in controllers)
            {
                if (serialized.MatchesDevice(controller))
                {
                    return controller;
                }
            }

            return null;
        }

        private static InputDevice EffectiveJoinDevice(Card card, InputDevice live) => live ?? card.JoinDevice;

        private YargProfile DeviceJoinProfile(InputDevice device)
        {
            var associated = _outside.ProfileForDevice(device);
            if (associated != null)
            {
                return associated;
            }

            YargProfile best = null;
            foreach (var profile in _outside.Profiles)
            {
                if (profile.IsBot || _outside.IsProfileTaken(profile))
                {
                    continue;
                }

                if (best == null || profile.LastUsed > best.LastUsed)
                {
                    best = profile;
                }
            }

            return best;
        }

        private YargProfile SeatJoinProfile()
        {
            YargProfile best = null;
            foreach (var profile in _outside.Profiles)
            {
                if (_outside.IsProfileTaken(profile))
                {
                    continue;
                }

                if (best == null ||
                    (best.IsBot && !profile.IsBot) ||
                    (best.IsBot == profile.IsBot && profile.LastUsed > best.LastUsed))
                {
                    best = profile;
                }
            }

            return best;
        }

        private PartyVocalsChartPreference LeaderChartPreference(Card card) =>
            LeaderFor(card).Player.Profile.PartyVocalsChartPreference;

        private Card FirstSinger() => FirstSingerBefore(before: null);

        private Card FirstSingerBefore(Card before)
        {
            foreach (var seat in _seats)
            {
                if (before != null && seat == before)
                {
                    break;
                }

                if (seat != null &&
                    seat.HasChosenInstrument &&
                    !seat.Player.IsReplay &&
                    seat.Player.Profile.GameMode == GameMode.Vocals &&
                    !CountsAsSittingOut(seat))
                {
                    return seat;
                }
            }

            return null;
        }

        private void UnreadyBlockedVocalistsIfSongMode(Card changed)
        {
            if (!IsEverywhere)
            {
                UnreadyBlockedVocalists(changed);
            }
        }

        private void SaveMicrophoneChange()
        {
            _outside.SaveMicBindings();
            RefreshMicrophoneCards();
        }

        private void RefreshMicrophoneCards()
        {
            foreach (var card in OccupiedCards())
            {
                bool lostMicrophone = card.IsReady &&
                    card.Player.Profile.GameMode == GameMode.Vocals &&
                    _outside.IsMissingMicrophone(card.Player);
                if (lostMicrophone)
                {
                    card.ClearReady();
                }
            }

            NotifyBandChange(
                change: BandChange.Microphones,
                source: null);
            PublishCardsChanged();
        }

        private void NotifyBandChange(BandChange change, Card source)
        {
            foreach (var card in _seats)
            {
                if (card != null && CardReactsToBandChange(
                    card: card,
                    change: change,
                    source: source))
                {
                    card.Refresh();
                }
            }
        }

        private static bool CardReactsToBandChange(Card card, BandChange change, Card source)
        {
            if (card == source)
            {
                return false;
            }

            var profile = card.Player.Profile;
            return change switch
            {
                BandChange.Microphones => profile.GameMode == GameMode.Vocals || card.IsOnMicrophonesScreen,
                BandChange.MicrophoneListeners => card.IsOnMicrophonesScreen,
                BandChange.Vocals => IsVocalistOrPicking(
                    card: card,
                    profile: profile),
                BandChange.Profiles => card.IsJoining,
                BandChange.Seats => card.Screen == ScreenId.Position,
                _ => throw new ArgumentOutOfRangeException(nameof(change), change, null),
            };
        }

        private static bool IsVocalistOrPicking(Card card, YargProfile profile)
        {
            bool vocalist = card.HasChosenInstrument && profile.GameMode == GameMode.Vocals;
            return vocalist || card.Screen == ScreenId.Instrument;
        }

        private void PutAwayCards()
        {
            var joining = JoiningCards();
            var collapsed = new List<Card>();
            foreach (var card in _seats)
            {
                if (card != null && !card.IsJoining && card.IsExpanded)
                {
                    card.ApplyStart(
                        phase: CardPhase.Playing,
                        readiness: CardReadiness.Collapsed,
                        options: null,
                        lockedSittingOut: card.IsLockedSittingOut);
                    collapsed.Add(card);
                }
            }

            foreach (var card in joining)
            {
                _outside.DisposePlayer(card.Player);
                RemoveCard(
                    card: card,
                    forgetRememberedSeat: false);
            }

            if (joining.Count > 0)
            {
                SyncSeating(
                    change: SeatChange.Left,
                    hadRemoval: true);
            }

            foreach (var card in collapsed)
            {
                card.ResetScreen();
            }
        }

        private List<Card> JoiningCards()
        {
            var joining = new List<Card>();
            foreach (var card in _seats)
            {
                if (card != null && card.IsJoining)
                {
                    joining.Add(card);
                }
            }

            return joining;
        }

        private List<Card> OccupiedCards()
        {
            var cards = new List<Card>(OccupiedCount);
            foreach (var card in _seats)
            {
                if (card != null)
                {
                    cards.Add(card);
                }
            }

            return cards;
        }

        private List<YargPlayer> PlayersInSeatOrder() =>
            OccupiedCards().Select(card => card.Player).ToList();

        private Card NearestCard(int startIndex, int step)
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

        private void SeatNewCard(Card card)
        {
            _focused ??= card;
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

        private void SeatAll(List<Card> cards)
        {
            _seats.Clear();
            ResizeSeats(Math.Max(
                MIN_SEATS,
                cards.Count + 1));
            var withoutSavedSeat = new List<Card>();
            foreach (var card in cards)
            {
                if (SeatMemory.TryRememberedSeat(
                    player: card.Player,
                    seatIndex: out int savedSeat) &&
                    IsEmptySeat(savedSeat))
                {
                    _seats[savedSeat] = card;
                }
                else
                {
                    withoutSavedSeat.Add(card);
                }
            }

            var emptySeats = new Queue<int>();
            for (int i = 0; i < _seats.Count; i++)
            {
                if (_seats[i] == null)
                {
                    emptySeats.Enqueue(i);
                }
            }

            foreach (var card in withoutSavedSeat)
            {
                _seats[emptySeats.Dequeue()] = card;
            }

            _focused = NearestCard(
                startIndex: 0,
                step: 1);
        }

        private void ResizeSeats(int seatCount)
        {
            while (_seats.Count > seatCount)
            {
                _seats.RemoveAt(_seats.LastIndexOf(null));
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

        private void SyncSeating(SeatChange change, bool hadRemoval = false)
        {
            if (!IsOpen)
            {
                return;
            }

            _outside.WriteSeatOrder(PlayersInSeatOrder());
            SettleSeats();
            SeatingChanged?.Invoke(change, hadRemoval);
            UnreadyBlockedVocalistsAfterSeating(change);
            PublishCardsChanged();
        }

        private void UnreadyBlockedVocalistsAfterSeating(SeatChange change)
        {
            if (!IsEverywhere && change != SeatChange.Opened)
            {
                UnreadyBlockedVocalists(changed: null);
            }
        }
    }
}
