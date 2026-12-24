using System.Globalization;
using TMPro;
using UnityEngine;
using YARG.Core.Input;
using YARG.Menu.Navigation;
using YARG.Settings.Types;

namespace YARG.Menu.Settings.Visuals
{
    public class DMXChannelsSettingVisual : BaseSettingVisual<DMXChannelsSetting>
    {
        [SerializeField]
        private TMP_InputField[] _inputField;

        public override void RefreshVisual()
        {
            for (int i = 0; i < Setting.Value.Length; i++)
            {
                _inputField[i].text = Setting.Value[i].ToString(CultureInfo.InvariantCulture);
            }
        }

        public override NavigationScheme GetNavigationScheme()
        {
            return new NavigationScheme(new()
            {
                NavigateFinish,
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Increase", () =>
                {
                    // need to change this to the correct index
                    SetChannel(index: 0, value: Setting.Value[0] + 1);
                }),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Decrease", () =>
                {
                    // need to change this to the correct index
                    SetChannel(index: 0, value: Setting.Value[0] - 1);
                })
            }, true);
        }

        private void SetChannel(int index, int value)
        {
            Setting.Value[index] = Mathf.Clamp(value, Setting.Min, Setting.Max);
            RefreshVisual();
        }

        public void OnTextFieldChange(int index)
        {

            try
            {
                int value = int.Parse(_inputField[index].text, CultureInfo.InvariantCulture);
                value = Mathf.Clamp(value, Setting.Min, Setting.Max);
                Setting.Value[index] = value;
            }
            catch
            {
                // Ignore error
            }

            RefreshVisual();
        }
    }
}
