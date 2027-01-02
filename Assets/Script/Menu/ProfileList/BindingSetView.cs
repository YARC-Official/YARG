using TMPro;
using UnityEngine;
using YARG.Input.Bindings;
using YARG.Localization;
using YARG.Menu.Navigation;

namespace YARG.Menu.ProfileList
{
    public class BindingSetView : NavigatableBehaviour
    {
        [Space]
        [SerializeField]
        private TextMeshProUGUI _bindingSetName;
        private BindingSetsCenterPane _centerPane;

        public ReusableBindingSet BindingSet { get; private set; }

        public void Init(ReusableBindingSet bindingSet, BindingSetsCenterPane centerPane)
        {
            _centerPane = centerPane;
            BindingSet = bindingSet;
            UpdateDisplay(bindingSet);
        }

        public void UpdateDisplay(ReusableBindingSet bindingSet)
        {
            _bindingSetName.text = bindingSet.Name +
                (bindingSet.IsHardcoded ?
                    $" <i><sup>({Localize.Key("Bindings.Hardcoded")})</sup></i>" :
                    string.Empty
                );
        }

        protected override void OnSelectionChanged(bool selected)
        {
            base.OnSelectionChanged(selected);

            if (selected)
            {
                _centerPane.SelectBindingSet(BindingSet);
            }
        }

    }
}
