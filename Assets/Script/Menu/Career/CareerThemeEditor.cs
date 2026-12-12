using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YARG.Career;
using YARG.Core.Input;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Song;

namespace YARG.Menu.Career
{
    /// <summary>
    /// The theme of a bonus show the players build (see <see cref="CareerCustomTours"/>): a page over the
    /// tour screen, in rows like the Settings menu's: the show's description, then years, genres or artists,
    /// sources and band intensity, each of which can be turned on. Genres, artists and sources are picked
    /// from the library's (see <see cref="CareerThemePicker"/>).
    /// </summary>
    public static class CareerThemeEditor
    {
        public sealed class Result
        {
            public CareerGigTheme Theme;
            // Shown under the show's name (CareerTier.CustomUnlockText); null for none.
            public string Description;
        }

        /// <summary>The edited theme (a copy) and description, or null if cancelled.</summary>
        public static UniTask<Result> Edit(RectTransform host, CareerGigTheme current, string description)
        {
            return CareerThemePage.Open(host, current, description);
        }

        /// <summary>Every genre of the library (and of <paramref name="extra"/>), one spelling each, sorted.</summary>
        public static List<string> LibraryGenres(IEnumerable<string> extra)
        {
            return SongContainer.Genres.Keys.Select(genre => genre.Original)
                .Concat(extra ?? Array.Empty<string>())
                .Where(genre => CareerThemes.NormalizeGenre(genre).Length > 0)
                .GroupBy(CareerThemes.NormalizeGenre)
                .Select(group => group.First().Trim())
                .OrderBy(genre => genre, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>Every artist of the library (and of <paramref name="extra"/>), one spelling each, sorted.</summary>
        public static List<string> LibraryArtists(IEnumerable<string> extra)
        {
            return SongContainer.Artists.Keys.Select(artist => artist.Original)
                .Concat(extra ?? Array.Empty<string>())
                .Where(artist => !string.IsNullOrWhiteSpace(artist))
                .GroupBy(ArtistKey)
                .Select(group => group.First().Trim())
                .OrderBy(artist => artist, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>
        /// The display names of the library's sources (and of <paramref name="extra"/>), one each, sorted.
        /// A theme matches a source by its id or its display name.
        /// </summary>
        public static List<string> LibrarySources(IEnumerable<string> extra)
        {
            // A song's unknown source id shows as the game's fallback source ("Custom/Unknown"), as in the library.
            return SongContainer.Songs.Select(song => song.Source.Original).Distinct()
                .Select(SongSources.SourceToGameName)
                .Concat((extra ?? Array.Empty<string>()).Select(SourceName))
                .Where(source => !string.IsNullOrWhiteSpace(source))
                .GroupBy(ArtistKey)
                .Select(group => group.First().Trim())
                .OrderBy(source => source, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        /// <summary>A source's display name, given its id or its name.</summary>
        public static string SourceName(string source)
        {
            return SongSources.TryGetSource(source?.Trim() ?? string.Empty, out var parsed)
                ? parsed.GetDisplayName()
                : source?.Trim();
        }

        // How the theme compares artists and sources: ignoring case and surrounding spaces.
        public static string ArtistKey(string artist) => (artist ?? string.Empty).Trim().ToLowerInvariant();
    }

    /// <summary>
    /// The Settings menu's own controls (toggle, number field, row label), taken from its row prefabs so the
    /// career pages look the same, and copied as needed.
    /// </summary>
    internal sealed class CareerSettingsParts
    {
        private readonly GameObject _holder;
        private readonly Transform _toggleRoot;
        private readonly RectTransform _toggleSwitch;
        private readonly Transform _inputRoot;
        private readonly TextMeshProUGUI _label;

        public CareerSettingsParts(Transform parent)
        {
            // Kept inactive, so the rows' own scripts (which expect the Settings menu) never start.
            _holder = new GameObject("Settings Parts", typeof(RectTransform));
            _holder.SetActive(false);
            _holder.transform.SetParent(parent, false);

            var toggleRow = UnityEngine.Object.Instantiate(Load("Setting/Toggle"), _holder.transform);
            var toggle = toggleRow.GetComponentInChildren<Toggle>(true);
            _toggleRoot = Enclosing(toggle.transform, toggleRow.transform, toggle.graphic, toggle.targetGraphic);
            _toggleSwitch = (RectTransform) toggle.transform;
            var labels = toggleRow.GetComponentsInChildren<TextMeshProUGUI>(true);
            _label = labels.FirstOrDefault(text => text.name == "Label") ?? labels.FirstOrDefault();

            var intRow = UnityEngine.Object.Instantiate(Load("Setting/Int"), _holder.transform);
            var input = intRow.GetComponentInChildren<TMP_InputField>(true);
            _inputRoot = Enclosing(input.transform, intRow.transform, input.textViewport, input.textComponent,
                input.placeholder, input.targetGraphic);
        }

        private static GameObject Load(string address) =>
            Addressables.LoadAssetAsync<GameObject>(address).WaitForCompletion();

        /// <summary>
        /// The smallest object holding the control and everything it points at, so a copy of it points at
        /// its own parts.
        /// </summary>
        private static Transform Enclosing(Transform control, Transform row, params Component[] parts)
        {
            var root = control;
            while (root != row && root.parent != null &&
                parts.Any(part => part != null && !part.transform.IsChildOf(root)))
            {
                root = root.parent;
            }

            return root;
        }

        /// <summary>The switch's size: the parent of a new toggle should be this size.</summary>
        public Vector2 ToggleSize => _toggleSwitch.rect.size;

        public Toggle NewToggle(Transform parent)
        {
            var root = (RectTransform) UnityEngine.Object.Instantiate(_toggleRoot.gameObject, parent, false).transform;
            // The prefab keeps its switch in from its right edge: line the switch up with the parent.
            Stretch(root, 0f, _toggleSwitch.anchorMax.x >= 1f ? _toggleSwitch.anchoredPosition.x : 0f);
            var toggle = root.GetComponentInChildren<Toggle>(true);
            // The prefab's listeners belong to the Settings row it came from.
            toggle.onValueChanged = new Toggle.ToggleEvent();
            toggle.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
            return toggle;
        }

        public (RectTransform Root, TMP_InputField Input) NewInput(Transform parent)
        {
            var root = (RectTransform) UnityEngine.Object.Instantiate(_inputRoot.gameObject, parent, false).transform;
            var input = root.GetComponentInChildren<TMP_InputField>(true);
            input.onValueChanged = new TMP_InputField.OnChangeEvent();
            input.onEndEdit = new TMP_InputField.SubmitEvent();
            input.onSubmit = new TMP_InputField.SubmitEvent();
            input.onSelect = new TMP_InputField.SelectionEvent();
            input.onDeselect = new TMP_InputField.SelectionEvent();
            input.restoreOriginalTextOnEscape = false;
            input.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };
            input.text = string.Empty;
            return (root, input);
        }

        public TextMeshProUGUI NewLabel(Transform parent, string text, TextAlignmentOptions alignment)
        {
            var label = _label != null
                ? UnityEngine.Object.Instantiate(_label, parent, false)
                : new GameObject("Label", typeof(RectTransform)).AddComponent<TextMeshProUGUI>();
            label.transform.SetParent(parent, false);
            label.name = "Label";
            if (label.TryGetComponent<LayoutElement>(out var layout))
            {
                layout.ignoreLayout = true;
            }

            label.text = text;
            label.alignment = alignment;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.raycastTarget = false;
            return label;
        }

        public void Destroy() => UnityEngine.Object.Destroy(_holder);

        public static RectTransform Rect(string name, Transform parent)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            return rect;
        }

        public static Image Fill(string name, Transform parent, Color color, bool raycast = false)
        {
            var image = Rect(name, parent).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            Stretch(image.rectTransform);
            return image;
        }

        /// <summary>Fills the parent, less these margins (negative ones reach past its edges).</summary>
        public static void Stretch(RectTransform rect, float left = 0, float right = 0, float top = 0, float bottom = 0)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = new Vector2(left, bottom);
            rect.offsetMax = new Vector2(-right, -top);
        }

        /// <summary>
        /// From <paramref name="top"/> down, <paramref name="height"/> tall, across the parent less the insets.
        /// </summary>
        public static void Top(RectTransform rect, float top, float height, float left = 0f, float right = 0f)
        {
            rect.anchorMin = new Vector2(0, 1);
            rect.anchorMax = new Vector2(1, 1);
            rect.pivot = new Vector2(0.5f, 1);
            rect.offsetMin = new Vector2(left, -top - height);
            rect.offsetMax = new Vector2(-right, -top);
        }

        /// <summary>From <paramref name="x"/>, this wide; the row's full height unless a height is given.</summary>
        public static void Place(RectTransform rect, float x, float width, float height = 0)
        {
            rect.anchorMin = new Vector2(0, height > 0 ? 0.5f : 0);
            rect.anchorMax = new Vector2(0, height > 0 ? 0.5f : 1);
            rect.pivot = new Vector2(0, 0.5f);
            rect.anchoredPosition = new Vector2(x, 0);
            rect.sizeDelta = new Vector2(width, height);
        }

        public static void PlaceRight(RectTransform rect, float right, float width, float height = 0)
        {
            rect.anchorMin = new Vector2(1, height > 0 ? 0.5f : 0);
            rect.anchorMax = new Vector2(1, height > 0 ? 0.5f : 1);
            rect.pivot = new Vector2(1, 0.5f);
            rect.anchoredPosition = new Vector2(-right, 0);
            rect.sizeDelta = new Vector2(width, height);
        }

    }

    /// <summary>Pointer events for code-built rows.</summary>
    internal sealed class CareerPointer : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler
    {
        public Action Entered;
        public Action Clicked;

        public void OnPointerEnter(PointerEventData eventData) => Entered?.Invoke();

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left)
            {
                Clicked?.Invoke();
            }
        }
    }

