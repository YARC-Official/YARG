using DG.Tweening.Plugins.Core.PathCore;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Utilities;
using YARG.Audio;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Input.Bindings;
using YARG.Menu.ProfileList;
using static YARG.Input.Serialization.SerializedBindingsV4;

#nullable enable

namespace YARG.Input.Serialization
{
    // These classes are what the bindings will use for serialization/deserialization.
    // They are *not* what will get written to the bindings file in the end, however,
    // since bindings are versioned. These are used to separate the written format and actual loaded format,
    // and to make adding things easier, since each layer of the serialization has its own type.
    //
    // When making changes to the bindings format, create a copy of the current `BindingsVersion.vX.cs` file
    // and make your changes to that. **Do not modify the existing version files!**
    // Next, make changes to the classes below, if needed, e.g. new data needs to be stored/loaded.
    // Finally, update SerializeBindings/DeserializeBindings here to reflect the new version:
    // - Make SerializeBindings serialize to the new version of the format.
    // - Add a new case branch to DeserializeBindings for the new version.

    public class SerializedBindings
    {
        public Dictionary<Guid, SerializedPlayerDeviceInfo> Profiles = new();
        public Dictionary<Guid, SerializedReusableBindingSet> ReusableBindingSets = new();
        internal VocalBindingSetMigration VocalSets = new();
    }

    public class SerializedPlayerDeviceInfo
    {
        public List<SerializedInputDevice> Controllers = new();
        public List<SerializedMic> Microphones = new();

        // Legacy single microphone, only filled when loading v0-v2 files
        public SerializedMic? Microphone;

        public Dictionary<GameMode, SerializedModeMappingCollection> ModeMappings = new();
        internal VocalBindingMigrationState? VocalBindings;
    }

    public class SerializedModeMappingCollection
    {
        public Dictionary<ControllerFamily, Guid> MappingsByControllerFamily = new();
    }

    public class SerializedReusableBindingSet
    {
        public SerializedReusableBindingSet(string name, ControllerFamily family, GameMode mode, string description = "")
        {
            Name = name;
            Family = family;
            Mode = mode;
            Description = description;
        }

        public string Name;
        public string Description;
        public Guid? Guid;
        public int? Version;
        public GameMode Mode;
        public ControllerFamily Family;

        // Key is binding name, like "FiveFret.Green" or "FourDrums.RedPad"
        // These names come from BindingCollection.Templates.cs; they are YARG's, not PlasticBand's
        public Dictionary<string, SerializedReusableControlBinding> Bindings = new();
    }

    public class SerializedReusableControlBinding
    {
        public Dictionary<string, string> Parameters = new();
        public List<SerializedSingleBinding> Controls = new();
    }

    public class SerializedInputDevice
    {
        public string BaseLayout;
        public string Layout;
        public string Hash;

        // The hash of the description alone, where Hash is of the serial number as well
        public string? DescriptionHash;

        /// <summary>
        /// Whether this is for one device in particular, not for any of its model.
        /// </summary>
        public bool HasSerial => DescriptionHash is not null;

        public SerializedInputDevice(string baseLayout, string layout, string hash, string? descriptionHash = null)
        {
            BaseLayout = baseLayout;
            Layout = layout;
            Hash = hash;
            DescriptionHash = descriptionHash;
        }

        public SerializedInputDevice(InputDevice device)
        {
            BaseLayout = LayoutHelper.LayoutStringToSourceLayout(device.layout);
            Layout = device.layout;
            Hash = device.GetHash();

            string descriptionHash = device.GetDescriptionHash();
            DescriptionHash = Hash == descriptionHash ? null : descriptionHash;
        }

        public bool MatchesDevice(InputDevice device)
        {
            return Layout == device.layout && Hash == device.GetHash();
        }

        /// <summary>
        /// Whether this was saved for a device with the same description: the device itself, or another
        /// of its model.
        /// </summary>
        public bool MatchesDescription(InputDevice device)
        {
            return Layout == device.layout && (DescriptionHash ?? Hash) == device.GetDescriptionHash();
        }
    }

    public class SerializedSingleBinding
    {
        public string SourceLayout;

        public string ControlName;

        public Dictionary<string, string> Parameters = new();

        public SerializedSingleBinding(string controlName, string sourceLayout)
        {
            ControlName = controlName;
            SourceLayout = sourceLayout;
        }
    }

    public static partial class BindingSerialization
    {
        public const int CURRENT_VERSION = 5;
        public const int STANDALONE_SET_VERSION = SerializedBindingsV4.VERSION;

        public const string REPORT_ID_SUFFIX = "_ReportId";

        private static readonly SHA1 _hashAlgorithm = SHA1.Create();
        private static readonly Regex _xinputUserIndexRegex = new(@"\\""userIndex\\"":\s*\d,");

