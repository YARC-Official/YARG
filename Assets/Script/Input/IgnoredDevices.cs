using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine.InputSystem;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Input.Serialization;

namespace YARG.Input
{
    /// <summary>
    /// Controllers the player chose to ignore on this computer, such as a copy of a controller made by Steam Input or
    /// DS4Windows. An ignored controller never joins the overshell or connects a profile. The list belongs to the
    /// computer rather than a profile, and devices are matched the same way profile bindings match them.
    /// </summary>
    public static class IgnoredDevices
    {
        private static string FilePath => Path.Combine(PathHelper.PersistentDataPath, "ignoredDevices.json");

        private static List<IgnoredDevice> _devices;

        private static List<IgnoredDevice> Devices => _devices ??= Load();

        public static IReadOnlyList<IgnoredDevice> All => Devices;

        public static bool IsIgnored(InputDevice device)
        {
            foreach (var ignored in Devices)
            {
                if (ignored.Matches(device))
                {
                    return true;
                }
            }

            return false;
        }

        public static void Ignore(InputDevice device)
        {
            string hash = device.GetHash();
            var ignored = new IgnoredDevice(
                name: device.displayName,
                layout: device.layout,
                hash: hash);
            Ignore(ignored);
        }

        public static void Ignore(IgnoredDevice device)
        {
            bool isAlreadyIgnored = Devices.Exists(ignored => ignored.IsSameDevice(device));
            if (isAlreadyIgnored)
            {
                return;
            }

            Devices.Add(device);
            Save();
        }

        public static void StopIgnoring(IgnoredDevice device)
        {
            int removed = Devices.RemoveAll(ignored => ignored.IsSameDevice(device));
            if (removed > 0)
            {
                Save();
            }
        }

        private static List<IgnoredDevice> Load()
        {
            if (!File.Exists(FilePath))
            {
                return new List<IgnoredDevice>();
            }

            try
            {
                string json = File.ReadAllText(FilePath);
                return JsonConvert.DeserializeObject<List<IgnoredDevice>>(json) ?? new List<IgnoredDevice>();
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to load ignored devices");
                return new List<IgnoredDevice>();
            }
        }

        private static void Save()
        {
            try
            {
                string json = JsonConvert.SerializeObject(Devices, Formatting.Indented);
                File.WriteAllText(FilePath, json);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to save ignored devices");
            }
        }
    }

    /// <summary>
    /// One entry in <see cref="IgnoredDevices"/>: the controller's name for display, and the layout and description
    /// hash used to recognize it.
    /// </summary>
    public sealed class IgnoredDevice
    {
        public readonly string Name;
        public readonly string Layout;
        public readonly string Hash;

        public IgnoredDevice(string name, string layout, string hash)
        {
            Name = name;
            Layout = layout;
            Hash = hash;
        }

        public bool Matches(InputDevice device)
        {
            string layout = device.layout;
            string hash = device.GetHash();
            return HasIdentity(layout: layout, hash: hash);
        }

        public bool IsSameDevice(IgnoredDevice other)
        {
            return HasIdentity(layout: other.Layout, hash: other.Hash);
        }

        private bool HasIdentity(string layout, string hash)
        {
            return Layout == layout && Hash == hash;
        }
    }
}
