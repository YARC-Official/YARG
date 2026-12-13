using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.UI;
using YARG.Career;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.Settings;
using YARG.Settings.Customization;
using YARG.Settings.Types;
using YARG.Song;
using Object = UnityEngine.Object;

namespace YARG.Settings.Metadata
{
    public partial class TourPresetSubTab : PresetSubTab<TourPreset>
    {
        private const string TOUR_EDITOR_KEY = "Settings.PresetSetting.TourEditor";

        private GameObject _careerInfoPrefab;
        private GameObject _careerAddRowPrefab;
        private GameObject _tourShowPrefab;
        private GameObject _careerSongPrefab;
        private readonly TourPresetPreviewBuilder _careerPreview;

        public TourPresetSubTab(CustomContent<TourPreset> customContent, IPreviewBuilder previewBuilder = null,
            bool hasDescriptions = true) : base(customContent,
            previewBuilder ?? new TourPresetPreviewBuilder(), hasDescriptions)
        {
            _careerPreview = (TourPresetPreviewBuilder) PreviewBuilder;
        }

        public override void BuildSettingTab(Transform container, NavigationGroup navGroup)
        {
            if (_presetRef == null)
            {
                return;
            }

            _fieldIndex = 0;

            // Header: Career Information
            _ = SpawnHeader(container, "TourInformation");
            _fieldIndex++;

            // Editable TourPreset metadata fields
            CreateField(container, navGroup, nameof(TourPreset), nameof(TourPreset.Description),
                new StringSetting(_presetRef.Description ?? string.Empty, val =>
                {
                    _presetRef.Description = val;
                    Save();
                }));

            CreateField(container, navGroup, nameof(TourPreset), nameof(TourPreset.BackgroundImageName),
                new FileInfoSetting(_presetRef.BackgroundImageName, _presetRef,
                    nameof(TourPreset.BackgroundImageName), val =>
                    {
                        _presetRef.BackgroundImageName = val;
                        Save();
                    }));

            CreateField(container, navGroup, nameof(TourPreset), nameof(TourPreset.Source),
                new StringSetting(_presetRef.Source ?? string.Empty, val =>
                {
                    _presetRef.Source = val;
                    Save();
                }));

            // Header: Career Shows
            var showsHeader = SpawnCareerInfo(container);
            Action onAddShow = ReadOnlyFields
                ? null
                : AddEmptyShowAndEdit;
            showsHeader.Initialize(Localize.Key("Settings.Header.TourShows"), null, null, null, null, null);
            showsHeader.SetButtonsVisible(false);
            _fieldIndex++;

            var shows = _presetRef.Shows;
            if (shows == null || shows.Count == 0)
            {
                AddTrailingShowButton(container, navGroup, onAddShow, false);
                return;
            }

            int summaryRowIndex = 0;
            for (int t = 0; t < shows.Count; t++)
            {
                int showIndex = t;
                var show = shows[showIndex];

                string showName = string.IsNullOrWhiteSpace(show.Name) ? "..." : show.Name;
                string showTitle = Localize.KeyFormat(TOUR_EDITOR_KEY + ".ShowTitle", showIndex + 1, showName);
                string showDetails = FormatShowDetails(show);

                var showHeader = SpawnTourShow(container);
                void RefreshShowSummary()
                {
                    string currentName = string.IsNullOrWhiteSpace(show.Name) ? "..." : show.Name;
                    string currentDetails = FormatShowDetails(show);
                    showHeader.SetText(Localize.KeyFormat(TOUR_EDITOR_KEY + ".ShowTitle",
                        showIndex + 1, currentName) + currentDetails);
                    showHeader.SetDetailsTitle(currentName);
                }
                Action onAddSong = ReadOnlyFields ? null : () => AddEmptySongAndEdit(show);
                Action onEditShow = ReadOnlyFields ? null : () => ShowEditShowDialog(show, RefreshShowSummary);
                Action onUpShow = (ReadOnlyFields || showIndex == 0)
                    ? null
                    : () =>
                    {
                        _presetRef.MoveShow(showIndex, showIndex - 1);
                        SaveAndRefresh(show);
                    };
                Action onDownShow = (ReadOnlyFields || showIndex >= shows.Count - 1)
                    ? null
                    : () =>
                    {
                        _presetRef.MoveShow(showIndex, showIndex + 1);
                        SaveAndRefresh(show);
                    };
                Action onRemoveShow = ReadOnlyFields
                    ? null
                    : () =>
                    {
                        _presetRef.RemoveShowAt(showIndex);
                        SaveAndRefresh();
                    };

                showHeader.Initialize(showTitle + showDetails, onAddSong, onEditShow, onUpShow, onDownShow,
                    onRemoveShow, marquee: true);
                showHeader.UseSettingRowStyle(summaryRowIndex++ % 2 != 0);
                // An empty details title is treated by SettingsMenu as a row with
                // no editor, so use the same visible placeholder as the summary.
                showHeader.SetDetailsTitle(showName);
                showHeader.SetRowIdentity(show);
                showHeader.SetRowActions(false, onUpShow, onDownShow, onRemoveShow);
                AddCareerRowNavigation(navGroup, showHeader,
                    () => ShowEditShowDialog(show, RefreshShowSummary));
                _fieldIndex++;

                // Render songs in this show
                var songs = show.Songs;
                if (songs == null || songs.Length == 0)
                {
                    // The Add Song action below is the empty-state affordance.
                }
                else
                {
                    // The show's own songs come first; its user-pick slots follow them and are not listed,
                    // so the last song that can be moved is the last of its own.
                    int lastOwnIndex = Array.FindLastIndex(songs, own => own is { IsUserPick: false });

                    for (int s = 0; s < songs.Length; s++)
                    {
                        int songIndex = s;
                        var song = songs[songIndex];

                        // User-pick slots are made from the show's User Picks field, not edited as songs.
                        if (song.IsUserPick)
                        {
                            continue;
                        }

                        if (song.SongEntry == null)
                        {
                            song.RefreshSongEntry();
                        }

                        string songLabel = FormatSongSummary(song, songIndex, out string songDetailsTitle);

                        var songHeader = SpawnCareerSong(container);
                        void RefreshSongSummary()
                        {
                            string label = FormatSongSummary(song, songIndex, out string detailsTitle);
                            songHeader.SetText(label);
                            songHeader.SetDetailsTitle(detailsTitle);
                        }
                        Action onEditSong = ReadOnlyFields ? null : () =>
                            ShowEditSongDialog(song, RefreshSongSummary);
                        bool isFirstSongInCareer = showIndex == 0 && songIndex == 0;
                        bool isLastSongInCareer = showIndex == shows.Count - 1 &&
                            songIndex >= lastOwnIndex;

                        Action onUpSong = (ReadOnlyFields || isFirstSongInCareer)
                            ? null
                            : () =>
                            {
                                if (songIndex > 0)
                                {
                                    show.MoveSong(songIndex, songIndex - 1);
                                }
                                else
                                {
                                    show.RemoveSongAt(songIndex);
                                    shows[showIndex - 1].AddSong(song);
                                }
                                SaveAndRefresh(song);
                            };
                        Action onDownSong = (ReadOnlyFields || isLastSongInCareer)
                            ? null
                            : () =>
                            {
                                if (songIndex < lastOwnIndex)
                                {
                                    show.MoveSong(songIndex, songIndex + 1);
                                }
                                else
                                {
                                    show.RemoveSongAt(songIndex);
                                    shows[showIndex + 1].InsertSong(0, song);
                                }
                                SaveAndRefresh(song);
                            };
                        Action onRemoveSong = ReadOnlyFields
                            ? null
                            : () =>
                            {
                                show.RemoveSongAt(songIndex);
                                SaveAndRefresh();
                            };

                        songHeader.Initialize(songLabel, null, onEditSong, onUpSong, onDownSong, onRemoveSong,
                            marquee: true);
                        songHeader.UseSettingRowStyle(summaryRowIndex++ % 2 != 0);
                        songHeader.SetDetailsTitle(songDetailsTitle);
                        songHeader.SetRowIdentity(song);
                        songHeader.SetRowActions(true, onUpSong, onDownSong, onRemoveSong);
                        AddCareerRowNavigation(navGroup, songHeader,
                            () => ShowEditSongDialog(song, RefreshSongSummary));
                        _fieldIndex++;
                    }
                }

                AddTrailingSongButton(container, navGroup, onAddSong, summaryRowIndex++ % 2 != 0);
            }

            AddTrailingShowButton(container, navGroup, onAddShow, summaryRowIndex % 2 != 0);
        }

