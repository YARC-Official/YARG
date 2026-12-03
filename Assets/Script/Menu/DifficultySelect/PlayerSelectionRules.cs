using System.Collections.Generic;
using System.Linq;
using YARG.Core;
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
    /// Represents a playable song instrument paired with the game mode used to play it.
    /// </summary>
    public readonly struct PlayableInstrumentOption
    {
        public readonly Instrument Instrument;
        public readonly GameMode Mode;

        public PlayableInstrumentOption(Instrument instrument, GameMode mode)
        {
            Instrument = instrument;
            Mode = mode;
        }
    }

    /// <summary>
    /// Song-aware rules for what a player can pick: playable instruments and difficulties, modifiers, and the
    /// summary text shown for each choice. Shared by the difficulty select menu and the overshell.
    /// </summary>
    public static class PlayerSelectionRules
    {
        // Modifiers relocated from the Modifiers menu to the Accessibility menu.
        // RangeCompress is folded into the "No Range Shifts" toggle there.
        public const Modifier ACCESSIBILITY_MODIFIERS =
            Modifier.OpensToGreens | Modifier.NoKicks | Modifier.UnpitchedOnly | Modifier.RangeCompress;

        private const int HIGH_TIER_INTENSITY = 5;
        private const int TOP_TIER_INTENSITY = 6;
        private const string HIGH_TIER_COLOR = "#FF8400";
        private const string TOP_TIER_COLOR = "#FB443F";
        private const int TIER_LINE_FONT_SIZE = 18;
        private const string TIER_LINE_COLOR = "#FFFFFF80";

        // Instruments that use the (X-Fret) suffix and not the (X-Lane) suffix when in 6-fret mode
        private static readonly Instrument[] FRET_INSTRUMENTS = {
            Instrument.FiveFretGuitar,
            Instrument.FiveFretBass,
            Instrument.FiveFretCoopGuitar,
            Instrument.FiveFretRhythm,
            Instrument.SixFretGuitar,
            Instrument.SixFretBass,
            Instrument.SixFretRhythm,
            Instrument.SixFretCoopGuitar,
        };

        /// <summary>
        /// Switches the profile to <paramref name="instrument"/>, updating the preferred instrument when the old
        /// preference was playable on this chart.
        /// </summary>
        public static void PickInstrument(YargProfile profile, Instrument instrument,
            IReadOnlyCollection<Instrument> availableInstruments, int maxHarmonyIndex)
        {
            var preferredInstrument = profile.PreferredInstrument;
            profile.CurrentInstrument = instrument;

            // Re-resolve after an instrument switch in case the raw harmony index is out
            // of range for this song (ChangePlayer's check can be masked by the
            // HarmonyIndex getter returning 0 when not on Harmony).
            profile.ResolveHarmonyIndex(maxHarmonyIndex);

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

                if (player.Profile.GameMode == GameMode.Vocals)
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

        /// <summary>
        /// Returns true if the profile has anything to show in the Accessibility menu.
        /// </summary>
        public static bool HasAccessibilityOptions(YargProfile profile, IReadOnlyList<Modifier> possibleModifiers)
            => SupportsLeftyFlip(profile.GameMode)
                || SupportsRangeShifts(profile.GameMode)
                || possibleModifiers.Any(m => (m & ACCESSIBILITY_MODIFIERS) != 0);

        /// <summary>
        /// Returns true if any of <paramref name="activeModes"/> or <paramref name="possibleModifiers"/>
        /// provides an option in the Accessibility menu.
        /// </summary>
        public static bool HasAccessibilityOptions(IReadOnlyList<GameMode> activeModes,
            IReadOnlyList<Modifier> possibleModifiers)
        {
            foreach (var mode in activeModes)
            {
                if (SupportsLeftyFlip(mode) || SupportsRangeShifts(mode))
                {
                    return true;
                }
            }

            return possibleModifiers.Any(m => (m & ACCESSIBILITY_MODIFIERS) != 0);
        }

        /// <summary>
        /// Returns the instrument's localized name, appending a mode tag when <paramref name="showModeTag"/> is true
        /// or when <paramref name="gameMode"/> differs from the instrument's native mode.
        /// </summary>
        public static string GetInstrumentDisplayName(Instrument instrument, GameMode gameMode,
            bool showModeTag = false)
        {
            var name = instrument.ToLocalizedName();
            bool isNonNativeMode = gameMode != instrument.ToNativeGameMode();
            if (showModeTag || isNonNativeMode)
            {
                string modeTag = GetModeTag(gameMode);
                return $"{name} ({modeTag})";
            }

            return name;
        }

        private static string GetModeTag(GameMode mode)
        {
            return mode switch
            {
                GameMode.FiveFretGuitar => "5-Fret",
                GameMode.SixFretGuitar  => "6-Fret",
                GameMode.FourLaneDrums  => "4-Lane",
                GameMode.FiveLaneDrums  => "5-Lane",
                GameMode.EliteDrums     => "Elite",
                GameMode.ProGuitar      => "Pro Guitar",
                GameMode.ProKeys        => "Pro Keys",
                GameMode.Vocals         => "Vocals",
                _                       => mode.ToLocalizedNameShort(),
            };
        }

        /// <summary>
        /// Instrument name with its charted tier on a smaller, dimmed
        /// second line (mirroring the header text style).
        /// </summary>
        public static string GetInstrumentLabelWithTier(SongEntry song, Instrument instrument, GameMode gameMode,
            bool showModeTag = false)
        {
            var tierValues = GetTierValues(song, instrument);
            string tierLabel = GetTierLabel(tierValues);
            string name = GetInstrumentDisplayName(instrument, gameMode, showModeTag);
            return name + $"\n<size={TIER_LINE_FONT_SIZE}><color={TIER_LINE_COLOR}>{tierLabel}</color></size>";
        }

        /// <summary>
        /// Returns true for the solo, harmony, and party vocals instruments.
        /// </summary>
        public static bool IsVocalsInstrument(Instrument instrument)
        {
            return instrument is Instrument.Vocals or Instrument.Harmony or Instrument.PartyVocals;
        }

        /// <summary>
        /// Returns true if the song has a chart for the instrument, counting drum charts that convert between
        /// 4-lane and 5-lane.
        /// </summary>
        public static bool SongHasInstrument(SongEntry entry, Instrument instrument)
        {
            return entry.HasInstrument(instrument) || instrument switch
            {
                // Allow 5 -> 4-lane conversions to be played on 4-lane
                Instrument.FourLaneDrums or
                Instrument.ProDrums      => entry.HasInstrument(Instrument.FiveLaneDrums),
                // Allow 4 -> 5-lane conversions to be played on 5-lane
                Instrument.FiveLaneDrums => entry.HasInstrument(Instrument.ProDrums),
                _ => false
            };
        }

        /// <summary>
        /// Summary body for the main menu's Adjustments row: the active options
        /// from both nested menus (Modifiers and Accessibility) combined.
        /// optionCount lets the caller pick a font size for the list.
        /// </summary>
        public static string BuildAdjustmentsSummary(YargProfile profile, IReadOnlyList<Modifier> possibleModifiers,
            Modifier excusableModifiers, out int optionCount)
        {
            string none = Modifier.None.ToLocalizedName();
            string text = "";

            string modifierSummary = BuildModifierSummary(profile, possibleModifiers, excusableModifiers);
            if (modifierSummary != none)
            {
                text += modifierSummary + "\n";
            }

            if (HasAccessibilityOptions(profile, possibleModifiers))
            {
                string accessibilitySummary = BuildAccessibilitySummary(profile, possibleModifiers);
                if (accessibilitySummary != none)
                {
                    text += accessibilitySummary + "\n";
                }
            }

            text = text.Trim();

            if (text.Length == 0)
            {
                optionCount = 0;
                return none;
            }

            optionCount = text.Count(c => c == '\n') + 1;
            return text;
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
            string text = "";

            var listedModifiers = profile.CurrentModifiers & ~excusableModifiers & ~ACCESSIBILITY_MODIFIERS;
            if (listedModifiers != Modifier.None)
            {
                foreach (var modifier in possibleModifiers)
                {
                    if ((modifier & ACCESSIBILITY_MODIFIERS) != 0)
                    {
                        continue;
                    }

                    if (!profile.IsModifierActive(modifier))
                    {
                        continue;
                    }

                    text += modifier.ToLocalizedName() + "\n";
                }
            }

            // The bare display-type names wouldn't be meaningful in a summary;
            // Never counts as "off" and isn't listed.
            if (profile.GameMode == GameMode.ProKeys)
            {
                switch (profile.OpenLaneDisplayType)
                {
                    case OpenLaneDisplayType.Always:
                        text += LocalizeHeader("OpenLaneAlways") + "\n";
                        break;
                    case OpenLaneDisplayType.IfChartContainsOpens:
                        text += LocalizeHeader("OpenLaneWhenCharted") + "\n";
                        break;
                }
            }

            text = text.Trim();
            return text.Length == 0 ? Modifier.None.ToLocalizedName() : text;
        }

        /// <summary>
        /// Summary body for the Adjustments menu's Accessibility row.
        /// </summary>
        public static string BuildAccessibilitySummary(YargProfile profile, IReadOnlyList<Modifier> possibleModifiers)
        {
            string text = "";

            if (SupportsLeftyFlip(profile.GameMode) && profile.LeftyFlip)
            {
                text += LocalizeHeader("LeftyFlip") + "\n";
            }

            bool areRangeShiftsOff = !profile.RangeEnabled || profile.IsModifierActive(Modifier.RangeCompress);
            if (SupportsRangeShifts(profile.GameMode) && areRangeShiftsOff)
            {
                text += LocalizeHeader("NoRangeShifts") + "\n";
            }

            foreach (var modifier in possibleModifiers)
            {
                if ((modifier & ACCESSIBILITY_MODIFIERS) == 0)
                {
                    continue;
                }

                if (modifier == Modifier.RangeCompress)
                {
                    continue;
                }

                if (!profile.IsModifierActive(modifier))
                {
                    continue;
                }

                text += modifier.ToLocalizedName() + "\n";
            }

            text = text.Trim();
            return text.Length == 0 ? Modifier.None.ToLocalizedName() : text;
        }

        /// <summary>
        /// Get the charter-rated tier values for an instrument. Harmony and party
        /// vocals read from HarmonyVocals, which is empty on solo-only songs (no
        /// harmony chart) — fall back to the lead vocals tier so the ring still
        /// shows meaningful data instead of the dimmed state.
        /// </summary>
        public static PartValues GetTierValues(SongEntry song, Instrument instrument)
        {
            var tierValues = song[instrument];

            bool readsHarmonyVocals = instrument is Instrument.Harmony or Instrument.PartyVocals;
            if (readsHarmonyVocals && !tierValues.IsActive())
            {
                tierValues = song[Instrument.Vocals];
            }

            return tierValues;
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

        /// <summary>
        /// Returns the smallest vocal part count across the current song and the setlist.
        /// </summary>
        public static int GetMaxHarmonyPartCount(SongEntry currentSong, IReadOnlyList<SongEntry> songs)
        {
            int max = currentSong.VocalsCount;
            if (songs == null)
            {
                return max;
            }

            foreach (var song in songs)
            {
                if (song.VocalsCount < max)
                {
                    max = song.VocalsCount;
                }
            }

            return max;
        }

        /// <summary>
        /// Fills <paramref name="destination"/> with every instrument the current song offers that all setlist
        /// songs also chart, in enum order.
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
                    instruments.Add(instrument);
                }
            }

            destination.Clear();
            foreach (var instrument in instruments.OrderBy(i => i))
            {
                if (songs.All(s => SongHasInstrument(s, instrument)))
                {
                    destination.Add(instrument);
                }
            }
        }

        /// <summary>
        /// Returns why the player can't pick <paramref name="instrument"/>, or null if they can. Also returns the
        /// game mode the player would use for it.
        /// </summary>
        public static string GetInstrumentBlocker(SongEntry song, YargPlayer player, Instrument instrument,
            IEnumerable<Instrument> otherChosenInstruments, out GameMode mode, List<GameMode> modeBuffer = null)
        {
            var profile = player.Profile;
            mode = profile.GameMode;

            if (IsVocalsInstrument(instrument))
            {
                if (profile.IsBot && mode != GameMode.Vocals)
                {
                    return Localize.Key("Menu.DifficultySelect.Band.NoBinding");
                }

                mode = GameMode.Vocals;
                return GetVocalsBlocker(player, instrument, otherChosenInstruments);
            }

            if (!mode.PossibleInstrumentsForSong(song).Contains(instrument))
            {
                return Localize.Key("Menu.DifficultySelect.Band.NoBinding");
            }

            if (profile.IsBot)
            {
                return null;
            }

            if (!player.DeviceInfo.HasControllerAssigned)
            {
                return Localize.Key("Menu.DifficultySelect.Band.NeedsController");
            }

            if (player.DeviceInfo.HasGameplayBindingsForMode(mode))
            {
                return null;
            }

            return Localize.Key("Menu.DifficultySelect.Band.NoBinding");
        }

        /// <summary>
        /// Returns true if <paramref name="player"/> can currently play <paramref name="mode"/> with their assigned
        /// hardware/bindings (or bot configuration).
        /// </summary>
        public static bool IsModePlayable(YargPlayer player, GameMode mode)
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
                return player.DeviceInfo.HasMicrophoneAssigned;
            }

            return player.DeviceInfo.HasControllerAssigned && player.DeviceInfo.HasGameplayBindingsForMode(mode);
        }

        /// <summary>
        /// Fills <paramref name="destination"/> with every <see cref="GameMode"/> that <paramref name="player"/> can
        /// currently play.
        /// </summary>
        public static void CollectPlayableModes(YargPlayer player, List<GameMode> destination)
        {
            destination.Clear();
            foreach (var mode in EnumExtensions<GameMode>.Values)
            {
                if (IsModePlayable(player, mode))
                {
                    destination.Add(mode);
                }
            }
        }

        /// <summary>
        /// Fills <paramref name="destination"/> with every playable (instrument, game mode) combination for
        /// <paramref name="player"/> on <paramref name="song"/>.
        /// </summary>
        public static void CollectPlayableInstrumentOptions(SongEntry song, YargPlayer player,
            IReadOnlyList<Instrument> songInstruments, IEnumerable<Instrument> otherChosenInstruments,
            List<PlayableInstrumentOption> destination, List<GameMode> modeBuffer = null)
        {
            destination.Clear();
            modeBuffer ??= new List<GameMode>();

            foreach (var instrument in songInstruments)
            {
                if (IsVocalsInstrument(instrument))
                {
                    if (GetVocalsBlocker(player, instrument, otherChosenInstruments) == null)
                    {
                        destination.Add(new PlayableInstrumentOption(instrument, GameMode.Vocals));
                    }

                    continue;
                }

                bool isBot = player.Profile.IsBot;
                bool hasNoController = !isBot && !player.DeviceInfo.HasControllerAssigned;
                if (hasNoController)
                {
                    continue;
                }

                GetCandidateModes(song, player.Profile, instrument, modeBuffer);
                if (isBot)
                {
                    destination.Add(new PlayableInstrumentOption(instrument, modeBuffer[0]));
                    continue;
                }

                foreach (var candidateMode in modeBuffer)
                {
                    if (player.DeviceInfo.HasGameplayBindingsForMode(candidateMode))
                    {
                        destination.Add(new PlayableInstrumentOption(instrument, candidateMode));
                    }
                }
            }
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

            return entry[instrument][difficulty] || instrument switch
            {
                // Allow 5 -> 4-lane conversions to be played on 4-lane
                Instrument.FourLaneDrums or
                Instrument.ProDrums      => entry[Instrument.FiveLaneDrums][difficulty],
                // Allow 4 -> 5-lane conversions to be played on 5-lane
                Instrument.FiveLaneDrums => entry[Instrument.ProDrums][difficulty],
                _ => false
            };
        }

        // "5 - Nightmare"-style tier text for the instrument menu, using the
        // filters menu's localized tier names. "No Part" can't come up here —
        // the menu only lists playable instruments.
        private static string GetTierLabel(PartValues values)
        {
            if (!values.IsActive() || values.Intensity < 0)
            {
                return "? - " + Localize.Key("Menu.Filters.Intensities.Unknown");
            }

            // The label clamps at the top tier; the number stays exact.
            string text = $"{values.Intensity} - {IntensityLabels.GetLabelByIndex(values.Intensity)}";

            // Top-tier colors (matching the web export's tier palette): orange
            // at 5, the ring segments' red at 6+.
            return values.Intensity switch
            {
                >= TOP_TIER_INTENSITY => $"<color={TOP_TIER_COLOR}>{text}</color>",
                HIGH_TIER_INTENSITY   => $"<color={HIGH_TIER_COLOR}>{text}</color>",
                _                     => text,
            };
        }

        private static void GetCandidateModes(SongEntry song, YargProfile profile, Instrument instrument,
            List<GameMode> destination)
        {
            destination.Clear();

            void TryAdd(GameMode mode)
            {
                bool isAlreadyAdded = destination.Contains(mode);
                if (!isAlreadyAdded && mode.PossibleInstrumentsForSong(song).Contains(instrument))
                {
                    destination.Add(mode);
                }
            }

            TryAdd(profile.GameMode);
            TryAdd(instrument.ToNativeGameMode());
            foreach (var mode in EnumExtensions<GameMode>.Values)
            {
                if (mode is not (GameMode.Menu or GameMode.ProGuitar))
                {
                    TryAdd(mode);
                }
            }

            if (destination.Count == 0)
            {
                destination.Add(instrument.ToNativeGameMode());
            }
        }

        private static string GetVocalsBlocker(YargPlayer player, Instrument instrument,
            IEnumerable<Instrument> otherChosenInstruments)
        {
            foreach (var otherInstrument in otherChosenInstruments)
            {
                if (IsVocalsInstrument(otherInstrument) && otherInstrument != instrument)
                {
                    return Localize.Key("Menu.DifficultySelect.Band.SingersMustMatch");
                }
            }

            if (player.Profile.IsBot || player.DeviceInfo.HasMicrophoneAssigned)
            {
                return null;
            }

            return Localize.Key("Menu.DifficultySelect.Band.NeedsMicrophone");
        }

        private static string LocalizeHeader(string key)
        {
            return Localize.Key("Menu.DifficultySelect", key);
        }
    }
}
