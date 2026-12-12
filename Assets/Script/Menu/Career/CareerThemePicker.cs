using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.Navigation;

namespace YARG.Menu.Career
{
    /// <summary>
    /// Picks any number of genres or artists for a bonus show's theme (see <see cref="CareerThemePage"/>):
    /// one per row, with a search box that filters the rows, and what is picked so far listed above it
    /// whatever the filter.
    /// </summary>
    internal sealed class CareerThemePicker : MonoBehaviour
    {
        private static readonly Color DimColor = new(0f, 0f, 0f, 0.7f);
        private static readonly Color BoxColor = new(0.02f, 0.05f, 0.09f, 1f);

        private const float BOX_WIDTH = 1100f;
        private const float ROW_HEIGHT = 64f;

        private sealed class Item
        {
            public string Name;
            public string Key;
            public GameObject Row;
            public Image Background;
            public Image Marker;
            public Toggle Toggle;
        }

        private UniTaskCompletionSource<List<string>> _done;
        private readonly List<Item> _items = new();
        private readonly List<Item> _visible = new();
        // In the order they were picked.
        private readonly List<Item> _chosen = new();
        private int _selected;

        private RectTransform _viewport;
        private RectTransform _content;
        private TMP_InputField _search;
        private TextMeshProUGUI _chosenText;
        private CareerSettingsParts _parts;

        public static UniTask<List<string>> Open(RectTransform page, CareerSettingsParts parts, string title,
            IReadOnlyList<string> items, IReadOnlyList<string> chosen, Func<string, string> key)
        {
            var root = CareerSettingsParts.Rect("Picker", page);
            CareerSettingsParts.Stretch(root);
            root.SetAsLastSibling();

            var picker = root.gameObject.AddComponent<CareerThemePicker>();
            picker._done = new UniTaskCompletionSource<List<string>>();
            picker.Build(parts, title, items, chosen, key);
            return picker._done.Task;
        }

        private void Build(CareerSettingsParts parts, string title, IReadOnlyList<string> names,
            IReadOnlyList<string> chosen, Func<string, string> key)
        {
            _parts = parts;
            CareerSettingsParts.Fill("Dim", transform, DimColor, true);

            var box = CareerSettingsParts.Fill("Box", transform, BoxColor, true).rectTransform;
            box.anchorMin = new Vector2(0.5f, 0);
            box.anchorMax = new Vector2(0.5f, 1);
            box.sizeDelta = new Vector2(BOX_WIDTH, -40f);
            box.anchoredPosition = Vector2.zero;

            var heading = parts.NewLabel(box, title, TextAlignmentOptions.Center);
            CareerSettingsParts.Top(heading.rectTransform, 18f, 50f, 30f, 30f);

            _chosenText = parts.NewLabel(box, string.Empty, TextAlignmentOptions.TopLeft);
            _chosenText.fontStyle &= ~FontStyles.UpperCase;
            _chosenText.textWrappingMode = TextWrappingModes.Normal;
            _chosenText.color = CareerThemePage.HintColor;
            CareerSettingsParts.Top(_chosenText.rectTransform, 76f, 64f, 30f, 30f);

            var (searchRoot, search) = parts.NewInput(box);
            CareerSettingsParts.Top(searchRoot, 148f, 72f, 26f, 26f);
            _search = search;
            _search.contentType = TMP_InputField.ContentType.Standard;
            _search.characterLimit = 0;
            if (_search.placeholder is TMP_Text placeholder)
            {
                placeholder.text = Localize.Key("Menu.Career.ThemeEditor.Search");
            }

            _search.onValueChanged.AddListener(_ => Filter());

            _viewport = CareerSettingsParts.Rect("Viewport", box);
            CareerSettingsParts.Stretch(_viewport, 20f, 20f, 236f, 24f);
            _viewport.gameObject.AddComponent<RectMask2D>();
            // Catches the scroll wheel between rows.
            _viewport.gameObject.AddComponent<Image>().color = Color.clear;

            _content = CareerSettingsParts.Rect("Content", _viewport);
            _content.anchorMin = new Vector2(0, 1);
            _content.anchorMax = new Vector2(1, 1);
            _content.pivot = new Vector2(0.5f, 1);
            _content.sizeDelta = Vector2.zero;
            var layout = _content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;
            _content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = _viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = _viewport;
            scroll.content = _content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40f;

            var chosenKeys = new HashSet<string>(chosen.Select(key));
            foreach (var name in names)
            {
                var item = NewItem(name, key(name));
                _items.Add(item);
            }

            // What was picked before, in its own order.
            foreach (var name in chosen)
            {
                if (_items.FirstOrDefault(item => item.Key == key(name)) is { } item && !_chosen.Contains(item))
                {
                    _chosen.Add(item);
                }
            }

            foreach (var item in _items)
            {
                item.Toggle.SetIsOnWithoutNotify(chosenKeys.Contains(item.Key));
            }

            ShowChosen();
            Filter();

            Navigator.Instance.PushSchemeImmediate(new NavigationScheme(new List<NavigationScheme.Entry>
            {
                new(MenuAction.Up, "Menu.Common.Up", () => Move(-1), hide: true),
                new(MenuAction.Down, "Menu.Common.Down", () => Move(1), hide: true),
                new(MenuAction.Green, "Menu.Career.ThemeEditor.Pick", () => Flip(_selected)),
                new(MenuAction.Blue, "Menu.Career.ThemeEditor.Done", Close),
                new(MenuAction.Red, "Menu.Career.ThemeEditor.Done", Close, hide: true),
                new(MenuAction.Search, "Menu.Career.ThemeEditor.Search", () => _search.ActivateInputField(), hide: true),
            }, false));
        }

