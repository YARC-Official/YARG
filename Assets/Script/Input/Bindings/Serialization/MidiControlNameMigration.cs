using System.Collections.Generic;
using System.Text.RegularExpressions;
using YARG.Helpers;
using YARG.Menu.ProfileList;

#nullable enable

namespace YARG.Input.Serialization
{
    /// <summary>
    /// Renames MIDI CC bindings saved under the old Minis control names (<c>control000</c>)
    /// to the current ones (<c>cc000</c>). Safe to run on already-migrated data.
    /// </summary>
    public static class MidiControlNameMigration
    {
        private const string CC_PREFIX = "cc";

        private static readonly Regex _legacyCcNameRegex = new(@"^control(\d{3})$", RegexOptions.IgnoreCase);

        /// <summary>
        /// Migrates the MIDI CC bindings of every reusable binding set in the given bindings.
        /// </summary>
        public static void Apply(SerializedBindings bindings)
        {
            foreach (var bindingSet in bindings.ReusableBindingSets.Values)
            {
                Apply(bindingSet);
            }
        }

        /// <summary>
        /// Migrates the MIDI CC bindings of a single reusable binding set.
        /// </summary>
        public static void Apply(SerializedReusableBindingSet bindingSet)
        {
            foreach (var controlBinding in bindingSet.Bindings.Values)
            {
                MigrateControls(controlBinding.Controls, bindingSet.Family);
            }
        }

        private static void MigrateControls(List<SerializedSingleBinding> controls, ControllerFamily family)
        {
            foreach (var control in controls)
            {
                bool isMidiControl = family is ControllerFamily.MidiDevice ||
                    control.SourceLayout == LayoutStrings.MIDI_DEVICE;
                if (!isMidiControl || string.IsNullOrEmpty(control.ControlName))
                {
                    continue;
                }

                var match = _legacyCcNameRegex.Match(control.ControlName);
                if (!match.Success)
                {
                    continue;
                }

                control.ControlName = CC_PREFIX + match.Groups[1].Value;
            }
        }
    }
}
