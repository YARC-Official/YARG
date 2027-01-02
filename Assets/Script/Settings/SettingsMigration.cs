using System;
using Newtonsoft.Json.Linq;
using YARG.Core.Logging;
using YARG.Scores;
using YARG.Song;

namespace YARG.Settings
{
    internal static class SettingsMigration
    {
        internal const int CURRENT_SETTINGS_SCHEMA_VERSION = 5;

        private const string SETTINGS_SCHEMA_VERSION_PROPERTY = "SettingsSchemaVersion";
        private const string LEGACY_CROWD_FX_SETTING = "UseCrowdFx";
        private const string LEGACY_AUTOMATIC_PLAYBACK_BUFFER_SETTING = "AutomaticPlaybackBuffer";

        private const string LEGACY_HIGH_SCORE_HISTORY_SETTING = "HighScoreHistory";
        private const string FIRST_SETTING_ADDED_AFTER_015 = nameof(SettingsManager.SettingContainer.AllowRemoteContent);

        private const string PLAYBACK_BUFFER_LENGTH_SETTING =
            nameof(SettingsManager.SettingContainer.PlaybackBufferLength);

        private const string CROWD_CHEERING_SETTING = nameof(SettingsManager.SettingContainer.UseCrowdCheering);
        private const string CROWD_IDLE_SETTING = nameof(SettingsManager.SettingContainer.UseCrowdIdle);
        private const string STAR_POWER_CLAPS_SETTING = nameof(SettingsManager.SettingContainer.UseStarPowerClaps);
        private const string PERFORMANCE_CLAPS_SETTING = nameof(SettingsManager.SettingContainer.UsePerformanceClaps);

        private enum LegacyCrowdFxMode
        {
            Disabled = 0,
            StarpowerClapsOnly = 1,
            Enabled = 2
        }

        private enum LegacyHighScoreHistoryMode
        {
            HighestPercentageOverall = 0,
            HighestPercentageDifficulty = 1,
            HighestScoreOverall = 2,
            HighestScoreDifficulty = 3
        }

        private enum LegacySortAttribute
        {
            Unspecified,
            Name,
            Artist,
            Album,
            Artist_Album,
            Genre,
            Subgenre,
            Year,
            Charter,
            Folder,
            Source,
            SongLength,
            DateAdded,
            Playcount,
            Stars,
            Playable,
            Random,
            Instrument,
            FiveFretGuitar,
            FiveFretBass,
            FiveFretRhythm,
            FiveFretCoop,
            Keys,
            SixFretGuitar,
            SixFretBass,
            SixFretRhythm,
            SixFretCoop,
            FourLaneDrums,
            ProDrums,
            FiveLaneDrums,
            EliteDrums,
            ProGuitar_17,
            ProGuitar_22,
            ProBass_17,
            ProBass_22,
            ProKeys,
            Vocals,
            Harmony,
            Band
        }

        internal static bool TryMigrate(JObject settings)
        {
            if (!TryGetSettingsSchemaVersion(settings, out var version))
            {
                YargLogger.LogWarning("Settings file has an invalid schema version and could not be fully loaded.");
                return false;
            }

            if (version > CURRENT_SETTINGS_SCHEMA_VERSION)
            {
                YargLogger.LogFormatWarning(
                    "Settings file uses unsupported schema version {0} and could not be fully loaded.", version);
                return false;
            }

            while (version < CURRENT_SETTINGS_SCHEMA_VERSION)
            {
                switch (version)
                {
                    case 0:
                        MigrateSettingsV0ToV1(settings);
                        version = 1;
                        break;
                    case 1:
                        MigrateHighScoreDisplay(settings);
                        MigrateHighScoreHistory(settings);
                        version = 2;
                        break;
                    // Schema versions 2 through 4 were used by prerelease builds of the
                    // score-context changes. Re-run the idempotent migration so settings
                    // from any of those builds remain writable after updating.
                    case 2:
                    case 3:
                    case 4:
                        MigrateHighScoreDisplay(settings);
                        MigrateHighScoreHistory(settings);
                        version++;
                        break;
                    default:
                        YargLogger.LogFormatWarning(
                            "Settings file has no migration for schema version {0} and could not be fully loaded.", version);
                        return false;
                }
            }

            SetCurrentSchemaVersion(settings);
            MigrateGraphics(settings);
            MigrateLegacyEffectsMode(settings);
            MigrateLegacyAutomaticPlaybackBuffer(settings);
            return true;
        }

        internal static void SetCurrentSchemaVersion(JObject settings)
        {
            settings[SETTINGS_SCHEMA_VERSION_PROPERTY] = CURRENT_SETTINGS_SCHEMA_VERSION;
        }

