using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Input;
using YARG.Menu.DifficultySelect;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The song and instrument rules for one moment of a session: which instruments a card may pick,
    /// which singers lead the band's vocal chart, and whether a controller card is open. "Pickable"
    /// instruments may use an available microphone; "playable" ones must be playable without mic help.
    /// </summary>
    internal sealed class InstrumentRules
    {
        private readonly SongChoice _song;
        private readonly bool _isEverywhere;
        private readonly IReadOnlyList<Instrument> _instruments;
        private readonly Seating _seats;

        public InstrumentRules(SongChoice song, bool isEverywhere,
            IReadOnlyList<Instrument> instruments, Seating seats)
        {
            _song = song;
            _isEverywhere = isEverywhere;
            _instruments = instruments;
            _seats = seats;
        }

        public SongChoice Song => _song;
        public bool IsEverywhere => _isEverywhere;
        public IReadOnlyList<Instrument> SongInstruments => _instruments;

        public bool IsPickable(CardInfo card, Instrument instrument)
        {
            return IsPickable(
                card: card,
                instrument: instrument,
                canGetMicrophone: CanGetMicrophone(card));
        }

        public bool IsPickable(CardInfo card, Instrument instrument, bool canGetMicrophone)
        {
            return PlayerSelectionRules.CanPickInstrument(
                song: _song.CurrentSong,
                player: card.Player,
                instrument: instrument,
                canGetMicrophone: canGetMicrophone);
        }

        public bool IsPlayable(CardInfo card, Instrument instrument) =>
            IsPickable(card, instrument, canGetMicrophone: false);

        public static bool CanGetMicrophone(CardInfo card)
        {
            return !card.Player.Profile.IsBot && !card.Player.IsReplay && MicrophoneWatcher.Connected.Count > 0;
        }

        // A card choosing vocals takes its place in seat order. Later singers follow the first singer's
        // chart for this session without overwriting their own saved preference.
        public CardState VocalLeaderFor(CardInfo card) => FirstSingerBefore(card) ?? card.Card;

        public PartyVocalsChartPreference LeaderChartPreference(CardInfo card) =>
            VocalLeaderFor(card).Player.Profile.PartyVocalsChartPreference;

        public CardState VocalLeader() => FirstSingerBefore(null);

        public CardState VocalLeader(IReadOnlyList<CardInfo> cards)
        {
            foreach (var card in cards)
            {
                if (card.Card.HasChosenInstrument && !card.Player.IsReplay &&
                    card.Player.Profile.GameMode == GameMode.Vocals && !CountsAsSittingOut(card))
                {
                    return card.Card;
                }
            }

            return null;
        }

        public static List<Instrument> CollectSongInstruments(SongChoice song)
        {
            var instruments = new List<Instrument>();
            PlayerSelectionRules.CollectSongInstruments(
                currentSong: song.CurrentSong,
                songs: song.Songs,
                destination: instruments);
            return instruments;
        }

        private CardState FirstSingerBefore(CardInfo card)
        {
            foreach (var seat in _seats)
            {
                if (card != null && seat == card.Card)
                {
                    break;
                }

                if (seat != null && seat.HasChosenInstrument && !seat.Player.IsReplay &&
                    seat.Player.Profile.GameMode == GameMode.Vocals && !CountsAsSittingOut(CardInfo.For(seat)))
                {
                    return seat;
                }
            }

            return null;
        }

        public bool CanPlayVocalChart(PartyVocalsChartPreference preference)
            => PlayerSelectionRules.CanPlayVocalChart(_song.Songs, VocalChartSelector.ForPreference(preference));

        public bool IsLocked(CardInfo card) => _song.IsCareer && card.Player.Profile.IsBot;

        public List<Instrument> PickerOptions(CardInfo card)
        {
            var rules = this;
            var mode = card.Player.Profile.GameMode;
            return _instruments
                .Where(instrument => rules.IsPickable(card, instrument))
                .OrderBy(instrument => instrument.ToNativeGameMode() == mode ? 0 : 1)
                .ToList();
        }

        public bool AnyControllerCardOpen()
        {
            foreach (var card in _seats)
            {
                if (card != null && card.IsExpanded && !CountsAsSittingOut(CardInfo.For(card)) &&
                    card.Player.DeviceInfo.HasControllerAssigned)
                {
                    return true;
                }
            }

            return false;
        }

        public bool HasPickableInstrument(CardInfo card) =>
            HasAnyInstrument(card, canGetMicrophone: CanGetMicrophone(card));

        public bool HasPlayableInstrument(CardInfo card) =>
            HasAnyInstrument(card, canGetMicrophone: false);

        public Difficulty ResolveDifficulty(Difficulty fallback, IReadOnlyList<Difficulty> possible)
        {
            int candidateDifficulty = (int) fallback;
            while (candidateDifficulty >= (int) Difficulty.Beginner &&
                !possible.Contains((Difficulty) candidateDifficulty))
            {
                --candidateDifficulty;
            }

            if (candidateDifficulty >= (int) Difficulty.Beginner)
            {
                return (Difficulty) candidateDifficulty;
            }

            candidateDifficulty = (int) fallback;
            while (candidateDifficulty < (int) Difficulty.ExpertPlus)
            {
                ++candidateDifficulty;
                if (possible.Contains((Difficulty) candidateDifficulty))
                {
                    break;
                }
            }

            return (Difficulty) candidateDifficulty;
        }

        public VocalChartInfo VocalChartInfoFor(CardInfo card)
        {
            var leader = VocalLeaderFor(card);
            var requestedChart =
                VocalChartSelector.ForPreference(leader.Player.Profile.PartyVocalsChartPreference);
            bool chartWasResolved =
                VocalChartSelector.TryResolve(_song.CurrentSong, requestedChart, out var effectiveChart);
            bool isLeader = leader == card.Card;
            return new VocalChartInfo(
                leader: leader,
                isLeader: isLeader,
                effectiveChart: chartWasResolved ? effectiveChart : requestedChart,
                isFallback: chartWasResolved && effectiveChart != requestedChart,
                followingName: isLeader ? null : leader.Player.Profile.Name,
                playableEverySong: CanPlayVocalChart(
                    leader.Player.Profile.PartyVocalsChartPreference));
        }

        public InitialSetup ChooseInitialSetup(CardInfo card)
        {
            var profile = card.Profile;
            bool forceVocals = card.Card.IsControllerlessClickJoin;
            if (_isEverywhere)
            {
                return new InitialSetup(
                    phase: Phase.Playing,
                    readiness: Readiness.Collapsed,
                    instrument: null,
                    vocalChart: null,
                    options: null,
                    isLockedSittingOut: false,
                    forceVocals: forceVocals);
            }

            profile.RestoreSavedModifiers();

            if (IsLocked(card))
            {
                return new InitialSetup(
                    phase: Phase.SittingOut,
                    readiness: Readiness.Open,
                    instrument: null,
                    vocalChart: null,
                    options: null,
                    isLockedSittingOut: true,
                    forceVocals: forceVocals);
            }

            if (AutoSelectedInstrument(card) is Instrument autoSelected)
            {
                return new InitialSetup(
                    phase: Phase.Playing,
                    readiness: Readiness.Open,
                    instrument: autoSelected,
                    vocalChart: autoSelected == Instrument.PartyVocals
                        ? VocalLeaderFor(card).Player.Profile.PartyVocalsChartPreference
                        : null,
                    options: CollectOptions(card, autoSelected),
                    isLockedSittingOut: false,
                    forceVocals: forceVocals);
            }

            if (HasPickableInstrument(card))
            {
                return new InitialSetup(
                    phase: Phase.PickingInstrument,
                    readiness: Readiness.Open,
                    instrument: null,
                    vocalChart: null,
                    options: null,
                    isLockedSittingOut: false,
                    forceVocals: forceVocals);
            }

            return new InitialSetup(
                phase: Phase.Playing,
                readiness: Readiness.Open,
                instrument: profile.CurrentInstrument,
                vocalChart: null,
                options: CollectOptions(card, profile.CurrentInstrument),
                isLockedSittingOut: false,
                forceVocals: forceVocals);
        }

        public Instrument? AutoSelectedInstrument(CardInfo card)
        {
            var profile = card.Profile;
            var candidates = new[] { profile.PreferredInstrument, profile.CurrentInstrument };

            foreach (var candidate in candidates)
            {
                if (!_instruments.Contains(candidate))
                {
                    continue;
                }

                if (!IsPickable(card, candidate))
                {
                    continue;
                }

                profile.CurrentInstrument = candidate;
                return candidate;
            }

            return null;
        }

        public CollectedOptions CollectOptions(CardInfo card, Instrument? instrument)
        {
            var profile = card.Profile;
            var options = new CollectedOptions();
            options.ExcusableModifiers =
                PlayerSelectionRules.CollectPossibleModifiers(profile, options.Modifiers);
            PlayerSelectionRules.CollectPossibleDifficulties(profile, _song.Songs, options.Difficulties);
            profile.CurrentDifficulty =
                ResolveDifficulty(profile.DifficultyFallback, options.Difficulties);
            return options;
        }

        public bool SongHasInstrument(Instrument instrument)
        {
            for (int i = 0; i < _instruments.Count; i++)
            {
                if (_instruments[i] == instrument)
                {
                    return true;
                }
            }

            return false;
        }

        private bool HasAnyInstrument(CardInfo card, bool canGetMicrophone)
        {
            for (int i = 0; i < _instruments.Count; i++)
            {
                if (IsPickable(
                        card: card,
                        instrument: _instruments[i],
                        canGetMicrophone: canGetMicrophone))
                {
                    return true;
                }
            }

            return false;
        }

        private bool CountsAsSittingOut(CardInfo card)
        {
            if (card.Screen == Screen.SittingOut)
            {
                return true;
            }

            bool instrumentScreenHasNothingPlayable =
                card.Screen == Screen.Instrument && !HasPlayableInstrument(card);
            if (instrumentScreenHasNothingPlayable)
            {
                return true;
            }

            return !_isEverywhere && card.Screen == Screen.Main && !HasPickableInstrument(card);
        }
    }

    /// <summary>
    /// How a card starts: the phase and readiness it enters, the instrument auto-selected for it (if any),
    /// the options collected for that instrument, and whether it is locked sitting out or forced to vocals.
    /// </summary>
    internal readonly struct InitialSetup
    {
        public readonly Phase Phase;
        public readonly Readiness Readiness;
        public readonly Instrument? Instrument;
        public readonly PartyVocalsChartPreference? VocalChart;
        public readonly CollectedOptions Options;
        public readonly bool IsLockedSittingOut;
        public readonly bool ForceVocals;

        public InitialSetup(Phase phase, Readiness readiness, Instrument? instrument,
            PartyVocalsChartPreference? vocalChart, CollectedOptions options, bool isLockedSittingOut,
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
    /// Which vocal chart one singer effectively gets: their leader's chart after resolution for this song,
    /// whether resolution fell back, and whose chart a follower is following.
    /// </summary>
    internal readonly struct VocalChartInfo
    {
        public readonly CardState Leader;
        public readonly bool IsLeader;
        public readonly VocalChartSelection EffectiveChart;
        public readonly bool IsFallback;
        public readonly string FollowingName;
        public readonly bool PlayableEverySong;

        public VocalChartInfo(CardState leader, bool isLeader, VocalChartSelection effectiveChart,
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
}
