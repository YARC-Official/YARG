using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Input.Bindings;
using YARG.Menu.ProfileList;

namespace YARG.Input.Serialization
{
    using static YARG.Input.Serialization.SerializedBindingsV4;
    // Unchanged data types
    using SerializedMicV4 = SerializedMicV3;

    /*
     * The Profile Rework
     * Bindings are now stored independently from profiles, allowing profiles to share and reuse binding sets.
     * Whereas a BindingCollection was previously a soup of all of one profile's bindings across all devices
     * and modes, a ReusableBindingSet is now specific to a (ControllerFamily, GameMode) tuple and can be reused
     * across different controllers and profiles.
     */
    public class SerializedBindingsV4
    {
        public const int VERSION = 4;

        public int Version = VERSION;
        public Dictionary<Guid, SerializedProfileDeviceInfoV4> Profiles = new();
        public Dictionary<Guid, SerializedReusableBindingSetV4> BindingCollections = new();

        [JsonConstructor]
        public SerializedBindingsV4() { }

        public SerializedBindingsV4(SerializedBindings serialized)
        {

            foreach (var (guid, profile) in serialized.Profiles)
            {
                Profiles[guid] = new SerializedProfileDeviceInfoV4(profile);
            }

            foreach (var (guid, bind) in serialized.ReusableBindingSets)
            {
                BindingCollections[guid] = new SerializedReusableBindingSetV4(bind);
            }
        }

        public SerializedBindings Deserialize()
        {
            var deserialized = new SerializedBindings();

            foreach (var (guid, bind) in BindingCollections)
            {
                deserialized.ReusableBindingSets[guid] = bind.Deserialize(guid);
            }

            foreach (var (guid, profile) in Profiles)
            {
                deserialized.Profiles[guid] = profile.Deserialize();
            }

            return deserialized;
        }

        public class SerializedProfileDeviceInfoV4
        {
            public List<SerializedControllerV4> Controllers = new();
            public List<SerializedMicV4> Microphones = new();
            public Dictionary<GameMode, SerializedModeMappingCollectionV4> ModeMappings = new();

            [JsonConstructor]
            public SerializedProfileDeviceInfoV4() { }

            public SerializedProfileDeviceInfoV4(SerializedPlayerDeviceInfo serialized)
            {
                Controllers.AddRange(serialized.Controllers.Select((controller) => new SerializedControllerV4(controller)));

                foreach (var mic in serialized.Microphones)
                {
                    if (mic is not null)
                    {
                        Microphones.Add(new SerializedMicV4(mic));
                    }
                }

                foreach (var (gameMode, modeMappingCollection) in serialized.ModeMappings)
                {
                    ModeMappings[gameMode] = new(modeMappingCollection);
                }
            }

            public SerializedPlayerDeviceInfo Deserialize()
            {
                var deserialized = new SerializedPlayerDeviceInfo();

                foreach (var mic in Microphones)
                {
                    if (mic is not null)
                    {
                        deserialized.Microphones.Add(mic.Deserialize());
                    }
                }

                deserialized.Controllers.AddRange(Controllers.Select((controller) => controller.Deserialize()));

                foreach (var (gameMode, modeMappingCollection) in ModeMappings)
                {
                    deserialized.ModeMappings[gameMode] = modeMappingCollection.Deserialize();
                }

                return deserialized;
            }
        }

        public class SerializedModeMappingCollectionV4
        {
            public Dictionary<ControllerFamily, Guid> MappingsByControllerFamily = new();

            [JsonConstructor]
            public SerializedModeMappingCollectionV4() { }

            public SerializedModeMappingCollectionV4(SerializedModeMappingCollection serialized)
            {
                foreach (var (family, bindingSetGuid) in serialized.MappingsByControllerFamily)
                {
                    MappingsByControllerFamily[family] = bindingSetGuid;
                }
            }

            public SerializedModeMappingCollection Deserialize()
            {
                var deserialized = new SerializedModeMappingCollection();

                foreach (var (family, serializedBindingCollection) in MappingsByControllerFamily)
                {
                    deserialized.MappingsByControllerFamily[family] = serializedBindingCollection;
                }

                return deserialized;
            }
        }

        public class SerializedReusableBindingSetV4
        {
            public string Name;
            public string Description;
            public int? Version; // Populated only in single-set export files
            public Dictionary<string, SerializedControlBindingV4> Bindings = new();
            public GameMode Mode;
            public ControllerFamily Family;

            [JsonConstructor]
            public SerializedReusableBindingSetV4() { }

