using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    /// Identical controllers can't be told apart by that match, so an entry also says how many of them keep working:
    /// the ones left when the player ignored another, and after a reconnect or restart the first ones to connect.
    /// </summary>
    public static class IgnoredDevices
    {
        private static string FilePath => Path.Combine(PathHelper.PersistentDataPath, "ignoredDevices.json");

        private static readonly HashSet<InputDevice> _workingTwins = new();

        private static List<IgnoredDevice> _devices;

        private static List<IgnoredDevice> Devices => _devices ??= Load();

        public static IReadOnlyList<IgnoredDevice> All => Devices;

        public static bool IsIgnored(InputDevice device)
        {
            return FindEntry(device) != null && !_workingTwins.Contains(device);
        }

        public static void OnDeviceConnected(InputDevice device)
        {
            _workingTwins.Remove(device);
            KeepWorkingIfAllowed(device);
        }

        public static void Ignore(InputDevice device)
        {
            string hash = device.GetHash();
            var identicalDevices = InputSystem.devices
                .Where(other => other != device && other.layout == device.layout && other.GetHash() == hash);
            var workingTwins = identicalDevices.Where(twin => twin.enabled && !IsIgnored(twin)).ToList();
            var ignored = new IgnoredDevice(
                name: device.displayName,
                layout: device.layout,
                hash: hash,
                workingTwinCount: workingTwins.Count);

            _workingTwins.Remove(device);
            _workingTwins.UnionWith(workingTwins);
            Devices.RemoveAll(entry => entry.IsSameDevice(ignored));
            Devices.Add(ignored);
            Save();
        }

        public static void Ignore(IgnoredDevice device)
        {
            bool isAlreadyIgnored = Devices.Exists(ignored => ignored.IsSameDevice(device));
            if (isAlreadyIgnored)
            {
                return;
            }

            Devices.Add(device);
            foreach (var connected in InputSystem.devices)
            {
                KeepWorkingIfAllowed(connected);
            }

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

        private static IgnoredDevice FindEntry(InputDevice device) => Devices.Find(entry => entry.Matches(device));

        private static void KeepWorkingIfAllowed(InputDevice device)
        {
            var entry = FindEntry(device);
            if (entry == null)
            {
                return;
            }

            int workingTwinCount = _workingTwins.Count(twin => twin.added && entry.Matches(twin));
            if (workingTwinCount < entry.WorkingTwinCount)
            {
                _workingTwins.Add(device);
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
    /// One entry in <see cref="IgnoredDevices"/>: the controller's name for display, the layout and description
    /// hash used to recognize it, and how many identical controllers keep working.
    /// </summary>
    public sealed class IgnoredDevice
    {
        public readonly string Name;
        public readonly string Layout;
        public readonly string Hash;
        public readonly int WorkingTwinCount;

        public IgnoredDevice(string name, string layout, string hash, int workingTwinCount)
        {
            Name = name;
            Layout = layout;
            Hash = hash;
            WorkingTwinCount = workingTwinCount;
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
