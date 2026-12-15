using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using YARG.Helpers.Extensions;
using YARG.Menu.Navigation;

namespace YARG.Menu.DifficultySelect
{
    public class DifficultyItem : MonoBehaviour
    {
        private const float MIN_SHRINK = 0.5f;
        private const float TINY_FONT_SIZE = 4f;

        [SerializeField]
        private TextMeshProUGUI _header;
        [SerializeField]
        private TextMeshProUGUI _body;

        [SerializeField]
        private CanvasGroup _canvasGroup;
        [SerializeField]
        private Image _avatar;

        private Color _defaultHeaderColor;
        private Color _defaultBodyColor;
        private TextFitDefaults _defaultHeaderFit;
        private TextFitDefaults _defaultBodyFit;
        private bool _defaultsCaptured;

        private struct TextFitDefaults
        {
            public float FontSizeMin;
            public TextWrappingModes WrappingMode;
            public TextOverflowModes OverflowMode;
            public bool AutoSizing;

            public static TextFitDefaults Capture(TextMeshProUGUI label) => new()
            {
                FontSizeMin = label.fontSizeMin,
                WrappingMode = label.textWrappingMode,
                OverflowMode = label.overflowMode,
                AutoSizing = label.enableAutoSizing,
            };

            public void Apply(TextMeshProUGUI label)
            {
                label.fontSizeMin = FontSizeMin;
                label.textWrappingMode = WrappingMode;
                label.overflowMode = OverflowMode;
                label.enableAutoSizing = AutoSizing;
            }
        }

        private void Awake()
        {
            CaptureDefaults();
        }

        [field: SerializeField]
        public NavigatableButton Button { get; private set; }

        public void Initialize(string header, string body, UnityAction action)
        {
            _header.gameObject.SetActive(true);
            _header.text = header;

            _body.text = body;
            Button.SetOnClickEvent(action);
        }

        public void Initialize(string body, UnityAction action)
        {
            _header.gameObject.SetActive(false);

            _body.text = body;
            Button.SetOnClickEvent(action);
        }

        /// <summary>
        /// Tints the header/body text, using the selected accent while selected.
        /// Each text's own alpha is preserved.
        /// </summary>
        public void SetAccentColors(Color textColor, Color selectedTextColor)
        {
            ApplyAccent(Button.Selected);

            Button.SelectionStateChanged += (_, selected, _) => ApplyAccent(selected);

            void ApplyAccent(bool selected)
            {
                var color = selected ? selectedTextColor : textColor;
                _header.color = color.WithAlpha(_header.color.a);
                _body.color = color.WithAlpha(_body.color.a);
            }
        }

        /// <summary>
        /// Shows the item as a non-interactive menu title: header text only, no
        /// body, no action. Used so a sub-menu identifies itself.
        /// </summary>
        public void InitializeAsTitle(string header)
        {
            // A title never joins the navigation group, so nothing ever
            // deselects it once the pointer selects it. Keep the pointer away
            // from it entirely; the row is a label, not a button.
            Button.SelectOnHover = false;
            _canvasGroup.interactable = false;
            _canvasGroup.blocksRaycasts = false;

            _header.gameObject.SetActive(true);
            _header.text = header;
            _body.gameObject.SetActive(false);
        }

        /// <summary>
        /// Dims the item and disables interaction (used to show a fixed, non-editable choice).
        /// </summary>
        public void SetInteractable(bool interactable)
        {
            _canvasGroup.alpha = interactable ? 1f : 0.3f;
            _canvasGroup.interactable = interactable;
            _canvasGroup.blocksRaycasts = interactable;
        }

        public void SetTextColor(Color color)
        {
            _header.color = color;
            _body.color = color;
        }

        public void UseCompactText(float fontSize)
        {
            UseCompactText(fontSize, fontSize);
        }

        public void UseCompactText(float headerSize, float bodySize)
        {
            ShrinkToFit(_header, headerSize);
            ShrinkToFit(_body, bodySize);
        }

        public void SetBody(string body)
        {
            _body.text = body;
        }

        public void SetBodyColor(Color? color)
        {
            CaptureDefaults();
            _body.color = color ?? _defaultBodyColor;
        }

        public void ResetColors()
        {
            CaptureDefaults();
            _header.color = _defaultHeaderColor;
            _body.color = _defaultBodyColor;
        }

        public void ResetTextFit()
        {
            CaptureDefaults();
            _defaultHeaderFit.Apply(_header);
            _defaultBodyFit.Apply(_body);
        }


        public bool IsSingleLine => MainLabel.textWrappingMode == TextWrappingModes.NoWrap;

        private TextMeshProUGUI MainLabel => _body.gameObject.activeSelf ? _body : _header;

        public bool WrapIfLong()
        {
            var label = MainLabel;
            float width = label.rectTransform.rect.width;
            float oneLineWidth = label.GetPreferredValues(label.text, float.PositiveInfinity, float.PositiveInfinity).x;
            bool wrap = width > 0f && oneLineWidth > width;
            label.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
            return wrap;
        }

        public void AllowTinyText()
        {
            _header.fontSizeMin = TINY_FONT_SIZE;
            _body.fontSizeMin = TINY_FONT_SIZE;
        }

        public void UseWrappedText()
        {
            _header.fontSizeMin = TINY_FONT_SIZE;
            _header.textWrappingMode = TextWrappingModes.Normal;
            _header.overflowMode = TextOverflowModes.Overflow;
        }

        public void SetAvatar(Sprite sprite, bool flipped)
        {
            _avatar.sprite = sprite;
            _avatar.rectTransform.localScale = new Vector3(1f, flipped ? -1f : 1f, 1f);
        }

        public void FitAvatar(float rowHeight, float size, float margin)
        {
            var rect = (RectTransform) _avatar.rectTransform.parent;
            rect.sizeDelta = new Vector2(rect.sizeDelta.x, size - rowHeight);
            rect.anchoredPosition = new Vector2(margin, rect.anchoredPosition.y);
            AllowTinyText();
        }

        private void CaptureDefaults()
        {
            if (_defaultsCaptured || _header == null || _body == null)
            {
                return;
            }

            _defaultsCaptured = true;
            _defaultHeaderColor = _header.color;
            _defaultBodyColor = _body.color;
            _defaultHeaderFit = TextFitDefaults.Capture(_header);
            _defaultBodyFit = TextFitDefaults.Capture(_body);
        }

        private static void ShrinkToFit(TextMeshProUGUI label, float fontSize)
        {
            label.fontSize = fontSize;
            label.fontSizeMax = fontSize;
            label.fontSizeMin = fontSize * MIN_SHRINK;
            label.enableAutoSizing = true;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
        }
    }
}