        private void AddTrailingShowButton(Transform container, NavigationGroup navGroup, Action onAddShow,
            bool alternate)
        {
            if (onAddShow == null)
            {
                return;
            }

            var addShowRow = SpawnCareerAddRow(container);
            addShowRow.Initialize(string.Empty, onAddShow, null, null, null, null);
            addShowRow.ConfigureAsStandaloneAddButton(EditorText("AddShow"), 24, alternate);

            var navigatable = RuntimeNavigatable.Attach(addShowRow.gameObject, onAddShow);
            addShowRow.TightenStandaloneButtonOutline();
            navGroup.AddNavigatable(navigatable);
            _fieldIndex++;
        }

        private void AddTrailingSongButton(Transform container, NavigationGroup navGroup, Action onAddSong,
            bool alternate)
        {
            if (onAddSong == null)
            {
                return;
            }

            var addSongRow = SpawnCareerAddRow(container);
            addSongRow.Initialize(string.Empty, onAddSong, null, null, null, null);
            addSongRow.ConfigureAsStandaloneAddButton(EditorText("AddSong"), 48, alternate);

            var navigatable = RuntimeNavigatable.Attach(addSongRow.gameObject, onAddSong);
            addSongRow.TightenStandaloneButtonOutline();
            navGroup.AddNavigatable(navigatable);
            _fieldIndex++;
        }