    internal sealed class CareerThemePage : MonoBehaviour
    {
        // The Settings menu's colours (SettingsItemVisual, BaseSetting.prefab).
        public static readonly Color PageColor = new(0.012f, 0.024f, 0.05f, 1f);
        public static readonly Color RowColor = new(0.04f, 0.11f, 0.16f, 0.45f);
        public static readonly Color CurrentColor = new(0.035f, 0.3f, 0.42f, 0.9f);
        public static readonly Color MarkerColor = new(0f, 0.8f, 1f, 1f);
        public static readonly Color DividerColor = new(0.15f, 0.28f, 0.35f, 0.5f);
        public static readonly Color FocusColor = new(0f, 0.8f, 1f, 0.45f);
        public static readonly Color AdjustColor = new(0.2f, 1f, 0.55f, 0.6f);
        public static readonly Color HintColor = new(0.55f, 0.66f, 0.74f);

        private const float COLUMN_WIDTH = 1240f;
        private const float ROW_HEIGHT = 84f;
        private const float SUB_ROW_HEIGHT = 70f;
        private const float SUB_ROW_INDENT = 90f;
        private const float FIELD_WIDTH = 200f;
        private const float FIELD_HEIGHT = 72f;
        private const float OFF_ALPHA = 0.4f;

        private const int YEAR_MIN = 1900;
        private const int YEAR_MAX = 2100;
        private const int INTENSITY_MIN = 0;
        private const int INTENSITY_MAX = 6;

