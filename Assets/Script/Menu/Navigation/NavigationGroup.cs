using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Core.Logging;
using YARG.Settings;

namespace YARG.Menu.Navigation
{
    public sealed class NavigationGroup : MonoBehaviour
    {
        private static readonly List<NavigationGroup> _navGroupsStack = new();

        public static event Action CurrentChanged;

        public static NavigationGroup CurrentNavigationGroup => _navGroupsStack.Count <= 0
            ? null
            : _navGroupsStack[^1];

        private readonly List<NavigatableBehaviour> _navigatables = new();

        [SerializeField]
        private bool _defaultGroup;
        [SerializeField]
        private bool _canBeCurrent = true;

        [Space]
        [SerializeField]
        private bool _addAllChildrenOnAwake;
        [SerializeField]
        private bool _selectFirst;

        public int Count => _navigatables.Count;

        public IReadOnlyList<NavigatableBehaviour> Navigatables => _navigatables;

        public int? SelectedIndex { get; private set; } = null;

        public NavigatableBehaviour SelectedBehaviour
        {
            get
            {
                if (SelectedIndex is not {} index || index < 0 || index >= _navigatables.Count)
                    return null;

                return _navigatables[index];
            }
        }

        public delegate void SelectionAction(NavigatableBehaviour selected, SelectionOrigin selectionOrigin);
        public event SelectionAction SelectionChanged;

        private void Awake()
        {
            if (_addAllChildrenOnAwake)
            {
                foreach (var navigatable in GetComponentsInChildren<NavigatableBehaviour>())
                {
                    _AddNavigatable(navigatable);
                }
            }
        }

        private void OnEnable()
        {
            if (_defaultGroup)
            {
                PushNavGroupToStack();
            }

            if (_selectFirst && SelectedBehaviour == null)
            {
                SelectFirst();
            }
        }

        private void OnDisable()
        {
            var wasCurrent = CurrentNavigationGroup == this;
            // Remove this navigation group from the stack
            _navGroupsStack.Remove(this);
            if (wasCurrent)
            {
                CurrentChanged?.Invoke();
            }
        }

        private void _AddNavigatable(NavigatableBehaviour navigatable)
        {
            InsertNavigatable(_navigatables.Count, navigatable);
        }

        public void InsertNavigatable(int index, NavigatableBehaviour navigatable)
        {
            if (_navigatables.Contains(navigatable))
                throw new InvalidOperationException($"Navigation group {this} already contains navigatable {navigatable}!");

            _navigatables.Insert(index, navigatable);
            if (SelectedIndex >= index)
            {
                SelectedIndex++;
            }

            navigatable.NavigationGroup = this;
            navigatable.SelectionStateChanged += OnSelectionStateChanged;
        }

        public void AddNavigatable(NavigatableBehaviour navigatable)
        {
            if (_addAllChildrenOnAwake)
            {
                YargLogger.LogFormatWarning("Navigation group {0} has 'Add All Children On Awake' enabled but is being added " +
                    "to manually! This is most likely an error and will result in duplicate entries, so it has been disabled.",
                    ToString());
                _addAllChildrenOnAwake = false;
            }

            _AddNavigatable(navigatable);
        }

        public void AddNavigatable(GameObject gameObj)
        {
            if (!gameObj.TryGetComponent<NavigatableBehaviour>(out var navigatable))
                return;

            AddNavigatable(navigatable);
        }

        public void RemoveNavigatable(NavigatableBehaviour navigatable)
        {
            if (SelectedBehaviour == navigatable && SelectedBehaviour != null)
            {
                SelectedBehaviour.SetSelected(false, SelectionOrigin.Programmatically);
            }

            navigatable.SelectionStateChanged -= OnSelectionStateChanged;
            int index = _navigatables.IndexOf(navigatable);
            if (index >= 0)
            {
                _navigatables.RemoveAt(index);
                if (SelectedIndex > index)
                {
                    SelectedIndex--;
                }
            }

            navigatable.NavigationGroup = null;
        }

        public void ClearNavigatables()
        {
            ClearSelection();
            foreach (var navigatable in _navigatables)
            {
                navigatable.SelectionStateChanged -= OnSelectionStateChanged;
                navigatable.NavigationGroup = null;
            }
            _navigatables.Clear();
        }

        public void RefreshNavigatables(IReadOnlyList<NavigatableBehaviour> controls)
        {
            if (HasSameControls(controls))
                return;

            var selected = SelectedBehaviour;
            ClearNavigatables();
            for (int i = 0; i < controls.Count; i++)
            {
                var control = controls[i];
                AddNavigatable(control);
                if (control == selected)
                    SelectAt(i, SelectionOrigin.Navigation);
            }
        }

        private bool HasSameControls(IReadOnlyList<NavigatableBehaviour> controls)
        {
            if (controls.Count != Count)
                return false;

            for (int i = 0; i < controls.Count; i++)
            {
                if (controls[i] != _navigatables[i])
                    return false;
            }

            return true;
        }

        public void SelectFirst(SelectionOrigin selectionOrigin = SelectionOrigin.Programmatically)
        {
            for (int i = 0; i < _navigatables.Count; i++)
            {
                if (_navigatables[i].gameObject.activeInHierarchy)
                {
                    SelectAt(i, selectionOrigin);
                    return;
                }
            }
        }