        private static readonly Dictionary<InputDevice, string> _hashCache = new();
        private static readonly Dictionary<InputDevice, (string Serial, string Hash)> _serialHashCache = new();

        public static SerializedInputDevice Serialize(this InputDevice device)
        {
            return new(device);
        }

        /// <summary>
        /// Identifies a device across sessions: by its description and, for a controller known to be a
        /// particular USB device, its serial number, which tells apart two of the same model.
        /// </summary>
        public static string GetHash(this InputDevice device)
        {
            string descriptionHash = device.GetDescriptionHash();
            string? serial = DeviceIdentity.GetUsbSerial(device);
            if (serial is null)
            {
                return descriptionHash;
            }

            if (!_serialHashCache.TryGetValue(device, out var cached) || cached.Serial != serial)
            {
                cached = (serial, ComputeHash(descriptionHash + serial));
                _serialHashCache[device] = cached;
            }

            return cached.Hash;
        }

        public static string GetDescriptionHash(this InputDevice device)
        {
            // Check if we have a calculated hash cached already
            if (_hashCache.TryGetValue(device, out string hash))
                return hash;

            var description = device.description;
            string descriptionJson = description.ToJson();
            // Exclude user index on XInput devices
            if (description.interfaceName == "XInput")
                descriptionJson = _xinputUserIndexRegex.Replace(descriptionJson, "");

            hash = ComputeHash(descriptionJson);

            // Cache the calculated hash
            _hashCache.Add(device, hash);

            return hash;
        }

        private static string ComputeHash(string text)
        {
            var hashBytes = _hashAlgorithm.ComputeHash(Encoding.Default.GetBytes(text));
            return BitConverter.ToString(hashBytes).Replace("-", "");
        }

        public static bool SerializeBindings(SerializedBindings bindings, string bindingsPath, string? backupPath = null,
            Func<string, bool>? validateBackupSource = null)
        {
            try
            {
                var serialized = new SerializedBindingsV5(bindings);
                string bindingsJson = JsonConvert.SerializeObject(serialized, Formatting.Indented);
                return AtomicProfileDataFile.TryWrite(bindingsPath, bindingsJson,
                    path => DeserializeBindings(path) is { } written &&
                        written.Profiles.Count == bindings.Profiles.Count &&
                        written.ReusableBindingSets.Count == bindings.ReusableBindingSets.Count, backupPath,
                    validateBackupSource ?? (path => DeserializeBindings(path) is not null));
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Error while saving bindings!");
                return false;
            }
        }

        public static SerializedBindings? DeserializeBindings(string bindingsPath)
        {
            try
            {
                if (!File.Exists(bindingsPath))
                {
                    return null;
                }

                string bindingsJson = File.ReadAllText(bindingsPath);
                var jObject = JObject.Parse(bindingsJson);

                int version = jObject["Version"] switch
                {
                    null => 0,
                    { Type: JTokenType.Integer } versionToken => (int) versionToken,
                    {} unhandled => throw new InvalidDataException($"Invalid bindings version! Expected JSON type {JTokenType.Integer}, got {unhandled.Type}")
                };

                var bindings = version switch
                {
                    0 => DeserializeBindingsV0(jObject), 
                    1 => DeserializeBindingsV1(jObject),
                    2 => DeserializeBindingsV2(jObject),
                    3 => DeserializeBindingsV3(jObject),
                    4 => DeserializeBindingsV4(jObject),
                    5 => DeserializeBindingsV5(jObject),
                    _ => throw new NotImplementedException($"Unhandled bindings version {version}!")
                };

                if (bindings is not null)
                {
                    MidiControlNameMigration.Apply(bindings);
                }

                return bindings;
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Error while loading bindings!");
                return null;
            }
        }

        public static SerializedReusableBindingSet? DeserializeImport(string importPath)
        {
            try
            {
                if (!File.Exists(importPath))
                {
                    return null;
                }

                var text = File.ReadAllText(importPath);
                var jObject = JObject.Parse(text);

                int version = jObject["Version"] switch
                {
                    null => 0,
                    { Type: JTokenType.Integer } versionToken => (int) versionToken,
                    { } unhandled => throw new InvalidDataException($"Invalid bindings version! Expected JSON type {JTokenType.Integer}, got {unhandled.Type}")
                };

                var deserialized = version switch {
                    STANDALONE_SET_VERSION => DeserializeBindingSetV4(jObject),
                    _ => throw new NotImplementedException($"Unhandled bindings version {version}!")
                };

                if (deserialized is not null)
                {
                    MidiControlNameMigration.Apply(deserialized);
                }

                return deserialized;
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to import binding set.");
                return null;
            }
        }
    }
}