using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Menu.Navigation;

namespace YARG.Menu.ProfileList
{
    internal sealed class ProfileControlNavigation
    {
        private readonly ProfileCenterPane _profileCenterPane;
        private readonly BindingSetsCenterPane _bindingSetsCenterPane;
        private readonly List<Selectable> _selectables = new();
        private readonly List<RuntimeNavigatable> _activeControls = new();
        private readonly InputFieldNavigation _inputNavigation = new();

        private readonly NavigationGroup _group;
        private readonly NavigationGroup _listGroup;
        private readonly Action<TMP_InputField> _editInput;

        public ProfileControlNavigation(
            NavigationGroup group,
            NavigationGroup listGroup,
            ProfileCenterPane profileCenterPane,
            BindingSetsCenterPane bindingSetsCenterPane)
        {
            _group = group;
            _listGroup = listGroup;
            _editInput = BeginInputEdit;
            _profileCenterPane = profileCenterPane;
            _bindingSetsCenterPane = bindingSetsCenterPane;
        }

        public void Subscribe()
        {
            _listGroup.SelectionChanged += ScrollControlSelection;
            _group.SelectionChanged += ScrollControlSelection;
        }

        public void Close()
        {
            _inputNavigation.Close();
            _listGroup.SelectionChanged -= ScrollControlSelection;
            _group.SelectionChanged -= ScrollControlSelection;
            _group.ClearNavigatables();
        }

        public void Focus(bool showProfileControls)
        {
            Refresh(showProfileControls);
            if (_group.Count > 0)
                _group.Focus();
        }

        public void Confirm(bool showProfileControls)
        {
            var selected = _group.SelectedBehaviour;
            Refresh(showProfileControls);
            if (selected == null || !selected.Selected || selected != _group.SelectedBehaviour)
            {
                _group.SelectFirst(SelectionOrigin.Navigation);
                return;
            }

            _group.ConfirmSelection();
        }

        public void Refresh(bool showProfileControls)
        {
            _activeControls.Clear();
            if (showProfileControls)
            {
                CollectControls(_profileCenterPane.ConnectActions);
                CollectControls(_profileCenterPane.DisconnectActions);
                CollectControls(_profileCenterPane.gameObject);
            }
            else
            {
                CollectControls(_bindingSetsCenterPane.gameObject);
            }

            _group.RefreshNavigatables(_activeControls);
        }

        private void CollectControls(GameObject root)
        {
            if (!root.activeInHierarchy)
            {
                return;
            }

            root.GetComponentsInChildren(false, _selectables);
            foreach (var control in _selectables)
            {
                if (!control.isActiveAndEnabled || !control.IsInteractable())
                    continue;

                var controllerHeader = control is Button && control.GetComponentInParent<ControllerEntryView>() is ControllerEntryView entry
                    && entry.IsHeaderButton(control);
                if (controllerHeader)
                {
                    continue;
                }

                var navigation = ControlNavigation.ForControl(control, _editInput);
                if (navigation != null && !_activeControls.Contains(navigation))
                    _activeControls.Add(navigation);
            }
        }

        private void ScrollControlSelection(NavigatableBehaviour selected, SelectionOrigin origin)
        {
            EndNumericEdit();
            if (selected != null && origin == SelectionOrigin.Navigation)
            {
                ScrollViewNavigationUpdater.ScrollToSelection(selected);
            }
        }

        private void BeginInputEdit(TMP_InputField input)
        {
            var adjust = _profileCenterPane.GetNumericAdjustment(input) ?? _bindingSetsCenterPane.GetNumericAdjustment(input);
            _inputNavigation.Begin(input, adjust);
        }

        public void EndNumericEdit() => _inputNavigation.EndNumericEdit();
    }
}
