using System;
using DG.Tweening;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YARG.Menu.DifficultySelect;
using YARG.Menu.Navigation;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// One rendered row: a plain holder over the shared item or toggle component on a pooled row
    /// view, used for selection, stepper editing, and layout fitting. The card view creates it,
    /// binds a shown row to it, and returns it to the pools when the screen rebuilds.
    /// </summary>
    internal sealed class RowView
    {
        private bool _relaySubscribed;

        public RowView(GameObject root)
        {
            Root = root;
            Item = root.GetComponent<DifficultyItem>();
            Toggle = root.GetComponent<ModifierItem>();
            MeterFill = root.GetComponent<LevelFill>();
            Relay = root.GetComponent<PointerClickRelay>();
            var dividerTransform = root.transform.Find("Divider");
            Divider = dividerTransform as RectTransform;
        }

        public GameObject Root { get; }
        public DifficultyItem Item { get; }
        public ModifierItem Toggle { get; }
        public LevelFill MeterFill { get; }
        public PointerClickRelay Relay { get; }
        public RectTransform Divider { get; internal set; }
        public RowKind Kind { get; internal set; }
        public ShownRow Shown { get; private set; }
        public RowKey? RowKey => Shown?.Key;
        public bool IsStepper => Shown != null && Shown.Kind == RowKind.Stepper;
        public float BaseHeight { get; private set; }
        public bool WrapIfLong { get; private set; }
        public VerticalLayoutGroup AvatarLayout { get; internal set; }
        public Texture2D AvatarTexture { get; internal set; }
        public Sprite AvatarSprite { get; internal set; }
        public Func<string> StepperValueText { get; internal set; }

        public NavigatableBehaviour Navigatable =>
            Toggle != null
                ? Toggle
                : (Item != null && Shown != null && Shown.IsEnabled ? Item.Button : null);

        public event Action<RowView, int> PickRequested;
        public event Action<RowView> HoverEntered;

        public static string FormatStepper(string value) =>
            $"<noparse><</noparse>  {value}  <noparse>></noparse>";

        public void BindRow(ShownRow row, float cardWidth)
        {
            Shown = row;
            Kind = row.Kind;
            var layout = Root.GetComponent<LayoutElement>();
            BaseHeight = layout != null ? layout.preferredHeight : -1f;
            WrapIfLong = row.WrapIfLong && Item != null && Item.IsSingleLine;
            _ = cardWidth;
        }

        public void SetEditing(bool editing)
        {
            if (Item != null)
            {
                Item.SetBodyColor(editing ? CardView.READY_COLOR : null);
            }
        }

        public void SetMeterLevel(float level) => MeterFill?.SetLevel(level);

        public void Step(int direction)
        {
            if (!IsStepper || Item == null)
            {
                return;
            }

            Item.SetBody(FormatStepper(StepperValueText()));
            PickRequested?.Invoke(
                arg1: this,
                arg2: direction);
        }

        public void StepFromClick(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            var rect = (RectTransform) Item.transform;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(
                rect,
                eventData.position,
                eventData.pressEventCamera,
                out var point))
            {
                Step(point.x < rect.rect.center.x ? -1 : 1);
            }
        }

        public void PointerDown() => PickRequested?.Invoke(
            arg1: this,
            arg2: 0);

        public void PointerEnter() => HoverEntered?.Invoke(this);

        public void SubscribeRelay()
        {
            if (Relay != null && !_relaySubscribed)
            {
                Relay.Clicked += StepFromClick;
                _relaySubscribed = true;
            }
        }

        public void ReturnToPool(RowPools pools)
        {
            UnsubscribeRelay();
            pools.Return(this);
        }

        public void KillTweens() => Root.transform.DOKill();

        internal void ResetForPool()
        {
            KillTweens();
            if (Item != null)
            {
                Item.ResetColors();
                Item.ResetTextFit();
            }

            MeterFill?.SetLevel(0f);

            var layout = Root.GetComponent<LayoutElement>();
            if (layout != null)
            {
                layout.preferredHeight = -1f;
            }

            Shown = null;
            StepperValueText = null;
            AvatarLayout = null;
            AvatarTexture = null;
            AvatarSprite = null;
        }

        private void UnsubscribeRelay()
        {
            if (Relay != null && _relaySubscribed)
            {
                Relay.Clicked -= StepFromClick;
                _relaySubscribed = false;
            }
        }
    }
}
