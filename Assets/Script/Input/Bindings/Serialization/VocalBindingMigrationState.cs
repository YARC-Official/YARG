using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using YARG.Core;
using YARG.Core.Game;
using YARG.Input.Bindings;
using YARG.Menu.ProfileList;
using static YARG.Input.Serialization.SerializedBindingsV4;

namespace YARG.Input.Serialization
{
    internal sealed class VocalBindingMigrationState
    {
        public Dictionary<ControllerFamily, Guid> LegacyVocals = new();
        public Dictionary<ControllerFamily, Guid> LegacyParty = new();
        public Dictionary<VocalBindingOrigin, Dictionary<ControllerFamily, Guid>> Canonical = new();

        internal static VocalBindingOrigin? ActiveOrigin(YargProfile profile)
        {
            return profile.GameMode == GameMode.Vocals && profile.CurrentInstrument == Instrument.PartyVocals
                ? profile.VocalBindingOrigin
                : null;
        }

        internal static VocalBindingMigrationState Capture(SerializedPlayerDeviceInfo device)
        {
            return new VocalBindingMigrationState
            {
                LegacyVocals = ReadContext(device, GameMode.Vocals),
                LegacyParty = ReadContext(device, GameMode.PartyVocals),
            };
        }

        internal void SaveActive(VocalBindingOrigin origin, SerializedPlayerDeviceInfo device)
        {
            Canonical[origin] = ReadContext(device, GameMode.Vocals);
            device.ModeMappings.Remove(GameMode.PartyVocals);
        }

        internal void RemoveBinding(Guid id)
        {
            foreach (var context in Canonical.Values)
            {
                foreach (var family in context.Where(mapping => mapping.Value == id).Select(mapping => mapping.Key).ToArray())
                {
                    context.Remove(family);
                }
            }
        }

        private static Dictionary<ControllerFamily, Guid> ReadContext(SerializedPlayerDeviceInfo device, GameMode mode)
        {
            return device.ModeMappings.TryGetValue(mode, out var mapping)
                ? new Dictionary<ControllerFamily, Guid>(mapping.MappingsByControllerFamily)
                : new Dictionary<ControllerFamily, Guid>();
        }
    }

    internal sealed class VocalBindingSetMigration
    {
        public Dictionary<Guid, SerializedReusableBindingSetV4> OriginalSets = new();
        public Dictionary<Guid, Guid> GuidMap = new();

        // SHA-256(namespace bytes + source GUID bytes + the destination mode byte).
        // Both GUIDs use Guid.ToByteArray ordering. The first 16 hash bytes form the new GUID.
        private static readonly Guid _migrationNamespace = new("e52ccb93-943e-463e-b280-ad4e4a61fc38");

        internal void Project(SerializedBindings bindings, Func<Guid, YargProfile> findProfile,
            Func<Guid, ReusableBindingSet> findDefault)
        {
            var targets = new HashSet<Guid>();
            foreach (var (source, target) in GuidMap)
            {
                if (target != MigratedId(source) || target == Guid.Empty || !targets.Add(target) ||
                    !OriginalSets.TryGetValue(source, out var original) || original.Mode != GameMode.PartyVocals ||
                    findDefault(target) != null ||
                    (bindings.ReusableBindingSets.TryGetValue(target, out var canonical) &&
                        (canonical.Mode != GameMode.Vocals || canonical.Family != original.Family)))
                {
                    throw new InvalidDataException("Invalid migrated vocal binding ID or binding set.");
                }
            }

            foreach (var (id, device) in bindings.Profiles)
            {
                var profile = findProfile(id);
                if (profile == null || VocalBindingMigrationState.ActiveOrigin(profile) is not { } origin)
                {
                    continue;
                }

                var state = device.VocalBindings ??= VocalBindingMigrationState.Capture(device);
                if (!state.Canonical.TryGetValue(origin, out var context))
                {
                    context = new Dictionary<ControllerFamily, Guid>();
                    if (origin == VocalBindingOrigin.LegacyParty16)
                    {
                        CopyContext(state.LegacyParty, context);
                    }
                    if (origin != VocalBindingOrigin.New)
                    {
                        CopyContext(state.LegacyVocals, context);
                    }
                    state.Canonical.Add(origin, context);
                }

                device.ModeMappings[GameMode.Vocals] = new SerializedModeMappingCollection
                {
                    MappingsByControllerFamily = context
                        .Where(mapping => IsCanonical(mapping.Key, mapping.Value))
                        .ToDictionary(mapping => mapping.Key, mapping => mapping.Value),
                };
                device.ModeMappings.Remove(GameMode.PartyVocals);
            }

            void CopyContext(Dictionary<ControllerFamily, Guid> source, Dictionary<ControllerFamily, Guid> target)
            {
                foreach (var (family, preferred) in source)
                {
                    if (target.ContainsKey(family))
                    {
                        continue;
                    }

                    if (IsCanonical(family, preferred))
                    {
                        target.Add(family, preferred);
                        continue;
                    }

                    // An explicit legacy preference overrides the fallback even if its custom
                    // set was deleted. The absent mapping then uses the built-in Vocals default.
                    target.Add(family, CanonicalizePartySet(family, preferred));
                }
            }

            bool IsCanonical(ControllerFamily family, Guid id)
            {
                if (id == ReusableBindingSetDefaults.GUID_NONE)
                {
                    return true;
                }
                if (bindings.ReusableBindingSets.TryGetValue(id, out var set))
                {
                    return set.Mode == GameMode.Vocals && set.Family == family;
                }
                var defaults = findDefault(id);
                return defaults != null && defaults.Mode == GameMode.Vocals && defaults.ControllerFamily == family;
            }

            Guid CanonicalizePartySet(ControllerFamily family, Guid source)
            {
                if (GuidMap.TryGetValue(source, out var existing))
                {
                    return existing;
                }
                if (!bindings.ReusableBindingSets.TryGetValue(source, out var set) ||
                    set.Mode != GameMode.PartyVocals || set.Family != family)
                {
                    return source;
                }

                var target = MigratedId(source);
                if (target == Guid.Empty || bindings.ReusableBindingSets.ContainsKey(target) ||
                    findDefault(target) != null || !targets.Add(target))
                {
                    throw new InvalidDataException("Migrated vocal binding ID conflicts with an existing binding set.");
                }

                var original = new SerializedReusableBindingSetV4(set);
                var migrated = original.Deserialize(target);
                migrated.Mode = GameMode.Vocals;
                migrated.InputCalibrationMilliseconds = set.InputCalibrationMilliseconds;
                OriginalSets[source] = original;
                GuidMap.Add(source, target);
                bindings.ReusableBindingSets.Add(target, migrated);
                return target;
            }
        }

        private static Guid MigratedId(Guid source)
        {
            using var sha = SHA256.Create();
            var data = _migrationNamespace.ToByteArray().Concat(source.ToByteArray()).Append((byte) GameMode.Vocals);
            return new Guid(sha.ComputeHash(data.ToArray()).Take(16).ToArray());
        }
    }
}
