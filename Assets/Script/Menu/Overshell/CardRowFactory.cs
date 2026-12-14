using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Game;
using YARG.Helpers.Extensions;
using YARG.Menu.DifficultySelect;
using YARG.Menu.Navigation;
using Object = UnityEngine.Object;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Creates the rows one card screen is built from: labels, buttons in each prefab style, toggles, steppers and
    /// profile rows with avatars. Rows are appended to the view's row list in creation order.
    /// </summary>
    internal sealed class CardRowFactory
    {
        private const string DIVIDER_NAME = "Divider";
        private const float SMALL_FONT_SIZE = 20f;

        private readonly Transform _rowsParent;
        private readonly NavigationGroup _nav;
        private readonly List<CardRow> _rows;
        private readonly RectTransform _cardRoot;

        private readonly DifficultyItem _itemPrefab;
        private readonly DifficultyItem _smallPrefab;
        private readonly DifficultyItem _readyPrefab;
        private readonly DifficultyItem _profilePrefab;
        private readonly DifficultyItem _instrumentPrefab;
        private readonly DifficultyItem _stepperPrefab;
        private readonly DifficultyItem _meterPrefab;
        private readonly ModifierItem _modifierPrefab;

        private readonly Sprite _profileGenericSprite;
        private readonly Sprite _profileBotSprite;

        public CardRowFactory(Transform rowsParent, NavigationGroup nav, List<CardRow> rows, RectTransform cardRoot,
            DifficultyItem itemPrefab, DifficultyItem smallPrefab, DifficultyItem readyPrefab,
            DifficultyItem profilePrefab, DifficultyItem instrumentPrefab, DifficultyItem stepperPrefab,
            DifficultyItem meterPrefab, ModifierItem modifierPrefab, Sprite profileGenericSprite, Sprite profileBotSprite)
        {
            _rowsParent = rowsParent;
            _nav = nav;
            _rows = rows;
            _cardRoot = cardRoot;
            _itemPrefab = itemPrefab;
            _smallPrefab = smallPrefab;
            _readyPrefab = readyPrefab;
            _profilePrefab = profilePrefab;
            _instrumentPrefab = instrumentPrefab;
            _stepperPrefab = stepperPrefab;
            _meterPrefab = meterPrefab;
            _modifierPrefab = modifierPrefab;
            _profileGenericSprite = profileGenericSprite;
            _profileBotSprite = profileBotSprite;
        }

        private float Width => _cardRoot.rect.width;

        public void AddLabel(string text, Color? textColor = null, bool wrapText = false, float? height = null)
        {
            var label = Object.Instantiate(_itemPrefab, _rowsParent);
            label.InitializeAsTitle(text);
            label.UseCompactText(SMALL_FONT_SIZE);
            if (textColor.HasValue)
            {
                label.SetTextColor(textColor.Value);
            }

            if (wrapText)
            {
                label.UseWrappedText();
            }

            if (height.HasValue)
            {
                label.GetComponent<LayoutElement>().preferredHeight = height.Value;
            }

            _rows.Add(new ItemCardRow(label, key: null, enabled: false, FindDivider(label.transform)));
        }

        public void AddToggle(RowKey key, string label, Func<bool> isOn, Action<bool> toggled)
        {
            var toggle = Object.Instantiate(_modifierPrefab, _rowsParent);
            toggle.Initialize(label, isOn(), on =>
            {
                toggled(on);
                CardLayout.RefreshToggles(_rows);
            });
            toggle.CenterTitle();
            _nav.AddNavigatable(toggle);

            _rows.Add(new ToggleCardRow(toggle, key, FindDivider(toggle.transform), isOn));
        }

        public ItemCardRow AddButton(RowKey key, string body, Action picked, bool enabled = true) =>
            BuildButton(_itemPrefab, key, body, picked, enabled);

        public ItemCardRow AddTallButton(RowKey key, string body, Action picked, float height, bool enabled = true) =>
            BuildButton(_itemPrefab, key, body, picked, enabled, height: height);

        public ItemCardRow AddWrappingButton(RowKey key, string body, Action picked, string header = null) =>
            BuildButton(_itemPrefab, key, body, picked, enabled: true, wrapIfLong: true, header: header);

        public ItemCardRow AddScreenLinkButton(RowKey key, string body, Action picked, bool enabled = true,
            float? height = null, bool wrapIfLong = false, string header = null, Color? bodyColor = null) =>
            BuildButton(_itemPrefab, key, body, picked, enabled, height, wrapIfLong, header, bodyColor);

        public ItemCardRow AddSmallButton(RowKey key, string body, Action picked) =>
            BuildButton(_smallPrefab, key, body, picked, enabled: true);

        public ItemCardRow AddReadyButton(string body, Action picked) =>
            BuildButton(_readyPrefab, RowId.Ready, body, picked, enabled: true);

        public ItemCardRow AddInstrumentButton(RowKey key, string body, Action picked, bool enabled, float? height,
            bool wrapIfLong, string header, Color? bodyColor) =>
            BuildButton(_instrumentPrefab, key, body, picked, enabled, height, wrapIfLong, header, bodyColor);

        public ItemCardRow AddMeterButton(RowKey key, string body, Action picked) =>
            BuildButton(_meterPrefab, key, body, picked, enabled: true, wrapIfLong: true);

        public ItemCardRow AddProfileButton(YargProfile profile, Action picked)
        {
            var key = new RowKey(RowId.Profile, profile);
            var item = CreateItem(_profilePrefab, header: null, profile.Name, picked);
            EnableItem(item, enabled: true);

            var texture = CardHeaderView.HasValidAvatar(profile) ? profile.Avatar.LoadTexture(false) : null;
            var avatarSprite = texture != null ? CardHeaderView.CreateSquareSprite(texture) : null;
            var avatarLayout = item.GetComponent<VerticalLayoutGroup>();
            var row = Track(new ItemCardRow(
                item: item,
                key: key,
                divider: FindDivider(item.transform),
                avatarLayout: avatarLayout,
                avatarTexture: texture,
                avatarSprite: avatarSprite));
            if (avatarSprite != null)
            {
                item.SetAvatar(avatarSprite, flipped: true);
            }
            else
            {
                item.SetAvatar(profile.IsBot ? _profileBotSprite : _profileGenericSprite, flipped: false);
            }

            CardLayout.FitAvatar(row, Width);
            return row;
        }

        public void AddStepper(RowKey key, string header, Func<string> value, Action<int> stepped)
        {
            var item = CreateItem(_stepperPrefab, header, CardRow.FormatStepper(value()), picked: null);
            EnableItem(item, enabled: true);
            var row = Track(new ItemCardRow(item, key, enabled: true, FindDivider(item.transform),
                new StepperControl(value, stepped)));
            row.Item.AllowTinyText();
            row.Item.GetComponent<PointerClickRelay>().Clicked += row.StepFromClick;
        }

        private ItemCardRow BuildButton(DifficultyItem prefab, RowKey key, string body, Action picked, bool enabled,
            float? height = null, bool wrapIfLong = false, string header = null, Color? bodyColor = null)
        {
            var item = CreateItem(prefab, header, body, picked);
            if (height.HasValue)
            {
                item.GetComponent<LayoutElement>().preferredHeight = height.Value;
            }

            EnableItem(item, enabled);
            if (bodyColor.HasValue)
            {
                item.SetBodyColor(bodyColor.Value);
            }

            return Track(new ItemCardRow(item, key, enabled, FindDivider(item.transform), wrapIfLong: wrapIfLong));
        }

        private DifficultyItem CreateItem(DifficultyItem prefab, string header, string body, Action picked)
        {
            var item = Object.Instantiate(prefab, _rowsParent);
            if (header == null)
            {
                item.Initialize(body, () => picked?.Invoke());
            }
            else
            {
                item.Initialize(header, body, () => picked?.Invoke());
                item.UseCompactText(CardPresenter.LABEL_FONT_SIZE, CardPresenter.VALUE_FONT_SIZE);
            }

            return item;
        }

        private void EnableItem(DifficultyItem item, bool enabled)
        {
            item.SetInteractable(enabled);
            if (enabled)
            {
                _nav.AddNavigatable(item.Button);
            }
        }

        private TRow Track<TRow>(TRow row)
            where TRow : CardRow
        {
            _rows.Add(row);
            return row;
        }

        private RectTransform FindDivider(Transform root)
        {
            bool isFirstRow = _rows.Count == 0;
            return isFirstRow ? null : (RectTransform) root.Find(DIVIDER_NAME);
        }
    }
}