        private void Save()
        {
            if (_presetRef != null && !_presetRef.DefaultPreset)
            {
                CustomContentManager.Careers.SavePresetFile(_presetRef);
                SettingsMenu.Instance?.OnSettingChanged();
            }
        }

        private void SaveAndRefresh()
        {
            Save();
            SettingsMenu.Instance?.RefreshSettingsKeepPosition();
        }

        private void SaveAndRefresh(object rowIdentity)
        {
            Save();
            SettingsMenu.Instance?.RefreshSettingsAndSelectCareerRow(rowIdentity);
        }

        public void ClearEditor()
        {
            _careerPreview.Show(Array.Empty<TourPresetPreviewBuilder.Field>());
        }

        private void AddCareerRowNavigation(NavigationGroup navGroup, CareerHeader row, Action showActions)
        {
            row.SetShowDetails(showActions);
            var navigatable = RuntimeNavigatable.Attach(row.gameObject, _careerPreview.FocusSettings);
            var selectionVisual = navigatable.SelectionVisual;
            navigatable.SelectionVisual = selected =>
            {
                selectionVisual?.Invoke(selected);
                if (selected)
                {
                    row.ShowDetails();
                }
            };
            navGroup.AddNavigatable(navigatable);
        }

        private sealed class CareerEnumSetting<T> : DropdownSetting<T> where T : Enum
        {
            private readonly Func<T, string> _formatter;

            public CareerEnumSetting(T value, Action<T> onChange, Func<T, string> formatter = null)
                : base(value, onChange, localizable: false)
            {
                _formatter = formatter;
            }

            public override string ValueToString(T value) =>
                _formatter?.Invoke(value) ?? FormatEnumValue(value);
        }

        private DropdownSetting<T> CreateEnumSetting<T>(T value, Action<T> onChange,
            Func<T, string> formatter = null) where T : Enum
        {
            var setting = new CareerEnumSetting<T>(value, newValue =>
            {
                onChange(newValue);
                Save();
            }, formatter);
            foreach (T possibleValue in Enum.GetValues(typeof(T)))
            {
                setting.Add(possibleValue);
            }
            return setting;
        }

        private static string EditorText(string key) => Localize.Key($"{TOUR_EDITOR_KEY}.{key}");

        private static string FieldText(string key) => Localize.Key($"{TOUR_EDITOR_KEY}.Fields.{key}");

