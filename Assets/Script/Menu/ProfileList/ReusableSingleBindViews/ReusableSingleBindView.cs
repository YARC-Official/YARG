using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.UI;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Input.Bindings;
using YARG.Menu.ProfileInfo;

namespace YARG.Menu.ProfileList
{
    public abstract class ReusableSingleBindView : MonoBehaviour
    {
        [SerializeField]
        protected GameObject _dummyControllerWarning;

        public ReusableBindGroup BindGroup { get; protected set; }
    }

    public abstract class ReusableSingleBindView<TBinding, TState, TSingle, TSingleState> : ReusableSingleBindView
        where TBinding : ReusableControlBinding<TSingle, TSingleState>
        where TState : struct
        where TSingle : ReusableSingleBinding<TSingleState>
        where TSingleState : struct
    {
        [Space]
        [SerializeField]
        protected TMP_Dropdown _controlDropdown;
        [SerializeField]
        private Button _deleteButton;
        [SerializeField]
        private Button _recordButton;

        public event Action<TSingle> DeleteRequested;

        protected TBinding _binding;
        public TSingle SingleBinding { get; protected set; }
        protected List<ControlItemInfo> _allControls;
        protected List<DropdownControl> _dropdownControls = new();
        private DropdownControl _adHocControl;

        protected ControlItemInfo? _current;
        protected ProfilesMenu _profilesMenu;
        protected BindingSetsCenterPane _centerPane;
        protected DummyControllerRecordDialogMenu _quickBindDialog;
        private bool _interactable { get; set; }
        private DropdownDrawer _drawer;

        protected InputControl _dummyInputControl;

        public virtual void Init(
            ReusableBindGroup bindGroup,
            TBinding binding,
            TSingle singleBinding,
            List<ControlItemInfo> controls,
            ProfilesMenu profilesMenu,
            BindingSetsCenterPane centerPane,
            DummyControllerRecordDialogMenu quickBindDialog,
            bool interactable
        )
        {
            BindGroup = bindGroup;
            _profilesMenu = profilesMenu;
            _centerPane = centerPane;
            _quickBindDialog = quickBindDialog;
            _binding = binding;
            SingleBinding = singleBinding;
            _allControls = controls;
            _interactable = interactable;
            _drawer = GetComponentInChildren<DropdownDrawer>(true);
            if (_drawer != null)
                _drawer.DrawerChanged += _centerPane.RequestRowBackgroundRefresh;

            bindGroup.Unlocked += OnUnlocked;

            UpdateDummyInputControl();
            PopulateControlDropdown();

            var selectedIndex = _dropdownControls.FindIndex(i =>
                string.Equals(i.ControlPath, singleBinding.ControlPath, StringComparison.OrdinalIgnoreCase)
            );

            if (selectedIndex >= 0) {
                // Known control for this controller family; set the dropdown, accounting for the None option
                _controlDropdown.value = selectedIndex + 1;
            }
            else if (!string.IsNullOrEmpty(SingleBinding.ControlPath))
            {
                // Unexpected control for this controller family; create an ad hoc option and select it
                _adHocControl = new(SingleBinding.ControlPath, SingleBinding.DisplayName, SingleBinding.SourceLayout);
                _dropdownControls.Add(_adHocControl);
                _controlDropdown.options.Add(new(_adHocControl.DisplayName));

                _controlDropdown.SetValueWithoutNotify(_controlDropdown.options.Count - 1);
                _controlDropdown.RefreshShownValue();
            }
            else
            {
                // Nothing; select None
                _controlDropdown.value = 0;
            }

            OnControlDropdownChange();


            _controlDropdown.interactable = _interactable;
            _deleteButton.interactable = _interactable;
            _recordButton.interactable = _interactable && _centerPane.DummyController is not null;
            _dummyControllerWarning?.SetActive(_centerPane.DummyController is null);

            _centerPane.DummyControllerChanged += OnDummyControllerChanged;
        }

        private void OnDestroy()
        {
            if (_drawer != null)
                _drawer.DrawerChanged -= _centerPane.RequestRowBackgroundRefresh;
            _centerPane.DummyControllerChanged -= OnDummyControllerChanged;
            BindGroup.Unlocked -= OnUnlocked;

            if (_dummyInputControl is not null)
            {
                OnDummyInputControlChanged(_dummyInputControl, null);
                _dummyInputControl = null;
            }
        }

        protected virtual void PopulateControlDropdown()
        {
            _controlDropdown.options.Clear();
            _dropdownControls.Clear();
            _controlDropdown.options.Add(new("<i>None</i>"));
        }

        public virtual void OnControlDropdownChange()
        {
            if (_controlDropdown.value <= 0)
            {
                SingleBinding.ControlPath = null;
                _current = null;
                RemoveAdHocControl();
            }
            else
            {
                // The -1 corrects for the presence of the None option
                var selected = _dropdownControls[_controlDropdown.value - 1];
                SingleBinding.ControlPath = selected.ControlPath;
                _current = selected.KnownControl;

                if (selected != _adHocControl)
                {
                    RemoveAdHocControl();
                }
            }

            UpdateDummyInputControl();
        }

        private void RemoveAdHocControl()
        {
            if (_adHocControl is null)
            {
                return;
            }

            var adHocIndex = _dropdownControls.IndexOf(_adHocControl);

            if (adHocIndex >= 0)
            {
                _dropdownControls.RemoveAt(adHocIndex);
                _controlDropdown.options.RemoveAt(adHocIndex + 1);
            }

            _adHocControl = null;
        }

        private void OnDummyControllerChanged()
        {
            _recordButton.interactable = _interactable && _centerPane.DummyController is not null;
            _dummyControllerWarning?.SetActive(_centerPane.DummyController is null);
            UpdateDummyInputControl();
        }

        public void OnDelete()
        {
            DeleteRequested?.Invoke(SingleBinding);
        }

        public async void OnRecord()
        {
            if (await SingleBinding.QuickBind(_centerPane.DummyController, _quickBindDialog, _binding.Info.Type))
            {
                var idx = _dropdownControls.FindIndex(c =>
                            string.Equals(
                                c.ControlPath,
                                SingleBinding.ControlPath,
                                StringComparison.OrdinalIgnoreCase
                            )
                        );

                if (idx >= 0)
                {
                    _controlDropdown.value = idx + 1;
                }
                else
                {
                    RemoveAdHocControl();
                    _adHocControl = new(SingleBinding.ControlPath, SingleBinding.DisplayName, SingleBinding.SourceLayout);

                    _dropdownControls.Add(_adHocControl);
                    _controlDropdown.options.Add(
                        new(_adHocControl.DisplayName));

                    _controlDropdown.value = _controlDropdown.options.Count - 1;
                    _controlDropdown.RefreshShownValue();
                }
            }
        }

        public virtual void OnUnlocked()
        {
            _interactable = true;
            _recordButton.interactable = _centerPane.DummyController is not null;
            _controlDropdown.interactable = true;
            _deleteButton.interactable = true;

        }

        public TState? GetAndDisplayState()
        {
            if (_dummyInputControl is not null)
            {
                return UpdateDummyInputVisuals(_dummyInputControl as InputControl<TSingleState>);
            }

            return null;
        }

        protected abstract TState UpdateDummyInputVisuals(InputControl<TSingleState> dummyInput);

        protected virtual string DisambiguateDisplayName(ControlItemInfo item)
        {
            return item.DisplayName;
        }

        private void UpdateDummyInputControl()
        {
            var previous = _dummyInputControl;
            _dummyInputControl = SingleBinding?.FindControl(_centerPane.DummyController);

            if (_dummyInputControl != previous)
            {
                OnDummyInputControlChanged(previous, _dummyInputControl);
            }
        }

        protected virtual void OnDummyInputControlChanged(InputControl previous, InputControl current)
        {
        }

        protected class DropdownControl
        {
            public string ControlPath { get; }
            public string DisplayName { get; }
            public string SourceLayout { get; }
            public ControlItemInfo? KnownControl { get; }

            public DropdownControl(ControlItemInfo control)
            {
                ControlPath = control.ControlPath;
                DisplayName = control.DisplayName;
                SourceLayout = control.SourceLayout;
                KnownControl = control;
            }

            public DropdownControl(string controlPath, string displayName, string sourceLayout)
            {
                ControlPath = controlPath;
                DisplayName = displayName;
                SourceLayout = sourceLayout;
                KnownControl = null;
            }
        }
    }

}