        private sealed class Cell
        {
            public RectTransform Rect;
            public Image Focus;
            public Action Confirm;
            public NumberField Number;
        }

        private sealed class Row
        {
            public Image Background;
            public Image Marker;
            public readonly List<Cell> Cells = new();
        }

        private sealed class NumberField
        {
            public TMP_InputField Input;
            public int Min;
            public int Max;
            // Where Up or Down starts from an empty field.
            public int Start;
            public int? Value;
            public Toggle Section;
        }

        private const int DESCRIPTION_LIMIT = 300;

        private UniTaskCompletionSource<CareerThemeEditor.Result> _done;
        private CareerGigTheme _original;
        private CareerSettingsParts _parts;
        private RectTransform _column;

        private readonly List<Row> _rows = new();
        private int _row;
        private int _cell;
        private NumberField _adjusting;
        private bool _pickerOpen;

        private Toggle _yearOn;
        private Toggle _genreArtistOn;
        private Toggle _intensityOn;
        private Toggle _sourceOn;
        private TMP_InputField _description;
        private NumberField _yearFrom;
        private NumberField _yearTo;
        private NumberField _intensityFrom;
        private NumberField _intensityTo;
        private CanvasGroup _yearControls;
        private CanvasGroup _genreArtistControls;
        private CanvasGroup _intensityControls;
        private CanvasGroup _sourceControls;
        private TextMeshProUGUI _genresText;
        private TextMeshProUGUI _artistsText;
        private TextMeshProUGUI _sourcesText;

        private List<string> _genres;
        private List<string> _artists;
        private List<string> _sources;

