using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Localization;

namespace YARG.Player
{
    /// <summary>
    /// The overshell border colors a player can pick for their profile. Picks are saved by profile id beside the
    /// profiles file, since profiles themselves are defined in YARG.Core. A profile without a pick uses the color of
    /// the seat it sits in.
    /// </summary>
    public static class ProfileBorderColors
    {
        public const int SEAT_DEFAULT = -1;

        private const string FILE_NAME = "border_colors.json";
        private const string LABEL_PREFIX = "Menu.ProfileList.BorderColors";

        private static readonly BorderColor[] PALETTE =
        {
            new BorderColor("Blue", new Color32(0x4C, 0x7D, 0xFF, 0xFF)),
            new BorderColor("Orange", new Color32(0xFF, 0x8A, 0x1F, 0xFF)),
            new BorderColor("Magenta", new Color32(0xFF, 0x3D, 0xA5, 0xFF)),
            new BorderColor("Lime", new Color32(0x8F, 0xE3, 0x3B, 0xFF)),
            new BorderColor("Violet", new Color32(0xA0, 0x70, 0xFF, 0xFF)),
            new BorderColor("Yellow", new Color32(0xFF, 0xD2, 0x3F, 0xFF)),
            new BorderColor("Red", new Color32(0xFF, 0x4D, 0x4D, 0xFF)),
            new BorderColor("Mint", new Color32(0x3D, 0xFF, 0xB0, 0xFF)),
        };

        private static Dictionary<Guid, string> _picks;

        public static event Action Changed;

        public static int ChoiceCount => PALETTE.Length;

        private static string FilePath => Path.Combine(PlayerContainer.ProfilesDirectory, FILE_NAME);

        public static Color ForSeat(Guid profileId, int seat)
        {
            int choice = GetChoice(profileId);
            return choice == SEAT_DEFAULT ? PALETTE[seat % PALETTE.Length].Color : PALETTE[choice].Color;
        }

        public static int GetChoice(Guid profileId)
        {
            if (!Picks.TryGetValue(profileId, out var key))
            {
                return SEAT_DEFAULT;
            }

            for (int i = 0; i < PALETTE.Length; i++)
            {
                if (PALETTE[i].Key == key)
                {
                    return i;
                }
            }

            return SEAT_DEFAULT;
        }

        public static void SetChoice(Guid profileId, int choice)
        {
            if (choice == GetChoice(profileId))
            {
                return;
            }

            if (choice == SEAT_DEFAULT)
            {
                Picks.Remove(profileId);
            }
            else
            {
                Picks[profileId] = PALETTE[choice].Key;
            }

            Save();
            Changed?.Invoke();
        }

        public static int StepChoice(int choice, int direction)
        {
            int count = PALETTE.Length + 1;
            int next = (choice + 1 + direction) % count;
            return (next < 0 ? next + count : next) - 1;
        }

        public static string GetLabel(int choice)
        {
            string key = choice == SEAT_DEFAULT ? "SeatDefault" : PALETTE[choice].Key;
            return Localize.Key(LABEL_PREFIX, key);
        }

        private static Dictionary<Guid, string> Picks => _picks ??= Load();

        private static Dictionary<Guid, string> Load()
        {
            try
            {
                if (File.Exists(FilePath))
                {
                    return JsonConvert.DeserializeObject<Dictionary<Guid, string>>(File.ReadAllText(FilePath)) ??
                        new Dictionary<Guid, string>();
                }
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to load profile border colors");
            }

            return new Dictionary<Guid, string>();
        }

        private static void Save()
        {
            try
            {
                Directory.CreateDirectory(PlayerContainer.ProfilesDirectory);
                AtomicDataFile.TryWrite(
                    path: FilePath,
                    json: JsonConvert.SerializeObject(_picks, Formatting.Indented),
                    verify: File.Exists);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to save profile border colors");
            }
        }

        private readonly struct BorderColor
        {
            public readonly string Key;
            public readonly Color Color;

            public BorderColor(string key, Color color)
            {
                Key = key;
                Color = color;
            }
        }
    }
}
