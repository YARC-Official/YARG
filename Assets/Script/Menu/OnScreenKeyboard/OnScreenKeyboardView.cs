using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Input;
using YARG.Menu.Data;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;

namespace YARG.Menu.OnScreenKeyboard
{
    /// <summary>
    /// The keyboard's panel: the typed text, the grid and the bottom row, just above the help bar. It's built in code
    /// on its own canvas and borrows the menus' font, button colors and the music library's selected-row look.
    /// </summary>
    public class OnScreenKeyboardView : MonoBehaviour
    {
        private const float REFERENCE_WIDTH = 1920f;
        private const float REFERENCE_HEIGHT = 1080f;
        private const float PANEL_WIDTH = 980f;
        private const float ROW_HEIGHT = 96f;
        private const float BOTTOM_ROW_HEIGHT = 72f;
        private const float STRIPE_HEIGHT = 6f;

        // Just under the music library's header, so the panel covers the song list rather than the help bar and the
        // player strip at the foot of the screen.
        private const float TOP_OFFSET = 215f;
        private const float GLYPH_HEIGHT = 30f;
        private const float HINT_FONT_SIZE = 20f;

        private const int ROWS = KeyboardModel.BOTTOM_ROW + 1;

        private static readonly Color PanelColor = new(0.05f, 0.05f, 0.08f, 0.96f);
        private static readonly Color TextBoxColor = new(0.11f, 0.12f, 0.16f, 1f);
        private static readonly Color CellColor = new(0.16f, 0.17f, 0.22f, 1f);
        private static readonly Color RowColor = new(0.25f, 0.27f, 0.36f, 1f);
        private static readonly Color ShiftOnColor = new(0.36f, 0.38f, 0.5f, 1f);
        private static readonly Color MarkerColor = new(0.3f, 0.3f, 0.36f, 1f);
        private static readonly Color LabelColor = new(0.94f, 0.94f, 0.96f, 1f);

        // The help bar's label color for buttons at rest.
        private static readonly Color HintColor = new(123 / 255f, 127 / 255f, 154 / 255f, 1f);

        // Used if the menu data isn't there, e.g. when a scene is played on its own in the editor.
        private static readonly Color FallbackSelectedColor = new(0f, 0.51f, 0.73f, 1f);

        private static readonly MenuAction[] ColumnActions = { MenuAction.Yellow, MenuAction.Blue, MenuAction.Orange };

        // Shown by example rather than by name: "Numbers & Symbols" doesn't fit a third of the row.
        private const string LETTERS_LABEL = "ABCDEF";
        private const string SYMBOLS_LABEL = "123!@#";

        private TextMeshProUGUI _text;
        private readonly GameObject[] _rows = new GameObject[ROWS];
        private readonly Image[] _markers = new Image[ROWS];
        private readonly Image[,] _cells = new Image[ROWS, 3];
        private readonly Image[,] _fades = new Image[ROWS, 3];
        private readonly TextMeshProUGUI[,] _labels = new TextMeshProUGUI[ROWS, 3];
        private readonly Image[] _columnColors = new Image[3];
        private readonly Image[] _stripes = new Image[3];
        private Transform _hintRow;
        private TMP_FontAsset _font;
        // The font's look (face, outline, shadow) goes with it: a font asset's own default material can have a heavy
        // outline that the menus never show.
        private Material _fontMaterial;
        private bool _styled;

        public static OnScreenKeyboardView Create(Transform parent)
        {
            var root = new GameObject("On-Screen Keyboard Canvas");
            root.transform.SetParent(parent, false);
            var view = root.AddComponent<OnScreenKeyboardView>();
            view.Build();
            root.SetActive(false);
            return view;
        }

        public void Show(KeyboardModel model, TMP_InputField field = null)
        {
            if (!_styled)
            {
                _styled = UseMenuStyle();
            }

            UseFieldFont(field);
            gameObject.SetActive(true);
            Render(model);
        }

        public void Hide()
        {
            gameObject.SetActive(false);
        }