        public static UniTask<CareerThemeEditor.Result> Open(RectTransform host, CareerGigTheme current,
            string description)
        {
            var root = CareerSettingsParts.Rect("Bonus Show Theme", host);
            root.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            CareerSettingsParts.Stretch(root);
            root.SetAsLastSibling();

            var page = root.gameObject.AddComponent<CareerThemePage>();
            page._done = new UniTaskCompletionSource<CareerThemeEditor.Result>();
            page.Build(current, description);
            return page._done.Task;
        }

        private void Build(CareerGigTheme current, string description)
        {
            _original = current is null ? new CareerGigTheme() : new CareerGigTheme(current);
            _parts = new CareerSettingsParts(transform);
            _genres = Clean(_original.Genres);
            _artists = Clean(_original.Artists);
            _sources = Clean(_original.Sources).Select(CareerThemeEditor.SourceName).ToList();

            // Covers the tour screen, and keeps the mouse off it.
            CareerSettingsParts.Fill("Background", transform, PageColor, true);

            _column = CareerSettingsParts.Rect("Column", transform);
            _column.anchorMin = new Vector2(0.5f, 0);
            _column.anchorMax = new Vector2(0.5f, 1);
            _column.pivot = new Vector2(0.5f, 1);
            _column.sizeDelta = new Vector2(COLUMN_WIDTH, 0);
            _column.anchoredPosition = Vector2.zero;

            var y = 30f;
            var intro = _parts.NewLabel(_column, Localize.Key("Menu.Career.ThemeEditor.Intro"), TextAlignmentOptions.MidlineLeft);
            intro.fontStyle &= ~FontStyles.UpperCase;
            intro.color = HintColor;
            CareerSettingsParts.Top(intro.rectTransform, y, 50f, 20f, 20f);
            y += 66f;

            DescriptionRow(ref y, description);

            // Years.
            var years = NewRow(ref y, ROW_HEIGHT, 0f, _column);
            _yearOn = SectionToggle(years, _original.YearMin is not null || _original.YearMax is not null);
            SectionLabel(years, "Menu.Career.ThemeEditor.Year");
            _yearControls = Controls(years);
            var (firstYear, lastYear) = LibraryYears();
            _yearFrom = RangeField(years, _yearControls, _yearOn, true, _original.YearMin, YEAR_MIN, YEAR_MAX, firstYear);
            _yearTo = RangeField(years, _yearControls, _yearOn, false, _original.YearMax, YEAR_MIN, YEAR_MAX, lastYear);

            // Genres or artists: a song fits with one of either.
            var genreArtist = NewRow(ref y, ROW_HEIGHT, 0f, _column);
            _genreArtistOn = SectionToggle(genreArtist, _genres.Count > 0 || _artists.Count > 0);
            SectionLabel(genreArtist, "Menu.Career.ThemeEditor.GenreArtist");
            var hint = _parts.NewLabel(genreArtist.Background.transform, Localize.Key("Menu.Career.ThemeEditor.GenreArtistHint"),
                TextAlignmentOptions.MidlineRight);
            hint.fontStyle &= ~FontStyles.UpperCase;
            hint.color = HintColor;
            CareerSettingsParts.PlaceRight(hint.rectTransform, 30f, 640f);

            var subRows = CareerSettingsParts.Rect("Genre Artist Controls", _column);
            CareerSettingsParts.Stretch(subRows);
            _genreArtistControls = subRows.gameObject.AddComponent<CanvasGroup>();
            _genresText = PickerRow(ref y, subRows, "Menu.Career.ThemeEditor.Genres", () => PickGenres().Forget());
            _artistsText = PickerRow(ref y, subRows, "Menu.Career.ThemeEditor.Artists", () => PickArtists().Forget());

            // Sources.
            var sources = NewRow(ref y, ROW_HEIGHT, 0f, _column);
            _sourceOn = SectionToggle(sources, _sources.Count > 0);
            SectionLabel(sources, "Menu.Career.ThemeEditor.Sources");
            _sourceControls = Controls(sources);
            _sourcesText = PickerValue(sources, _sourceControls.transform, 560f, () => PickSources().Forget());

            // Band intensity.
            var intensity = NewRow(ref y, ROW_HEIGHT, 0f, _column);
            _intensityOn = SectionToggle(intensity, _original.HasIntensity);
            SectionLabel(intensity, "Menu.Career.ThemeEditor.Intensity");
            _intensityControls = Controls(intensity);
            _intensityFrom = RangeField(intensity, _intensityControls, _intensityOn, true, _original.BandIntensityMin,
                INTENSITY_MIN, INTENSITY_MAX, INTENSITY_MIN);
            _intensityTo = RangeField(intensity, _intensityControls, _intensityOn, false, _original.BandIntensityMax,
                INTENSITY_MIN, INTENSITY_MAX, INTENSITY_MAX);

            ShowChoices();
            Refresh();
            PushScheme();
        }

