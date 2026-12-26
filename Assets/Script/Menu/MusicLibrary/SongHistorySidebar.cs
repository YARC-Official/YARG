using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Song;
using YARG.Menu.History;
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

        private void Awake()
        {
            _scroll = GetComponent<ScrollRect>();
            _contentOrigin = _scroll.content.anchoredPosition;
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
                _rows.Add(Instantiate(original: _rowPrefab, parent: _scroll.content));
            }

            return _rows[index];
        }
    }
}
