using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace YARG.Input.Serialization
{
    // The set and device layouts stay at v4. This envelope persists the provenance
    // needed when profiles and bindings are recovered independently.
    internal sealed class SerializedBindingsV5 : SerializedBindingsV4
    {
        public Dictionary<Guid, VocalBindingMigrationState> VocalProfiles = new();
        public VocalBindingSetMigration VocalSets = new();

        public SerializedBindingsV5()
        {
            Version = BindingSerialization.CURRENT_VERSION;
        }

        public SerializedBindingsV5(SerializedBindings bindings) : base(bindings)
        {
            Version = BindingSerialization.CURRENT_VERSION;
            VocalSets = bindings.VocalSets;
            foreach (var (id, device) in bindings.Profiles)
            {
                if (device.VocalBindings != null)
                {
                    VocalProfiles.Add(id, device.VocalBindings);
                }
            }
        }

        internal SerializedBindings ToRuntimeData()
        {
            var bindings = Deserialize();
            bindings.VocalSets = VocalSets;
            foreach (var (id, state) in VocalProfiles)
            {
                if (bindings.Profiles.TryGetValue(id, out var device))
                {
                    device.VocalBindings = state;
                }
            }
            return bindings;
        }
    }

    public static partial class BindingSerialization
    {
        private static SerializedBindings DeserializeBindingsV5(JObject obj)
        {
            var serialized = obj.ToObject<SerializedBindingsV5>();
            return serialized?.Version == CURRENT_VERSION ? serialized.ToRuntimeData() : null;
        }
    }
}