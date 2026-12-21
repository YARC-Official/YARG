using System.Globalization;
using TMPro;
using UnityEngine;
using YARG.Menu.Navigation;
using YARG.Settings.Types;

namespace YARG.Menu.Settings.Visuals
{
    public class IntSettingVisual : BaseSettingVisual<IntSetting>
    {
        [SerializeField]
        private TMP_InputField _inputField;

        public override void RefreshVisual()
        {
            _inputField.text = Setting.Value.ToString(CultureInfo.InvariantCulture);
        }

        public override NavigationScheme GetNavigationScheme()
        {
            return NavigationScheme.NumericEdit(direction =>
            {
                Setting.Value += direction;
                RefreshVisual();
            });
        }

        public void OnTextFieldChange()
        {
            try
            {
                int value = int.Parse(_inputField.text, CultureInfo.InvariantCulture);
                value = Mathf.Clamp(value, Setting.Min, Setting.Max);

                Setting.Value = value;
            }
            catch
            {
                // Ignore error
            }

            RefreshVisual();
        }
    }
}
