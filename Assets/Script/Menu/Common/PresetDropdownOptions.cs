using System;
using TMPro;
using YARG.Core.Game;
using YARG.Settings.Customization;

namespace YARG.Menu
{
    internal static class PresetDropdownOptions
    {
        public static void Populate(TMP_Dropdown dropdown, CustomContent content, Predicate<Guid> allowed = null)
        {
            dropdown.options.Clear();

            // Add defaults
            foreach (var preset in content.DefaultBasePresets)
            {
                if (allowed == null || allowed(preset.Id))
                    dropdown.options.Add(new DropdownOption<BasePreset>(preset, $"<color=#1CCFFF>{preset.Name}</color>"));
            }

            // Add customs
            foreach (var preset in content.CustomBasePresets)
            {
                if (allowed == null || allowed(preset.Id))
                    dropdown.options.Add(new DropdownOption<BasePreset>(preset, preset.Name));
            }
        }

        public static void Select(TMP_Dropdown dropdown, Guid id)
        {
            int index = dropdown.options.FindIndex(option => ((DropdownOption<BasePreset>) option).Value.Id == id);
            dropdown.SetValueWithoutNotify(index);
        }

        public static BasePreset Selected(TMP_Dropdown dropdown) => DropdownOption<BasePreset>.Selected(dropdown);
    }
}
