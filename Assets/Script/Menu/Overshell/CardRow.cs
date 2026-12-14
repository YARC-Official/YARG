using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YARG.Menu.DifficultySelect;
using YARG.Menu.Navigation;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// One row shown in a <see cref="CardView"/>, used for selection, stepper editing, and layout fitting.
    /// </summary>
    internal sealed class CardRow
    {
        public readonly DifficultyItem Item;
        public readonly NavigatableBehaviour Navigatable;
        public readonly RectTransform Divider;
        public readonly RowControl Control;

        /// <summary>The item's preferred height when it was added, before any wrapping grew it.</summary>
        public readonly float BaseHeight;

        public readonly string FocusKey;
        public readonly bool WrapIfLong;
        public readonly VerticalLayoutGroup AvatarLayout;

        public readonly Texture2D AvatarTexture;

        /// <summary>A row showing a <see cref="DifficultyItem"/>, navigatable only when enabled.</summary>
        public CardRow(DifficultyItem item, bool enabled, RectTransform divider, RowControl control = null)
        {
            Item = item;
            Navigatable = enabled ? item.Button : null;
            Divider = divider;
            Control = control;
            BaseHeight = item.GetComponent<LayoutElement>().preferredHeight;
        }

        /// <summary>A button row that can be focused by key and may wrap onto a second line.</summary>
        public CardRow(DifficultyItem item, bool enabled, RectTransform divider, string focusKey, bool wrapIfLong)
            : this(item, enabled, divider)
        {
            FocusKey = focusKey;
            WrapIfLong = wrapIfLong;
        }

        /// <summary>A profile row, whose avatar is refit whenever the card resizes.</summary>
        public CardRow(DifficultyItem item, RectTransform divider, VerticalLayoutGroup avatarLayout,
            Texture2D avatarTexture)
            : this(item, enabled: true, divider)
        {
            AvatarLayout = avatarLayout;
            AvatarTexture = avatarTexture;
        }

        /// <summary>A row showing a toggle, which is always navigatable.</summary>
        public CardRow(ToggleControl toggle, RectTransform divider)
        {
            Navigatable = toggle.Toggle;
            Divider = divider;
            Control = toggle;
        }

        public bool IsStepper => Control is StepperControl;

        public static string FormatStepper(string value) => $"<noparse><</noparse>  {value}  <noparse>></noparse>";

        public void Step(int direction)
        {
            var stepper = (StepperControl) Control;
            stepper.Stepped(direction);
            Item.SetBody(FormatStepper(stepper.Value()));
        }

        public void StepFromClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            var rect = (RectTransform) Item.transform;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, eventData.position,
                eventData.pressEventCamera, out var point))
            {
                Step(point.x < rect.rect.center.x ? -1 : 1);
            }
        }
    }

    /// <summary>
    /// What a row edits in place: a toggle's on state, or a stepper's value.
    /// </summary>
    internal abstract class RowControl
    {
    }

    internal sealed class ToggleControl : RowControl
    {
        public readonly ModifierItem Toggle;
        public readonly Func<bool> IsOn;

        public ToggleControl(ModifierItem toggle, Func<bool> isOn)
        {
            Toggle = toggle;
            IsOn = isOn;
        }
    }

    internal sealed class StepperControl : RowControl
    {
        public readonly Func<string> Value;
        public readonly Action<int> Stepped;

        public StepperControl(Func<string> value, Action<int> stepped)
        {
            Value = value;
            Stepped = stepped;
        }
    }
}