        private static string FormatEnumValue<T>(T value) where T : Enum =>
            Localize.Key($"{TOUR_EDITOR_KEY}.Enums.{typeof(T).Name}.{value}");

        private static string FormatSessionLength(CareerCompletionMode value) => FormatEnumValue(value);

        private string FormatShowDetails(TourShow show)
        {
            string bonus = show.IsBonus ? EditorText("BonusSummary") : string.Empty;
            return Localize.KeyFormat(TOUR_EDITOR_KEY + ".ShowDetails", bonus, show.UnlockCriteria,
                FormatEnumValue(show.UnlockType), FormatSessionLength(show.CompletionMode),
                FormatEnumValue(show.VenueSize)) + ShowWarningSummary(show);
        }

        private static string FormatSongSummary(CareerSong song, int songIndex, out string detailsTitle)
        {
            string songName = song.SongEntry != null
                ? song.SongEntry.Name.Original
                : (!string.IsNullOrEmpty(song.Description)
                    ? song.Description
                    : (song.ShortName ?? song.SongTuple?.Title ?? song.SongId?.ToString() ??
                        EditorText("UnknownSong")));
            string artistName = song.SongEntry != null
                ? song.SongEntry.Artist.Original
                : (song.SongTuple?.Artist ?? EditorText("UnknownArtist"));

            // Only the active identifier determines whether this row has a
            // selection. Ignore stale values belonging to other modes.
            bool hasSelectedIdentifier = song.Identifier switch
            {
                CareerSongIdentifier.SongId => song.SongId.HasValue && song.SongId.Value != Guid.Empty,
                CareerSongIdentifier.SongHash => song.SongHash.HasValue,
                CareerSongIdentifier.ShortName => !string.IsNullOrWhiteSpace(song.ShortName),
                CareerSongIdentifier.SongTuple => song.SongTuple.HasValue &&
                    (!string.IsNullOrWhiteSpace(song.SongTuple.Value.Title) ||
                     !string.IsNullOrWhiteSpace(song.SongTuple.Value.Artist) ||
                     !string.IsNullOrWhiteSpace(song.SongTuple.Value.Source) ||
                     !string.IsNullOrWhiteSpace(song.SongTuple.Value.Charter)),
                _ => false,
            };
            bool isClearedSong = song.SongEntry == null && !hasSelectedIdentifier;
            detailsTitle = isClearedSong ? "..." : songName;
            return isClearedSong
                ? Localize.KeyFormat(TOUR_EDITOR_KEY + ".EmptySongSummary", songIndex + 1,
                    FormatEnumValue(song.Identifier))
                : Localize.KeyFormat(TOUR_EDITOR_KEY + ".SongSummary", songIndex + 1, artistName,
                    songName, FormatEnumValue(song.Identifier));
        }

