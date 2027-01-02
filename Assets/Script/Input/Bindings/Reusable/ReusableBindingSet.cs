using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Input.Serialization;
using YARG.Menu.ProfileList;

namespace YARG.Input.Bindings
{
    public class ReusableBindingSet
    {
        public Guid Guid { get; private set; }
        public GameMode Mode { get; }
        public ControllerFamily ControllerFamily { get; private set; }
        public string Name;
        public string Description;
        public long InputCalibrationMilliseconds { get; set; }
        public bool IsHardcoded { get; private set; }

        // Key is binding name, like "FiveFret.Green" or "FourDrums.RedPad"
        // These names come from BindingCollection.Templates.cs; they are YARG's, not PlasticBand's
        private Dictionary<string, ReusableControlBinding> _bindings = new();
        public IReadOnlyDictionary<string, ReusableControlBinding> Bindings => _bindings;

        public event Action<ReusableBindingSet> Changed;
        protected void NotifyChanged()
        {
            Changed?.Invoke(this);
        }

        public ReusableBindingSet(string name, GameMode mode, ControllerFamily controllerFamily, Guid guid, bool isHardcoded, string description = "") {
            Name = name;
            Mode = mode;
            ControllerFamily = controllerFamily;
            Guid = guid;
            IsHardcoded = isHardcoded;
        }

        // For making a copy
        public ReusableBindingSet(ReusableBindingSet original) : this(BindingsContainer.GetNameWithNumber($"Copy of {original.Name}", original.ControllerFamily, original.Mode), original.Mode, original.ControllerFamily, Guid.NewGuid(), false)
        {
            InputCalibrationMilliseconds = original.InputCalibrationMilliseconds;
            foreach (var (key, binding) in original.Bindings)
            {
                AddBinding(key, binding switch
                {
                    ReusableButtonBinding button => new ReusableButtonBinding(button),
                    ReusableAxisBinding axis => new ReusableAxisBinding(axis),
                    ReusableIntegerBinding integer => new ReusableIntegerBinding(integer),
                    _ => throw new ArgumentOutOfRangeException("Unreachable."),
                });
            }
        }

        public ReusableBindingSet(SerializedReusableBindingSet serialized)
        {
            var name = SanitizeName(serialized.Name);
            Name = BindingsContainer.GetNameWithNumber(name, serialized.Family, serialized.Mode);
            Guid = serialized.Guid ?? Guid.NewGuid();
            Mode = serialized.Mode;
            Description = serialized.Description?.Replace("\r", "") ?? string.Empty;
            ControllerFamily = serialized.Family;
            InputCalibrationMilliseconds = serialized.InputCalibrationMilliseconds;

            var template = ReusableBindingSetTemplates.GetTemplate(Mode);

            foreach (var (key, info) in template)
            {
                if (serialized.Bindings.TryGetValue(key, out var binding))
                {
                    ReusableControlBinding newBinding = info.Type switch
                    {
                        BindingType.Button or
                        BindingType.Impulse or
                        BindingType.Retrigger => new ReusableButtonBinding(binding, info),
                        BindingType.Axis => new ReusableAxisBinding(binding, info),
                        BindingType.Integer => new ReusableIntegerBinding(binding, info),
                        _ => null
                    };

                    if (newBinding is not null)
                    {
                        AddBinding(key, newBinding);
                    }
                    else
                    {
                        YargLogger.LogWarning($"Failed to parse binding with key {key} as any known binding type");
                    }
                }
            }
        }



#nullable enable
        public SerializedReusableBindingSet? Serialize(bool export = false)
        {
            if (Bindings.Count < 1)
            {
                return null;
            }

            var serializedBindings = new Dictionary<string, SerializedReusableControlBinding>();

            foreach (var (key, binding) in Bindings)
            {
                serializedBindings[key] = binding.Serialize();
            }

            return new SerializedReusableBindingSet(Name, ControllerFamily, Mode)
            {
                Guid = export ? null : Guid, // When exporting, don't include a GUID; we'll make a fresh one on import
                Version = export ? BindingSerialization.STANDALONE_SET_VERSION : null, // But DO include a version number, since we'll deserialize this in a vacuum
                Bindings = serializedBindings,
                Description = Description ?? string.Empty,
                InputCalibrationMilliseconds = InputCalibrationMilliseconds
            };
        }

        public RuntimeBindingSet GetRuntimeBindings(YargProfile profile, InputDevice controller)
        {
            var providedControllerFamily = LayoutHelper.InputDeviceToControllerFamily(controller);
            if (ControllerFamily != providedControllerFamily)
            {
                throw new InvalidOperationException($"Tried to apply a(n) {ControllerFamily} reusable binding set to a(n) {providedControllerFamily} controller!");
            }

            return new(controller, this);
        }

        public void AddBinding(string key, ReusableControlBinding binding)
        {
            binding.Changed += NotifyChanged;
            _bindings[key] = binding;
        }

        public void RemoveBinding(string key)
        {
            _bindings[key].Changed -= NotifyChanged;
            _bindings.Remove(key);
        }

        /// <summary>
        /// Strips line breaks from a binding set name. TextMeshPro renders a carriage return by moving
        /// back to the start of the current line, so a stray one makes the rest of the name overlap.
        /// Names migrated from older profiles can contain one inherited from the profile name.
        /// </summary>
        public static string SanitizeName(string name)
        {
            return name?.Replace("\r", "").Replace("\n", "") ?? string.Empty;
        }
    }
}
