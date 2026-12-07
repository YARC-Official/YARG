using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using YARG.Core.Logging;
using YARG.Core.Utility;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Persistent;

namespace YARG.Settings
{
    /// <summary>
    /// Owns settings.json on disk. The file is only overwritten once its contents were fully understood
    /// or a copy was set aside, and every write is atomic so a crash can't leave a truncated file.
    /// </summary>
    internal static class SettingsFile
    {
        private sealed class StartupSettingValues
        {
            public string OutputDevice { get; set; }
        }

        private const string DEFAULT_OUTPUT_DEVICE = "Default";

        private static readonly JsonSerializerSettings JsonSettings = new()
        {
            Formatting = Formatting.Indented,
            Converters = new List<JsonConverter>
            {
                new JsonUnityColorConverter(),
                new JsonColorConverter(),
                new JsonVector2Converter()
            }
        };

        private static bool _canOverwrite = true;

        private static string FilePath => Path.Combine(PathHelper.PersistentDataPath, "settings.json");

        public static string ReadOutputDevice()
        {
            try
            {
                var startupSettings = JsonConvert.DeserializeObject<StartupSettingValues>(File.ReadAllText(FilePath));
                return startupSettings?.OutputDevice ?? DEFAULT_OUTPUT_DEVICE;
            }
            catch
            {
                return DEFAULT_OUTPUT_DEVICE;
            }
        }

        public static SettingsManager.SettingContainer Load()
        {
            if (!File.Exists(FilePath))
            {
                _canOverwrite = true;
                return null;
            }

            SettingsManager.SettingContainer settings = null;
            bool fullyLoaded = false;
            try
            {
                var json = JObject.Parse(File.ReadAllText(FilePath));
                fullyLoaded = SettingsMigration.TryMigrate(json);
                settings = JsonConvert.DeserializeObject<SettingsManager.SettingContainer>(
                    json.ToString(Formatting.None), JsonSettings);
            }
            catch (Exception e)
            {
                fullyLoaded = false;
                YargLogger.LogException(e, "Failed to load settings!");
            }

            _canOverwrite = fullyLoaded || TryBackUp();
            return settings;
        }

        public static void Save(SettingsManager.SettingContainer settings)
        {
            if (!_canOverwrite)
            {
                return;
            }

            var json = JObject.Parse(JsonConvert.SerializeObject(settings, JsonSettings));
            SettingsMigration.SetCurrentSchemaVersion(json);
            AtomicDataFile.TryWrite(
                path: FilePath,
                json: json.ToString(Formatting.Indented),
                verify: IsReadable);
        }

        public static void Delete()
        {
            try
            {
                File.Delete(FilePath);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to delete settings!");
            }
        }

        private static bool TryBackUp()
        {
            string backupPath = Path.Combine(PathHelper.PersistentDataPath,
                $"settings.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}.json");

            try
            {
                File.Copy(FilePath, backupPath);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to back up the unreadable settings file. Settings will not be saved.");
                ToastManager.ToastWarning(() => Localize.Key("Menu.Toast.SettingsNotSaved"));
                return false;
            }

            YargLogger.LogFormatWarning("Backed up the unreadable settings file to {0}.", backupPath);
            ToastManager.ToastWarning(() => Localize.KeyFormat("Menu.Toast.SettingsReset", backupPath));
            return true;
        }

        private static bool IsReadable(string path)
        {
            try
            {
                JObject.Parse(File.ReadAllText(path));
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }
    }
}
