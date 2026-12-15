using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Core.Extensions;
using YARG.Core.Game;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The per-card and per-song option rules: which instruments a card may pick, which options it
    /// collects for its instrument, and which vocal charts every song can play. "Pickable"
    /// instruments may count on a microphone the player could still get; "playable" ones must work
    /// without one. Songs are read from the card's band.
    /// </summary>
    internal sealed class OptionRules
    {
        private readonly Game _game;

        public OptionRules(Game game)
        {
            _game = game;
        }

        public IReadOnlyList<Instrument> SongInstruments(SongChoice songs)
        {
            var instruments = new List<Instrument>();
            if (songs.CurrentSong == null)
            {
                return instruments;
            }

            _game.CollectSongInstruments(
                currentSong: songs.CurrentSong,
                songs: songs.Songs,
                destination: instruments);
            return instruments;
        }

        public CardOptions Collect(Card card)
        {
            var profile = card.Player.Profile;
            var modifiers = new List<Modifier>();
            var excusable = _game.CollectPossibleModifiers(
                profile: profile,
                possible: modifiers);
            var difficulties = new List<Difficulty>();
            _game.CollectPossibleDifficulties(
                profile: profile,
                songs: card.Band.Songs.Songs,
                possible: difficulties);
            return new CardOptions(
                difficulties: difficulties,
                modifiers: modifiers,
                excusableModifiers: excusable);
        }

        public bool IsPickable(Card card, Instrument instrument, bool playableOnly) =>
            _game.CanPickInstrument(
                song: card.Band.Songs.CurrentSong,
                player: card.Player,
                instrument: instrument,
                canGetMicrophone: !playableOnly && CanGetMicrophone(card));

        public bool CanPlayChartEverySong(PartyVocalsChartPreference preference, SongChoice songs) =>
            _game.CanPlayVocalChart(
                songs: songs.Songs,
                chart: _game.VocalChartForPreference(preference));

        public bool CanGetMicrophone(Card card) =>
            !card.Player.Profile.IsBot &&
            !card.Player.IsReplay &&
            _game.ConnectedMicrophones.Count > 0;

        public IReadOnlyList<Instrument> PickerOptions(Card card)
        {
            var mode = card.Player.Profile.GameMode;
            return card.Band.SongInstruments
                .Where(instrument => IsPickable(
                    card: card,
                    instrument: instrument,
                    playableOnly: false))
                .OrderBy(instrument => instrument.ToNativeGameMode() == mode ? 0 : 1)
                .ToList();
        }

        public bool HasPickableInstrument(Card card) => card.Band.SongInstruments.Any(instrument => IsPickable(
            card: card,
            instrument: instrument,
            playableOnly: false));

        public bool HasPlayableInstrument(Card card) => card.Band.SongInstruments.Any(instrument => IsPickable(
            card: card,
            instrument: instrument,
            playableOnly: true));

        public Instrument? AutoSelectedInstrument(Card card)
        {
            var profile = card.Player.Profile;
            var candidates = new[] { profile.PreferredInstrument, profile.CurrentInstrument };
            foreach (var candidate in candidates)
            {
                bool offered = card.Band.SongInstruments.Contains(candidate);
                if (offered && IsPickable(
                    card: card,
                    instrument: candidate,
                    playableOnly: false))
                {
                    profile.CurrentInstrument = candidate;
                    return candidate;
                }
            }

            return null;
        }
    }
}
