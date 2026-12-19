using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Gameplay.Visuals;
using YARG.Menu.ProfileList;
using YARG.Input.Serialization;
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
    /// Which vocal chart one singer effectively gets: their leader, the leader's chart after
    /// resolution for this song, whether resolution fell back, and whose chart a follower follows.
    /// </summary>
    internal readonly struct VocalChartInfo
    {
        public readonly Card Leader;
        public readonly bool IsLeader;
        public readonly VocalChartSelection EffectiveChart;
        public readonly bool IsFallback;
        public readonly string FollowingName;

        public VocalChartInfo(Card leader, bool isLeader, VocalChartSelection effectiveChart, bool isFallback,
            string followingName)
        {
            Leader = leader;
            IsLeader = isLeader;
            EffectiveChart = effectiveChart;
            IsFallback = isFallback;
            FollowingName = followingName;
        }
    }

    /// <summary>
    /// The band session: which mode the strip is in and which song it sets up, every card's
    /// lifecycle (open, join, profile picks and swaps, drop out, players added or removed elsewhere),
    /// and the band-wide rules (vocal leader, ready blockers, sitting out, and when the song starts).
    /// Seats and focus belong to its <see cref="Seating"/>. Event contract: per-card changes redraw
    /// only the affected cards; the operation that changed the band then publishes `CardsChanged`
    /// once, either directly or by settling the seats.
    /// </summary>
    internal sealed class Band
    {
        public const int MAX_PLAYERS = HighwayCameraRendering.MAX_MATRICES;

        internal const string GUEST_PROFILE_NAME = "Guest";

        private enum BandChange
        {
            Microphones,
            MicrophoneListeners,
            Vocals,
            Profiles,
            Seats,
        }

        private StripMode _state = StripMode.Closed;
        private SongChoice _songs = SongChoice.NONE;
        private IReadOnlyList<Instrument> _songInstruments = new Instrument[0];

        public Band(Game game, OptionRules rules)
        {
            Game = game;
            Rules = rules;
        }

        public event Action<SeatChange, bool> SeatingChanged;
        public event Action CardsChanged;
        public event Action<Card> CardAdded;
        public event Action<Card> CardRemoved;

        public Game Game { get; }
        public OptionRules Rules { get; }
        public Seating Seating { get; } = new();
        public SongChoice Songs => _songs;
        public IReadOnlyList<Instrument> SongInstruments => _songInstruments;
        public bool RingTemplateAvailable { get; private set; }
        public bool IsOpen => _state != StripMode.Closed;
        public bool IsEverywhere => _state is StripMode.MenuStrip or StripMode.MenuStripHidden;
        public bool IsHidden => _state == StripMode.MenuStripHidden;
        public bool IsShowingCards => _state is StripMode.Song or StripMode.MenuStrip;
        public bool IsSongStarting => _state == StripMode.SongStarting;
        public bool IsFull => Game.Players.Count >= MAX_PLAYERS;
        public bool CanClickCards => !IsSongStarting && !IsHidden && !Game.DialogShowing;
        public bool CanAcceptJoins => CanClickCards && !IsFull;

        public bool CanStart
        {
            get
            {
                var cards = Seating.CardsInSeatOrder;
                var classifications = cards.Select(ClassificationOf).ToList();
                bool everyCardDecided = classifications.All(status => status != CardClassification.Undecided);
                bool anyCardReady = classifications.Contains(CardClassification.Ready);
                return cards.Count > 0 && everyCardDecided && anyCardReady;
            }
        }

        public bool ConfirmEnabled => Seating.CardsInSeatOrder.Any(card =>
            ClassificationOf(card) is not (CardClassification.Stuck or CardClassification.LockedSittingOut));

        public Card TapOwner => Seating.CardsInSeatOrder.FirstOrDefault(card => card.IsOnMicrophonesScreen);

        public void Open(SongChoice songs, bool ringTemplateAvailable)
        {
            var guestCards = new List<Card>();
            foreach (var card in Seating.CardsInSeatOrder)
            {
                if (card.IsJoining)
                {
                    continue;
                }

                if (!Game.IsGuestProfile(card.Player.Profile))
                {
                    continue;
                }

                if (Game.Players.Contains(card.Player))
                {
                    continue;
                }

                guestCards.Add(card);
            }
            Close();
            _songs = songs;
            _songInstruments = Rules.SongInstruments(songs);
            _state = songs.CurrentSong == null ? StripMode.MenuStrip : StripMode.Song;
            RingTemplateAvailable = ringTemplateAvailable;

            var cards = Game.Players
                .Select(player => new Card(band: this, player, joinDevice: null))
                .ToList();
            Seating.SeatAll(cards);
            foreach (var card in cards)
            {
                InitializeAndPublish(card);
            }

            foreach (var card in guestCards)
            {
                RestoreRememberedSeat(card);
                InitializeAndPublish(card);
            }

            SyncSeating(change: SeatChange.Opened);
        }

        public void Close()
        {
            if (IsOpen)
            {
                DisposeAllCards();
            }
        }

        public void DisposeAllCards()
        {
            foreach (var card in JoiningCards())
            {
                Game.DisposePlayer(card.Player);
            }

            Seating.Clear();
            _state = StripMode.Closed;
            _songs = SongChoice.NONE;
            _songInstruments = new Instrument[0];
            RingTemplateAvailable = false;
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
            if (!IsHidden)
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
            var cards = Seating.CardsInSeatOrder;
            foreach (var card in cards)
            {
                card.Player.SittingOut = IsSittingOut(card);
            }

            var vocalLeader = FirstSingerBefore(before: null);
            if (vocalLeader != null)
            {
                Game.ShareVocalModifiers(
                    leader: vocalLeader.Player,
                    players: cards.Select(card => card.Player).ToList());
            }
        }

        public Card CardFor(YargPlayer player)
        {
            if (player == null)
            {
                return IsEverywhere ? null : Seating.FocusedCard;
            }

            return Seating.CardsInSeatOrder.FirstOrDefault(card => card.Player == player);
        }

        public Card AddPlayerCard(YargPlayer player, InputDevice joinDevice)
        {
            var card = new Card(band: this, player, joinDevice);
            SeatInOldSeatOrNew(card);
            CardAdded?.Invoke(card);
            return card;
        }

        public void AddExternalPlayer(YargPlayer player)
        {
            if (Game.SuppressingOwnPlayerChanges || CardFor(player) != null)
            {
                return;
            }

            var card = AddPlayerCard(player, joinDevice: null);
            Initialize(card);
            card.Refresh();
            SyncSeating(change: SeatChange.Added);
        }

        public void RemoveExternalPlayer(YargPlayer player)
        {
            SeatMemory.Forget(player);
            if (Game.SuppressingOwnPlayerChanges)
            {
                return;
            }

            var removed = CardFor(player);
            if (removed == null)
            {
                return;
            }

            RemoveCard(removed);
            SyncSeating(change: SeatChange.Left, hadRemoval: true);
            NotifyBandChange(change: BandChange.Profiles, source: removed);
        }

        public bool JoinDevice(InputDevice device)
        {
            var profile = DeviceJoinProfile(device);
            var player = CreatePlayerOrGuest(profile, resolveDevices: false);
            if (player == null)
            {
                return false;
            }

            Game.AttachJoinDevice(player, device);
            AddPlayerCard(player, device);
            SyncSeating(change: SeatChange.Joined);
            return true;
        }

        public Card CreateRehearsalCard() => new(this, Game.CreateRehearsalPlayer(), joinDevice: null);

        public bool ClickJoinSeat(int seatIndex)
        {
            if (!CanAcceptJoins || !Seating.IsEmptySeat(seatIndex))
            {
                return false;
            }

            var profile = SeatJoinProfile();
            var player = CreatePlayerOrGuest(profile, resolveDevices: true);
            if (player == null)
            {
                return false;
            }

            var card = new Card(band: this, player, joinDevice: null);
            card.AttachToProfile(player, joinDevice: null);
            Seating.SeatAt(seatIndex, card);
            CardAdded?.Invoke(card);
            SyncSeating(change: SeatChange.Joined);
            return true;
        }

        public void PickGuestProfile(Card picker)
        {
            bool alreadyGuest = Game.IsGuestProfile(picker.Player.Profile);
            if (!alreadyGuest)
            {
                SwapToGuestProfile(picker);
            }

            RestartWithChosenProfile(picker);
            SyncSeating(SeatChange.ProfileChanged);
            NotifyBandChange(change: BandChange.Profiles, source: picker);
        }

        public ProfilePickResult PickProfile(Card picker, YargProfile target)
        {
            var outcome = ProfilePickOutcomeFor(picker, target);
            if (outcome == ProfilePickResult.Failed)
            {
                NotifyBandChange(change: BandChange.Profiles, source: null);
                return outcome;
            }

            var displacedHolder = TakeProfile(picker, target);
            displacedHolder?.ResetScreen();

            if (!target.IsBot)
            {
                target.ClaimProfile();
            }

            RestartWithChosenProfile(picker);
            SyncSeating(SeatChange.ProfileChanged, hadRemoval: outcome == ProfilePickResult.HolderLeaves);
            NotifyBandChange(change: BandChange.Profiles, source: picker);
            Game.SaveProfiles();
            return outcome;
        }

        public bool ToggleReady(Card card)
        {
            bool canReady = card.IsReady || !BlockerFor(card).HasValue;
            if (!card.TryToggleReady(canReady))
            {
                return false;
            }

            PublishCardsChanged();
            return true;
        }

        public bool SitOut(Card card)
        {
            bool blocked = BlockerFor(card).HasValue;
            if (!card.TrySitOut(blocked))
            {
                return false;
            }

            PublishCardsChanged();
            return true;
        }

        public bool PickInstrument(Card card, Instrument instrument, PartyVocalsChartPreference? chart)
        {
            bool pickable = Rules.IsPickable(card, instrument, playableOnly: false);
            if (!pickable)
            {
                return false;
            }

            var profile = card.Player.Profile;
            if (instrument == Instrument.PartyVocals)
            {
                if (!CanSingChart(card, chart))
                {
                    return false;
                }

                if (LeaderFor(card) == card)
                {
                    profile.PartyVocalsChartPreference = chart.Value;
                }
            }

            Game.PickInstrumentOnProfile(profile, instrument, available: _songInstruments);
            if (IsEverywhere)
            {
                profile.PreferredInstrument = instrument;
            }
            if (!Game.IsEnginePresetAllowed(profile.GameMode, profile.EnginePreset))
            {
                profile.EnginePreset = EnginePreset.Default.Id;
            }

            Game.AnnouncePartChanged(profile);
            CollectOptionsAndPlay(card);
            UnreadyBlockedVocalists(changed: card);
            PublishCardsChanged();
            return true;
        }

        public void ChangeInputMode(Card card, GameMode mode)
        {
            if (!SwitchMode(card.Player, mode))
            {
                return;
            }

            if (!IsEverywhere)
            {
                ReopenInstrumentChoiceForNewMode(card);
            }
            else
            {
                card.ReplaceOptions(Rules.Collect(card));
            }

            Game.AnnouncePartChanged(card.Player.Profile);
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
            var profile = card.Player.Profile;
            edit(profile);
            Game.NotifyProfileChanged(profile);
            Game.SaveProfiles();
        }

        public bool MoveSeat(Card card, int direction)
        {
            if (!Seating.Move(card, direction))
            {
                return false;
            }

            SyncSeating(change: SeatChange.Moved);
            NotifyBandChange(change: BandChange.Seats, source: card);
            return true;
        }

        public void FinishMicSetup(Card card)
        {
            if (card.Player.Profile.GameMode != GameMode.Vocals)
            {
                return;
            }

            if (!IsEverywhere && Rules.AutoSelectedInstrument(card).HasValue)
            {
                card.ReplaceOptions(Rules.Collect(card));
            }

            UnreadyBlockedVocalistsIfSongMode(card);
            PublishCardsChanged();
        }

        public void RemoveMicrophone(Card card, MicDevice mic)
        {
            Game.RemoveMic(card.Player, mic);
            SaveTakenMicrophone();
        }

        public void DropOut(Card card)
        {
            RememberDropOut(card);
            ReleasePlayer(card);
            RemoveCard(card);
            SyncSeating(change: SeatChange.Left, hadRemoval: true);
            NotifyBandChange(change: BandChange.Profiles, source: card);
        }

        public void IgnoreDevice(Card card)
        {
            Game.IgnoreDevice(card.JoinDevice);
            DropOut(card);
        }

        public void SaveTakenMicrophone()
        {
            Game.SaveMicBindings();
            RefreshMicrophones();
        }

        public void RefreshMicrophoneListeners() =>
            NotifyBandChange(change: BandChange.MicrophoneListeners, source: null);

        public void RefreshMicrophones()
        {
            foreach (var card in Seating.CardsInSeatOrder)
            {
                bool lostMicrophone = card.IsReady &&
                    card.Player.Profile.GameMode == GameMode.Vocals &&
                    Game.IsMissingMicrophone(card.Player);
                if (lostMicrophone)
                {
                    card.ClearReady();
                }
            }

            NotifyBandChange(change: BandChange.Microphones, source: null);
            PublishCardsChanged();
        }

        public void PublishCardsChanged()
        {
            if (IsOpen)
            {
                CardsChanged?.Invoke();
            }
        }

        public Card LeaderFor(Card card) => FirstSingerBefore(card) ?? card;

        public VocalChartInfo VocalChartFor(Card card)
        {
            var leader = LeaderFor(card);
            bool isLeader = leader == card;
            string followingName = isLeader ? null : leader.Player.Profile.Name;
            var requested = Game.VocalChartForPreference(leader.Player.Profile.PartyVocalsChartPreference);
            var effective = requested;
            bool resolved = _songs.CurrentSong != null && Game.TryResolveVocalChart(
                song: _songs.CurrentSong,
                requested: requested,
                effective: out effective);
            return new VocalChartInfo(
                leader: leader,
                isLeader: isLeader,
                effectiveChart: resolved ? effective : requested,
                isFallback: resolved && effective != requested,
                followingName: followingName);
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
                return Rules.HasPlayableInstrument(card)
                    ? null
                    : new ReadyBlocker(Game.NoPlayableInstrumentsText(player), place: ReadyBlockerPlace.TopLabel);
            }

            if (!_songInstruments.Contains(Instrument.PartyVocals))
            {
                return new ReadyBlocker(
                    text: Game.Text("Menu.DifficultySelect.Band.NoVocalsPart"),
                    place: ReadyBlockerPlace.TopLabel);
            }

            if (Game.IsMissingMicrophone(player))
            {
                return new ReadyBlocker(
                    text: Game.Text("Menu.DifficultySelect.Band.NoMicrophone"),
                    place: ReadyBlockerPlace.MicrophonesRow);
            }

            if (Game.ExceedsVocalMicLimit(player))
            {
                return new ReadyBlocker(
                    text: Game.Text("Menu.DifficultySelect.PartyMicLimit"),
                    place: ReadyBlockerPlace.MicrophonesRow);
            }

            bool leaderChartPlayable = Rules.CanPlayChartEverySong(LeaderChartPreference(card), _songs);
            return leaderChartPlayable
                ? null
                : new ReadyBlocker(
                    text: Game.Text("Menu.DifficultySelect.ChartUnavailable"),
                    place: ReadyBlockerPlace.InstrumentRow);
        }

        public CardClassification ClassificationOf(Card card)
        {
            if (IsSittingOut(card))
            {
                return SittingOutKind(card);
            }

            bool isReadyAndUnblocked = card.Screen == ScreenId.Main && card.IsReady && !BlockerFor(card).HasValue;
            return isReadyAndUnblocked ? CardClassification.Ready : CardClassification.Undecided;
        }

        public bool IsSittingOut(Card card)
        {
            bool satOutByChoice = card.Screen == ScreenId.Main && card.IsSatOut;
            if (card.Screen == ScreenId.SittingOut || satOutByChoice)
            {
                return true;
            }

            bool instrumentScreenHasNothingPlayable =
                card.Screen == ScreenId.Instrument && !Rules.HasPlayableInstrument(card);
            if (instrumentScreenHasNothingPlayable)
            {
                return true;
            }

            return !IsEverywhere && card.Screen == ScreenId.Main && !Rules.HasPickableInstrument(card);
        }

        public bool IsInstrumentLocked(Card card) => _songs.IsCareer && card.Player.Profile.IsBot;

        public bool AnyControllerCardOpen() => Seating.CardsInSeatOrder.Any(card =>
            card.IsExpanded &&
            !IsSittingOut(card) &&
            card.Player.DeviceInfo.HasControllerAssigned);

        public IReadOnlyList<YargProfile> ChoosableProfiles(Card chooser) =>
            Game.Profiles.Where(profile => IsChoosable(chooser, profile)).ToList();

        internal void RemoveCard(Card card)
        {
            if (Seating.Remove(card))
            {
                CardRemoved?.Invoke(card);
            }
        }

        private CardClassification SittingOutKind(Card card)
        {
            if (card.Screen == ScreenId.SittingOut)
            {
                return IsInstrumentLocked(card)
                    ? CardClassification.LockedSittingOut
                    : CardClassification.SittingOut;
            }

            bool stuckOnOpenedPicker = card.Screen == ScreenId.Instrument && !card.IsAtHome;
            return stuckOnOpenedPicker ? CardClassification.Stuck : CardClassification.SittingOut;
        }

        private bool CanSingChart(Card card, PartyVocalsChartPreference? chart)
        {
            if (!chart.HasValue)
            {
                return false;
            }

            bool playableEverySong = Rules.CanPlayChartEverySong(chart.Value, _songs);
            bool isLeader = LeaderFor(card) == card;
            bool followsLeadersChart = LeaderChartPreference(card) == chart.Value;
            return playableEverySong && (isLeader || followsLeadersChart);
        }

        private void InitializeAndPublish(Card card)
        {
            Initialize(card);
            CardAdded?.Invoke(card);
        }

        private void RestoreRememberedSeat(Card card)
        {
            bool hasRememberedSeat = SeatMemory.TryRememberedSeat(
                player: card.Player,
                seatIndex: out int rememberedSeat);
            bool restoredSeat = hasRememberedSeat && Seating.SeatAt(
                seatIndex: rememberedSeat,
                card: card);
            if (!restoredSeat)
            {
                Seating.SeatNew(card);
            }
        }

        private void Initialize(Card card) => card.Start(StartFor(card));

        private CardStart StartFor(Card card)
        {
            if (IsEverywhere)
            {
                card.ReplaceOptions(Rules.Collect(card));
                return CardStart.Collapsed();
            }

            card.Player.Profile.RestoreSavedModifiers();
            if (IsInstrumentLocked(card))
            {
                return CardStart.Locked();
            }

            if (Rules.AutoSelectedInstrument(card).HasValue)
            {
                return CardStart.Playing(Rules.Collect(card));
            }

            if (Rules.HasPickableInstrument(card))
            {
                return CardStart.PickingInstrument();
            }

            return CardStart.Playing(Rules.Collect(card));
        }

        private void RestartWithChosenProfile(Card card)
        {
            SyncModeToController(card.Player);
            if (!card.IsControllerlessClickJoin)
            {
                Initialize(card);
                return;
            }

            SwitchMode(card.Player, mode: GameMode.Vocals);
            Game.AnnouncePartChanged(card.Player.Profile);
            if (IsEverywhere)
            {
                Initialize(card);
                return;
            }

            card.Player.Profile.RestoreSavedModifiers();
            CollectOptionsAndPlay(card);
            UnreadyBlockedVocalists(changed: card);
        }

        private void CollectOptionsAndPlay(Card card) => card.Start(CardStart.Playing(Rules.Collect(card)));

        private void ReopenInstrumentChoiceForNewMode(Card card)
        {
            if (Rules.AutoSelectedInstrument(card).HasValue)
            {
                card.ReplaceOptions(Rules.Collect(card));
                return;
            }

            if (!card.HasChosenInstrument)
            {
                return;
            }

            if (Rules.HasPickableInstrument(card))
            {
                card.Start(CardStart.PickingInstrument());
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

            Game.ApplyModeDefaults(profile, mode);
            player.DeviceInfo.RefreshGameMode();
            return true;
        }

        private void SyncModeToController(YargPlayer player)
        {
            if (!NeedsControllerMode(player))
            {
                return;
            }

            var controllerMode = FirstControllerMode(player);
            if (!controllerMode.HasValue)
            {
                return;
            }

            SwitchMode(player, mode: controllerMode.Value);
            Game.AnnouncePartChanged(player.Profile);
        }

        private static GameMode? FirstControllerMode(YargPlayer player)
        {
            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                if (mode != GameMode.Vocals && player.DeviceInfo.HasGameplayBindingsForMode(mode))
                {
                    return mode;
                }
            }

            return null;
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

            bool vocalistWithMic = profile.GameMode == GameMode.Vocals && deviceInfo.HasMicrophoneAssigned;
            return !vocalistWithMic;
        }

        private ProfilePickResult ProfilePickOutcomeFor(Card picker, YargProfile target)
        {
            if (target == picker.Player.Profile)
            {
                return ProfilePickResult.SameProfile;
            }

            if (!IsChoosable(chooser: picker, profile: target))
            {
                return ProfilePickResult.Failed;
            }

            var holder = FindHolder(picker, target);
            if (!CanTakeProfile(target, holder))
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
            foreach (var card in Seating.CardsInSeatOrder)
            {
                bool heldByController = card != chooser &&
                    !card.IsJoining &&
                    card.Player.Profile == profile &&
                    card.Player.DeviceInfo.HasControllerAssigned;
                if (heldByController)
                {
                    return false;
                }
            }

            return true;
        }

        private bool CanTakeProfile(YargProfile profile, Card holder)
        {
            bool heldByHolder = holder != null && holder.Player.Profile == profile;
            bool isFree = !Game.IsProfileTaken(profile) || heldByHolder;
            return Game.Profiles.Contains(profile) && isFree;
        }

        public Card FindHolder(Card picker, YargProfile target) =>
            Seating.CardsInSeatOrder.FirstOrDefault(card => card != picker && card.Player.Profile == target);

        public bool TakingDisruptsHolder(Card picker, YargProfile target)
        {
            var holder = FindHolder(picker, target);
            return holder != null && !holder.IsJoining;
        }

        private Card TakeProfile(Card picker, YargProfile target)
        {
            if (target == picker.Player.Profile)
            {
                return null;
            }

            var holder = FindHolder(picker, target);
            if (holder == null)
            {
                SwapToFreeProfile(card: picker, profile: target);
                return null;
            }

            return StealProfile(picker, holder, target);
        }

        private void SwapToFreeProfile(Card card, YargProfile profile)
        {
            var liveDevice = LiveDevice(card);
            var joinDevice = liveDevice ?? card.JoinDevice;
            ReleasePlayer(card);
            AttachProfile(
                card: card,
                profile: profile,
                isGuestProfile: false,
                liveDevice: liveDevice,
                joinDevice: joinDevice);
        }

        private Card StealProfile(Card picker, Card holder, YargProfile target)
        {
            var pickerPreviousProfile = picker.Player.Profile;
            bool pickerWasGuest = Game.IsGuestProfile(pickerPreviousProfile);
            var pickerLiveDevice = LiveDevice(picker);
            var pickerJoinDevice = pickerLiveDevice ?? picker.JoinDevice;
            var holderLiveDevice = LiveDevice(holder);
            var holderJoinDevice = holderLiveDevice ?? holder.JoinDevice;
            bool holderStaysSeated = !holder.Player.Profile.IsBot && !holder.Player.IsReplay;

            ReleasePlayer(holder);
            ReleasePlayer(picker);
            AttachProfile(
                card: picker,
                profile: target,
                isGuestProfile: false,
                liveDevice: pickerLiveDevice,
                joinDevice: pickerJoinDevice);
            if (!holderStaysSeated)
            {
                RemoveCard(holder);
                return null;
            }

            AttachProfile(
                card: holder,
                profile: pickerPreviousProfile,
                isGuestProfile: pickerWasGuest,
                liveDevice: holderLiveDevice,
                joinDevice: holderJoinDevice);
            return holder;
        }

        private void SwapToGuestProfile(Card card)
        {
            var liveDevice = LiveDevice(card);
            var joinDevice = liveDevice ?? card.JoinDevice;
            ReleasePlayer(card);
            AttachPlayer(
                card: card,
                player: Game.CreateGuestPlayer(NextGuestName(excluding: card)),
                liveDevice: liveDevice,
                joinDevice: joinDevice);
        }

        private YargPlayer CreatePlayerOrGuest(YargProfile profile, bool resolveDevices) =>
            profile != null
                ? Game.CreatePlayer(profile, resolveDevices: resolveDevices)
                : Game.CreateGuestPlayer(NextGuestName());

        private string NextGuestName(Card excluding = null)
        {
            var takenNames = new HashSet<string>();
            foreach (var card in Seating.CardsInSeatOrder)
            {
                if (card != excluding)
                {
                    takenNames.Add(card.Player.Profile.Name);
                }
            }

            int number = 1;
            while (takenNames.Contains(GuestNameFor(number)))
            {
                number++;
            }

            return GuestNameFor(number);
        }

        private static string GuestNameFor(int number) =>
            number == 1 ? GUEST_PROFILE_NAME : $"{GUEST_PROFILE_NAME} {number}";

        private void AttachProfile(Card card, YargProfile profile, bool isGuestProfile, InputDevice liveDevice,
            InputDevice joinDevice)
        {
            YargPlayer player;
            if (isGuestProfile)
            {
                player = Game.CreateGuestPlayer(profile.Name);
            }
            else
            {
                player = Game.CreatePlayer(profile, resolveDevices: liveDevice == null);
            }
            if (player == null)
            {
                return;
            }

            AttachPlayer(
                card: card,
                player: player,
                liveDevice: liveDevice,
                joinDevice: joinDevice);
        }

        private void AttachPlayer(Card card, YargPlayer player, InputDevice liveDevice, InputDevice joinDevice)
        {
            Game.AttachJoinDevice(player, liveDevice);
            if (liveDevice == null && joinDevice != null)
            {
                player.DeviceInfo.RememberDropped(joinDevice);
            }

            card.AttachToProfile(player, joinDevice);
        }

        private void ReleasePlayer(Card card)
        {
            Game.ReturnTappedMics(card.Player);
            Game.DisposePlayer(card.Player);
        }

        private static InputDevice LiveDevice(Card card)
        {
            var controllers = card.Player.DeviceInfo.Controllers;
            var joinedBy = card.JoinDevice;
            if (joinedBy == null)
            {
                return controllers.FirstOrDefault();
            }

            var serialized = joinedBy.Serialize();
            return controllers.FirstOrDefault(controller => serialized.MatchesDevice(controller));
        }

        private void SeatInOldSeatOrNew(Card card)
        {
            var dropOut = SeatMemory.DropOutOf(card.Player.Profile);
            bool backInOldSeat = dropOut != null && Seating.SeatAt(dropOut.Seat, card);
            if (!backInOldSeat)
            {
                Seating.SeatNew(card);
            }
        }

        private void RememberDropOut(Card card)
        {
            var player = card.Player;
            bool wasPlaying = !card.IsJoining && !player.Profile.IsBot && !player.IsReplay;
            var seat = Seating.SeatIndexOf(card);
            if (!wasPlaying || !seat.HasValue)
            {
                return;
            }

            var controllers = player.DeviceInfo.Controllers
                .Select(controller => controller.Serialize())
                .ToArray();
            SeatMemory.RememberDropOut(new DroppedProfile(player.Profile, seat.Value, controllers));
            player.Profile.ClaimProfile();
            Game.SaveProfiles();
        }

        private IEnumerable<DroppedProfile> FreeDropOutsNewestFirst() =>
            SeatMemory.DropOutsNewestFirst.Where(dropOut => Game.IsFreeProfile(dropOut.Profile));

        private YargProfile DeviceJoinProfile(InputDevice device)
        {
            var lastOnThisController = FreeDropOutsNewestFirst()
                .FirstOrDefault(dropOut => dropOut.UsedController(device));
            if (lastOnThisController != null)
            {
                return lastOnThisController.Profile;
            }

            var bound = Game.ProfileForDevice(device);
            var latestDropOut = FreeDropOutsNewestFirst().FirstOrDefault();
            bool boundProfileIsFree = bound != null && Game.IsFreeProfile(bound);
            bool boundProfilePlayedThisSession = bound != null && SeatMemory.DropOutOf(bound) != null;
            bool bindingStillCounts = boundProfileIsFree &&
                (latestDropOut == null || boundProfilePlayedThisSession);
            if (bindingStillCounts)
            {
                return bound;
            }

            return latestDropOut?.Profile ?? MostRecentFreePerson();
        }

        private YargProfile MostRecentFreePerson()
        {
            YargProfile best = null;
            foreach (var profile in Game.Profiles)
            {
                bool available = !profile.IsBot && !Game.IsProfileTaken(profile);
                if (available && (best == null || profile.LastUsed > best.LastUsed))
                {
                    best = profile;
                }
            }

            return best;
        }

        private YargProfile SeatJoinProfile()
        {
            var latestDropOut = FreeDropOutsNewestFirst().FirstOrDefault();
            if (latestDropOut != null)
            {
                return latestDropOut.Profile;
            }

            YargProfile best = null;
            foreach (var profile in Game.Profiles)
            {
                if (Game.IsProfileTaken(profile))
                {
                    continue;
                }

                bool beatsBotWithPerson = best != null && best.IsBot && !profile.IsBot;
                bool moreRecentOfSameKind = best != null && best.IsBot == profile.IsBot &&
                    profile.LastUsed > best.LastUsed;
                if (best == null || beatsBotWithPerson || moreRecentOfSameKind)
                {
                    best = profile;
                }
            }

            return best;
        }

        private PartyVocalsChartPreference LeaderChartPreference(Card card) =>
            LeaderFor(card).Player.Profile.PartyVocalsChartPreference;

        private Card FirstSingerBefore(Card before)
        {
            foreach (var card in Seating.CardsInSeatOrder)
            {
                if (card == before)
                {
                    break;
                }

                bool isSinger = card.HasChosenInstrument &&
                    !card.Player.IsReplay &&
                    card.Player.Profile.GameMode == GameMode.Vocals &&
                    !IsSittingOut(card);
                if (isSinger)
                {
                    return card;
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

        private void UnreadyBlockedVocalists(Card changed)
        {
            foreach (var card in Seating.CardsInSeatOrder)
            {
                bool readyVocalist = card != changed &&
                    card.IsReady &&
                    card.Player.Profile.GameMode == GameMode.Vocals;
                if (readyVocalist && BlockerFor(card).HasValue)
                {
                    card.ClearReady();
                }
            }

            NotifyBandChange(change: BandChange.Vocals, source: changed);
        }

        private void NotifyBandChange(BandChange change, Card source)
        {
            foreach (var card in Seating.CardsInSeatOrder)
            {
                if (card != source && CaresAbout(card, change))
                {
                    card.Refresh();
                }
            }
        }

        private static bool CaresAbout(Card card, BandChange change)
        {
            var profile = card.Player.Profile;
            bool isVocalist = card.HasChosenInstrument && profile.GameMode == GameMode.Vocals;
            return change switch
            {
                BandChange.Microphones => profile.GameMode == GameMode.Vocals || card.IsOnMicrophonesScreen,
                BandChange.MicrophoneListeners => card.IsOnMicrophonesScreen,
                BandChange.Vocals => isVocalist || card.Screen == ScreenId.Instrument,
                BandChange.Profiles => card.IsJoining,
                BandChange.Seats => card.Screen == ScreenId.Position,
                _ => throw new ArgumentOutOfRangeException(nameof(change), change, null),
            };
        }

        private void PutAwayCards()
        {
            var joining = JoiningCards();
            var collapsed = Seating.CardsInSeatOrder
                .Where(card => !card.IsJoining && card.IsExpanded)
                .ToList();
            foreach (var card in collapsed)
            {
                card.Start(CardStart.Collapsed());
            }

            foreach (var card in joining)
            {
                Game.DisposePlayer(card.Player);
                RemoveCard(card);
            }

            if (joining.Count > 0)
            {
                SyncSeating(change: SeatChange.Left, hadRemoval: true);
            }

            foreach (var card in collapsed)
            {
                card.ResetScreen();
            }
        }

        private List<Card> JoiningCards() => Seating.CardsInSeatOrder.Where(card => card.IsJoining).ToList();

        private void SyncSeating(SeatChange change, bool hadRemoval = false)
        {
            if (!IsOpen)
            {
                return;
            }

            var cards = Seating.CardsInSeatOrder;
            Game.WriteSeatOrder(cards.Select(card => card.Player).ToList());
            Seating.Settle(anyoneJoining: cards.Any(card => card.IsJoining));
            SeatingChanged?.Invoke(change, hadRemoval);
            if (!IsEverywhere && change != SeatChange.Opened)
            {
                UnreadyBlockedVocalists(changed: null);
            }

            PublishCardsChanged();
        }
    }
}
