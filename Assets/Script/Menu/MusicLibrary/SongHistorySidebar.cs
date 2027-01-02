using System.Collections.Generic;
using System;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Song;
using YARG.Core.Input;
using YARG.Menu.History;
using YARG.Menu.Navigation;
using HistoryCategory = YARG.Menu.History.CategoryViewType;

namespace YARG.Menu.MusicLibrary
{
    [RequireComponent(typeof(ScrollRect))]
    internal sealed class SongHistorySidebar : MonoBehaviour
    {
        private const float DAY_HEADER_HEIGHT = 56f;
        private const float PLAY_ROW_HEIGHT = 82f;

        [SerializeField]
        private HistoryView _rowPrefab;

        private readonly List<HistoryView> _rows = new();
        private ScrollRect _scroll;
        private Vector2 _contentOrigin;
        private SongHistoryRecords _records;
        private HashWrapper? _displayedSong;
        private HistoryView _selectedRow;

        internal event Action FocusChanged;

        internal bool IsFocused => _selectedRow != null;

        private void Awake()
        {
            _scroll = GetComponent<ScrollRect>();
            _contentOrigin = _scroll.content.anchoredPosition;
        }

        private void OnDisable() => Unfocus();

        private void OnDestroy()
        {
            foreach (var row in _rows)
            {
                row.Clicked -= OnRowClicked;
            }
        }

        internal void Focus()
        {
            foreach (var row in _rows)
            {
                if (row.gameObject.activeSelf && row.Replay != null)
                {
                    SelectRow(row);
                    return;
                }
            }
        }

        internal void Unfocus()
        {
            if (!IsFocused)
            {
                return;
            }

            _selectedRow.SetCompactSelected(false);
            _selectedRow = null;
            FocusChanged?.Invoke();
        }

        internal NavigationScheme CreateNavigationScheme()
        {
            var entries = new List<NavigationScheme.Entry>
            {
                new NavigationScheme.Entry(
                    action: MenuAction.Up,
                    localizationKey: "Menu.Common.Up",
                    handler: context => MoveSelection(direction: -1, wrapAround: !context.IsRepeat)),
                new NavigationScheme.Entry(
                    action: MenuAction.Down,
                    localizationKey: "Menu.Common.Down",
                    handler: context => MoveSelection(direction: 1, wrapAround: !context.IsRepeat)),
                new NavigationScheme.Entry(
                    action: MenuAction.Left,
                    localizationKey: "Menu.Common.Back",
                    handler: Unfocus,
                    hide: true),
                new NavigationScheme.Entry(
                    action: MenuAction.Red,
                    localizationKey: "Menu.Common.Back",
                    handler: Unfocus,
                    hide: true),
                new NavigationScheme.Entry(
                    action: MenuAction.Green,
                    localizationKey: "Menu.History.WatchReplay",
                    handler: () => _selectedRow?.Replay.ViewClick()),
                new NavigationScheme.Entry(
                    action: MenuAction.Yellow,
                    localizationKey: "Menu.History.ViewScoreCard",
                    handler: () => _selectedRow?.Replay.ViewScoreCardClick()),
                new NavigationScheme.Entry(
                    action: MenuAction.Orange,
                    localizationKey: "Menu.History.PlayWithReplay",
                    handler: () => _selectedRow?.Replay.PlayWithReplayClick())
            };
            return new NavigationScheme(entries: entries, allowsMusicPlayer: false);
        }

        private void OnRowClicked(HistoryView row)
        {
            if (row.Replay != null)
            {
                SelectRow(row);
            }
        }

        private void SelectRow(HistoryView row)
        {
            var wasFocused = IsFocused;
            _selectedRow?.SetCompactSelected(false);
            _selectedRow = row;
            _selectedRow.SetCompactSelected(true);
            RevealSelection();
            if (!wasFocused)
            {
                FocusChanged?.Invoke();
            }
        }

        private void MoveSelection(int direction, bool wrapAround)
        {
            if (!IsFocused)
            {
                return;
            }

            var index = _rows.IndexOf(_selectedRow);
            for (var count = 0; count < _rows.Count; count++)
            {
                index += direction;
                if (index < 0 || index >= _rows.Count)
                {
                    if (!wrapAround)
                    {
                        return;
                    }

                    index = (index + _rows.Count) % _rows.Count;
                }

                var row = _rows[index];
                if (row.gameObject.activeSelf && row.Replay != null)
                {
                    SelectRow(row);
                    return;
                }
            }
        }

        private void RevealSelection()
        {
            _scroll.StopMovement();
            var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(
                root: _scroll.viewport,
                child: _selectedRow.transform);
            var viewport = _scroll.viewport.rect;
            var offset = 0f;
            if (bounds.max.y > viewport.yMax)
            {
                offset = viewport.yMax - bounds.max.y;
            }
            else if (bounds.min.y < viewport.yMin)
            {
                offset = viewport.yMin - bounds.min.y;
            }

            _scroll.content.anchoredPosition += new Vector2(x: 0f, y: offset);
        }

        internal void SetBottomInset(float height)
        {
            var rect = (RectTransform) transform;
            rect.offsetMin = new Vector2(x: rect.offsetMin.x, y: height);
        }

        internal void RefreshRecords()
        {
            _records = SongHistoryRecords.Load();
            _displayedSong = null;
        }

        internal bool HasHistory(HashWrapper song) => _records?.HasHistory(song) == true;

        internal void ShowSong(HashWrapper? song)
        {
            if (song.HasValue && song.Equals(_displayedSong))
            {
                return;
            }

            Unfocus();
            _displayedSong = song;
            var rowIndex = 0;
            var height = 0f;
            if (song.HasValue && _records != null)
            {
                foreach (var entry in _records.RowsFor(song.Value))
                {
                    var row = GetRow(rowIndex++);
                    row.gameObject.SetActive(true);
                    row.ShowCompact(entry);

                    var rowRect = (RectTransform) row.transform;
                    var rowHeight = entry is HistoryCategory ? DAY_HEADER_HEIGHT : PLAY_ROW_HEIGHT;
                    rowRect.SetSizeWithCurrentAnchors(axis: RectTransform.Axis.Vertical, size: rowHeight);
                    rowRect.anchoredPosition = new Vector2(x: 0, y: -height);
                    height += rowHeight;
                }
            }

            for (var index = rowIndex; index < _rows.Count; index++)
            {
                _rows[index].gameObject.SetActive(false);
            }

            _scroll.StopMovement();
            _scroll.content.SetSizeWithCurrentAnchors(axis: RectTransform.Axis.Vertical, size: height);
            _scroll.content.anchoredPosition = _contentOrigin;
        }

        private HistoryView GetRow(int index)
        {
            if (index == _rows.Count)
            {
                var row = Instantiate(original: _rowPrefab, parent: _scroll.content);
                row.Clicked += OnRowClicked;
                _rows.Add(row);
            }

            return _rows[index];
        }
    }
}