        private void ShowEditShowDialog(TourShow show, Action onInputBlur = null, string selectLabel = null)
        {
            bool editable = !ReadOnlyFields;
            bool isFirstShow = _presetRef?.Shows.Count > 0 && ReferenceEquals(_presetRef.Shows[0], show);

            var fields = new List<TourPresetPreviewBuilder.Field>
            {
                new(FieldText("Name"), new StringSetting(show.Name ?? string.Empty, value =>
                {
                    show.Name = value;
                    Save();
                }), editable),
                new(FieldText("Description"), new StringSetting(show.Description ?? string.Empty, value =>
                {
                    show.Description = value;
                    Save();
                }), editable),
            };

            fields.AddRange(new TourPresetPreviewBuilder.Field[]
            {
                new(FieldText("UnlockCriteria"), CreateEnumSetting(show.UnlockType, value => show.UnlockType = value), editable),
                new(FieldText("UnlockThreshold"), new IntSetting(show.UnlockCriteria, min: 0, onChange: value =>
                {
                    show.UnlockCriteria = value;
                    Save();
                }), editable, !isFirstShow),
                new(FieldText("UnlockText"), new StringSetting(show.CustomUnlockText ?? string.Empty, value =>
                {
                    show.CustomUnlockText = value;
                    Save();
                }), editable, !isFirstShow),
                new(FieldText("IsBonusShow"), new ToggleSetting(show.IsBonus, value =>
                {
                    show.IsBonus = value;
                    Save();
                }), editable),
                new(FieldText("SessionLength"), CreateEnumSetting(show.CompletionMode,
                    value => show.CompletionMode = value, FormatSessionLength), editable),
                new(FieldText("VenueSize"), CreateEnumSetting(show.VenueSize, value => show.VenueSize = value), editable),
                new(FieldText("VenueHint"), new StringSetting(show.VenueHint ?? string.Empty, value =>
                {
                    show.VenueHint = value;
                    Save();
                }), editable),
                new(FieldText("BonusMediaType"), CreateEnumSetting(show.CompletionBonus, value =>
                {
                    show.CompletionBonus = value;
                    bool hasBonusMedia = !isFirstShow && value != CompletionBonusType.None;
                    _careerPreview.SetFieldVisible(FieldText("BonusMediaFile"), hasBonusMedia);
                    _careerPreview.SetFieldVisible(FieldText("BonusMediaText"), hasBonusMedia);
                }), editable, !isFirstShow),
                new(FieldText("BonusMediaFile"), new FileInfoSetting(show.MediaFilename, _presetRef,
                    nameof(TourShow.MediaFilename), value =>
                    {
                        show.MediaFilename = value;
                        Save();
                    }), editable, !isFirstShow && show.CompletionBonus != CompletionBonusType.None),
                new(FieldText("BonusMediaText"), new StringSetting(show.CompletionBonusText ?? string.Empty, value =>
                {
                    show.CompletionBonusText = value;
                    Save();
                }), editable, !isFirstShow && show.CompletionBonus != CompletionBonusType.None),
            });

            fields.InsertRange(0, ShowWarningFields(show));
            fields.AddRange(ShowFanFields(show, editable));
            fields.AddRange(ShowSetlistFields(show, editable));
            fields.AddRange(ShowThemeFields(show, editable));

            int selected = fields.FindIndex(field => field.Label == selectLabel);
            _careerPreview.Show(fields, selected >= 0 ? selected : (int?) null, onInputBlur);
        }


        private void AddEmptySongAndEdit(TourShow show)
        {
            var song = new CareerSong
            {
                Id = Guid.NewGuid(),
                Identifier = CareerSongIdentifier.SongId,
                Description = string.Empty,
            };

            show.AddSong(song);
            SaveAndRefresh(song);
            _careerPreview.FocusFirstDropdownAndOpen();
        }

        private void AddEmptyShowAndEdit()
        {
            var show = new TourShow
            {
                Id = Guid.NewGuid(),
                Name = string.Empty,
                Description = string.Empty,
                UnlockType = UnlockType.StarCount,
                UnlockCriteria = 0,
                VenueSize = VenueSize.NotSpecified,
                CompletionMode = CareerCompletionMode.SingleSong,
                Songs = Array.Empty<CareerSong>(),
            };

            _presetRef.AddShow(show);
            SaveAndRefresh(show);
            _careerPreview.FocusFirstInput();
        }

        private void ShowEditSongDialog(CareerSong song, Action onSummaryChanged = null)
        {
            if (song.SongId.HasValue || song.SongHash.HasValue || !string.IsNullOrEmpty(song.ShortName) ||
                song.SongTuple.HasValue)
            {
                song.RefreshSongEntry();
            }
            if (song.SongEntry != null && song.Identifier == CareerSongIdentifier.SongId &&
                !HasSongId(song.SongEntry))
            {
                song.UpdateIdentifier(CareerSongIdentifier.SongHash, song.SongEntry);
                Save();
                onSummaryChanged?.Invoke();
            }
            var state = new SongFilterState(song, onSummaryChanged);
            ShowSongFields(state);
        }

        private static bool HasSongId(SongEntry song) =>
            song != null && Guid.TryParse(song.YargGuid, out Guid guid) && guid != Guid.Empty;

        private static bool HasShortName(SongEntry song) =>
            song is RBCONEntry rbconEntry && !string.IsNullOrEmpty(rbconEntry.RBSongId);