        public void SelectLast(SelectionOrigin selectionOrigin = SelectionOrigin.Programmatically)
        {
            for (int i = _navigatables.Count - 1; i >= 0; i--)
            {
                if (_navigatables[i].gameObject.activeInHierarchy)
                {
                    SelectAt(i, selectionOrigin);
                    return;
                }
            }
        }

        public void SelectNext(bool isHeld = false)
        {
            // Allows the user to quickly select an option without needing mouse.
            // This is a genuine navigation input, so scroll the selection into view.
            if (SelectedIndex is null)
            {
                SelectFirst(SelectionOrigin.Navigation);
                return;
            }

            if (SelectedIndex is not { } selected)
                return;

            // Search forward for the next active navigatable
            for (int i = selected + 1; i < _navigatables.Count; i++)
            {
                if (_navigatables[i].gameObject.activeInHierarchy)
                {
                    SelectAt(i, SelectionOrigin.Navigation);
                    return;
                }
            }

            // Wrap around if enabled. Pass Navigation so ScrollViewNavigationUpdater
            // scrolls the wrapped selection into view (it early-returns on other origins).
            if (!isHeld && SettingsManager.Settings.WrapAroundNavigation.Value)
            {
                SelectFirst(SelectionOrigin.Navigation);
            }
        }

        public void SelectPrevious(bool isHeld = false)
        {
            // Allows the user to quickly select an option without needing mouse.
            // This is a genuine navigation input, so scroll the selection into view.
            if (SelectedIndex is null)
            {
                SelectLast(SelectionOrigin.Navigation);
                return;
            }

            if (SelectedIndex is not { } selected)
                return;

            // Search backward for the previous active navigatable
            for (int i = selected - 1; i >= 0; i--)
            {
                if (_navigatables[i].gameObject.activeInHierarchy)
                {
                    SelectAt(i, SelectionOrigin.Navigation);
                    return;
                }
            }

            // Wrap around if enabled. Pass Navigation so ScrollViewNavigationUpdater
            // scrolls the wrapped selection into view (it early-returns on other origins).
            if (!isHeld && SettingsManager.Settings.WrapAroundNavigation.Value)
            {
                SelectLast(SelectionOrigin.Navigation);
            }
        }

        public void SelectAt(int? index, SelectionOrigin selectionOrigin = SelectionOrigin.Programmatically)
        {
            if (index == SelectedIndex || _navigatables.Count < 1)
                return;

            if (index < 0 || index >= _navigatables.Count)
                throw new ArgumentOutOfRangeException(nameof(index), index, $"Index must be between 0 and the count of navigatables ({_navigatables.Count})!");

            if (SelectedBehaviour != null)
                SelectedBehaviour.SetSelected(false, selectionOrigin);

            SelectedIndex = index;
            if (SelectedBehaviour != null)
                SelectedBehaviour.SetSelected(true, selectionOrigin);

            SelectionChanged?.Invoke(SelectedBehaviour, selectionOrigin);
        }

        private void OnSelectionStateChanged(NavigatableBehaviour navigatableBehaviour, bool selected,
            SelectionOrigin selectionOrigin)
        {
            int? index;
            if (selected)
            {
                if (SelectedBehaviour == navigatableBehaviour)
                    return;

                index = _navigatables.IndexOf(navigatableBehaviour);
                if (index < 0)
                {
                    // Can happen during tab rebuilds: an old button's onClick
                    // fires before the old navigatable is fully destroyed.
                    // Just ignore rather than crashing the EventSystem.
                    return;
                }
            }
            else
            {
                if (SelectedBehaviour != navigatableBehaviour)
                    return;

                index = null;
            }

            // Avoid a redundant runthrough of this code by deselecting the previous before
            // setting the index, so that the SelectedBehaviour != navigatableBehaviour check above happens
            var previousSelection = SelectedBehaviour;
            SelectedIndex = index;
            if (previousSelection != null)
                previousSelection.SetSelected(false, selectionOrigin);

            SelectionChanged?.Invoke(SelectedBehaviour, selectionOrigin);
            if (selected)
            {
                PushNavGroupToStack();
            }
        }

        public void ClearSelection()
        {
            var hadSelection = SelectedIndex.HasValue;
            SelectedIndex = null;
            foreach (var navigatable in _navigatables)
            {
                navigatable.SetSelected(false, SelectionOrigin.Programmatically);
            }

            if (hadSelection)
            {
                SelectionChanged?.Invoke(null, SelectionOrigin.Programmatically);
            }
        }

        public void ConfirmSelection()
        {
            if (SelectedBehaviour != null)
            {
                SelectedBehaviour.Confirm();
            }
        }

        public void Focus()
        {
            PushNavGroupToStack();
            if (SelectedBehaviour == null)
                SelectFirst(SelectionOrigin.Navigation);
        }

        public void PushNavGroupToStack()
        {
            if (_canBeCurrent && CurrentNavigationGroup != this)
            {
                _navGroupsStack.Remove(this);
                _navGroupsStack.Add(this);
                CurrentChanged?.Invoke();
            }
        }

        public void SelectLastNavGroup()
        {
            if (CurrentNavigationGroup != this)
            {
                return;
            }

            _navGroupsStack.RemoveAt(_navGroupsStack.Count - 1);
            ClearSelection();
            CurrentChanged?.Invoke();
        }

        public void RemoveNavGroupFromStack()
        {
            bool wasCurrent = CurrentNavigationGroup == this;
            _navGroupsStack.Remove(this);
            if (!wasCurrent)
            {
                return;
            }

            ClearSelection();
            CurrentChanged?.Invoke();
        }
    }
}
