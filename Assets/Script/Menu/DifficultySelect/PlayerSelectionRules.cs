using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Engine.Vocals;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Player;

namespace YARG.Menu.DifficultySelect
{
    /// <summary>
    /// Song-aware rules for what a player can pick: playable instruments and difficulties, modifiers, and the
    /// summary text shown for each choice.
    /// </summary>
    public static class PlayerSelectionRules
    {
        // Modifiers relocated from the Modifiers menu to the Accessibility menu.
        // RangeCompress is folded into the "No Range Shifts" toggle there.
        private const Modifier ACCESSIBILITY_MODIFIERS =
            Modifier.OpensToGreens | Modifier.NoKicks | Modifier.UnpitchedOnly | Modifier.RangeCompress;

        /// <summary>
        /// Switches the profile to <paramref name="instrument"/>, updating the preferred instrument when the old
        /// preference was playable on this chart.
        /// </summary>
        public static void PickInstrument(YargProfile profile, Instrument instrument,
            IReadOnlyCollection<Instrument> availableInstruments)
        {
            var preferredInstrument = profile.PreferredInstrument;
            profile.CurrentInstrument = instrument;

            // What we are doing here is resetting preferred instrument only if the current preferred instrument
            // was an option for this chart. This ensures that preferred instrument does not change when the
            // player is forced to use a different instrument.
            bool wasPreferredPlayable = availableInstruments.Contains(preferredInstrument);
            if (instrument != preferredInstrument && wasPreferredPlayable)
            {
                profile.PreferredInstrument = instrument;
            }
        }

        /// <summary>
        /// Apply the primary player's modifiers to the other vocal players
        /// for this session only, so their own saved selections survive
        /// </summary>
        public static void ShareVocalModifiers(YargPlayer leader, IEnumerable<YargPlayer> players)
        {
            foreach (var player in players)
            {
                if (player.SittingOut || player == leader)
                {
                    continue;
                }

                if (player.Profile.GameMode is GameMode.Vocals or GameMode.PartyVocals)
                {
                    player.Profile.ApplySessionModifiers(leader.Profile);
                }
            }
        }

        /// <summary>
        /// Fills <paramref name="possibleDifficulties"/> with the difficulties every song charts for the profile's
        /// instrument, and moves the profile's difficulty to the closest one available.
        /// </summary>
        public static void CollectPossibleDifficulties(YargProfile profile, IReadOnlyList<SongEntry> songs,
            List<Difficulty> possibleDifficulties)
        {
            possibleDifficulties.Clear();

            // Get the possible difficulties for the player's instrument in the song
            foreach (var difficulty in EnumExtensions<Difficulty>.Values)
            {
                bool isMissingFromAnySong = false;
                foreach (var song in songs)
                {
                    if (!HasPlayableDifficulty(song, profile.CurrentInstrument, difficulty))
                    {
                        isMissingFromAnySong = true;
                        break;
                    }
                }

                if (!isMissingFromAnySong)
                {
                    possibleDifficulties.Add(difficulty);
                }
            }

            profile.CurrentDifficulty = FindFallbackDifficulty(profile.DifficultyFallback, possibleDifficulties);
        }

        /// <summary>
        /// Fills <paramref name="possibleModifiers"/> with the modifiers the profile's instrument supports, removes
        /// active ones it can't use, and returns the modifiers that are allowed to stay active anyway.
        /// </summary>
        public static Modifier CollectPossibleModifiers(YargProfile profile, List<Modifier> possibleModifiers)
        {
            possibleModifiers.Clear();
            var (possible, excusable) = profile.GameMode.PossibleModifiers(profile.CurrentInstrument);

            foreach (var modifier in EnumExtensions<Modifier>.Values)
            {
                // Skip if the modifier is not a possible one
                if ((possible & modifier) == 0)
                {
                    // Also try to clear it if it isn't considered excusable yet the player somehow has it
                    bool isExcusable = (excusable & modifier) != 0;
                    if (!isExcusable && profile.IsModifierActive(modifier))
                    {
                        profile.RemoveModifiers(modifier);
                    }

                    continue;
                }

                possibleModifiers.Add(modifier);
            }

            return excusable;
        }

        public static bool IsAccessibilityModifier(Modifier modifier) => (modifier & ACCESSIBILITY_MODIFIERS) != 0;