        private enum SongFacet
        {
            Song,
            Artist,
            Source,
            Charter,
        }

        /// <summary>
        /// Tracks which facets the user has deliberately chosen. The displayed values always describe the
        /// resolved song, while only deliberate choices constrain the option lists. This lets any of the four
        /// dropdowns be the first filter without the initially displayed song over-constraining the others.
        /// </summary>
        private sealed class SongFilterState
        {
            public readonly CareerSong CareerSong;
            public readonly Action SummaryChanged;
            public readonly HashSet<SongFacet> ActiveFacets = new();
            public bool LockAllFacets;

            public string Song;
            public string Artist;
            public string Source;
            public string Charter;

            public SongFilterState(CareerSong song, Action summaryChanged)
            {
                CareerSong = song;
                SummaryChanged = summaryChanged;
                LockAllFacets = song.SongEntry != null;
                Song = song.SongEntry?.Name.Original ?? song.SongTuple?.Title ?? song.Description ?? string.Empty;
                Artist = song.SongEntry?.Artist.Original ?? song.SongTuple?.Artist ?? string.Empty;
                string rawSource = song.SongEntry?.Source.Original ?? song.SongTuple?.Source ?? string.Empty;
                Source = string.IsNullOrWhiteSpace(rawSource)
                    ? string.Empty
                    : SongSources.SourceToGameName(rawSource);
                Charter = song.SongEntry?.Charter.Original ?? song.SongTuple?.Charter ?? string.Empty;
            }
        }

        private void ShowSongFields(SongFilterState state, int? selectedIndex = null)
        {
            CareerSong song = state.CareerSong;

            bool editable = !ReadOnlyFields;

            bool songIdAvailable = song.SongEntry == null || HasSongId(song.SongEntry);
            bool shortNameAvailable = song.Identifier == CareerSongIdentifier.ShortName ||
                HasShortName(song.SongEntry);
            var identifierSetting = new CareerEnumSetting<CareerSongIdentifier>(song.Identifier, value =>
            {
                song.UpdateIdentifier(value);
                Save();
                state.SummaryChanged?.Invoke();
            });

            if (songIdAvailable)
            {
                identifierSetting.Add(CareerSongIdentifier.SongId);
            }
            identifierSetting.Add(CareerSongIdentifier.SongHash);
            if (shortNameAvailable)
            {
                identifierSetting.Add(CareerSongIdentifier.ShortName);
            }
            identifierSetting.Add(CareerSongIdentifier.SongTuple);

            _careerPreview.Show(new TourPresetPreviewBuilder.Field[]
            {
                new(FieldText("Song"), CreateSongFacetSetting(state, SongFacet.Song), editable),
                new(FieldText("Artist"), CreateSongFacetSetting(state, SongFacet.Artist), editable),
                new(FieldText("Source"), CreateSongFacetSetting(state, SongFacet.Source), editable),
                new(FieldText("Charter"), CreateSongFacetSetting(state, SongFacet.Charter), editable),
                new(EditorText("Clear"), () => ClearSongFacets(state), MenuData.Colors.CancelButton,
                    visible: editable),
                new(FieldText("Identifier"), identifierSetting, editable),
                new(FieldText("FallbackDescription"), new StringSetting(song.Description ?? string.Empty, value =>
                {
                    song.Description = value;
                    Save();
                }), editable),
            }.Concat(SongSetlistFields(state, editable)).ToArray(),
                selectedIndex, state.SummaryChanged);
        }

        private SearchableDropdownSetting<string> CreateSongFacetSetting(SongFilterState state, SongFacet facet)
        {
            string currentValue = GetFacetValue(state, facet);
            var setting = new SearchableDropdownSetting<string>(currentValue,
                value => SelectSongFacet(state, facet, value), localizable: false);

            // A resolved song, or a facet the user deliberately selected while
            // resolving one, is immutable until the explicit Clear action.
            if (state.LockAllFacets || state.ActiveFacets.Contains(facet))
            {
                setting.Add(currentValue);
                return setting;
            }

            if (string.IsNullOrWhiteSpace(currentValue))
            {
                setting.Add(string.Empty);
            }

            IEnumerable<string> values = SongContainer.Songs
                .Where(entry => MatchesActiveFacets(entry, state, facet))
                .Select(entry => GetFacetValue(entry, facet))
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(value => value, StringComparer.OrdinalIgnoreCase);

            foreach (string value in values)
            {
                setting.Add(value);
            }

            // Keep unresolved/custom career entries visible even when their metadata is not in the library.
            if (!string.IsNullOrWhiteSpace(currentValue) &&
                !setting.Any(value => string.Equals(value, currentValue, StringComparison.OrdinalIgnoreCase)))
            {
                setting.Add(currentValue);
            }

            return setting;
        }