        private static List<string> Clean(string[] values)
        {
            return (values ?? Array.Empty<string>()).Where(value => !string.IsNullOrWhiteSpace(value))
                .Select(value => value.Trim()).ToList();
        }

        private Row NewRow(ref float y, float height, float indent, Transform parent)
        {
            var rect = CareerSettingsParts.Rect("Row", parent);
            CareerSettingsParts.Top(rect, y, height, indent);
            y += height;

            var row = new Row
            {
                Background = CareerSettingsParts.Fill("Background", rect, RowColor, true),
            };

            var divider = CareerSettingsParts.Fill("Divider", row.Background.transform, DividerColor);
            divider.rectTransform.anchorMin = Vector2.zero;
            divider.rectTransform.anchorMax = new Vector2(1, 0);
            divider.rectTransform.pivot = new Vector2(0.5f, 0);
            divider.rectTransform.sizeDelta = new Vector2(0, 2f);
            divider.rectTransform.anchoredPosition = Vector2.zero;

            row.Marker = CareerSettingsParts.Fill("Marker", row.Background.transform, MarkerColor);
            CareerSettingsParts.Place(row.Marker.rectTransform, 0f, 6f);

            var index = _rows.Count;
            _rows.Add(row);
            var pointer = row.Background.gameObject.AddComponent<CareerPointer>();
            pointer.Entered = () => Hover(index, -1);
            return row;
        }

        private static CanvasGroup Controls(Row row)
        {
            var rect = CareerSettingsParts.Rect("Controls", row.Background.transform);
            CareerSettingsParts.Stretch(rect);
            return rect.gameObject.AddComponent<CanvasGroup>();
        }

        private Toggle SectionToggle(Row row, bool on)
        {
            var cell = AddCell(row, row.Background.transform);
            CareerSettingsParts.Place(cell.Rect, 40f, _parts.ToggleSize.x, _parts.ToggleSize.y);
            var toggle = _parts.NewToggle(cell.Rect);
            toggle.isOn = on;
            toggle.onValueChanged.AddListener(_ => Refresh());
            cell.Confirm = () => toggle.isOn = !toggle.isOn;
            return toggle;
        }

        private void SectionLabel(Row row, string key)
        {
            var label = _parts.NewLabel(row.Background.transform, Localize.Key(key), TextAlignmentOptions.MidlineLeft);
            CareerSettingsParts.Place(label.rectTransform, 150f, 380f);
        }

        /// <summary>"From [  ]" or "To [  ]", on the right of the row.</summary>
        private NumberField RangeField(Row row, CanvasGroup controls, Toggle section, bool from, int? value,
            int min, int max, int start)
        {
            var right = from ? 30f + FIELD_WIDTH + 140f : 30f;

            var label = _parts.NewLabel(controls.transform,
                Localize.Key(from ? "Menu.Career.ThemeEditor.From" : "Menu.Career.ThemeEditor.To"), TextAlignmentOptions.MidlineRight);
            CareerSettingsParts.PlaceRight(label.rectTransform, right + FIELD_WIDTH + 16f, 110f);

            var cell = AddCell(row, controls.transform);
            CareerSettingsParts.PlaceRight(cell.Rect, right, FIELD_WIDTH, FIELD_HEIGHT);
            var (root, input) = _parts.NewInput(cell.Rect);
            CareerSettingsParts.Stretch(root, 4f, 4f, 4f, 4f);
            input.contentType = TMP_InputField.ContentType.IntegerNumber;
            input.characterLimit = 4;
            if (input.placeholder is TMP_Text placeholder)
            {
                placeholder.text = Localize.Key("Menu.Career.ThemeEditor.Any");
            }

            var field = new NumberField
            {
                Input = input,
                Min = min,
                Max = max,
                Start = Math.Clamp(start, min, max),
                Value = value is { } v ? Math.Clamp(v, min, max) : null,
                Section = section,
            };
            input.text = field.Value?.ToString() ?? string.Empty;
            input.onEndEdit.AddListener(text => SetNumber(field, int.TryParse(text?.Trim(), out var typed) ? typed : null));
            cell.Number = field;
            cell.Confirm = () => StartAdjusting(field);
            return field;
        }

