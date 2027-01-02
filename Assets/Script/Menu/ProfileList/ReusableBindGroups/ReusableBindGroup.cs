using System;
using System.Collections.Generic;
using UnityEngine;
using YARG.Core;
using YARG.Helpers;
using YARG.Input.Bindings;
using YARG.Menu.ProfileInfo;

namespace YARG.Menu.ProfileList
{
    public abstract class ReusableBindGroup : MonoBehaviour
    {
        [SerializeField]
        protected ReusableBindHeader _header;
        [SerializeField]
        protected GameObject _dummyControllerWarning;

        protected ReusableBindingSet _bindingSet;
        public BindingSetsCenterPane CenterPane { get; protected set; }
        public event Action Unlocked;
        protected bool _interactable;

        protected virtual void OnUnlocked()
        {
            _interactable = !_bindingSet.IsHardcoded;
            _header.SetInteractable(!_bindingSet.IsHardcoded);
            Unlocked?.Invoke();
        }
    }

    public abstract class ReusableBindGroup<TSingleView, TBinding, TState, TSingle, TSingleState> : ReusableBindGroup
        where TSingleView : ReusableSingleBindView<TBinding, TState, TSingle, TSingleState>
        where TBinding : ReusableControlBinding<TSingle, TSingleState>
        where TState: struct
        where TSingle : ReusableSingleBinding<TSingleState>, new()
        where TSingleState : struct
    {
        
        [SerializeField]
        protected DropdownDrawer _bindingList;
        [SerializeField]
        protected DropdownDrawer _settingsList;
        [SerializeField]
        protected TSingleView _viewPrefab;

        public TBinding Binding { get; protected set; }

        protected List<ControlItemInfo> _controls;
        private List<TSingleView> _singleViews = new();
        protected List<TState> _states = new();

        protected ProfilesMenu _profilesMenu;
        protected BindingsCenterPaneSettingsPanel _settingsPanel;
        protected DummyControllerRecordDialogMenu _quickBindDialog;
        protected bool _showLeftyNames;

        public virtual void Init(
            ProfilesMenu profilesMenu,
            BindingSetsCenterPane centerPane,
            BindingsCenterPaneSettingsPanel settingsPanel,
            DummyControllerRecordDialogMenu quickBindDialog,
            ReusableBindingSet bindingSet,
            TBinding binding,
            List<ControlItemInfo> controls
        )
        {
            _profilesMenu = profilesMenu;
            CenterPane = centerPane;
            _settingsPanel = settingsPanel;
            _quickBindDialog = quickBindDialog;
            _bindingSet = bindingSet;
            _interactable = !bindingSet.IsHardcoded && !settingsPanel.Locked;

            Binding = binding;
            _controls = controls;

            _header.Init(this, binding, _interactable, CenterPane.ShowLeftyNames, bindingSet.Mode is GameMode.Menu);
            _header.BindingsClicked += ToggleBindingsDrawer;
            _header.SettingsClicked += ToggleSettingsDrawer;

            _dummyControllerWarning?.SetActive(CenterPane.DummyController is null);

            _bindingList.SetDrawerWithoutRebuild(true);
            _settingsList.SetDrawerWithoutRebuild(false);
            _header.SetSettingsButtonActive(false);
            _header.SetArrowOpen(true);
            CenterPane.HandednessChanged += RefreshHandedness;
            CenterPane.DummyControllerChanged += OnDummyControllerChanged;
            _settingsPanel.Unlocked += OnUnlocked;
            RefreshBindings();

        }

        public void OnDestroy()
        {
            _header.BindingsClicked -= ToggleBindingsDrawer;
            _header.SettingsClicked -= ToggleSettingsDrawer;
            CenterPane.HandednessChanged -= RefreshHandedness;
            CenterPane.DummyControllerChanged -= OnDummyControllerChanged;
            _settingsPanel.Unlocked -= OnUnlocked;
        }

        public void RefreshBindings()
        {
            foreach (var view in _singleViews)
                view.gameObject.SetActive(false);

            _bindingList.ClearDrawer();
            _singleViews.Clear();

            foreach (var control in Binding.Bindings)
            {
                AddBindingView(control);
            }

            _bindingList.RebuildLayout();
            CenterPane.RequestRowBackgroundRefresh();
        }

        public async void AddNewBinding()
        {
            TSingle newBinding = new();
            await newBinding.QuickBind(CenterPane.DummyController, _quickBindDialog, Binding.Info.Type); // Will return immediately if no dummy controller
            Binding.AddBinding(newBinding);
            SetBindingsDrawer(true);
            RefreshBindings();
        }

        protected void AddBindingView(TSingle control)
        {
            var bindView = _bindingList.AddNewWithoutRebuild(_viewPrefab);
            bindView.Init(this, Binding, control, _controls, _profilesMenu, CenterPane, _quickBindDialog, _interactable);
            _singleViews.Add(bindView);
            bindView.DeleteRequested += DeleteBinding;
        }

        protected virtual void DeleteBinding(TSingle control)
        {
            Binding.RemoveBinding(control);
            RefreshBindings();
        }

        public void ToggleBindingsDrawer()
        {
            // Close settings drawer if it's opened instead of opening bindings drawer
            if (!_bindingList.DrawerOpened && _settingsList.DrawerOpened)
            {
                SetSettingsDrawer(false);
                return;
            }

            SetBindingsDrawer(!_bindingList.DrawerOpened);
        }

        public void SetBindingsDrawer(bool open)
        {
            _bindingList.DrawerOpened = open;

            if (!open)
                SetSettingsDrawer(false);

            _header.SetArrowOpen(_bindingList.DrawerOpened || _settingsList.DrawerOpened);
            CenterPane.RequestRowBackgroundRefresh();
        }

        public void SetSettingsDrawer(bool open)
        {
            _settingsList.DrawerOpened = open;
            _header.SetSettingsButtonActive(open);

            _header.SetArrowOpen(
                _bindingList.DrawerOpened || _settingsList.DrawerOpened
            );
            CenterPane.RequestRowBackgroundRefresh();
        }

        public void ToggleSettingsDrawer() => SetSettingsDrawer(!_settingsList.DrawerOpened);

        private void Update()
        {
            _states.Clear();

            foreach (var singleView in _singleViews)
            {
                var state = singleView.GetAndDisplayState();
                if (state is not null)
                {
                    _states.Add(state.Value);
                }
            }

            UpdateDisplay();
        }

        protected abstract void UpdateDisplay();

        private void RefreshHandedness(bool lefty)
        {
            _header.RefreshHandedness(lefty);
        }

        private void OnDummyControllerChanged()
        {
            _dummyControllerWarning?.SetActive(CenterPane.DummyController is null);
        }
    }
}
