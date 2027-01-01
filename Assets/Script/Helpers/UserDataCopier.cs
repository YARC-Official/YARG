using System;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace YARG.Helpers
{
    /// <summary>
    /// Seeds a build's data folder with another build's user data: settings, scores, profiles and so on,
    /// but not logs or a VLC install. It's staged beside the destination and moved into place, so
    /// an interrupted copy is never mistaken for a finished one. A file that can't be copied is skipped.
    /// New kinds of user data must be added to the lists here.
    /// </summary>
    internal static class UserDataCopier
    {
        private const string SETTINGS_FILE = "settings.json";

        private static readonly string[] USER_DATA_FILES =
        {
            SETTINGS_FILE, "ignoredDevices.json", "song_offsets.json", PathHelper.SONG_CACHE_FILE,
        };

        private static readonly string[] USER_DATA_FOLDERS =
        {
            "custom", "importedReplays", "playlists", "profiles", "scores", "venue",
        };

        public static void CopyFirstReadable(string[] sources, string dest)
        {
            string source = Array.Find(sources, HasReadableSettings);
            if (source == null)
            {
                return;
            }

            string stagingPath = dest + ".tmp";
            try
            {
                if (Directory.Exists(stagingPath))
                {
                    Directory.Delete(stagingPath, true);
                }
                CopyUserData(source, stagingPath);
                Directory.Move(stagingPath, dest);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
        }

        private static bool HasReadableSettings(string folder)
        {
            string settingsPath = Path.Combine(folder, SETTINGS_FILE);
            if (!File.Exists(settingsPath))
            {
                return false;
            }
            try
            {
                JObject.Parse(File.ReadAllText(settingsPath));
                return true;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"Not copying settings from {folder}: {settingsPath} isn't readable: {e.Message}");
                return false;
            }
        }

        private static void CopyUserData(string source, string dest)
        {
            Directory.CreateDirectory(dest);
            foreach (string name in USER_DATA_FILES)
            {
                var file = new FileInfo(Path.Combine(source, name));
                if (file.Exists)
                {
                    TryCopyFile(file, Path.Combine(dest, name));
                }
            }
            foreach (string name in USER_DATA_FOLDERS)
            {
                DirectoryCopy(Path.Combine(source, name), Path.Combine(dest, name));
            }
        }

        private static void TryCopyFile(FileInfo file, string target)
        {
            try
            {
                file.CopyTo(target, true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning($"Skipped copying {file.FullName}: {e.Message}");
                File.Delete(target);
            }
        }

        private static void DirectoryCopy(string source, string dest)
        {
            var dir = new DirectoryInfo(source);

            if (!dir.Exists)
            {
                return;
            }

            DirectoryInfo[] dirs = dir.GetDirectories();
            Directory.CreateDirectory(dest);

            foreach (var file in dir.GetFiles())
            {
                TryCopyFile(file, Path.Combine(dest, file.Name));
            }

            foreach (var subDir in dirs)
            {
                var newDir = Path.Combine(dest, subDir.Name);
                DirectoryCopy(subDir.FullName, newDir);
            }
        }
    }
}