        /// <summary>A row under Genre / Artist: what is picked, and the picker on click.</summary>
        private TextMeshProUGUI PickerRow(ref float y, Transform parent, string key, Action open)
        {
            var row = NewRow(ref y, SUB_ROW_HEIGHT, SUB_ROW_INDENT, parent);

            var label = _parts.NewLabel(row.Background.transform, Localize.Key(key), TextAlignmentOptions.MidlineLeft);
            CareerSettingsParts.Place(label.rectTransform, 70f, 260f);
            return PickerValue(row, row.Background.transform, 340f, open);
        }

        /// <summary>What is picked, from <paramref name="left"/> to the row's "›"; the picker on click.</summary>
        private TextMeshProUGUI PickerValue(Row row, Transform parent, float left, Action open)
        {
            // Under the text it frames.
            var cell = AddCell(row, parent);
            CareerSettingsParts.Stretch(cell.Rect, left - 20f, 14f, 10f, 10f);
            cell.Confirm = open;

            var value = _parts.NewLabel(parent, string.Empty, TextAlignmentOptions.MidlineRight);
            value.fontStyle &= ~FontStyles.UpperCase;
            CareerSettingsParts.Stretch(value.rectTransform, left, 70f);

            var arrow = _parts.NewLabel(parent, "›", TextAlignmentOptions.Center);
            CareerSettingsParts.PlaceRight(arrow.rectTransform, 24f, 40f);

            row.Background.GetComponent<CareerPointer>().Clicked = open;
            return value;
        }

        /// <summary>The show's description: shown under its name, like a built-in show's.</summary>
        private void DescriptionRow(ref float y, string description)
        {
            var row = NewRow(ref y, ROW_HEIGHT, 0f, _column);
            var label = _parts.NewLabel(row.Background.transform, Localize.Key("Menu.Career.ThemeEditor.Description"),
                TextAlignmentOptions.MidlineLeft);
            CareerSettingsParts.Place(label.rectTransform, 40f, 280f);

            var cell = AddCell(row, row.Background.transform);
            CareerSettingsParts.Stretch(cell.Rect, 340f, 30f, 6f, 6f);
            var (root, input) = _parts.NewInput(cell.Rect);
            CareerSettingsParts.Stretch(root, 4f, 4f, 4f, 4f);
            input.contentType = TMP_InputField.ContentType.Standard;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.characterLimit = DESCRIPTION_LIMIT;
            if (input.placeholder is TMP_Text placeholder)
            {
                placeholder.text = Localize.Key("Menu.Career.ThemeEditor.DescriptionHint");
            }

            input.text = description ?? string.Empty;
            cell.Confirm = () => input.ActivateInputField();
            _description = input;
        }

        private static Cell AddCell(Row row, Transform parent)
        {
            var cell = new Cell
            {
                Rect = CareerSettingsParts.Rect("Cell", parent),
            };
            // Behind the control, reaching a little past it.
            cell.Focus = CareerSettingsParts.Fill("Focus", cell.Rect, FocusColor);
            CareerSettingsParts.Stretch(cell.Focus.rectTransform, -4f, -4f, -4f, -4f);
            row.Cells.Add(cell);
            return cell;
        }

        private static (int First, int Last) LibraryYears()
        {
            var years = SongContainer.Songs.Select(song => song.YearAsNumber).Where(year => year is > 0 and < 10000).ToList();
            return years.Count == 0 ? (1960, DateTime.Now.Year) : (years.Min(), years.Max());
        }

        private void Hover(int row, int cell)
        {
            if (_adjusting is not null || _pickerOpen || row < 0 || row >= _rows.Count)
            {
                return;
            }

            _row = row;
            if (cell >= 0)
            {
                _cell = cell;
            }

            Refresh();
        }

        private void Refresh()
        {
            _yearControls.alpha = _yearOn.isOn ? 1f : OFF_ALPHA;
            _genreArtistControls.alpha = _genreArtistOn.isOn ? 1f : OFF_ALPHA;
            _intensityControls.alpha = _intensityOn.isOn ? 1f : OFF_ALPHA;
            _sourceControls.alpha = _sourceOn.isOn ? 1f : OFF_ALPHA;

            _cell = Math.Clamp(_cell, 0, Math.Max(0, _rows[_row].Cells.Count - 1));
            for (var r = 0; r < _rows.Count; r++)
            {
                var row = _rows[r];
                var current = r == _row;
                row.Background.color = current ? CurrentColor : RowColor;
                row.Marker.enabled = current;

                for (var c = 0; c < row.Cells.Count; c++)
                {
                    var cell = row.Cells[c];
                    // A row with one thing to do is shown by its own highlight.
                    cell.Focus.enabled = current && c == _cell && row.Cells.Count > 1;
                    cell.Focus.color = cell.Number is not null && cell.Number == _adjusting ? AdjustColor : FocusColor;
                }
            }
        }

