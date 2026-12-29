using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.Navigation
{
    internal static class ControlNavigation
    {
        public static void AddButtons(this NavigationGroup group, GameObject root, bool interactableOnly)
        {
            foreach (var button in root.GetComponentsInChildren<Button>())
            {
                if (interactableOnly && !button.IsInteractable())
                    continue;

                group.AddNavigatable(ForButton(button, interactableOnly));
            }
        }

        public static RuntimeNavigatable ForButton(Button button, bool interactableOnly)
        {
            if (button.TryGetComponent<RuntimeNavigatable>(out var existing))
                return existing;

            return RuntimeNavigatable.Attach(
                go: button.gameObject,
                confirm: () =>
                {
                    if (!interactableOnly || CanConfirm(button))
                        button.onClick.Invoke();
                });
        }

        public static RuntimeNavigatable ForDropdown(TMP_Dropdown dropdown)
        {
            if (dropdown.TryGetComponent<RuntimeNavigatable>(out var existing))
                return existing;

            return RuntimeNavigatable.Attach(
                go: dropdown.gameObject,
                confirm: () =>
                {
                    if (CanConfirm(dropdown))
                        RuntimeNavigatable.OpenDropdownList(dropdown);
                });
        }

        public static RuntimeNavigatable ForDropdownRow(GameObject row) =>
            RuntimeNavigatable.Attach(
                go: row,
                confirm: () => RuntimeNavigatable.OpenDropdownList(row.GetComponentInChildren<TMP_Dropdown>()));

        public static RuntimeNavigatable ForControl(Selectable control, Action<TMP_InputField> edit)
        {
            if (control is Button button)
                return ForButton(button, interactableOnly: true);

            if (control is TMP_Dropdown dropdown)
                return ForDropdown(dropdown);

            if (control is not Toggle and not TMP_InputField { readOnly: false })
                return null;

            if (control.TryGetComponent<RuntimeNavigatable>(out var existing))
                return existing;

            var navigation = control.gameObject.AddComponent<RuntimeNavigatable>();
            var outline = RuntimeNavigatable.CreateSelectionOutline(
                parent: control.transform,
                color: new Color(0f, 0.8f, 1f));
            navigation.SelectionVisual = outline.SetActive;
            navigation.ConfirmCallback = () =>
            {
                if (!CanConfirm(control))
                    return;

                if (control is Toggle toggle)
                    toggle.isOn = !toggle.isOn;
                else
                    edit((TMP_InputField) control);
            };
            return navigation;
        }

        private static bool CanConfirm(Selectable control) => control.isActiveAndEnabled && control.IsInteractable();
    }
}
