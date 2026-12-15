using System.Collections.Generic;
using YARG.Core;
using YARG.Core.Game;
using YARG.Localization;
using YARG.Menu.DifficultySelect;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    internal enum ReadyBlockerPlace
    {
        TopLabel,
        InstrumentRow,
        MicrophonesRow,
    }

    /// <summary>
    /// How a card stands for band purposes: ready to start, still undecided, or sitting out — on the
    /// SittingOut screen, stuck on the instrument screen with nothing playable, or locked out as a career bot.
    /// </summary>
    internal enum ReadyStatus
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
    /// The readiness rules for one moment of a session: why a card cannot ready, how each card stands,
    /// and whether the band can start the song or show the Confirm prompt.
    /// </summary>
    internal sealed class ReadyRules
    {
        private readonly SongChoice _song;
        private readonly bool _isEverywhere;
        private readonly Seating _seats;
        private readonly InstrumentRules _instrumentRules;

        public ReadyRules(SongChoice song, bool isEverywhere,
            IReadOnlyList<Instrument> instruments, Seating seats)
        {
            _song = song;
            _isEverywhere = isEverywhere;
            _seats = seats;
            _instrumentRules = new InstrumentRules(song, isEverywhere, instruments, seats);
        }

        public ReadyBlocker? ReadyBlockerFor(CardInfo card)
        {
            var player = card.Player;
            if (_isEverywhere || player.IsReplay)
            {
                return null;
            }

            if (player.Profile.GameMode != GameMode.Vocals)
            {
                bool hasPlayableInstrumentWithoutMicHelp = _instrumentRules.HasPlayableInstrument(card);
                return hasPlayableInstrumentWithoutMicHelp
                    ? null
                    : new ReadyBlocker(
                        text: PlayerSelectionRules.GetNoPlayableInstrumentsText(player),
                        place: ReadyBlockerPlace.TopLabel);
            }

            if (!_instrumentRules.SongHasInstrument(Instrument.PartyVocals))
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

            return _instrumentRules.CanPlayVocalChart(_instrumentRules.LeaderChartPreference(card))
                ? null
                : new ReadyBlocker(
                    text: Localize.Key("Menu.DifficultySelect.ChartUnavailable"),
                    place: ReadyBlockerPlace.InstrumentRow);
        }

        public ReadyStatus GetReadyStatus(CardInfo card) => Classify(card);

        public bool CanStart() => CanStart(InfosForSeats());

        public bool ConfirmEnabled() => ConfirmEnabled(InfosForSeats());

        public bool CanStart(IReadOnlyList<CardInfo> cards)
        {
            ComputeBand(
                cards: cards,
                anyCardReady: out bool anyCardReady,
                everyOccupiedCardDecided: out bool everyOccupiedCardDecided,
                anyCardCanStillConfirm: out _);
            return everyOccupiedCardDecided && anyCardReady;
        }

        public bool ConfirmEnabled(IReadOnlyList<CardInfo> cards)
        {
            ComputeBand(
                cards: cards,
                anyCardReady: out _,
                everyOccupiedCardDecided: out _,
                anyCardCanStillConfirm: out bool anyCardCanStillConfirm);
            return anyCardCanStillConfirm;
        }

        private List<CardInfo> InfosForSeats()
        {
            var infos = new List<CardInfo>();
            foreach (var card in _seats.OccupiedCards())
            {
                infos.Add(CardInfo.For(card));
            }

            return infos;
        }

        private void ComputeBand(IReadOnlyList<CardInfo> cards, out bool anyCardReady,
            out bool everyOccupiedCardDecided, out bool anyCardCanStillConfirm)
        {
            anyCardReady = false;
            everyOccupiedCardDecided = cards.Count > 0;
            anyCardCanStillConfirm = false;
            foreach (var card in cards)
            {
                var status = Classify(card);
                if (status is not (ReadyStatus.Stuck or ReadyStatus.LockedSittingOut))
                {
                    anyCardCanStillConfirm = true;
                }

                if (status == ReadyStatus.Ready)
                {
                    anyCardReady = true;
                }
                else if (status == ReadyStatus.Undecided)
                {
                    everyOccupiedCardDecided = false;
                }
            }
        }

        public bool IsSittingOut(CardInfo card)
        {
            return Classify(card) is ReadyStatus.SittingOut or ReadyStatus.Stuck or ReadyStatus.LockedSittingOut;
        }

        public bool ReadyIsBlocked(CardInfo card) => ReadyBlockerFor(card).HasValue;

        public bool CanToggleReady(CardInfo card) => card.IsReady || !ReadyIsBlocked(card);

        private ReadyStatus Classify(CardInfo card)
        {
            if (card.Screen == Screen.SittingOut)
            {
                return _instrumentRules.IsLocked(card) ? ReadyStatus.LockedSittingOut : ReadyStatus.SittingOut;
            }

            bool instrumentScreenHasNothingPlayable =
                card.Screen == Screen.Instrument && !_instrumentRules.HasPlayableInstrument(card);
            if (instrumentScreenHasNothingPlayable)
            {
                return card.IsAtHome ? ReadyStatus.SittingOut : ReadyStatus.Stuck;
            }

            bool mainScreenHasNothingPickable =
                !_isEverywhere && card.Screen == Screen.Main && !_instrumentRules.HasPickableInstrument(card);
            if (mainScreenHasNothingPickable)
            {
                return ReadyStatus.SittingOut;
            }

            bool isReadyAndUnblocked =
                card.Screen == Screen.Main && card.IsReady && !ReadyBlockerFor(card).HasValue;
            return isReadyAndUnblocked ? ReadyStatus.Ready : ReadyStatus.Undecided;
        }
    }
}