        /// <summary>
        /// Returns true if the game mode offers the lefty flip toggle.
        /// </summary>
        public static bool SupportsLeftyFlip(GameMode mode)
            => mode is GameMode.FiveFretGuitar or GameMode.SixFretGuitar
                or GameMode.FourLaneDrums or GameMode.FiveLaneDrums or GameMode.EliteDrums;

        /// <summary>
        /// Returns true if the game mode offers the "No Range Shifts" toggle.
        /// </summary>
        public static bool SupportsRangeShifts(GameMode mode)
            => mode is GameMode.FiveFretGuitar or GameMode.ProKeys;

        public static bool HasCardAccessibilityOptions(YargProfile profile, IReadOnlyList<Modifier> possibleModifiers)
            => SupportsRangeShifts(profile.GameMode) || possibleModifiers.Any(IsAccessibilityModifier);

        /// <summary>
        /// Returns true for the solo, harmony, and party vocals instruments.
        /// </summary>
        private static bool IsVocalsInstrument(Instrument instrument)
        {
            return instrument is Instrument.Vocals or Instrument.Harmony or Instrument.PartyVocals;
        }

        /// <summary>
        /// Returns true if the song has a chart for the instrument, counting drum charts that convert between
        /// 4-lane and 5-lane.
        /// </summary>
        private static bool SongHasInstrument(SongEntry entry, Instrument instrument)
        {
            if (instrument == Instrument.PartyVocals)
            {
                return VocalChartSelector.TryResolve(entry, VocalChartSelection.Harmonies, out _);
            }

            if (entry.HasInstrument(instrument))
            {
                return true;
            }

            var source = GetDrumConversionSource(instrument);
            return source.HasValue && entry.HasInstrument(source.Value);
        }

        public static string BuildCardAdjustmentsSummary(YargProfile profile, IReadOnlyList<Modifier> possibleModifiers,
            Modifier excusableModifiers, out int optionCount)
        {
            var lines = new List<string>();
            AddModifierLines(profile, possibleModifiers, excusableModifiers, lines);
            AddAccessibilityLines(profile, possibleModifiers, lines);
            optionCount = lines.Count;
            return JoinOrNone(lines);
        }

        /// <summary>
        /// Summary body for the Adjustments menu's Modifiers row. Accessibility-relocated
        /// modifiers are summarized on their own row; the keys open-lane toggles
        /// live in the Modifiers menu but are backed by OpenLaneDisplayType rather
        /// than a Modifier flag, so they're listed here explicitly.
        /// </summary>
        public static string BuildModifierSummary(YargProfile profile, IReadOnlyList<Modifier> possibleModifiers,
            Modifier excusableModifiers)
        {
            var lines = new List<string>();
            AddModifierLines(profile, possibleModifiers, excusableModifiers, lines);
            return JoinOrNone(lines);
        }

        public static string BuildCardAccessibilitySummary(YargProfile profile, IReadOnlyList<Modifier> possibleModifiers)
        {
            var lines = new List<string>();
            AddAccessibilityLines(profile, possibleModifiers, lines);
            return JoinOrNone(lines);
        }

        private static void AddModifierLines(YargProfile profile, IReadOnlyList<Modifier> possibleModifiers,
            Modifier excusableModifiers, List<string> lines)
        {
            var listedModifiers = profile.CurrentModifiers & ~excusableModifiers & ~ACCESSIBILITY_MODIFIERS;
            if (listedModifiers != Modifier.None)
            {
                foreach (var modifier in possibleModifiers)
                {
                    if (!IsAccessibilityModifier(modifier) && profile.IsModifierActive(modifier))
                    {
                        lines.Add(modifier.ToLocalizedName());
                    }
                }
            }

            // The bare display-type names wouldn't be meaningful in a summary;
            // Never counts as "off" and isn't listed.
            if (profile.GameMode != GameMode.ProKeys)
            {
                return;
            }

            switch (profile.OpenLaneDisplayType)
            {
                case OpenLaneDisplayType.Always:
                    lines.Add(LocalizeHeader("OpenLaneAlways"));
                    break;
                case OpenLaneDisplayType.IfChartContainsOpens:
                    lines.Add(LocalizeHeader("OpenLaneWhenCharted"));
                    break;
            }
        }

