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
}
