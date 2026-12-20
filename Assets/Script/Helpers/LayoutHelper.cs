using Minis;
using PlasticBand.Devices;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using YARG.Assets.Script.Helpers;
using YARG.Core.Logging;
using YARG.Input;
using YARG.Menu.ProfileList;
using static UnityEngine.InputSystem.Layouts.InputControlLayout;

namespace YARG.Helpers
{
    public static class LayoutHelper
    {
        private static readonly Dictionary<ControllerFamily, List<ControlItemInfo>> _controlInfoCache = new();

        private static readonly HashSet<string> _plasticBandDrumVelocityControls = new()
        {
            ControlStrings.DRUMKIT_5L_KICK,
            ControlStrings.DRUMKIT_RED_PAD,
            ControlStrings.DRUMKIT_YELLOW_PAD,
            ControlStrings.DRUMKIT_BLUE_PAD,
            ControlStrings.DRUMKIT_GREEN_PAD,
            ControlStrings.DRUMKIT_YELLOW_CYMBAL,
            ControlStrings.DRUMKIT_BLUE_CYMBAL,
            ControlStrings.DRUMKIT_GREEN_CYMBAL,
            ControlStrings.DRUMKIT_ORANGE_CYMBAL,
        };

        public static ControlItemInfo GetControlInfo(ControllerFamily family, string controlName)
        {
            var layouts = GetLayoutsForFamily(family);
            var (controlsByPath, aliasesToCanonicalPaths) = BuildControlInfoIndex(layouts);

            if (controlsByPath.TryGetValue(controlName, out var info))
            {
                return info;
            }

            if (aliasesToCanonicalPaths.TryGetValue(controlName, out var canonicalPath) &&
                controlsByPath.TryGetValue(canonicalPath, out info)
            )
            {
                return info;
            }


            throw new ArgumentOutOfRangeException($"Controller family {family} does not contain control {controlName}!");
        }

        public static string GetControlDisplayName(string layout, string controlPath)
        {
            if (string.IsNullOrEmpty(controlPath) || layout is null || InputSystem.LoadLayout(layout) is null)
            {
                return controlPath;
            }

            // We're about to make a temporary virtual device, which we don't want to toast for
            InputManager.SuppressDeviceToasts = true;

            InputDevice device = null;

            try
            {
                // Temporarily create virtual device so we can inspect its actual controls
                device = InputSystem.AddDevice(layout);

                var path = controlPath.TrimStart('/');

                var control = device.allControls.FirstOrDefault(c =>
                    string.Equals(
                        c.path[(device.path.Length)..].TrimStart('/'),
                        path,
                        StringComparison.OrdinalIgnoreCase
                    )
                );

                return control?.displayName ?? controlPath;
            }
            finally
            {
                if (device is not null)
                {
                    InputSystem.RemoveDevice(device);
                }

                InputManager.SuppressDeviceToasts = false;
            }
        }

        public static List<ControlItemInfo> GetAllControlsForControllerFamily(ControllerFamily family) {

            if (_controlInfoCache.TryGetValue(family, out var controls))
            {
                return controls;
            }

            var layouts = GetLayoutsForFamily(family);
            controls = BuildControlInfoIndex(layouts).ControlsByPath.Values.ToList();
            _controlInfoCache[family] = controls;
            return controls;
        }

        public static ControllerFamily InputDeviceToControllerFamily(InputDevice device)
        {
            return LayoutStringToControllerFamily(device.layout);
        }

        public static string LayoutStringToSourceLayout(string layout)
        {
            return LayoutStringToControllerFamily(layout) switch {
                ControllerFamily.FiveFretGuitar => LayoutStrings.FIVE_FRET_GUITAR,
                ControllerFamily.SixFretGuitar => LayoutStrings.SIX_FRET_GUITAR,
                ControllerFamily.FourLaneDrumkit => LayoutStrings.FOUR_LANE_DRUMKIT,
                ControllerFamily.FiveLaneDrumkit => LayoutStrings.FIVE_LANE_DRUMKIT,
                ControllerFamily.ProKeyboard => LayoutStrings.PRO_KEYBOARD,
                ControllerFamily.ProGuitar => LayoutStrings.PRO_GUITAR,
                ControllerFamily.Turntable => LayoutStrings.TURNTABLE,
                ControllerFamily.ComputerKeyboard => LayoutStrings.COMPUTER_KEYBOARD,
                ControllerFamily.Mouse => LayoutStrings.MOUSE,
                ControllerFamily.Gamepad => LayoutStrings.GAMEPAD,
                ControllerFamily.MidiDevice => LayoutStrings.MIDI_DEVICE,
                _ => layout,
            };
        }

