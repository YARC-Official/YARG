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
    /// Renders the rows one card screen is built from: labels, buttons in each prefab style, toggles, steppers and
    /// profile rows with avatars. Rows are appended to the view's row list in creation order. Picking a rendered
    /// row raises <see cref="RowPicked"/> with the row's action; the factory itself never decides anything.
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

        public event Action<RowAction> RowPicked;

        internal StripPresenter PoolOwner { get; set; }

        public void ReturnAllRows()
        {
            foreach (var row in _rows)
            {
                if (row is ItemCardRow itemRow && itemRow.IsStepper)
                {
                    itemRow.Item.GetComponent<PointerClickRelay>().Clicked -= itemRow.StepFromClick;
                }

                var root = row.RootTransform.gameObject;
                if (PoolOwner == null)
                {
                    Object.Destroy(root);
                }
                else
                {
                    PoolOwner.ReturnRowView(root, row.Kind);
                }
            }

            _rows.Clear();
        }

        private float Width => _cardRoot.rect.width;

        public CardRow Render(RowInfo info)
        {
            return info.Kind switch
            {
                RowKind.Label       => RenderLabel(info),
                RowKind.Toggle      => RenderToggle(info),
                RowKind.ReadyButton => RenderButton(_readyPrefab, info),
                RowKind.SmallButton => RenderSmallButton(info),
                RowKind.Instrument  => RenderButton(_instrumentPrefab, info),
                RowKind.Profile     => RenderProfile(info),
                RowKind.Stepper     => RenderStepper(info),
                _                   => RenderButton(_itemPrefab, info),
            };
        }

        private CardRow RenderLabel(RowInfo info)
        {
            var label = RentItem(_itemPrefab, RowKind.Label);
            label.InitializeAsTitle(info.Body);
            label.UseCompactText(SMALL_FONT_SIZE);
            if (info.BodyColor.HasValue)
            {
                label.SetTextColor(info.BodyColor.Value);
            }

            if (info.WrapIfLong)
            {
                label.UseWrappedText();
            }

            if (info.BaseHeight.HasValue)
            {
                label.GetComponent<LayoutElement>().preferredHeight = info.BaseHeight.Value;
            }

            return Track(new ItemCardRow(label, key: null, enabled: false, FindDivider(label.transform)), info);
        }

        private CardRow RenderToggle(RowInfo info)
        {
            var toggle = RentItem(_modifierPrefab, RowKind.Toggle);
            toggle.Initialize(
                title: info.Body,
                active: info.ToggleOn,
                activeChangedCallback: on => RaisePicked(info, toggleOn: on));
            toggle.CenterTitle();
            _nav.AddNavigatable(toggle);

            return Track(new ToggleCardRow(toggle, info.Key.Value, FindDivider(toggle.transform),
                () => info.ToggleOn), info);
        }

        private ItemCardRow RenderSmallButton(RowInfo info)
        {
            var row = RenderButton(_smallPrefab, info);
            if (info.AccentColor.HasValue)
            {
                row.Item.SetAccentColors(
                    textColor: info.AccentColor.Value,
                    selectedTextColor: info.SelectedAccentColor ?? Color.white);
            }

            return row;
        }

        private ItemCardRow RenderProfile(RowInfo info)
        {
            var profile = info.Action.Profile;
            var item = CreateItemForInfo(_profilePrefab, info);
            EnableItem(item, enabled: true);

            var texture = CardHeaderView.HasValidAvatar(profile) ? profile.Avatar.LoadTexture(false) : null;
            var avatarSprite = texture != null ? CardHeaderView.CreateSquareSprite(texture) : null;
            var avatarLayout = item.GetComponent<VerticalLayoutGroup>();
            var row = Track(new ItemCardRow(
                item: item,
                key: info.Key.Value,
                divider: FindDivider(item.transform),
                avatarLayout: avatarLayout,
                avatarTexture: texture,
                avatarSprite: avatarSprite), info);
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

        private ItemCardRow RenderStepper(RowInfo info)
        {
            var item = CreateItem(
                prefab: _stepperPrefab,
                kind: RowKind.Stepper,
                header: info.Header,
                body: CardRow.FormatStepper(info.StepperText),
                picked: null);
            EnableItem(item, enabled: true);
            var row = Track(new ItemCardRow(
                item,
                info.Key,
                enabled: true,
                FindDivider(item.transform),
                new StepperControl(
                    value: () => info.StepperText,
                    stepped: direction => RaisePicked(info, direction: direction))), info);
            if (info.AllowTinyText)
            {
                row.Item.AllowTinyText();
            }

            row.Item.GetComponent<PointerClickRelay>().Clicked += row.StepFromClick;
            return row;
        }

        private ItemCardRow RenderButton(DifficultyItem prefab, RowInfo info)
        {
            var item = CreateItemForInfo(prefab, info);
            if (info.BaseHeight.HasValue)
            {
                item.GetComponent<LayoutElement>().preferredHeight = info.BaseHeight.Value;
            }

            EnableItem(item, info.IsEnabled);
            if (info.BodyColor.HasValue)
            {
                item.SetBodyColor(info.BodyColor.Value);
            }

            if (info.AllowTinyText)
            {
                item.AllowTinyText();
            }

            return Track(new ItemCardRow(
                item,
                info.Key,
                info.IsEnabled,
                FindDivider(item.transform),
                wrapIfLong: info.WrapIfLong), info);
        }

        private DifficultyItem CreateItemForInfo(DifficultyItem prefab, RowInfo info)
        {
            return CreateItem(
                prefab: prefab,
                kind: info.Kind,
                header: info.Header,
                body: info.Body,
                picked: () => RaisePicked(info));
        }

        private T RentItem<T>(T prefab, RowKind kind)
            where T : Component
        {
            if (PoolOwner == null)
            {
                return Object.Instantiate(prefab, _rowsParent);
            }

            var view = PoolOwner.RentRowView(kind, prefab.gameObject, _rowsParent);
            return view.GetComponent<T>();
        }

        private void RaisePicked(RowInfo info, int direction = 0, bool toggleOn = false)
        {
            RowPicked?.Invoke(info.Action.AtPick(row: info.Key, direction: direction, toggleOn: toggleOn));
        }

        private DifficultyItem CreateItem(DifficultyItem prefab, RowKind kind, string header, string body,
            Action picked)
        {
            var item = RentItem(prefab, kind);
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

        private TRow Track<TRow>(TRow row, RowInfo info)
            where TRow : CardRow
        {
            row.Kind = info.Kind;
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
