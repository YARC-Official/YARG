using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using YARG.Input;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Menu.Settings;

namespace YARG.Settings.Metadata
{
    /// <summary>
    /// Lists the controllers ignored on this computer (see <see cref="IgnoredDevices"/>), each with a button to stop
    /// ignoring it.
    /// </summary>
    public class IgnoredDevicesTab : Tab
    {
        private static GameObject _headerPrefab;
        private static GameObject _textPrefab;
        private static GameObject _buttonPrefab;

        private static GameObject HeaderPrefab => _headerPrefab ??= LoadPrefab("SettingTab/Header");
        private static GameObject TextPrefab => _textPrefab ??= LoadPrefab("SettingTab/Text");
        private static GameObject ButtonPrefab => _buttonPrefab ??= LoadPrefab("SettingTab/Button");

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

            foreach (var device in IgnoredDevices.All)
            {
                SpawnStopIgnoringButton(
                    container: settingContainer,
                    navGroup: navGroup,
                    device: device);
            }
        }

        private static void SpawnStopIgnoringButton(Transform container, NavigationGroup navGroup,
            IgnoredDevice device)
        {
            var row = Object.Instantiate(ButtonPrefab, container).GetComponent<SettingsButton>();
            string label = Localize.KeyFormat("Settings.Button.StopIgnoring", device.Name);
            var button = new SettingsButton.CustomButton(
                label: label,
                action: () => StopIgnoring(device));

            row.SetCustomButtons(new[] { button });
            navGroup.AddNavigatable(row);
        }

        private static void StopIgnoring(IgnoredDevice device)
        {
            IgnoredDevices.StopIgnoring(device);
            SettingsMenu.Instance.RefreshAndKeepPosition();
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