        private static void AddAccessibilityLines(YargProfile profile, IReadOnlyList<Modifier> possibleModifiers,
            List<string> lines)
        {
            bool areRangeShiftsOff = !profile.RangeEnabled || profile.IsModifierActive(Modifier.RangeCompress);
            if (SupportsRangeShifts(profile.GameMode) && areRangeShiftsOff)
            {
                lines.Add(LocalizeHeader("NoRangeShifts"));
            }

            foreach (var modifier in possibleModifiers)
            {
                bool isListed = IsAccessibilityModifier(modifier) && modifier != Modifier.RangeCompress;
                if (isListed && profile.IsModifierActive(modifier))
                {
                    lines.Add(modifier.ToLocalizedName());
                }
            }
        }

        private static string JoinOrNone(List<string> lines)
        {
            return lines.Count == 0 ? Modifier.None.ToLocalizedName() : string.Join("\n", lines);
        }

        /// <summary>
        /// One positive "No Range Shifts" switch backed by both range
        /// mechanisms: the profile's RangeEnabled display setting (the
        /// profile editor's Range Disable toggle) and, where the game mode
        /// supports it, the RangeCompress chart modifier. Shown active if
        /// either says shifts are off, so it tracks the profile editor.
        /// </summary>
        public static bool HasNoRangeShifts(YargProfile profile, IReadOnlyList<Modifier> possibleModifiers)
        {
            if (!profile.RangeEnabled)
            {
                return true;
            }

            bool canCompressRange = possibleModifiers.Contains(Modifier.RangeCompress);
            return canCompressRange && profile.IsModifierActive(Modifier.RangeCompress);
        }

        /// <summary>
        /// Turns range shifts off or on through both the profile setting and, when possible, the RangeCompress
        /// modifier.
        /// </summary>
        public static void SetNoRangeShifts(YargProfile profile, IReadOnlyList<Modifier> possibleModifiers, bool on)
        {
            profile.RangeEnabled = !on;

            if (!possibleModifiers.Contains(Modifier.RangeCompress))
            {
                return;
            }

            if (on)
            {
                profile.AddSingleModifier(Modifier.RangeCompress);
            }
            else
            {
                profile.RemoveModifiers(Modifier.RangeCompress);
            }
        }

        public static bool CanPlayVocalChart(IReadOnlyList<SongEntry> songs, VocalChartSelection chart)
            => songs.All(song => VocalChartSelector.TryResolve(song, chart, out _));

        public static bool ExceedsVocalMicLimit(YargPlayer player)
            => !player.Profile.IsBot && !player.IsReplay &&
                player.DeviceInfo.Microphones.Count + player.DeviceInfo.UnresolvedMicrophones.Count >
                VocalsEngineParameters.MAX_PARTY_MIC_COUNT;

        /// <summary>
        /// Fills <paramref name="destination"/> with every instrument the current song offers that all setlist
        /// songs also chart on at least one shared difficulty, in enum order.
        /// </summary>
        public static void CollectSongInstruments(SongEntry currentSong, IReadOnlyList<SongEntry> songs,
            List<Instrument> destination)
        {
            var instruments = new HashSet<Instrument>();
            foreach (var mode in EnumExtensions<GameMode>.Values)
            {
                if (mode is GameMode.Menu or GameMode.ProGuitar)
                {
                    continue;
                }

                foreach (var instrument in mode.PossibleInstrumentsForSong(currentSong))
                {
                    if (instrument is not (Instrument.Harmony or Instrument.Vocals))
                        instruments.Add(instrument);
                }
            }

            destination.Clear();
            foreach (var instrument in instruments.OrderBy(i => i))
            {
                if (songs.All(s => SongHasInstrument(s, instrument)) && ShareDifficulty(songs, instrument))
                {
                    destination.Add(instrument);
                }
            }
        }

        private static bool ShareDifficulty(IReadOnlyList<SongEntry> songs, Instrument instrument) =>
            EnumExtensions<Difficulty>.Values.Any(difficulty =>
                songs.All(song => HasPlayableDifficulty(song, instrument, difficulty)));

