using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using YARG.Menu.Navigation;

namespace YARG.Menu.DifficultySelect
{
    public class ModifierItem : NavigatableBehaviour
    {
        [SerializeField]
        private TextMeshProUGUI _title;
        [SerializeField]
        private GameObject _checkedToggle;

        private bool _active;
        public bool Active
        {
            get => _active;
            set
            {
                _active = value;
                _checkedToggle.SetActive(_active);
            }
        }

        private Action<bool> _activeChangedCallback;
        private bool _isTitleCentered;
        private bool _centeredOnRow;
        private bool _hasCenteredOnRowDecision;

        private const float TITLE_FONT_SIZE_MIN = 4f;
        private const float SWITCH_WIDTH = 75f;
        private const float SWITCH_MARGIN = 25f;
        private const float SWITCH_WIDTH_SHARE = 0.3f;
        private const float TITLE_MARGIN = 25f;
        private const float TITLE_GAP = 8f;
        private const string UNCHECKED_NAME = "Unchecked";

        public void Initialize(string title, bool active, Action<bool> activeChangedCallback)
        {
            _title.text = title;
            _title.fontSizeMax = _title.fontSize;
            _title.fontSizeMin = TITLE_FONT_SIZE_MIN;
            _title.enableAutoSizing = true;
            _activeChangedCallback = activeChangedCallback;

            Active = active;
            FitToWidth();
        }

        /// <summary>
        /// Centers the title across the whole row while the switch stays on the right.
        /// </summary>
        public void CenterTitle()
        {
            _isTitleCentered = true;
            _hasCenteredOnRowDecision = false;
            _title.horizontalAlignment = HorizontalAlignmentOptions.Center;
            FitToWidth();
        }

        public bool FitsCenteredOnRow()
        {
            float width = ((RectTransform) transform).rect.width;
            if (width <= 0f)
            {
                return false;
            }

            float switchInset = (SWITCH_MARGIN + SWITCH_WIDTH + TITLE_GAP) * GetScale(width);
            return CanCenterOnRow(width, switchInset);
        }

        public void SetCenteredOnRow(bool centeredOnRow)
        {
            _centeredOnRow = centeredOnRow;
            _hasCenteredOnRowDecision = true;
            FitToWidth();
        }

        private void OnRectTransformDimensionsChange()
        {
            FitToWidth();
        }

        private void FitToWidth()
        {
            if (_title == null)
            {
                return;
            }

            float width = ((RectTransform) transform).rect.width;
            if (width <= 0f)
            {
                return;
            }

            float scale = GetScale(width);
            FitSwitch((RectTransform) _checkedToggle.transform, scale);
            if (transform.Find(UNCHECKED_NAME) is RectTransform uncheckedToggle)
            {
                FitSwitch(uncheckedToggle, scale);
            }

            float rightInset = (SWITCH_MARGIN + SWITCH_WIDTH + TITLE_GAP) * scale;
            float leftInset = TITLE_MARGIN * scale;

            if (_isTitleCentered && IsCenteredOnRow(width, rightInset))
            {
                leftInset = rightInset;
            }

            var title = _title.rectTransform;
            title.offsetMin = new Vector2(leftInset, title.offsetMin.y);
            title.offsetMax = new Vector2(-rightInset, title.offsetMax.y);
        }

        private bool IsCenteredOnRow(float rowWidth, float switchInset)
        {
            return _hasCenteredOnRowDecision
                ? _centeredOnRow
                : CanCenterOnRow(rowWidth, switchInset);
        }

        private static float GetScale(float width)
        {
            return Mathf.Min(1f, width * SWITCH_WIDTH_SHARE / SWITCH_WIDTH);
        }

        private bool CanCenterOnRow(float rowWidth, float switchInset)
        {
            if (!_isTitleCentered)
            {
                return false;
            }

            float centeredWidth = rowWidth - 2f * switchInset;
            float unbounded = float.PositiveInfinity;
            float titleWidth = _title.GetPreferredValues(_title.text, unbounded, unbounded).x;
            if (_title.fontSize > 0f)
            {
                titleWidth *= _title.fontSizeMax / _title.fontSize;
            }

            return titleWidth <= centeredWidth;
        }

        private static void FitSwitch(RectTransform toggle, float scale)
        {
            toggle.localScale = new Vector3(scale, scale, 1f);
            toggle.anchoredPosition = new Vector2(-SWITCH_MARGIN * scale, toggle.anchoredPosition.y);
        }

        public override void OnPointerDown(PointerEventData eventData)
        {
            base.OnPointerDown(eventData);
            Confirm();
        }

        public override void Confirm()
        {
            base.Confirm();

            Active = !Active;

            _activeChangedCallback?.Invoke(Active);
        }
    }
}