        public static ControllerFamily LayoutStringToControllerFamily(string layout)
        {
            switch (layout)
            {
                case LayoutStrings.FIVE_FRET_GUITAR:        return ControllerFamily.FiveFretGuitar;
                case LayoutStrings.SIX_FRET_GUITAR:         return ControllerFamily.SixFretGuitar;
                case LayoutStrings.FOUR_LANE_DRUMKIT:       return ControllerFamily.FourLaneDrumkit;
                case LayoutStrings.FIVE_LANE_DRUMKIT:       return ControllerFamily.FiveLaneDrumkit;
                case LayoutStrings.PRO_KEYBOARD:            return ControllerFamily.ProKeyboard;
                case LayoutStrings.PRO_GUITAR:              return ControllerFamily.ProGuitar;
                case LayoutStrings.TURNTABLE:               return ControllerFamily.Turntable;
                case LayoutStrings.COMPUTER_KEYBOARD:       return ControllerFamily.ComputerKeyboard;
                case LayoutStrings.MOUSE:                   return ControllerFamily.Mouse;
                case LayoutStrings.GAMEPAD:                 return ControllerFamily.Gamepad;
                case LayoutStrings.MIDI_DEVICE:             return ControllerFamily.MidiDevice;
                case LayoutStrings.INPUT_DEVICE or null:    return ControllerFamily.Other;
            }

            return LayoutStringToControllerFamily(InputSystem.GetNameOfBaseLayout(layout));
        }

        public static string ControllerFamilyToLayoutString(ControllerFamily controllerFamily)
        {
            return controllerFamily switch
            {
                ControllerFamily.FiveFretGuitar => LayoutStrings.FIVE_FRET_GUITAR,
                ControllerFamily.SixFretGuitar => LayoutStrings.SIX_FRET_GUITAR,
                ControllerFamily.FourLaneDrumkit => LayoutStrings.FOUR_LANE_DRUMKIT,
                ControllerFamily.FiveLaneDrumkit => LayoutStrings.FIVE_LANE_DRUMKIT,
                ControllerFamily.ProKeyboard => LayoutStrings.PRO_KEYBOARD,
                ControllerFamily.ProGuitar => LayoutStrings.PRO_GUITAR,
                ControllerFamily.Turntable => LayoutStrings.TURNTABLE,
                ControllerFamily.MidiDevice => LayoutStrings.MIDI_DEVICE,
                ControllerFamily.Gamepad => LayoutStrings.GAMEPAD,
                ControllerFamily.ComputerKeyboard => LayoutStrings.COMPUTER_KEYBOARD,
                ControllerFamily.Mouse => LayoutStrings.MOUSE,
                _ => LayoutStrings.INPUT_DEVICE
            };
        }

        private static List<string> GetLayoutsForFamily(ControllerFamily family)
        {
            return family switch
            {
                ControllerFamily.FiveFretGuitar => new() { LayoutStrings.FIVE_FRET_GUITAR, LayoutStrings.ROCK_BAND_GUITAR, LayoutStrings.GUITAR_HERO_GUITAR, LayoutStrings.RIFFMASTER_GUITAR },
                ControllerFamily.SixFretGuitar => new() { LayoutStrings.SIX_FRET_GUITAR },
                ControllerFamily.FourLaneDrumkit => new() { LayoutStrings.FOUR_LANE_DRUMKIT },
                ControllerFamily.FiveLaneDrumkit => new() { LayoutStrings.FIVE_LANE_DRUMKIT },
                ControllerFamily.ProKeyboard => new() { LayoutStrings.PRO_KEYBOARD },
                ControllerFamily.ProGuitar => new() { LayoutStrings.PRO_GUITAR },
                ControllerFamily.MidiDevice => new() { LayoutStrings.MIDI_DEVICE },
                ControllerFamily.Turntable => new() { LayoutStrings.TURNTABLE },
                ControllerFamily.Gamepad => new() { LayoutStrings.GAMEPAD },
                ControllerFamily.ComputerKeyboard => new() { LayoutStrings.COMPUTER_KEYBOARD },
                ControllerFamily.Mouse => new() { LayoutStrings.MOUSE },
                _ => new() { }
            };
        }

