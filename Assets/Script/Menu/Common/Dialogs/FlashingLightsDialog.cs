using UnityEngine;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Settings;

namespace YARG.Menu.Dialogs
{
    public class FlashingLightsDialog : MessageDialog
    {
        [SerializeField]
        private NavigatableUnityToggle _reduceFlashingToggle;

        public override bool AllowsJoining => true;

        public override void Initialize()
        {
            _reduceFlashingToggle.IsOn = SettingsManager.Settings.ReduceFlashingLights.Value;
            NavigationGroup.AddNavigatable(_reduceFlashingToggle);
        }

        public override void Submit()
        {
            SettingsManager.Settings.ReduceFlashingLights.Value = _reduceFlashingToggle.IsOn;
            SettingsManager.Settings.ShowFlashingLightsDialog = false;
            SettingsManager.SaveSettings();
        }

        protected override void Cancel()
        {
            DialogManager.Instance.SubmitAndClearDialog();
        }
    }
}
