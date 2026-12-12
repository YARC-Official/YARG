using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Assets.Script.Helpers;
using YARG.Core;

namespace YARG.Helpers.Extensions
{
    public static class GameModeExtensions
    {
        public static string ToResourceName(this GameMode instrument)
        {
            return instrument switch
            {
                GameMode.FiveFretGuitar => "guitar",
                GameMode.SixFretGuitar  => "guitar6",

                GameMode.FourLaneDrums  => "drums",
                GameMode.FiveLaneDrums  => "ghDrums",
                GameMode.EliteDrums  => "eliteDrums",

                GameMode.ProGuitar      => "realGuitar",
                GameMode.ProKeys        => "realKeys",

                GameMode.Vocals         => "vocals",
                GameMode.PartyVocals    => "vocals",

                // GameMode.Dj          => "dj",

                _                       => null,
            };
        }

        // Returns a list of valid settings for a given game mode. Each setting can optionally
        // come with override text, for settings that should have different names between profile
        // types
        #nullable enable
        public static List<(string setting, string? overrideText)> PossibleProfileSettings(
            this GameMode gameMode, Dictionary<string, object> dependencyNamesAndValues)
        {
            List<(string setting, string? overrideText)> unconditionallyValidInAllModes = new()
            {
                (ProfileSettingStrings.INSTRUMENT_SELECT, null),
                (ProfileSettingStrings.CONTROLLERS, null),
                (ProfileSettingStrings.ENGINE_PRESET, null),
                (ProfileSettingStrings.COLOR_PROFILE_SELECT, null),
                (ProfileSettingStrings.ROCK_METER_PRESET, null),
                (ProfileSettingStrings.INPUT_CALIBRATION, null),
                (ProfileSettingStrings.MENU_CONTROL, null),
                (ProfileSettingStrings.OVERSHELL_CONTROL, null),
                (ProfileSettingStrings.BORDER_COLOR, null),
            };

            List<(string setting, string? overrideText)> unconditionallyValidInAllModesExceptVocals = new()
            {
                (ProfileSettingStrings.THEME_SELECT, null),
                (ProfileSettingStrings.CAMERA_PRESET, null),
                (ProfileSettingStrings.HIGHWAY_PRESET, null),
                (ProfileSettingStrings.NOTE_SPEED_AND_HIGHWAY_LENGTH, null),
            };

            List<(string setting, string? overrideText)> unconditionalOptionsPerGameMode = gameMode switch
            {
                GameMode.FiveFretGuitar => new()
                {
                    (ProfileSettingStrings.LEFTY_FLIP, null),
                    (ProfileSettingStrings.RANGE_DISABLE, "RANGE SHIFT MARKERS"),
                    (ProfileSettingStrings.OPEN_LANE_DISPLAY_TYPE, "DEDICATED OPEN NOTE LANE"),
                },
                GameMode.EliteDrums => new()
                {
                    (ProfileSettingStrings.CONFIGURE_FOUR_LANE_DRUMS_HIGHWAY, null),
                    (ProfileSettingStrings.CONFIGURE_PRO_DRUMS_HIGHWAY, null),
                    (ProfileSettingStrings.CONFIGURE_FIVE_LANE_DRUMS_HIGHWAY, "5-LANE DRUMS HIGHWAY"),
                    (ProfileSettingStrings.LEFTY_FLIP, null),
                    (ProfileSettingStrings.DRUM_STAR_POWER_ACTIVATION_TYPE, null),
                    (ProfileSettingStrings.USE_CYMBAL_MODELS, "USE CYMBAL MODELS IN 5-LANE"),
                },
                GameMode.FourLaneDrums => new()
                {
                    (ProfileSettingStrings.CONFIGURE_FOUR_LANE_DRUMS_HIGHWAY, null),
                    (ProfileSettingStrings.CONFIGURE_PRO_DRUMS_HIGHWAY, null),
                    (ProfileSettingStrings.LEFTY_FLIP, null),
                    (ProfileSettingStrings.DRUM_STAR_POWER_ACTIVATION_TYPE, null),
                },
                GameMode.FiveLaneDrums => new()
                {
                    (ProfileSettingStrings.CONFIGURE_FIVE_LANE_DRUMS_HIGHWAY, "HIGHWAY"),
                    (ProfileSettingStrings.LEFTY_FLIP, null),
                    (ProfileSettingStrings.USE_CYMBAL_MODELS, "USE CYMBAL MODELS"),
                    (ProfileSettingStrings.DRUM_STAR_POWER_ACTIVATION_TYPE, null),
                },
                GameMode.SixFretGuitar => new()
                {
                    (ProfileSettingStrings.LEFTY_FLIP, null),
                },
                GameMode.ProKeys => new()
                {
                    (ProfileSettingStrings.RANGE_DISABLE, "5-LANE RANGE SHIFT MARKERS"),
                    (ProfileSettingStrings.OPEN_LANE_DISPLAY_TYPE, "DEDICATED OPEN NOTE LANE"),
                    (ProfileSettingStrings.PRO_KEYS_CHORD_NAMES, null),
                },
                GameMode.Vocals or GameMode.PartyVocals => new()
                {
                    (ProfileSettingStrings.MICROPHONES, null)
                },
                _ => new()
            };

            var possibleOptions = unconditionallyValidInAllModes;

            if (gameMode is not (GameMode.Vocals or GameMode.PartyVocals))
            {
                possibleOptions.AddRange(unconditionallyValidInAllModesExceptVocals);
            }

            possibleOptions.AddRange(unconditionalOptionsPerGameMode);

            // Split into a private method for readability
            possibleOptions.AddRange(ConditionalGameModeSettings(gameMode, dependencyNamesAndValues));

            return possibleOptions;
        }

        private static List<(string setting, string? overrideText)> ConditionalGameModeSettings(GameMode gameMode, Dictionary<string, object> dependencyNamesAndValues)
        {
            var conditionalSettings = new List<(string setting, string? overrideText)>();

            // This is empty because the only things we ever conditionalized were the old drum highway settings, which have been superseded by the new highway ordering interface.
            // The infrastructure remains in case we have another need for conditionalized game mode settings.
            Dictionary<string, (string dependencyName, Func<object, bool> dependencyCondition, string overrideText)> conditionalGameModeOptions = gameMode switch
            {
                _ => new()
            };

            // Some settings should only show if a different setting's value meets some condition. For each one of those...
            foreach ((var dependentSetting, var dependencyData) in conditionalGameModeOptions)
            {
                // ...if we received information about the dependency...
                if (dependencyNamesAndValues.ContainsKey(dependencyData.dependencyName))
                {
                    (var dependencyName, var dependencyCondition) = (dependencyData.dependencyName, dependencyData.dependencyCondition);
                    var dependencyValue = dependencyNamesAndValues[dependencyName];

                    // ...and the dependency's value satisfies the condition...
                    if (dependencyCondition(dependencyValue))
                    {
                        // ...then add the dependent setting as a possible option!
                        conditionalSettings.Add((dependentSetting, dependencyData.overrideText));
                    }
                }
            }

            return conditionalSettings;
        }
#nullable disable

        public static bool HasLeftyNames(this GameMode gameMode)
        {
            return gameMode is GameMode.FiveFretGuitar or GameMode.SixFretGuitar or GameMode.FourLaneDrums or GameMode.EliteDrums;
        }

        public static bool IsQuickBindable(this GameMode gameMode)
        {
            return gameMode is GameMode.FourLaneDrums or GameMode.ProKeys or
                    GameMode.FiveLaneDrums or GameMode.EliteDrums;
        }
    }
}
