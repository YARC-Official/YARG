using System;
using UnityEngine;
using YARG.Menu.Navigation;

namespace YARG.Menu.Dialogs
{
    public class OneTimeMessageDialog : MessageDialog
    {
        [SerializeField]
        private NavigatableUnityToggle _toggle;

        public Action DontShowAgainAction;

        public override void Initialize()
        {
            NavigationGroup.AddNavigatable(_toggle);
        }

        protected override void OnBeforeClose()
        {
            if (_toggle.IsOn)
            {
                DontShowAgainAction?.Invoke();
            }
        }
    }
}