        /// <summary>
        /// Returns true if the player can pick <paramref name="instrument"/> on this song.
        /// </summary>
        public static bool CanPickInstrument(SongEntry song, YargPlayer player, Instrument instrument,
            bool canGetMicrophone)
        {
            var profile = player.Profile;
            var mode = profile.GameMode;

            if (IsVocalsInstrument(instrument))
            {
                return mode == GameMode.Vocals && instrument == Instrument.PartyVocals &&
                    (profile.IsBot || player.DeviceInfo.HasMicrophoneAssigned || canGetMicrophone);
            }

            if (!mode.PossibleInstrumentsForSong(song).Contains(instrument))
            {
                return false;
            }

            if (profile.IsBot)
            {
                return true;
            }

            return player.DeviceInfo.HasControllerAssigned && player.DeviceInfo.HasGameplayBindingsForMode(mode);
        }

        public static string GetNoPlayableInstrumentsText(YargPlayer player)
        {
            var profile = player.Profile;
            var deviceInfo = player.DeviceInfo;
            var mode = profile.GameMode;
            string modeName = mode.ToLocalizedName();
            string noModePartsText = Localize.KeyFormat(
                key: "Menu.DifficultySelect.Band.NoModeParts",
                f1: modeName);

            if (profile.IsBot)
            {
                return noModePartsText;
            }

            if (mode == GameMode.Vocals)
            {
                return deviceInfo.HasMicrophoneAssigned
                    ? noModePartsText
                    : Localize.Key("Menu.DifficultySelect.Band.NoMicrophone");
            }

            if (!deviceInfo.HasControllerAssigned)
            {
                return Localize.Key("Menu.DifficultySelect.Band.NoController");
            }

            if (!deviceInfo.HasGameplayBindingsForMode(mode))
            {
                return Localize.KeyFormat(
                    key: "Menu.DifficultySelect.Band.NoBindingsForMode",
                    f1: modeName);
            }

            return noModePartsText;
        }

        /// <summary>
        /// Returns true if <paramref name="player"/> can currently play <paramref name="mode"/> with their assigned
        /// hardware/bindings (or bot configuration).
        /// </summary>
        public static bool IsModePlayable(YargPlayer player, GameMode mode, bool canGetMicrophone)
        {
            if (mode is GameMode.Menu or GameMode.ProGuitar)
            {
                return false;
            }

            if (player.Profile.IsBot)
            {
                return mode == player.Profile.GameMode;
            }

            if (mode == GameMode.Vocals)
            {
                return player.DeviceInfo.HasMicrophoneAssigned || canGetMicrophone;
            }

            return player.DeviceInfo.HasControllerAssigned && player.DeviceInfo.HasGameplayBindingsForMode(mode);
        }

        private static Difficulty FindFallbackDifficulty(Difficulty fallback, List<Difficulty> possibleDifficulties)
        {
            // TODO: Handle difficulty fallback better in play a show mode
            int candidateDifficulty = (int) fallback;
            while (candidateDifficulty >= (int) Difficulty.Beginner
                && !possibleDifficulties.Contains((Difficulty) candidateDifficulty))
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
                if (possibleDifficulties.Contains((Difficulty) candidateDifficulty))
                {
                    break;
                }
            }

            return (Difficulty) candidateDifficulty;
        }

        private static bool HasPlayableDifficulty(SongEntry entry, in Instrument instrument, in Difficulty difficulty)
        {
            // For vocals, insert special difficulties
            if (IsVocalsInstrument(instrument))
            {
                return difficulty is not Difficulty.ExpertPlus;
            }

            // For PK, disallow beginner
            if (instrument is Instrument.ProKeys && difficulty is Difficulty.Beginner)
            {
                return false;
            }

            if (entry[instrument][difficulty])
            {
                return true;
            }

            var source = GetDrumConversionSource(instrument);
            return source.HasValue && entry[source.Value][difficulty];
        }

        private static Instrument? GetDrumConversionSource(Instrument instrument)
        {
            return instrument switch
            {
                // Allow 5 -> 4-lane conversions to be played on 4-lane
                Instrument.FourLaneDrums or
                Instrument.ProDrums      => Instrument.FiveLaneDrums,
                // Allow 4 -> 5-lane conversions to be played on 5-lane
                Instrument.FiveLaneDrums => Instrument.ProDrums,
                _ => null
            };
        }

        private static string LocalizeHeader(string key)
        {
            return Localize.Key("Menu.DifficultySelect", key);
        }
    }
}