        private static bool TryGetSettingsSchemaVersion(JObject settings, out int version)
        {
            version = 0;

            if (!settings.TryGetValue(SETTINGS_SCHEMA_VERSION_PROPERTY, out var token))
            {
                return true;
            }

            if (!TryGetInteger(token, out var rawVersion) || rawVersion < 0 || rawVersion > int.MaxValue)
            {
                return false;
            }

            version = (int) rawVersion;
            return true;
        }

        private static void MigrateSettingsV0ToV1(JObject settings)
        {
            MigrateLegacyCrowdSettings(settings);

            bool wasSavedBy015 = !settings.ContainsKey(FIRST_SETTING_ADDED_AFTER_015);
            if (wasSavedBy015)
            {
                RenumberSetting<LegacyHighScoreHistoryMode, HighScoreHistoryMode>(settings,
                    LEGACY_HIGH_SCORE_HISTORY_SETTING);
                RenumberSetting<LegacySortAttribute, SortAttribute>(settings,
                    nameof(SettingsManager.SettingContainer.LibrarySort));
                RenumberSetting<LegacySortAttribute, SortAttribute>(settings,
                    nameof(SettingsManager.SettingContainer.PreviousLibrarySort));
            }
        }

        private static void RenumberSetting<TLegacy, TCurrent>(JObject settings, string settingName)
            where TLegacy : struct, Enum
            where TCurrent : struct, Enum
        {
            if (settings.TryGetValue(settingName, out var token) &&
                TryGetInteger(token, out var value) &&
                Enum.GetName(typeof(TLegacy), Enum.ToObject(typeof(TLegacy), value)) is string name &&
                Enum.TryParse<TCurrent>(name, out var current))
            {
                settings[settingName] = Convert.ToInt32(current);
            }
        }

        private static void MigrateHighScoreDisplay(JObject settings)
        {
            const string legacySetting = "HighScoreInfo";
            if (settings.TryGetValue(legacySetting, out var token) &&
                (token.Type is JTokenType.Integer or JTokenType.String) &&
                Enum.TryParse<LegacyHighScoreDisplay>(token.ToString(), true, out var mode) &&
                Enum.IsDefined(typeof(LegacyHighScoreDisplay), mode))
            {
                SetIfMissing(settings, nameof(SettingsManager.SettingContainer.ShowHighScorePercent), true);
                SetIfMissing(settings, nameof(SettingsManager.SettingContainer.ShowHighScore), mode == LegacyHighScoreDisplay.Score);
                SetIfMissing(settings, nameof(SettingsManager.SettingContainer.ShowHighScoreStars), mode == LegacyHighScoreDisplay.Stars);
            }

            settings.Remove(legacySetting);
        }

        private static void MigrateHighScoreHistory(JObject settings)
        {
            if (settings.TryGetValue(LEGACY_HIGH_SCORE_HISTORY_SETTING, out var token) &&
                (token.Type is JTokenType.Integer or JTokenType.String) &&
                Enum.TryParse<HighScoreHistoryMode>(token.ToString(), true, out var mode) &&
                Enum.IsDefined(typeof(HighScoreHistoryMode), mode))
            {
                const string criteria = nameof(SettingsManager.SettingContainer.BestPlayBy);
                const string searchArea = nameof(SettingsManager.SettingContainer.BestPlayFrom);
                if (!settings.ContainsKey(criteria))
                    settings[criteria] = (int) mode / 3;
                if (!settings.ContainsKey(searchArea))
                    settings[searchArea] = (int) mode % 3;
            }

            settings.Remove(LEGACY_HIGH_SCORE_HISTORY_SETTING);
        }

        private enum LegacyHighScoreDisplay
        {
            Stars = 0,
            Score = 1,
            Off = 2,
        }

        private static void MigrateLegacyCrowdSettings(JObject settings)
        {
            if (!TryGetLegacyCrowdFxMode(settings, out var crowdFxMode))
            {
                return;
            }

            SetIfMissing(settings, CROWD_CHEERING_SETTING, crowdFxMode == LegacyCrowdFxMode.Enabled);
            SetIfMissing(settings, CROWD_IDLE_SETTING, crowdFxMode == LegacyCrowdFxMode.Enabled);
            SetIfMissing(settings, STAR_POWER_CLAPS_SETTING, crowdFxMode != LegacyCrowdFxMode.Disabled);
            SetIfMissing(settings, PERFORMANCE_CLAPS_SETTING, crowdFxMode == LegacyCrowdFxMode.Enabled);
            settings.Remove(LEGACY_CROWD_FX_SETTING);
        }

        private static void SetIfMissing(JObject settings, string propertyName, bool value)
        {
            if (!settings.ContainsKey(propertyName))
            {
                settings[propertyName] = value;
            }
        }