        private void ShowChoices()
        {
            var any = Localize.Key("Menu.Career.ThemeEditor.Any");
            _genresText.text = _genres.Count > 0 ? string.Join(", ", _genres) : any;
            _artistsText.text = _artists.Count > 0 ? string.Join(", ", _artists) : any;
            _sourcesText.text = _sources.Count > 0 ? string.Join(", ", _sources) : any;
        }

        private void SetNumber(NumberField field, int? value)
        {
            field.Value = value is { } v ? Math.Clamp(v, field.Min, field.Max) : null;
            field.Input.SetTextWithoutNotify(field.Value?.ToString() ?? string.Empty);
            if (field.Value is not null)
            {
                field.Section.isOn = true;
            }

            Refresh();
        }

        private void Nudge(NumberField field, int delta)
        {
            SetNumber(field, field.Value is { } value ? value + delta : field.Start);
        }

        private async UniTaskVoid PickGenres()
        {
            var picked = await Pick("Menu.Career.ThemeEditor.Genres", CareerThemeEditor.LibraryGenres(_genres), _genres,
                CareerThemes.NormalizeGenre);
            if (picked is not null)
            {
                _genres = picked;
                ShowPicked();
            }
        }

        private async UniTaskVoid PickArtists()
        {
            var picked = await Pick("Menu.Career.ThemeEditor.Artists", CareerThemeEditor.LibraryArtists(_artists), _artists,
                CareerThemeEditor.ArtistKey);
            if (picked is not null)
            {
                _artists = picked;
                ShowPicked();
            }
        }

        private async UniTaskVoid PickSources()
        {
            var picked = await Pick("Menu.Career.ThemeEditor.Sources", CareerThemeEditor.LibrarySources(_sources),
                _sources, CareerThemeEditor.ArtistKey);
            if (picked is not null)
            {
                _sources = picked;
                if (_sources.Count > 0)
                {
                    _sourceOn.isOn = true;
                }

                ShowChoices();
                Refresh();
            }
        }

        private async UniTask<List<string>> Pick(string titleKey, List<string> items, List<string> chosen,
            Func<string, string> key)
        {
            if (_pickerOpen || _adjusting is not null)
            {
                return null;
            }

            _pickerOpen = true;
            ReleaseTextFocus();
            try
            {
                return await CareerThemePicker.Open((RectTransform) transform, _parts, Localize.Key(titleKey), items,
                    chosen, key);
            }
            finally
            {
                _pickerOpen = false;
            }
        }

        private void ShowPicked()
        {
            if (_genres.Count > 0 || _artists.Count > 0)
            {
                _genreArtistOn.isOn = true;
            }

            ShowChoices();
            Refresh();
        }

        private void PushScheme()
        {
            Navigator.Instance.PushSchemeImmediate(new NavigationScheme(new List<NavigationScheme.Entry>
            {
                // Up and Down reach every control (instruments have no Left or Right).
                new(MenuAction.Up, "Menu.Common.Up", () => Step(-1), hide: true),
                new(MenuAction.Down, "Menu.Common.Down", () => Step(1), hide: true),
                new(MenuAction.Left, "Menu.Common.Left", () => Move(0, -1), hide: true),
                new(MenuAction.Right, "Menu.Common.Right", () => Move(0, 1), hide: true),
                new(MenuAction.Green, "Menu.Common.Confirm", Confirm),
                new(MenuAction.Blue, "Menu.Career.ThemeEditor.Save", Save),
                new(MenuAction.Red, "Menu.Common.Cancel", Cancel),
            }, false));
        }

        /// <summary>To the next or previous control, row by row.</summary>
        private void Step(int delta)
        {
            if (_pickerOpen)
            {
                return;
            }

            var cells = _rows.SelectMany((row, r) => row.Cells.Select((_, c) => (r, c))).ToList();
            var at = Math.Max(0, cells.IndexOf((_row, _cell)));
            (_row, _cell) = cells[(at + delta + cells.Count) % cells.Count];
            Refresh();
        }

