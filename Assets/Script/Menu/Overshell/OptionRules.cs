using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The per-card and per-song option rules: which instruments a card may pick, which options it
    /// collects for its instrument, difficulty fallback, mode playability, and vocal-chart choice.
    /// "Pickable" instruments may use an obtainable microphone; "playable" ones must work without
    /// mic help. All outside reads go through the bound outside surface.
    /// </summary>
    internal sealed class OptionRules
    {
        private readonly BandOutside _outside;

        public OptionRules(BandOutside outside)
        {
            _outside = outside;
        }

        public IReadOnlyList<Instrument> SongInstruments(SongChoice songs)
        {
            var instruments = new List<Instrument>();
            if (songs.CurrentSong == null)
            {
                return instruments;
            }

            _outside.CollectSongInstruments(
                currentSong: songs.CurrentSong,
                songs: songs.Songs,
                destination: instruments);
            return instruments;
        }

        public CardOptions Collect(Card card)
        {
            var profile = card.Player.Profile;
            var options = new CardOptions
            {
                SongInstruments = card.Band.SongInstruments,
            };
            options.ExcusableModifiers = _outside.CollectPossibleModifiers(
                profile: profile,
                possible: options.Modifiers);
            _outside.CollectPossibleDifficulties(
                profile: profile,
                songs: card.Songs.Songs,
                possible: options.Difficulties);
            profile.CurrentDifficulty = DifficultyFallback(
                desired: profile.DifficultyFallback,
                possible: options.Difficulties);
            return options;
        }

        public Difficulty DifficultyFallback(Difficulty desired, IReadOnlyList<Difficulty> possible)
        {
            int candidate = (int) desired;
            while (candidate >= (int) Difficulty.Beginner && !possible.Contains((Difficulty) candidate))
            {
                --candidate;
            }

            if (candidate >= (int) Difficulty.Beginner)
            {
                return (Difficulty) candidate;
            }

            candidate = (int) desired;
            while (candidate < (int) Difficulty.ExpertPlus)
            {
                ++candidate;
                if (possible.Contains((Difficulty) candidate))
                {
                    break;
                }
            }

            return (Difficulty) candidate;
        }

        public bool IsPickable(Card card, Instrument instrument, bool playableOnly) =>
            _outside.CanPickInstrument(
                song: card.Songs.CurrentSong,
                player: card.Player,
                instrument: instrument,
                canGetMicrophone: !playableOnly && CanGetMicrophone(card));

        public bool CanPlayChartEverySong(PartyVocalsChartPreference preference, SongChoice songs) =>
            _outside.CanPlayVocalChart(
                songs: songs.Songs,
                chart: _outside.VocalChartForPreference(preference));

        public VocalChartSelection ResolveChart(PartyVocalsChartPreference preference, SongFacts song)
        {
            var requested = _outside.VocalChartForPreference(preference);
            if (song == null)
            {
                return requested;
            }

            return _outside.TryResolveVocalChart(
                song: song.Song,
                requested: requested,
                effective: out var effective)
                ? effective
                : requested;
        }

        public IReadOnlyList<Modifier> PossibleModifiers(GameMode mode, Instrument instrument)
        {
            var (possible, _) = mode.PossibleModifiers(instrument);
            return EnumExtensions<Modifier>.Values
                .Where(modifier => modifier != Modifier.None && (possible & modifier) != 0)
                .ToList();
        }

        public bool EnginePresetAllowed(System.Guid presetId, GameMode mode) =>
            _outside.IsEnginePresetAllowed(
                mode: mode,
                enginePresetId: presetId);

        public bool IsModePlayable(YargPlayer player, GameMode mode, bool canGetMicrophone) =>
            _outside.IsModePlayable(
                player: player,
                mode: mode,
                canGetMicrophone: canGetMicrophone);

        public bool CanGetMicrophone(Card card) =>
            !card.Player.Profile.IsBot &&
            !card.Player.IsReplay &&
            _outside.ConnectedMicrophones.Count > 0;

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

        public bool HasPickableInstrument(Card card) => HasAnyInstrument(
            card: card,
            playableOnly: false);

        public bool HasPlayableInstrument(Card card) => HasAnyInstrument(
            card: card,
            playableOnly: true);

        public Instrument? AutoSelectedInstrument(Card card)
        {
            var profile = card.Player.Profile;
            var candidates = new[] { profile.PreferredInstrument, profile.CurrentInstrument };
            foreach (var candidate in candidates)
            {
                if (!card.Band.SongInstruments.Contains(candidate))
                {
                    continue;
                }

                if (!IsPickable(
                    card: card,
                    instrument: candidate,
                    playableOnly: false))
                {
                    continue;
                }

                profile.CurrentInstrument = candidate;
                return candidate;
            }

            return null;
        }

        private bool HasAnyInstrument(Card card, bool playableOnly)
        {
            foreach (var instrument in card.Band.SongInstruments)
            {
                if (IsPickable(
                    card: card,
                    instrument: instrument,
                    playableOnly: playableOnly))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