        private static (Dictionary<string, ControlItemInfo> ControlsByPath, Dictionary<string, string> AliasesToCanonicalPaths)
            BuildControlInfoIndex(List<string> layoutNames)
        {
            var controlsByPath = new Dictionary<string, ControlItemInfo>(StringComparer.OrdinalIgnoreCase);
            var aliasesToCanonicalPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            void RegisterAliases(ControlItem controlItem, string controlPath)
            {
                foreach (var alias in controlItem.aliases)
                {
                    if (!aliasesToCanonicalPaths.TryAdd(alias, controlPath))
                    {
                        var existingPath = aliasesToCanonicalPaths[alias];

                        if (!string.Equals(existingPath, controlPath, StringComparison.OrdinalIgnoreCase))
                        {
                            YargLogger.LogWarning($"Alias {alias} refers to both {existingPath} and {controlPath}; the latter will be ignored");
                        }
                    }
                }
            }

            void AddControl(ControlItem controlItem, string sourceLayout, string parentPath = null, string parentLayout = null)
            {
                var controlPath = parentPath is null ? controlItem.name : $"{parentPath}/{controlItem.name}";
                var defaultPressPoint = GetDefaultPressPoint(sourceLayout, controlPath, controlItem.layout);

                if (controlItem.isModifyingExistingControl)
                {
                    if (!controlsByPath.TryGetValue(controlPath, out var existingControl))
                    {
                        throw new InvalidOperationException($"Control override {controlPath} was encountered before the original control.");
                    }
                   
                    existingControl.ApplyOverride(controlItem);
                    controlsByPath[controlPath] = existingControl;
                    RegisterAliases(controlItem, controlPath);
                    
                    return;
                }

                if (controlItem.layout.IsEmpty())
                {
                    controlsByPath[controlPath] = new(
                        controlPath: controlPath,
                        parentPath: parentPath,
                        sourceLayout: sourceLayout,
                        parentLayout: parentLayout,
                        defaultPressPoint: defaultPressPoint,
                        controlItem: controlItem
                    );
                    RegisterAliases(controlItem, controlPath);

                    return;
                }

                var childLayout = InputSystem.LoadLayout(controlItem.layout);

                if (childLayout.controls.Count == 0)
                {
                    controlsByPath[controlPath] = new(
                        controlPath: controlPath,
                        parentPath: parentPath,
                        sourceLayout: sourceLayout,
                        parentLayout: parentLayout,
                        defaultPressPoint: defaultPressPoint,
                        controlItem: controlItem
                    );
                    RegisterAliases(controlItem, controlPath);
                    return;
                }

                controlsByPath[controlPath] = new(
                    controlPath: controlPath,
                    parentPath: parentPath,
                    sourceLayout: sourceLayout,
                    parentLayout: parentLayout,
                    defaultPressPoint: defaultPressPoint,
                    controlItem: controlItem
                );
                RegisterAliases(controlItem, controlPath);

                foreach (var childControlItem in childLayout.controls)
                {
                    AddControl(childControlItem, sourceLayout, controlPath, controlItem.layout);
                }
            }

            foreach (var layoutTreeString in layoutNames)
            {
                var layout = InputSystem.LoadLayout(layoutTreeString);

                if (layout is not null)
                {
                    foreach (var controlItem in layout.controls)
                    {
                        if (controlItem.isFirstDefinedInThisLayout)
                        {
                            AddControl(controlItem, layoutTreeString);
                        }
                    }
                }
            }

            return (controlsByPath, aliasesToCanonicalPaths);
        }

        private static float? GetDefaultPressPoint(string sourceLayout, string controlPath, string controlLayout)
        {
            if (controlLayout is LayoutStrings.MIDI_BUTTON)
            {
                return 1f / 127f;
            }

            if (sourceLayout is LayoutStrings.FOUR_LANE_DRUMKIT or LayoutStrings.FIVE_LANE_DRUMKIT &&
                _plasticBandDrumVelocityControls.Contains(controlPath))
            {
                return 1f / 255f;
            }

            return null;
        }

        public static ControllerFamily GetFamily(this InputDevice device)
        {
            return InputDeviceToControllerFamily(device);
        }
    }

#nullable enable
    public struct ControlItemInfo
    {
        public string ControlPath;
        public string? ParentPath;
        public string SourceLayout;
        public string? ParentLayout;
        public string Layout;
        public string DisplayName;
        public float? DefaultPressPoint;

        public ControlItemInfo(
            string controlPath,
            string? parentPath,
            string sourceLayout,
            string? parentLayout,
            float? defaultPressPoint,
            ControlItem controlItem
        ) {
            ControlPath = controlPath;
            DisplayName = controlItem.displayName;
            Layout = controlItem.layout;
            ParentLayout = parentLayout;
            SourceLayout = sourceLayout;
            ParentPath = parentPath;
            DefaultPressPoint = defaultPressPoint;
        }

        public void ApplyOverride(ControlItem controlItem)
        {
            if (!string.IsNullOrEmpty(controlItem.displayName))
            {
                DisplayName = controlItem.displayName;
            }

            if (!string.IsNullOrEmpty(controlItem.layout))
            {
                Layout = controlItem.layout;
            }
        }
    }
#nullable disable
}