        private void Move(int rows, int cells)
        {
            if (_pickerOpen)
            {
                return;
            }

            if (rows != 0)
            {
                _row = (_row + rows + _rows.Count) % _rows.Count;
            }

            if (cells != 0)
            {
                _cell = Math.Clamp(_cell + cells, 0, Math.Max(0, _rows[_row].Cells.Count - 1));
            }

            Refresh();
        }

        private void Confirm()
        {
            if (_pickerOpen)
            {
                return;
            }

            var row = _rows[_row];
            if (_cell < row.Cells.Count)
            {
                row.Cells[_cell].Confirm?.Invoke();
            }

            if (this != null)
            {
                Refresh();
            }
        }

        /// <summary>
        /// Green on a number: Up and Down change it (holding repeats) until Green or Red. With a mouse or
        /// keyboard, type into the field instead.
        /// </summary>
        private void StartAdjusting(NumberField field)
        {
            ReleaseTextFocus();
            _adjusting = field;
            Refresh();
            Navigator.Instance.PushSchemeImmediate(new NavigationScheme(new List<NavigationScheme.Entry>
            {
                new(MenuAction.Up, "Menu.Career.ThemeEditor.Up", () => Nudge(field, 1)),
                new(MenuAction.Down, "Menu.Career.ThemeEditor.Down", () => Nudge(field, -1)),
                new(MenuAction.Yellow, "Menu.Career.ThemeEditor.Clear", () => SetNumber(field, null)),
                new(MenuAction.Green, "Menu.Career.ThemeEditor.Done", StopAdjusting),
                new(MenuAction.Red, "Menu.Career.ThemeEditor.Done", StopAdjusting, hide: true),
            }, false));
        }

        // A text field being typed in blocks navigation (see Navigator), so leave it first.
        private static void ReleaseTextFocus()
        {
            if (EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
        }

        private void StopAdjusting()
        {
            if (_adjusting is null)
            {
                return;
            }

            _adjusting = null;
            Navigator.Instance.PopScheme();
            Refresh();
        }

        private void Save()
        {
            // Saving with the mouse while a number is still being typed comes before its end-edit
            foreach (var field in new[] { _yearFrom, _yearTo, _intensityFrom, _intensityTo })
            {
                if (field.Input.isFocused)
                {
                    SetNumber(field, int.TryParse(field.Input.text?.Trim(), out var typed) ? typed : null);
                }
            }

            var theme = new CareerGigTheme(_original)
            {
                YearMin = null,
                YearMax = null,
                Genres = null,
                Artists = null,
                Sources = null,
                BandIntensityMin = null,
                BandIntensityMax = null,
            };

            if (_yearOn.isOn)
            {
                (theme.YearMin, theme.YearMax) = Ordered(_yearFrom.Value, _yearTo.Value);
            }

            if (_genreArtistOn.isOn)
            {
                theme.Genres = _genres.Count > 0 ? _genres.ToArray() : null;
                theme.Artists = _artists.Count > 0 ? _artists.ToArray() : null;
            }

            if (_sourceOn.isOn && _sources.Count > 0)
            {
                theme.Sources = _sources.ToArray();
            }

            if (_intensityOn.isOn)
            {
                (theme.BandIntensityMin, theme.BandIntensityMax) = Ordered(_intensityFrom.Value, _intensityTo.Value);
            }

            var description = _description.text?.Trim();
            Close(new CareerThemeEditor.Result
            {
                Theme = theme,
                Description = string.IsNullOrEmpty(description) ? null : description,
            });
        }

        private static (int?, int?) Ordered(int? from, int? to) => from > to ? (to, from) : (from, to);

        private void Cancel() => Close(null);

        /// <summary>Cancels a page left open under <paramref name="root"/>, as when its menu closes.</summary>
        public static void CancelIn(Transform root)
        {
            foreach (var page in root.GetComponentsInChildren<CareerThemePage>(true))
            {
                page.Cancel();
            }
        }

        private void Close(CareerThemeEditor.Result result)
        {
            if (_done is null)
            {
                return;
            }

            GetComponentInChildren<CareerThemePicker>(true)?.Close();
            StopAdjusting();
            Navigator.Instance.PopScheme();
            _parts.Destroy();
            var done = _done;
            _done = null;
            Destroy(gameObject);
            done.TrySetResult(result);
        }
    }
}
