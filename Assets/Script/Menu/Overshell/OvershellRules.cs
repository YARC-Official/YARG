using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Input;
using YARG.Localization;
using YARG.Menu.DifficultySelect;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Whether the band can start the song, and what the Confirm prompt shows.
    /// </summary>
    internal readonly struct BandStatus
    {
        public readonly bool IsEveryoneReady;
        public readonly bool IsGreenDisabled;

        public BandStatus(bool isEveryoneReady, bool isGreenDisabled)
        {
            IsEveryoneReady = isEveryoneReady;
            IsGreenDisabled = isGreenDisabled;
        }
    }

    internal enum ReadyBlockerPlace
    {
        TopLabel,
        InstrumentRow,
        MicrophonesRow,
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
    /// The song, instrument and readiness rules for one moment of a session: what a card may pick,
    /// whether it is sitting out, why it cannot ready, and whether the band can start.
    /// Pure queries; a fresh value is taken from the session each time, so it never goes stale.
    /// </summary>
    internal readonly struct OvershellRules
    {
        private readonly SongContext _song;
        private readonly bool _isEverywhere;
        private readonly IReadOnlyList<Instrument> _instruments;
        private readonly OvershellSeats _seats;

        public OvershellRules(SongContext song, bool isEverywhere, IReadOnlyList<Instrument> instruments, OvershellSeats seats)
        {
            _song = song;
            _isEverywhere = isEverywhere;
            _instruments = instruments;
            _seats = seats;
        }

        public SongContext Song => _song;
        public bool IsEverywhere => _isEverywhere;
        public IReadOnlyList<Instrument> Instruments => _instruments;

        public bool CanPickInstrument(CardModel card, Instrument instrument)
        {
            return CanPickInstrument(
                card: card,
                instrument: instrument,
                canGetMicrophone: CanGetMicrophone(card));
        }

        public bool CanPickInstrument(CardModel card, Instrument instrument, bool canGetMicrophone)
        {
            return PlayerSelectionRules.CanPickInstrument(
                song: _song.CurrentSong,
                player: card.Player,
                instrument: instrument,
                canGetMicrophone: canGetMicrophone);
        }

        public static bool CanGetMicrophone(CardModel card)
        {
            return !card.Player.Profile.IsBot && !card.Player.IsReplay && MicrophoneWatcher.Connected.Count > 0;
        }

        // A card choosing vocals takes its place in seat order. Later singers follow the first singer's
        // chart for this session without overwriting their own saved preference.
        public CardModel VocalChartLeader(CardModel card) => FirstSingerBefore(card) ?? card;

        public PartyVocalsChartPreference LeaderChartPreference(CardModel card) =>
            VocalChartLeader(card).Player.Profile.PartyVocalsChartPreference;

        public CardModel BandVocalLeader() => FirstSingerBefore(null);

        private CardModel FirstSingerBefore(CardModel card)
        {
            foreach (var seat in _seats)
            {
                if (seat == card && card != null)
                {
                    break;
                }

                if (seat != null && seat.HasChosenInstrument && !seat.Player.IsReplay &&
                    seat.Player.Profile.GameMode == GameMode.Vocals && !IsSittingOut(seat))
                {
                    return seat;
                }
            }

            return null;
        }

        public bool CanPlayVocalChart(PartyVocalsChartPreference preference)
            => PlayerSelectionRules.CanPlayVocalChart(_song.Songs, VocalChartSelector.ForPreference(preference));

        public bool IsLocked(CardModel card) => _song.IsCareer && card.Player.Profile.IsBot;

        public List<Instrument> PickableInstruments(CardModel card)
        {
            var rules = this;
            var mode = card.Player.Profile.GameMode;
            return _instruments
                .Where(instrument => rules.CanPickInstrument(card, instrument))
                .OrderBy(instrument => instrument.ToNativeGameMode() == mode ? 0 : 1)
                .ToList();
        }

        public bool AnyControllerCardOpen()
        {
            foreach (var card in _seats)
            {
                if (card != null && card.IsExpanded && !IsSittingOut(card) && card.Player.DeviceInfo.HasControllerAssigned)
                {
                    return true;
                }
            }

            return false;
        }

        public bool IsSittingOut(CardModel card)
        {
            return card.Screen == CardScreen.SittingOut ||
                (card.Screen == CardScreen.Instrument && !HasPlayableInstrument(card)) ||
                (!_isEverywhere && card.Screen == CardScreen.Main && !HasPickableInstrument(card));
        }

        public bool HasPickableInstrument(CardModel card) =>
            HasAnyInstrument(card, canGetMicrophone: CanGetMicrophone(card));

        public bool HasPlayableInstrument(CardModel card) =>
            HasAnyInstrument(card, canGetMicrophone: false);

        private bool HasAnyInstrument(CardModel card, bool canGetMicrophone)
        {
            for (int i = 0; i < _instruments.Count; i++)
            {
                if (CanPickInstrument(
                        card: card,
                        instrument: _instruments[i],
                        canGetMicrophone: canGetMicrophone))
                {
                    return true;
                }
            }

            return false;
        }

        private bool SongHasInstrument(Instrument instrument)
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

        public ReadyBlocker? GetReadyBlocker(CardModel card)
        {
            var player = card.Player;
            if (_isEverywhere || player.IsReplay)
            {
                return null;
            }

            if (player.Profile.GameMode != GameMode.Vocals)
            {
                return HasPlayableInstrument(card)
                    ? null
                    : new ReadyBlocker(
                        text: PlayerSelectionRules.GetNoPlayableInstrumentsText(player),
                        place: ReadyBlockerPlace.TopLabel);
            }

            if (!SongHasInstrument(Instrument.PartyVocals))
            {
                return new ReadyBlocker(
                    text: Localize.Key("Menu.DifficultySelect.Band.NoVocalsPart"),
                    place: ReadyBlockerPlace.TopLabel);
            }

            if (player.IsMissingMicrophone)
            {
                return new ReadyBlocker(
                    text: Localize.Key("Menu.DifficultySelect.Band.NoMicrophone"),
                    place: ReadyBlockerPlace.MicrophonesRow);
            }

            if (PlayerSelectionRules.ExceedsVocalMicLimit(player))
            {
                return new ReadyBlocker(
                    text: Localize.Key("Menu.DifficultySelect.PartyMicLimit"),
                    place: ReadyBlockerPlace.MicrophonesRow);
            }

            return CanPlayVocalChart(LeaderChartPreference(card))
                ? null
                : new ReadyBlocker(
                    text: Localize.Key("Menu.DifficultySelect.ChartUnavailable"),
                    place: ReadyBlockerPlace.InstrumentRow);
        }

        public BandStatus GetStatus()
        {
            bool anyReady = false;
            bool allDecided = _seats.OccupiedCount > 0;
            bool anyConfirmable = false;
            for (int i = 0; i < _seats.Count; i++)
            {
                var card = _seats[i];
                if (card == null)
                {
                    continue;
                }

                bool stuckOnNoInstruments = card.Screen == CardScreen.Instrument && !HasPlayableInstrument(card) && !card.IsAtHome;
                bool lockedSittingOut = card.Screen == CardScreen.SittingOut && IsLocked(card);
                if (!stuckOnNoInstruments && !lockedSittingOut)
                {
                    anyConfirmable = true;
                }

                if (IsSittingOut(card))
                {
                    continue;
                }

                if (card.Screen == CardScreen.Main && card.IsReady && !GetReadyBlocker(card).HasValue)
                {
                    anyReady = true;
                }
                else
                {
                    allDecided = false;
                }
            }

            return new BandStatus(
                isEveryoneReady: allDecided && anyReady,
                isGreenDisabled: !anyConfirmable);
        }

        public List<YargProfile> ChoosableProfilesFor(CardModel chooser)
        {
            var rules = this;
            return PlayerContainer.Profiles.Where(profile => rules.IsChoosable(chooser, profile)).ToList();
        }

        public bool IsChoosable(CardModel chooser, YargProfile profile)
        {
            foreach (var seat in _seats)
            {
                if (seat == null || seat == chooser)
                {
                    continue;
                }

                bool heldByController = !seat.IsJoining && seat.Player.Profile == profile &&
                    seat.Player.DeviceInfo.HasControllerAssigned;
                if (heldByController)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
