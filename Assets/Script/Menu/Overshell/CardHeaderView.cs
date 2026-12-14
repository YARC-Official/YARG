using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Game;
using YARG.Core.IO;
using YARG.Gameplay.HUD;
using YARG.Helpers.Extensions;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Renders a card's header: the heading text and either the profile's avatar or its instrument icon, sized to the
    /// card's width.
    /// </summary>
    internal sealed class CardHeaderView
    {
        private const float ICON_SIZE = 38f;
        private const float HEADER_MARGIN = 40f;
        private const float HEADER_SPACING = 10f;
        private const float ICON_MIN_CARD_WIDTH = 110f;

        private readonly HorizontalLayoutGroup _headerLayout;
        private readonly TextMeshProUGUI _heading;
        private readonly Image _icon;
        private readonly LayoutElement _iconLayout;
        private readonly GameObject _avatarMask;
        private readonly Image _avatar;
        private readonly CardActivityView _activity;
        private readonly PlayerCardHeader _playerHeader;
        private readonly Color _headingColor;

        private bool _hasHeaderImageToShow;
        private HeaderAvatar _headerAvatar;

        public CardHeaderView(HorizontalLayoutGroup headerLayout, TextMeshProUGUI heading, Image icon,
            LayoutElement iconLayout, GameObject avatarMask, Image avatar, CardActivityView activity)
        {
            _headerLayout = headerLayout;
            _heading = heading;
            _icon = icon;
            _iconLayout = iconLayout;
            _avatarMask = avatarMask;
            _avatar = avatar;
            _activity = activity;
            _playerHeader = new PlayerCardHeader(heading, icon);
            _headingColor = heading.color;
        }

        public void Show(string text, YargProfile profile, bool isReady, float width)
        {
            if (profile != null)
            {
                ShowProfileImage(profile);
                text = profile.Name;
            }

            _heading.text = text;
            bool isReadyProfile = profile != null && isReady;
            var headingColor = isReadyProfile ? CardPresenter.READY_COLOR : _headingColor;
            _activity.SetNameColor(headingColor);
            _heading.gameObject.SetActive(!string.IsNullOrEmpty(text));
            _hasHeaderImageToShow = profile != null && (_icon.sprite != null || _headerAvatar != null);
            Fit(width);
        }

        public void Fit(float width)
        {
            _icon.gameObject.SetActive(_hasHeaderImageToShow && width >= ICON_MIN_CARD_WIDTH);

            float iconScale = Mathf.Clamp01(width * CardPresenter.AVATAR_WIDTH_SHARE / ICON_SIZE);
            float iconSize = ICON_SIZE * iconScale;
            _iconLayout.minWidth = iconSize;
            _iconLayout.minHeight = iconSize;
            _iconLayout.preferredWidth = iconSize;
            _iconLayout.preferredHeight = iconSize;
            _icon.rectTransform.sizeDelta = new Vector2(iconSize, iconSize);

            float spacingScale = iconScale * iconScale;
            _headerLayout.spacing = HEADER_SPACING * spacingScale;
            _playerHeader.Fit(width, HEADER_MARGIN * spacingScale);
        }

        public void Release()
        {
            _playerHeader.ReleaseIcon();
            ReleaseHeaderAvatar();
        }

        private void ShowProfileImage(YargProfile profile)
        {
            var avatar = profile.Avatar;
            bool profileHasAvatar = HasValidAvatar(profile);
            if (!profileHasAvatar)
            {
                ReleaseHeaderAvatar();
                _avatarMask.SetActive(false);
                _icon.enabled = true;
                string mode = profile.GameMode.ToResourceName();
                _playerHeader.SetIcon(mode == null ? null : $"InstrumentIcons[{mode}]");
                return;
            }

            if (avatar != _headerAvatar?.Source)
            {
                ReleaseHeaderAvatar();
                _headerAvatar = new HeaderAvatar(avatar, CreateSquareSprite(avatar.LoadTexture(false)));
            }

            _playerHeader.ReleaseIcon();
            _icon.enabled = false;
            _avatar.sprite = _headerAvatar.Sprite;
            _avatarMask.SetActive(true);
        }

        private void ReleaseHeaderAvatar()
        {
            if (_headerAvatar == null)
            {
                return;
            }

            _avatar.sprite = null;
            Object.Destroy(_headerAvatar.Sprite.texture);
            Object.Destroy(_headerAvatar.Sprite);
            _headerAvatar = null;
        }

        /// <summary>The profile image shown in the header and the sprite this card made from it.</summary>
        private sealed class HeaderAvatar
        {
            public readonly YARGImage Source;
            public readonly Sprite Sprite;

            public HeaderAvatar(YARGImage source, Sprite sprite)
            {
                Source = source;
                Sprite = sprite;
            }
        }

        internal static bool HasValidAvatar(YargProfile profile) =>
            profile.Avatar != null && profile.Avatar.IsValid;

        internal static Sprite CreateSquareSprite(Texture2D texture)
        {
            float side = Mathf.Min(texture.width, texture.height);
            var square = new Rect((texture.width - side) / 2f, (texture.height - side) / 2f, side, side);
            return Sprite.Create(texture, square, new Vector2(0.5f, 0.5f));
        }
    }
}
