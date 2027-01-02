using TMPro;
using UnityEngine;
using YARG.Helpers;
using YARG.Localization;
using YARG.Settings.Customization;
using YARG.Settings.Metadata;

namespace YARG.Menu.Settings
{
    public class PresetTypeDropdown : MonoBehaviour
    {
        [SerializeField]
        private TMP_Dropdown _dropdown;

        private PresetsTab _tab;

        public void Initialize(PresetsTab tab, CustomContent[] presetTypes)
        {
            _tab = tab;
            DropdownOption<CustomContent>.Populate(
                dropdown: _dropdown,
                values: presetTypes,
                label: type => Localize.Key("Settings.PresetType", type.GetType().Name));

            // Set index
            DropdownOption<CustomContent>.SelectWithoutNotify(_dropdown, tab.SelectedContent);
        }

        public void OnDropdownChange()
        {
            _tab.SelectedContent = DropdownOption<CustomContent>.Selected(_dropdown);
            SettingsMenu.Instance.Refresh();
        }

        public void OpenPresetFolder()
        {
            var customContent = DropdownOption<CustomContent>.Selected(_dropdown);
            FileExplorerHelper.OpenFolder(customContent.FullContentDirectory);
        }
    }
}
