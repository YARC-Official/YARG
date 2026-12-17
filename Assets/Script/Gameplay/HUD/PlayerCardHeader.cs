using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;

namespace YARG.Gameplay.HUD
{
    /// <summary>
    /// Drives a player card's heading row: loads the instrument icon and shrinks the name to fit beside it.
    /// </summary>
    public sealed class PlayerCardHeader
    {
        private const float MARGIN = 40f;

        private readonly TextMeshProUGUI       _heading;
        private readonly LayoutElement         _headingLayout;
        private readonly Image                 _icon;
        private readonly LayoutElement         _iconLayout;
        private readonly HorizontalLayoutGroup _layout;

        private AsyncOperationHandle<Sprite> _iconHandle;
        private string                       _iconKey;

        /// <summary>
        /// Wraps the heading text and icon. The heading needs a <see cref="LayoutElement"/>.
        /// </summary>
        public PlayerCardHeader(TextMeshProUGUI heading, Image icon)
        {
            _heading = heading;
            _headingLayout = heading.GetComponent<LayoutElement>();
            _icon = icon;
            _iconLayout = icon.GetComponent<LayoutElement>();
            _layout = heading.GetComponentInParent<HorizontalLayoutGroup>(true);
        }

        /// <summary>
        /// Loads the Addressable sprite for <paramref name="key"/> into the icon, or clears it when null.
        /// </summary>
        public void SetIcon(string key)
        {
            if (key == _iconKey)
            {
                return;
            }

            ReleaseIcon();
            _iconKey = key;
            if (key is null)
            {
                return;
            }

            _iconHandle = Addressables.LoadAssetAsync<Sprite>(key);
            _icon.sprite = _iconHandle.WaitForCompletion();
        }

        /// <summary>
        /// Clears the icon and releases its Addressable sprite.
        /// </summary>
        public void ReleaseIcon()
        {
            if (_icon != null)
            {
                _icon.sprite = null;
            }

            _iconKey = null;
            if (_iconHandle.IsValid())
            {
                Addressables.Release(_iconHandle);
            }
        }

        /// <summary>
        /// Sizes the heading to the card width, letting the name shrink only when it would not fit.
        /// </summary>
        public void Fit(float cardWidth, float margin = MARGIN)
        {
            if (cardWidth <= 0f)
            {
                return;
            }

            float maxWidth = cardWidth - margin;
            if (_icon.gameObject.activeSelf)
            {
                maxWidth -= GetIconWidth() + GetSpacing();
            }

            _heading.enableAutoSizing = false;
            _heading.fontSize = _heading.fontSizeMax;

            float preferred = _heading.preferredWidth;
            _headingLayout.preferredWidth = Mathf.Min(preferred, maxWidth);
            _heading.enableAutoSizing = preferred > maxWidth;
        }

        private float GetIconWidth()
        {
            bool hasLayoutWidth = _iconLayout != null && _iconLayout.preferredWidth > 0f;
            return hasLayoutWidth ? _iconLayout.preferredWidth : _icon.rectTransform.sizeDelta.x;
        }

        private float GetSpacing()
        {
            return _layout != null ? _layout.spacing : 0f;
        }
    }
}
