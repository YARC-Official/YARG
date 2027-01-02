using System;
using System.Collections.Generic;
using TMPro;

namespace YARG.Menu
{
    internal sealed class DropdownOption<T> : TMP_Dropdown.OptionData
    {
        public T Value { get; }

        public DropdownOption(T value, string label) : base(label) => Value = value;

        public static void Populate(TMP_Dropdown dropdown, IEnumerable<T> values, Func<T, string> label)
        {
            dropdown.options.Clear();
            foreach (var value in values)
            {
                dropdown.options.Add(new DropdownOption<T>(value, label(value)));
            }
        }

        public static T Selected(TMP_Dropdown dropdown) => ((DropdownOption<T>) dropdown.options[dropdown.value]).Value;

        public static void SelectWithoutNotify(TMP_Dropdown dropdown, T value) =>
            dropdown.SetValueWithoutNotify(IndexOf(dropdown, value));

        public static int IndexOf(TMP_Dropdown dropdown, T value)
        {
            var comparer = EqualityComparer<T>.Default;
            for (int index = 0; index < dropdown.options.Count; index++)
            {
                var option = (DropdownOption<T>) dropdown.options[index];
                if (comparer.Equals(option.Value, value))
                    return index;
            }

            return -1;
        }
    }
}
