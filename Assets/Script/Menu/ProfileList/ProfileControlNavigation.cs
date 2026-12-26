using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Helpers.Extensions;
using YARG.Menu.Navigation;

namespace YARG.Menu.ProfileList
{
    internal sealed class ProfileControlNavigation
    {
        private readonly ProfileCenterPane _profileCenterPane;
        private readonly BindingSetsCenterPane _bindingSetsCenterPane;
        private readonly List<Selectable> _selectables = new();
        private readonly List<RuntimeNavigatable> _activeControls = new();
        private NavigationScheme _numericEditScheme;
        private TMP_InputField _editingInput;

        public NavigationGroup Group { get; }

        public ProfileControlNavigation(
            NavigationGroup group,
            ProfileCenterPane profileCenterPane,
            BindingSetsCenterPane bindingSetsCenterPane)
        {
            Group = group;
            _profileCenterPane = profileCenterPane;
            _bindingSetsCenterPane = bindingSetsCenterPane;
        }

        public void Subscribe() => Group.SelectionChanged += ScrollControlSelection;

        public void Close()
        {
            EndNumericEdit();
            _editingInput?.DeactivateInputField();
            Group.SelectionChanged -= ScrollControlSelection;
            Group.ClearNavigatables();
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

            var previous = Group.SelectedBehaviour;
            var registered = Group.Navigatables;
            if (registered.Count == _activeControls.Count)
            {
                int i = 0;
                while (i < registered.Count && registered[i] == _activeControls[i])
                    i++;
                if (i == registered.Count)
                    return;
            }

            Group.ClearNavigatables();
            for (int i = 0; i < _activeControls.Count; i++)
            {
                Group.AddNavigatable(_activeControls[i]);
                if (_activeControls[i] == previous)
                {
                    Group.SelectAt(i, SelectionOrigin.Navigation);
                }
            }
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

                if (control is Button or TMP_Dropdown or Toggle or TMP_InputField { readOnly: false })
                {
                    var navigation = GetControlNavigation(control);
                    if (!_activeControls.Contains(navigation))
                    {
                        _activeControls.Add(navigation);
                    }
                }
            }
        }

        public RuntimeNavigatable GetControlNavigation(Selectable control)
        {
            if (control.TryGetComponent<RuntimeNavigatable>(out var existing))
            {
                return existing;
            }

            if (control is TMP_InputField or Toggle)
            {
                var navigation = control.gameObject.AddComponent<RuntimeNavigatable>();
                var outline = RuntimeNavigatable.CreateSelectionOutline(
                    parent: control.transform,
                    color: new Color(0f, 0.8f, 1f));
                navigation.SelectionVisual = outline.SetActive;
                navigation.ConfirmCallback = () => ConfirmControl(control);
                return navigation;
            }

            return RuntimeNavigatable.Attach(
                go: control.gameObject,
                confirm: () => ConfirmControl(control));
        }

        private void ConfirmControl(Selectable control)
        {
            if (!control.isActiveAndEnabled || !control.IsInteractable())
            {
                return;
            }

            switch (control)
            {
                case Button button:
                    button.onClick.Invoke();
                    break;
                case TMP_Dropdown dropdown:
                    RuntimeNavigatable.OpenDropdownList(dropdown);
                    break;
                case Toggle toggle:
                    toggle.isOn = !toggle.isOn;
                    break;
                case TMP_InputField input:
                    BeginInputEdit(input);
                    break;
            }
        }

        public static void ScrollToControl(ScrollRect scrollRect, Transform item)
        {
            if (scrollRect == null || !scrollRect.vertical || scrollRect.content == null)
            {
                return;
            }

            var content = scrollRect.content;
            var viewport = scrollRect.viewport != null ? scrollRect.viewport : (RectTransform) scrollRect.transform;

            Canvas.ForceUpdateCanvases();

            var viewportRect = viewport.rect;
            var itemBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, item);

            var newPos = content.anchoredPosition.y;
            if (itemBounds.max.y > viewportRect.yMax)
            {
                newPos -= itemBounds.max.y - viewportRect.yMax;
            }
            else if (itemBounds.min.y < viewportRect.yMin)
            {
                newPos += viewportRect.yMin - itemBounds.min.y;
            }
            else
            {
                return;
            }

            scrollRect.StopMovement();
            content.anchoredPosition = content.anchoredPosition.WithY(Mathf.Clamp(newPos, 0f, scrollRect.ScrollableHeight()));
        }

        private void ScrollControlSelection(NavigatableBehaviour selected, SelectionOrigin origin)
        {
            EndNumericEdit();
            if (selected != null && origin == SelectionOrigin.Navigation)
            {
                ScrollToControl(
                    scrollRect: selected.GetComponentInParent<ScrollRect>(),
                    item: selected.transform);
            }
        }

        private void BeginInputEdit(TMP_InputField input)
        {
            var adjust = _profileCenterPane.GetNumericAdjustment(input) ?? _bindingSetsCenterPane.GetNumericAdjustment(input);
            if (adjust != null)
                BeginNumericEdit(input, adjust);
            else
                BeginTextEdit(input);
        }

        private void BeginNumericEdit(TMP_InputField input, Action<int> adjust)
        {
            EndNumericEdit();
            _numericEditScheme = NavigationScheme.NumericEdit(adjust);
            input.onSelect.AddListener(OnNumericFieldSelected);
            _numericEditScheme.PopCallback = () =>
            {
                input.onSelect.RemoveListener(OnNumericFieldSelected);
                _numericEditScheme = null;
            };
            Navigator.Instance.PushSchemeImmediate(_numericEditScheme);
        }

        private void OnNumericFieldSelected(string _) => EndNumericEdit();

        public void EndNumericEdit()
        {
            if (_numericEditScheme != null)
                Navigator.Instance?.RemoveScheme(_numericEditScheme);
        }

        private void BeginTextEdit(TMP_InputField input)
        {
            _editingInput = input;
            input.onEndEdit.AddListener(EndTextEdit);
            var scheme = new NavigationScheme(
                entries: new()
                {
                    new NavigationScheme.Entry(
                        action: MenuAction.Green,
                        localizationKey: "Menu.Common.Confirm",
                        handler: FinishTextEdit),
                    new NavigationScheme.Entry(
                        action: MenuAction.Red,
                        localizationKey: "Menu.Common.Back",
                        handler: FinishTextEdit),
                },
                allowsMusicPlayer: null,
                popCallback: () =>
                {
                    input.onEndEdit.RemoveListener(EndTextEdit);
                    _editingInput = null;
                });
            Navigator.Instance.PushTextInputScheme(scheme);
            input.Select();
            input.ActivateInputField();
        }

        private void FinishTextEdit()
        {
            var input = _editingInput;
            if (input == null)
                return;

            input.DeactivateInputField();
            if (EventSystem.current?.currentSelectedGameObject == input.gameObject)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
            if (_editingInput == input)
            {
                Navigator.Instance.PopScheme();
            }
        }

        private void EndTextEdit(string _) => Navigator.Instance.PopScheme();
    }
}