        public void Render(KeyboardModel model)
        {
            _text.text = model.Text + "_";

            RenderBottomRow(model);
            for (int r = 0; r < KeyboardModel.BOTTOM_ROW; r++)
            {
                // The root and a group are a single row, drawn in the grid's middle row.
                bool rowVisible = model.View == KeyboardView.Grid || r == 1;
                _rows[r].SetActive(rowVisible);
                if (!rowVisible)
                {
                    continue;
                }

                bool rowSelected = r == model.Row;
                _markers[r].color = rowSelected ? Color.white : MarkerColor;

                for (int c = 0; c < 3; c++)
                {
                    _labels[r, c].textWrappingMode = model.View == KeyboardView.Root
                        ? TextWrappingModes.Normal
                        : TextWrappingModes.NoWrap;
                    _labels[r, c].text = CellText(model, r, c);
                    Paint(r, c, rowSelected && c == model.Column, rowSelected ? RowColor : CellColor);
                }
            }
        }

        private void RenderBottomRow(KeyboardModel model)
        {
            int r = KeyboardModel.BOTTOM_ROW;
            bool rowSelected = model.IsOnBottomRow;
            _markers[r].color = rowSelected ? Color.white : MarkerColor;

            for (int c = 0; c < 3; c++)
            {
                bool shiftOn = c == (int) BottomKey.Shift && model.ShiftArmed;
                Paint(r, c, rowSelected && c == model.Column, shiftOn ? ShiftOnColor : rowSelected ? RowColor : CellColor);
                _labels[r, c].text = (BottomKey) c switch
                {
                    BottomKey.Space  => OnScreenKeyboardManager.Label("Space"),
                    BottomKey.Delete => OnScreenKeyboardManager.Label("Delete"),
                    _                => OnScreenKeyboardManager.Label(model.ShiftArmed ? "ShiftOn" : "Shift"),
                };
            }
        }