        private Item NewItem(string name, string key)
        {
            var row = CareerSettingsParts.Rect("Row", _content);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = ROW_HEIGHT;

            var item = new Item
            {
                Name = name,
                Key = key,
                Row = row.gameObject,
                Background = CareerSettingsParts.Fill("Background", row, CareerThemePage.RowColor, true),
            };

            item.Marker = CareerSettingsParts.Fill("Marker", item.Background.transform, CareerThemePage.MarkerColor);
            CareerSettingsParts.Place(item.Marker.rectTransform, 0f, 6f);

            var toggleCell = CareerSettingsParts.Rect("Toggle", item.Background.transform);
            CareerSettingsParts.Place(toggleCell, 30f, _parts.ToggleSize.x, _parts.ToggleSize.y);
            var toggle = _parts.NewToggle(toggleCell);
            // The row takes the click.
            foreach (var graphic in toggleCell.GetComponentsInChildren<Graphic>(true))
            {
                graphic.raycastTarget = false;
            }

            item.Toggle = toggle;

            var label = _parts.NewLabel(item.Background.transform, name, TextAlignmentOptions.MidlineLeft);
            label.fontStyle &= ~FontStyles.UpperCase;
            CareerSettingsParts.Stretch(label.rectTransform, 135f, 20f);

            var pointer = item.Background.gameObject.AddComponent<CareerPointer>();
            pointer.Entered = () => Select(_visible.IndexOf(item));
            pointer.Clicked = () => Flip(_visible.IndexOf(item));
            return item;
        }

        private void Filter()
        {
            var query = _search.text?.Trim() ?? string.Empty;
            _visible.Clear();
            foreach (var item in _items)
            {
                var shown = query.Length == 0 || item.Name.Contains(query, StringComparison.OrdinalIgnoreCase);
                item.Row.SetActive(shown);
                if (shown)
                {
                    _visible.Add(item);
                }
            }

            _content.anchoredPosition = Vector2.zero;
            Select(0);
        }

        private void Move(int delta)
        {
            if (_visible.Count > 0)
            {
                Select((_selected + delta + _visible.Count) % _visible.Count);
            }
        }

        private void Select(int index)
        {
            if (index < 0)
            {
                return;
            }

            _selected = Math.Min(index, Math.Max(0, _visible.Count - 1));
            for (var i = 0; i < _visible.Count; i++)
            {
                var current = i == _selected;
                _visible[i].Background.color = current ? CareerThemePage.CurrentColor : CareerThemePage.RowColor;
                _visible[i].Marker.enabled = current;
            }

            if (_visible.Count > 0)
            {
                KeepInView((RectTransform) _visible[_selected].Row.transform);
            }
        }

        private void KeepInView(RectTransform row)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(_content);
            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(_viewport, row);
            var view = _viewport.rect;
            var position = _content.anchoredPosition;
            if (bounds.max.y > view.yMax)
            {
                position.y -= bounds.max.y - view.yMax;
            }
            else if (bounds.min.y < view.yMin)
            {
                position.y += view.yMin - bounds.min.y;
            }

            _content.anchoredPosition = new Vector2(position.x, Mathf.Max(0f, position.y));
        }

        private void Flip(int index)
        {
            if (index < 0 || index >= _visible.Count)
            {
                return;
            }

            var item = _visible[index];
            if (!_chosen.Remove(item))
            {
                _chosen.Add(item);
            }

            item.Toggle.SetIsOnWithoutNotify(_chosen.Contains(item));
            Select(index);
            ShowChosen();
        }

        private void ShowChosen()
        {
            _chosenText.text = _chosen.Count == 0
                ? Localize.Key("Menu.Career.ThemeEditor.NoneChosen")
                : Localize.KeyFormat("Menu.Career.ThemeEditor.Chosen", string.Join(", ", _chosen.Select(item => item.Name)));
        }

        public void Close()
        {
            if (_done is null)
            {
                return;
            }

            Navigator.Instance.PopScheme();
            var done = _done;
            _done = null;
            var picked = _chosen.Select(item => item.Name).ToList();
            Destroy(gameObject);
            done.TrySetResult(picked);
        }
    }
}
