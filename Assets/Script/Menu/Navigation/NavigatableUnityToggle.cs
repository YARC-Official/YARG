using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.Navigation
{
    [RequireComponent(typeof(Toggle))]
    public sealed class NavigatableUnityToggle : NavigatableBehaviour
    {
        private Toggle _toggle;

        public bool IsOn
        {
            get => _toggle.isOn;
            set => _toggle.isOn = value;
        }

        protected override void Awake()
        {
            base.Awake();

            _toggle = GetComponent<Toggle>();
        }

        public override void Confirm()
        {
            if (!_toggle.interactable) return;

            IsOn = !IsOn;
        }
    }
}