        // The highlighted cell looks like the music library's selected song: its bar, with its fade drawn over it.
        private void Paint(int row, int column, bool selected, Color rest)
        {
            var cell = _cells[row, column];
            var fade = _fades[row, column];
            var background = MenuDataOrNull()?.SelectedRowBackgroundSprite;

            if (selected && background != null)
            {
                cell.sprite = background;
                cell.color = Color.white;
                fade.sprite = MenuDataOrNull()?.SelectedRowGradientSprite;
                fade.gameObject.SetActive(fade.sprite != null);
            }
            else
            {
                cell.sprite = null;
                cell.color = selected ? FallbackSelectedColor : rest;
                fade.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// The keyboard's buttons under the panel, as the help bar shows them: each visible entry's glyph in its color
        /// and its label, with left and right shown once, last.
        /// </summary>
        public void ShowHints(NavigationScheme scheme)
        {
            for (int i = _hintRow.childCount - 1; i >= 0; i--)
            {
                var old = _hintRow.GetChild(i).gameObject;
                // Destroy waits for the end of the frame; inactive, it's out of the layout straight away.
                old.SetActive(false);
                Destroy(old);
            }

            var icons = MenuDataOrNull() != null ? MenuData.NavigationIcons : null;
            if (icons == null)
            {
                return;
            }

            var visible = scheme.Entries.Where(e => !e.Hide && icons.HasIcon(e.Action)).ToList();
            var direction = visible.FirstOrDefault(e => e.Action is MenuAction.Left or MenuAction.Right);
            visible.RemoveAll(e => e.Action is MenuAction.Left or MenuAction.Right);
            if (direction.LocalizationKey != null)
            {
                visible.Add(direction);
            }

            foreach (var entry in visible)
            {
                var item = NewRow("Hint", _hintRow, GLYPH_HEIGHT);
                var layout = item.GetComponent<HorizontalLayoutGroup>();
                layout.spacing = 8f;
                layout.childAlignment = TextAnchor.MiddleLeft;
                layout.childForceExpandHeight = false;

                var sprite = icons.GetIcon(entry.Action);
                var color = icons.GetColor(entry.Action);
                color.a = 1f;
                var glyph = NewImage("Glyph", item.transform, color);
                glyph.sprite = sprite;
                glyph.preserveAspect = true;
                var glyphLayout = glyph.gameObject.AddComponent<LayoutElement>();
                glyphLayout.preferredHeight = glyphLayout.minHeight = GLYPH_HEIGHT;
                float aspect = sprite != null && sprite.rect.height > 0 ? sprite.rect.width / sprite.rect.height : 1f;
                glyphLayout.preferredWidth = glyphLayout.minWidth = GLYPH_HEIGHT * aspect;

                var label = NewLabel(item.transform, HINT_FONT_SIZE, TextAlignmentOptions.MidlineLeft);
                // The labels are the help bar's, which use markup for their "(Hold)" second line.
                label.richText = true;
                label.fontStyle = FontStyles.UpperCase;
                label.overflowMode = TextOverflowModes.Overflow;
                label.color = HintColor;
                label.text = entry.DisplayName;
                ApplyFont(label);
            }
        }

        private static string CellText(KeyboardModel model, int row, int column)
        {
            switch (model.View)
            {
                case KeyboardView.Root:
                    return KeyboardLayout.Root[column] switch
                    {
                        RootItem.Letters => LETTERS_LABEL,
                        RootItem.Symbols => SYMBOLS_LABEL,
                        _                => OnScreenKeyboardManager.Label("Clear"),
                    };
                case KeyboardView.Grid:
                    return string.Join(" ", model.Grid.Cell(row, column).ToCharArray());
                default:
                    return column < model.Group.Length ? model.Group[column].ToString() : string.Empty;
            }
        }

        private static MenuData MenuDataOrNull() => MenuData.Instance;

        // The menus' font, from the help bar, and the button colors the help bar draws its icons in.
        private bool UseMenuStyle()
        {
            var menuData = MenuDataOrNull();
            if (menuData != null)
            {
                for (int c = 0; c < 3; c++)
                {
                    var color = MenuData.NavigationIcons.GetColor(ColumnActions[c]);
                    color.a = 1f;
                    _columnColors[c].color = color;
                    _stripes[c].color = color;
                }
            }

            var helpBarText = HelpBar.Instance != null
                ? HelpBar.Instance.GetComponentsInChildren<TextMeshProUGUI>(true).FirstOrDefault(t => t.font != null)
                : null;
            if (helpBarText != null)
            {
                _font = helpBarText.font;
                _fontMaterial = helpBarText.fontSharedMaterial;
                ApplyFontToAll();
            }

            return menuData != null && helpBarText != null;
        }

        // The text field being typed into sets the keyboard's font and its look, so the keyboard matches the screen it's
        // on; the help bar's stays when the field has no text of its own.
        private void UseFieldFont(TMP_InputField field)
        {
            var source = field != null ? field.textComponent : null;
            if (source == null || source.font == null)
            {
                return;
            }

            _font = source.font;
            _fontMaterial = source.fontSharedMaterial;
            ApplyFontToAll();
        }

        private void ApplyFontToAll()
        {
            foreach (var label in GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                ApplyFont(label);
            }
        }

        private void ApplyFont(TextMeshProUGUI label)
        {
            if (_font == null)
            {
                return;
            }

            label.font = _font;
            if (_fontMaterial != null)
            {
                label.fontSharedMaterial = _fontMaterial;
            }
        }

        #region Building

        private void Build()
        {
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32000;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(REFERENCE_WIDTH, REFERENCE_HEIGHT);
            scaler.matchWidthOrHeight = 0.5f;

            var panel = NewImage("Panel", transform, PanelColor);
            var panelRect = (RectTransform) panel.transform;
            panelRect.anchorMin = panelRect.anchorMax = new Vector2(0.5f, 1f);
            panelRect.pivot = new Vector2(0.5f, 1f);
            panelRect.anchoredPosition = new Vector2(0f, -TOP_OFFSET);
            panelRect.sizeDelta = new Vector2(PANEL_WIDTH, 0f);
            var fitter = panel.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var column = panel.gameObject.AddComponent<VerticalLayoutGroup>();
            column.padding = new RectOffset(24, 24, 22, 22);
            column.spacing = 10;
            column.childControlWidth = column.childControlHeight = true;
            column.childForceExpandWidth = true;
            column.childForceExpandHeight = false;

            var textBox = NewImage("Text", panel.transform, TextBoxColor);
            SetHeight(textBox.gameObject, 76);
            _text = NewLabel(textBox.transform, 42, TextAlignmentOptions.MidlineLeft);
            ((RectTransform) _text.transform).offsetMin = new Vector2(18, 0);

            // A strip of the three button colors over the columns, which line up with Yellow / Blue / Orange in
            // every view.
            var header = NewRow("Column Colors", panel.transform, 12);
            NewMarker(header.transform).color = Color.clear;
            for (int c = 0; c < 3; c++)
            {
                _columnColors[c] = NewImage("Column Color", header.transform, Color.white);
                Widen(_columnColors[c].gameObject);
            }

            for (int r = 0; r < ROWS; r++)
            {
                bool bottom = r == KeyboardModel.BOTTOM_ROW;
                _rows[r] = NewRow(bottom ? "Bottom Row" : "Row " + r, panel.transform, bottom ? BOTTOM_ROW_HEIGHT : ROW_HEIGHT);
                _markers[r] = NewMarker(_rows[r].transform);
                for (int c = 0; c < 3; c++)
                {
                    _cells[r, c] = NewImage("Cell", _rows[r].transform, CellColor);
                    Widen(_cells[r, c].gameObject);

                    _fades[r, c] = NewImage("Fade", _cells[r, c].transform, Color.white);
                    Stretch((RectTransform) _fades[r, c].transform);
                    _fades[r, c].gameObject.SetActive(false);

                    _labels[r, c] = NewLabel(_cells[r, c].transform, bottom ? 32 : 44, TextAlignmentOptions.Center);
                    if (bottom)
                    {
                        _stripes[c] = AddStripe(_cells[r, c].transform);
                    }
                }
            }

            BuildHintRow(panel.transform);
        }

        private void BuildHintRow(Transform panel)
        {
            var row = NewRow("Hints", panel, 52f);
            var layout = row.GetComponent<HorizontalLayoutGroup>();
            layout.spacing = 32f;
            layout.childAlignment = TextAnchor.MiddleCenter;
            layout.childForceExpandHeight = false;
            _hintRow = row.transform;
        }

        private static Image NewImage(string name, Transform parent, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var image = go.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        private static TextMeshProUGUI NewLabel(Transform parent, float size, TextAlignmentOptions alignment)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Stretch((RectTransform) go.transform);
            var label = go.AddComponent<TextMeshProUGUI>();
            label.fontSize = size;
            label.alignment = alignment;
            label.color = LabelColor;
            // Typed text is shown as it is, never as markup.
            label.richText = false;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.raycastTarget = false;
            return label;
        }

        private static Image AddStripe(Transform cell)
        {
            var stripe = NewImage("Stripe", cell, Color.white);
            var rect = (RectTransform) stripe.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.right;
            rect.pivot = new Vector2(0.5f, 0f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = new Vector2(0f, STRIPE_HEIGHT);
            return stripe;
        }

        private static GameObject NewRow(string name, Transform parent, float height)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            SetHeight(go, height);
            var row = go.AddComponent<HorizontalLayoutGroup>();
            row.spacing = 10;
            row.childControlWidth = row.childControlHeight = true;
            row.childForceExpandWidth = false;
            row.childForceExpandHeight = true;
            return go;
        }

        // The bar left of each row that lights up on the highlighted row.
        private static Image NewMarker(Transform parent)
        {
            var marker = NewImage("Marker", parent, MarkerColor);
            var layout = marker.gameObject.AddComponent<LayoutElement>();
            layout.preferredWidth = layout.minWidth = 14;
            return marker;
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        private static void SetHeight(GameObject go, float height)
        {
            if (!go.TryGetComponent<LayoutElement>(out var layout))
            {
                layout = go.AddComponent<LayoutElement>();
            }

            layout.preferredHeight = layout.minHeight = height;
        }

        private static void Widen(GameObject go)
        {
            if (!go.TryGetComponent<LayoutElement>(out var layout))
            {
                layout = go.AddComponent<LayoutElement>();
            }

            layout.flexibleWidth = 1;
        }

        #endregion
    }
}
