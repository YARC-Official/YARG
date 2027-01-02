using TMPro;
using UnityEngine;
using YARG.Core.Game;
using YARG.Settings.Metadata;

namespace YARG.Menu.Settings
{
    public class PresetDropdown : MonoBehaviour
    {
        [SerializeField]
        private TMP_Dropdown _dropdown;

        private PresetsTab _tab;

        public void Initialize(PresetsTab tab)
        {
            _tab = tab;

            PresetDropdownOptions.Populate(_dropdown, tab.SelectedContent);
            DropdownOption<BasePreset>.SelectWithoutNotify(_dropdown, tab.SelectedPreset);
        }

        public void OnDropdownChange()
        {
            _tab.SelectedPreset = PresetDropdownOptions.Selected(_dropdown);

            SettingsMenu.Instance.Refresh();
        }
    }
}