        private void SelectSongFacet(SongFilterState state, SongFacet facet, string value)
        {
            SetFacetValue(state, facet, value);
            bool clearingFacet = string.IsNullOrWhiteSpace(value);

            if (clearingFacet)
            {
                state.ActiveFacets.Remove(facet);
            }
            else
            {
                state.ActiveFacets.Add(facet);
            }

            SongEntry[] matches = SongContainer.Songs
                .Where(entry => MatchesActiveFacets(entry, state))
                .OrderBy(entry => entry.Name.Original, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.Artist.Original, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.Source.Original, StringComparer.OrdinalIgnoreCase)
                .ThenBy(entry => entry.Charter.Original, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            // A deliberate choice filters the other facets, but must not silently
            // choose their first value. Fill an unchosen facet only when every
            // remaining song agrees on its value; otherwise leave it blank so the
            // user can make the next disambiguating choice.
            foreach (SongFacet otherFacet in Enum.GetValues(typeof(SongFacet)))
            {
                if (state.ActiveFacets.Contains(otherFacet)) continue;
                if (clearingFacet && otherFacet == facet) continue;

                string[] values = matches
                    .Select(entry => GetFacetValue(entry, otherFacet))
                    .Where(candidate => !string.IsNullOrWhiteSpace(candidate))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(2)
                    .ToArray();

                SetFacetValue(state, otherFacet, values.Length == 1 ? values[0] : string.Empty);
            }

            bool allFacetsResolved = Enum.GetValues(typeof(SongFacet))
                .Cast<SongFacet>()
                .All(candidate => !string.IsNullOrWhiteSpace(GetFacetValue(state, candidate)));

            if (!allFacetsResolved)
            {
                ShowSongFields(state, (int) facet);
                return;
            }

            // Multiple library records can share the same four displayed facets.
            // Prefer the current entry in that case, otherwise use their stable sort.
            SongEntry selected = state.CareerSong.SongEntry != null &&
                matches.Contains(state.CareerSong.SongEntry)
                    ? state.CareerSong.SongEntry
                    : matches.FirstOrDefault();

            if (selected == null)
            {
                ShowSongFields(state, (int) facet);
                return;
            }

            state.Song = selected.Name.Original;
            state.Artist = selected.Artist.Original;
            state.Source = SongSources.SourceToGameName(selected.Source.Original);
            state.Charter = selected.Charter.Original;

            CareerSongIdentifier identifier = state.CareerSong.Identifier;
            if (identifier == CareerSongIdentifier.ShortName && !HasShortName(selected))
            {
                identifier = CareerSongIdentifier.SongId;
            }
            if (identifier == CareerSongIdentifier.SongId && !HasSongId(selected))
            {
                identifier = CareerSongIdentifier.SongHash;
            }

            state.CareerSong.UpdateIdentifier(identifier, selected);
            // Rebuild the career list as well as the editor so the resolved
            // title/artist replaces the fallback identifier immediately.
            SaveAndRefresh(state.CareerSong);
        }

        private void ClearSongFacets(SongFilterState state)
        {
            if (ReadOnlyFields)
            {
                return;
            }

            state.Song = string.Empty;
            state.Artist = string.Empty;
            state.Source = string.Empty;
            state.Charter = string.Empty;
            state.ActiveFacets.Clear();
            state.LockAllFacets = false;

            state.CareerSong.SongId = null;
            state.CareerSong.SongHash = null;
            state.CareerSong.ShortName = null;
            state.CareerSong.SongTuple = null;
            state.CareerSong.SongEntry = null;

            SaveAndRefresh(state.CareerSong);
        }

        private static bool MatchesActiveFacets(SongEntry entry, SongFilterState state,
            SongFacet? excludedFacet = null)
        {
            foreach (SongFacet facet in state.ActiveFacets)
            {
                if (facet == excludedFacet)
                {
                    continue;
                }

                if (!string.Equals(GetFacetValue(entry, facet), GetFacetValue(state, facet),
                    StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return true;
        }

        private static string GetFacetValue(SongEntry entry, SongFacet facet)
        {
            return facet switch
            {
                SongFacet.Song => entry.Name.Original,
                SongFacet.Artist => entry.Artist.Original,
                SongFacet.Source => SongSources.SourceToGameName(entry.Source.Original),
                SongFacet.Charter => entry.Charter.Original,
                _ => string.Empty,
            };
        }

        private static string GetFacetValue(SongFilterState state, SongFacet facet)
        {
            return facet switch
            {
                SongFacet.Song => state.Song,
                SongFacet.Artist => state.Artist,
                SongFacet.Source => state.Source,
                SongFacet.Charter => state.Charter,
                _ => string.Empty,
            };
        }

        private static void SetFacetValue(SongFilterState state, SongFacet facet, string value)
        {
            switch (facet)
            {
                case SongFacet.Song: state.Song = value; break;
                case SongFacet.Artist: state.Artist = value; break;
                case SongFacet.Source: state.Source = value; break;
                case SongFacet.Charter: state.Charter = value; break;
            }
        }


        /// <summary>
        /// Spawns a career header into <see cref="container"/>. Caller is responsible for calling Initialize on the returned header.
        /// </summary>
        /// <param name="container"></param>
        /// <returns></returns>
        private CareerHeader SpawnCareerInfo(Transform container)
        {
            if (_careerInfoPrefab == null)
            {
                _careerInfoPrefab = Addressables.LoadAssetAsync<GameObject>("SettingTab/CareerHeader")
                    .WaitForCompletion();
            }

            var go = Object.Instantiate(_careerInfoPrefab, container);
            var header = go.GetComponent<CareerHeader>();
            return header;
        }

        private CareerHeader SpawnCareerAddRow(Transform container)
        {
            if (_careerAddRowPrefab == null)
            {
                _careerAddRowPrefab = Addressables.LoadAssetAsync<GameObject>("SettingTab/CareerAddRow")
                    .WaitForCompletion();
            }

            return Object.Instantiate(_careerAddRowPrefab, container).GetComponent<CareerHeader>();
        }

        /// <summary>
        /// Spawns a career show into <see cref="container"/>. Caller is responsible for calling Initialize on the returned show.
        /// </summary>
        /// <param name="container"></param>
        /// <returns></returns>
        private CareerHeader SpawnTourShow(Transform container)
        {
            if (_tourShowPrefab == null)
            {
                _tourShowPrefab =
                    Addressables.LoadAssetAsync<GameObject>("SettingTab/TourShow").WaitForCompletion();
            }

            var go = Object.Instantiate(_tourShowPrefab, container);
            var header = go.GetComponent<CareerHeader>();
            return header;
        }

        /// <summary>
        /// Spawns a career song into <see cref="container"/>. Caller is responsible for calling Initialize on the returned song.
        /// </summary>
        /// <param name="container"></param>
        /// <returns></returns>
        private CareerHeader SpawnCareerSong(Transform container)
        {
            if (_careerSongPrefab == null)
            {
                _careerSongPrefab =
                    Addressables.LoadAssetAsync<GameObject>("SettingTab/CareerSong").WaitForCompletion();
            }

            var go = Object.Instantiate(_careerSongPrefab, container);
            var header = go.GetComponent<CareerHeader>();
            return header;
        }

        private static void DimHeaderBackground(GameObject headerGo, float alphaMultiplier)
        {
            var image = headerGo.GetComponent<Image>();
            if (image != null)
            {
                var c = image.color;
                image.color = new Color(c.r, c.g, c.b, c.a * alphaMultiplier);
            }
        }
    }
}