            public SerializedReusableBindingSetV4(SerializedReusableBindingSet serialized)
            {
                Name = serialized.Name;
                Description = serialized.Description ?? "";
                Mode = serialized.Mode;
                Family = serialized.Family;

                foreach (var (id, serializedBindings) in serialized.Bindings)
                {
                    Bindings[id] = new SerializedControlBindingV4(serializedBindings);
                }
            }

            public SerializedReusableBindingSet Deserialize(Guid guid)
            {
                var converted = new SerializedReusableBindingSet(Name, Family, Mode, Description) {
                    Guid = guid,
                };

                foreach (var (id, serializedBinds) in Bindings)
                {
                    converted.Bindings[id] = serializedBinds.Deserialize();
                }

                // Flesh out any empty bindings from the template so we don't get KeyNotFound exceptions later
                var template = ReusableBindingSetTemplates.GetTemplate(Mode);
                foreach (var templateAction in template.Keys)
                {
                    if (!converted.Bindings.ContainsKey(templateAction))
                    {
                        converted.Bindings[templateAction] = new();
                    }
                }

                return converted;
            }
        }

        public class SerializedControlBindingV4
        {
            public Dictionary<string, string> Parameters = new();
            public List<SerializedInputControlV4> Controls = new();

            [JsonConstructor]
            public SerializedControlBindingV4() { }

            public SerializedControlBindingV4(SerializedReusableControlBinding serialized)
            {
                foreach (var (name, value) in serialized.Parameters)
                {
                    Parameters.Add(name, value);
                }

                Controls.AddRange(serialized.Controls.Select((bind) => new SerializedInputControlV4(bind)));
            }

            public SerializedReusableControlBinding Deserialize()
            {
                var control = new SerializedReusableControlBinding();

                foreach (var (name, value) in Parameters)
                {
                    control.Parameters.Add(name, value);
                }

                foreach (var bind in Controls)
                {
                    var deserialized = bind.Deserialize();
                    if (deserialized is null)
                        continue;

                    control.Controls.Add(deserialized);
                }

                return control;
            }

            public bool ShouldSerializeParameters() => Parameters.Count > 0;
        }

        public class SerializedInputControlV4
        {
            public string ControlName;
            public string SourceLayout;
            public Dictionary<string, string> Parameters = new();

            [JsonConstructor]
            public SerializedInputControlV4()
            {
                ControlName = string.Empty;
                SourceLayout = string.Empty;
            }

            public SerializedInputControlV4(SerializedSingleBinding serialized)
            {
                ControlName = serialized.ControlName;
                SourceLayout = serialized.SourceLayout;
                Parameters = serialized.Parameters;
            }

#nullable enable
            public SerializedSingleBinding? Deserialize()
            {
                return new(ControlName, SourceLayout)
                {
                    Parameters = Parameters,
                };
            }
#nullable disable

            // For conditional serialization
            public bool ShouldSerializeParameters() => Parameters.Count > 0;
        }

    }

    public class SerializedControllerV4
    {
        public string BaseLayout;
        public string Layout;
        public string Hash;
        public string DescriptionHash;

        [JsonConstructor]
        public SerializedControllerV4()
        {
            BaseLayout = string.Empty;
            Layout = string.Empty;
            Hash = string.Empty;
        }

        public SerializedControllerV4(SerializedInputDevice serialized)
        {
            BaseLayout = serialized.BaseLayout;
            Layout = serialized.Layout;
            Hash = serialized.Hash;
            DescriptionHash = serialized.DescriptionHash;
        }

        public SerializedInputDevice Deserialize()
        {
            return new(BaseLayout, Layout, Hash, string.IsNullOrEmpty(DescriptionHash) ? null : DescriptionHash);
        }

        // For conditional serialization
        public bool ShouldSerializeDescriptionHash() => DescriptionHash != null;
    }

    public static partial class BindingSerialization
    {
        private static SerializedBindingsV4 SerializeBindingsV4(SerializedBindings serialized)
        {
            return new SerializedBindingsV4(serialized);
        }
#nullable enable
        private static SerializedBindings? DeserializeBindingsV4(JObject obj)
        {
            var serialized = obj.ToObject<SerializedBindingsV4>();
            if (serialized is null || serialized.Version != SerializedBindingsV4.VERSION)
            {
                return null;
            }

            return serialized.Deserialize();
        }

        // For single-set exported files
        private static SerializedReusableBindingSet? DeserializeBindingSetV4(JObject obj)
        {
            var serialized = obj.ToObject<SerializedReusableBindingSetV4>();
            if (serialized is null || serialized.Version != SerializedBindingsV4.VERSION)
            {
                return null;
            }

            return serialized.Deserialize(Guid.NewGuid());
        }
#nullable disable
    }
}