        private static bool TryGetLegacyCrowdFxMode(JObject settings, out LegacyCrowdFxMode mode)
        {
            mode = default;

            if (!settings.TryGetValue(LEGACY_CROWD_FX_SETTING, out var token))
            {
                return false;
            }

            if (token.Type != JTokenType.Integer && token.Type != JTokenType.String)
            {
                return false;
            }

            return Enum.TryParse(token.ToString(), true, out mode) &&
                mode is LegacyCrowdFxMode.Disabled or LegacyCrowdFxMode.StarpowerClapsOnly or LegacyCrowdFxMode.Enabled;
        }

        private static void MigrateGraphics(JObject settings)
        {
            // Older saves stored whether each effect was disabled.
            if (settings["DisableBloom"]?.Type == JTokenType.Boolean)
            {
                settings[nameof(SettingsManager.SettingContainer.EnableBloom)] ??= !(bool) settings["DisableBloom"];
            }
            if (settings["DisableFilmGrain"]?.Type == JTokenType.Boolean)
            {
                settings[nameof(SettingsManager.SettingContainer.EnableFilmGrain)] ??= !(bool) settings["DisableFilmGrain"];
            }

            // Preserve the old quality level and any independent highway overrides.
            // Applying the new Low preset here would also lower highway resolution.
            bool low = settings["LowQuality"]?.Type == JTokenType.Boolean && (bool) settings["LowQuality"];
            bool reduced = settings.TryGetValue("HighwayPostProcessing", out var mode) &&
                TryGetInteger(mode, out var value) && value == 1;
            bool noOcclusion = settings["DisableHighwayAmbientOcclusion"]?.Type == JTokenType.Boolean &&
                (bool) settings["DisableHighwayAmbientOcclusion"];

            if (low)
            {
                settings[nameof(SettingsManager.SettingContainer.SceneDetail)] ??= (int) DetailLevel.Low;
                settings[nameof(SettingsManager.SettingContainer.Multisampling)] ??= (int) MsaaMode.Off;
                settings[nameof(SettingsManager.SettingContainer.ShadowRange)] ??= (int) ShadowDistance.Near;
                settings[nameof(SettingsManager.SettingContainer.SoftShadows)] ??= false;
            }
            if (low || noOcclusion)
            {
                settings[nameof(SettingsManager.SettingContainer.HighwayAmbientOcclusion)] ??= false;
            }
            if (low || reduced)
            {
                settings[nameof(SettingsManager.SettingContainer.HighwayAntiAliasing)] ??= false;
            }
            if (reduced)
            {
                settings[nameof(SettingsManager.SettingContainer.HighwayBloomQuality)] ??= (int) DetailLevel.Low;
            }
        }

        private static void MigrateLegacyEffectsMode(JObject settings)
        {
            const string EFFECTS_MODE_SETTING = nameof(SettingsManager.SettingContainer.EffectsMode);
            const string LEGACY_REVERB_SETTING = "ReverbImplementation";

            if (settings.TryGetValue(EFFECTS_MODE_SETTING, out var token))
            {
                if (TryGetInteger(token, out var value) &&
                    value is (int) EffectsMode.Performance or (int) EffectsMode.Quality)
                {
                    return;
                }

                settings[EFFECTS_MODE_SETTING] = (int) EffectsMode.Performance;
                return;
            }

            if (settings.TryGetValue(LEGACY_REVERB_SETTING, out var reverbToken) &&
                TryGetInteger(reverbToken, out var reverbVal) &&
                reverbVal == (int) ReverbMode.Quality)
            {
                settings[EFFECTS_MODE_SETTING] = (int) EffectsMode.Quality;
                return;
            }

            settings[EFFECTS_MODE_SETTING] = (int) EffectsMode.Performance;
        }

        // The automatic buffer only ever grew, so a buffer it managed may be far larger than needed.
        // Drop it so the default applies; a buffer the player set by hand is kept.
        private static void MigrateLegacyAutomaticPlaybackBuffer(JObject settings)
        {
            if (!settings.TryGetValue(LEGACY_AUTOMATIC_PLAYBACK_BUFFER_SETTING, out var token))
            {
                return;
            }

            settings.Remove(LEGACY_AUTOMATIC_PLAYBACK_BUFFER_SETTING);

            bool wasAutomatic = token.Type == JTokenType.Boolean && (bool) token;
            if (wasAutomatic)
            {
                settings.Remove(PLAYBACK_BUFFER_LENGTH_SETTING);
            }
        }

        private static bool TryGetInteger(JToken token, out long value)
        {
            value = 0;

            if (token.Type != JTokenType.Integer)
            {
                return false;
            }

            value = (long) token;
            return true;
        }
    }
}
