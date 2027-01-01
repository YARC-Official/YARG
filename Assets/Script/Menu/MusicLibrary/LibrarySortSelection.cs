using YARG.Settings;
using YARG.Song;

namespace YARG.Menu.MusicLibrary
{
    internal sealed class LibrarySortSelection
    {
        private SortAttribute _historySort = SortAttribute.LastPlayed;

        internal SortAttribute GetCurrent(MusicLibraryMode mode) => mode == MusicLibraryMode.History
            ? _historySort
            : SettingsManager.Settings.LibrarySort;

        internal void Open(MusicLibraryMode mode)
        {
            if (SettingsManager.Settings.LibrarySort == SortAttribute.LastPlayed)
            {
                var previous = SettingsManager.Settings.PreviousLibrarySort;
                SettingsManager.Settings.LibrarySort = previous is SortAttribute.LastPlayed or SortAttribute.Unspecified or SortAttribute.Playable
                    ? SortAttribute.Name
                    : previous;
            }

            if (mode == MusicLibraryMode.History)
            {
                _historySort = SortAttribute.LastPlayed;
            }
        }

        internal void Select(MusicLibraryMode mode, SortAttribute sort)
        {
            if (!IsAvailable(mode: mode, sort: sort))
            {
                return;
            }

            if (mode == MusicLibraryMode.History)
            {
                _historySort = sort;
            }

            if (sort == SortAttribute.LastPlayed)
            {
                return;
            }

            if (!IsDynamic(sort))
            {
                SettingsManager.Settings.PreviousLibrarySort = sort;
            }

            SettingsManager.Settings.LibrarySort = sort;
        }

        internal SortAttribute GetNext(MusicLibraryMode mode)
        {
            var current = GetCurrent(mode);
            if (current >= SortAttribute.Random)
            {
                return mode == MusicLibraryMode.History && current != SortAttribute.LastPlayed
                    ? SortAttribute.LastPlayed
                    : SortAttribute.Name;
            }

            var next = (SortAttribute) ((int) current + 1);
            return next == SortAttribute.Playable ? SortAttribute.Random : next;
        }

        internal static bool IsAvailable(MusicLibraryMode mode, SortAttribute sort) =>
            sort != SortAttribute.LastPlayed || mode == MusicLibraryMode.History;

        internal static bool IsDynamic(SortAttribute sort) =>
            sort is SortAttribute.LastPlayed or SortAttribute.Playcount or SortAttribute.Stars or
                SortAttribute.Percentage or SortAttribute.Score;
    }
}
