using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using static YARG.Input.Serialization.SerializedBindingsV4;

namespace YARG.Input.Serialization
{
    internal sealed class SerializedBindingsV6
    {
        public const int VERSION = 6;

        public int Version = VERSION;
        public Dictionary<Guid, SerializedProfileDeviceInfoV6> Profiles = new();
        public Dictionary<Guid, SerializedReusableBindingSetV6> BindingCollections = new();
        public Dictionary<Guid, VocalBindingMigrationState> VocalProfiles = new();
        public VocalBindingSetMigration VocalSets = new();

        public SerializedBindingsV6() { }

        public SerializedBindingsV6(SerializedBindings bindings)
        {
            VocalSets = bindings.VocalSets;
            foreach (var (id, device) in bindings.Profiles)
            {
                Profiles.Add(id, new SerializedProfileDeviceInfoV6(device));
                if (device.VocalBindings != null)
                    VocalProfiles.Add(id, device.VocalBindings);
            }

            foreach (var (id, set) in bindings.ReusableBindingSets)
                BindingCollections.Add(id, new SerializedReusableBindingSetV6(set));
        }

        public SerializedBindings Deserialize()
        {
            var bindings = new SerializedBindings { VocalSets = VocalSets };
            foreach (var (id, device) in Profiles)
            {
                var deserialized = device.Deserialize();
                if (VocalProfiles.TryGetValue(id, out var state))
                    deserialized.VocalBindings = state;

                bindings.Profiles.Add(id, deserialized);
            }

            foreach (var (id, set) in BindingCollections)
                bindings.ReusableBindingSets.Add(id, set.Deserialize(id));

            return bindings;
        }

        internal sealed class SerializedProfileDeviceInfoV6 : SerializedProfileDeviceInfoV4
        {
            public bool InputCalibrationMigrated;

            public SerializedProfileDeviceInfoV6() { }

            public SerializedProfileDeviceInfoV6(SerializedPlayerDeviceInfo device) : base(device)
            {
                InputCalibrationMigrated = device.InputCalibrationMigrated;
            }

            public new SerializedPlayerDeviceInfo Deserialize()
            {
                var device = base.Deserialize();
                device.InputCalibrationMigrated = InputCalibrationMigrated;
                return device;
            }
        }

        internal sealed class SerializedReusableBindingSetV6 : SerializedReusableBindingSetV4
        {
            public long InputCalibrationMilliseconds;

            public SerializedReusableBindingSetV6() { }

            public SerializedReusableBindingSetV6(SerializedReusableBindingSet set) : base(set)
            {
                InputCalibrationMilliseconds = set.InputCalibrationMilliseconds;
            }

            public new SerializedReusableBindingSet Deserialize(Guid guid)
            {
                var set = base.Deserialize(guid);
                set.InputCalibrationMilliseconds = InputCalibrationMilliseconds;
                return set;
            }
        }
    }

    public static partial class BindingSerialization
    {
        private static SerializedBindings DeserializeBindingsV6(JObject obj)
        {
            var serialized = obj.ToObject<SerializedBindingsV6>();
            return serialized?.Version == SerializedBindingsV6.VERSION ? serialized.Deserialize() : null;
        }

        private static SerializedReusableBindingSet DeserializeBindingSetV6(JObject obj)
        {
            var serialized = obj.ToObject<SerializedBindingsV6.SerializedReusableBindingSetV6>();
            return serialized?.Version == SerializedBindingsV6.VERSION ? serialized.Deserialize(Guid.NewGuid()) : null;
        }
    }
}
