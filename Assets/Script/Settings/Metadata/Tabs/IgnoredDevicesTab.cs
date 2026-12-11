using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using YARG.Input;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Menu.Settings.Visuals;
using YARG.Settings.Types;

namespace YARG.Settings.Metadata
{
    /// <summary>
    /// Lists the controllers ignored on this computer (see <see cref="IgnoredDevices"/>) as toggle rows. Unticking a
    /// row lets that controller join again, and ticking it ignores the controller again until the tab is rebuilt.
    /// </summary>
    public class IgnoredDevicesTab : Tab
    {
        private const string ROW_SETTING_NAME = "IgnoredDevice";

        private static GameObject _headerPrefab;
        private static GameObject _textPrefab;

        private static GameObject HeaderPrefab => _headerPrefab ??= LoadPrefab("SettingTab/Header");
        private static GameObject TextPrefab => _textPrefab ??= LoadPrefab("SettingTab/Text");

        public IgnoredDevicesTab(string name, string icon = "Generic") : base(name, icon)
        {
        }

        public override void BuildSettingTab(Transform settingContainer, NavigationGroup navGroup)
        {
            string header = Localize.Key("Settings.Header", Name);
            SpawnText(
                prefab: HeaderPrefab,
                container: settingContainer,
                text: header);

            if (IgnoredDevices.All.Count == 0)
            {
                string emptyMessage = Localize.Key("Settings.Text.NoIgnoredDevices");
                SpawnText(
                    prefab: TextPrefab,
                    container: settingContainer,
                    text: emptyMessage);
                return;
            }

            int index = 0;
            foreach (var device in IgnoredDevices.All)
            {
                var row = SpawnDeviceRow(settingContainer, device);
                row.AssignIndex(index);
                navGroup.AddNavigatable(row.gameObject);
                index++;
            }
        }

        private static BaseSettingVisual SpawnDeviceRow(Transform container, IgnoredDevice device)
        {
            var setting = new ToggleSetting(
                value: true,
                onChange: ignored => SetIgnored(device, ignored));
            var prefab = LoadPrefab(setting.AddressableName);
            var row = Object.Instantiate(prefab, container).GetComponent<BaseSettingVisual>();

            row.AssignPresetSetting(
                unlocalizedName: ROW_SETTING_NAME,
                hasDescription: true,
                reference: setting);
            row.SettingLabel.text = device.Name;
            return row;
        }

        private static void SetIgnored(IgnoredDevice device, bool ignored)
        {
            if (ignored)
            {
                IgnoredDevices.Ignore(device);
            }
            else
            {
                IgnoredDevices.StopIgnoring(device);
            }
        }

        private static void SpawnText(GameObject prefab, Transform container, string text)
        {
            var go = Object.Instantiate(prefab, container);
            go.GetComponentInChildren<TextMeshProUGUI>().text = text;
        }

        private static GameObject LoadPrefab(string address)
        {
            return Addressables.LoadAssetAsync<GameObject>(address).WaitForCompletion();
        }
    }
}
