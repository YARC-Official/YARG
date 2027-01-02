using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using UniRx;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Core.Song.Cache;
using YARG.Core.Utility;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Player;
using YARG.Playlists;
using YARG.Scores;
using YARG.Settings;
using YARG.Settings.Customization;

namespace YARG.Song
{
    public enum SortAttribute
    {
        Unspecified,
        Name,
        Artist,
        Album,
        Artist_Album,
        Genre,
        Subgenre,
        Year,
        Charter,
        Folder,
        Source,
        SongLength,
        DateAdded,
        Playcount,
        Stars,
        Percentage,
        Score,
        Playable,
        Random,

        Instrument,
        FiveFretGuitar,
        FiveFretBass,
        FiveFretRhythm,
        FiveFretCoop,
        Keys,
        SixFretGuitar,
        SixFretBass,
        SixFretRhythm,
        SixFretCoop,
        FourLaneDrums,
        ProDrums,
        FiveLaneDrums,
        EliteDrums,
        AggregateDrums,
        ProGuitar_17,
        ProGuitar_22,
        ProBass_17,
        ProBass_22,
        ProKeys,
        Vocals,
        Harmony,
        Band,
        FreeHarmony,
        SixLaneKeys // this sucks, but to preserve saved filters it needs to go at the end
    }

    public readonly struct SongCategory
    {
        public string      Category      { get; }
        public string      CategoryGroup { get; }
        public SongEntry[] Songs         { get; }
        public bool Collapsed { get; }

        public SongCategory(string category, SongEntry[] songs, string categoryGroupName, bool collapsed = false)
        {
            Category = category;
            Songs = songs;
            CategoryGroup = categoryGroupName;
            Collapsed = collapsed;
        }

        public void Deconstruct(out string category, out SongEntry[] songs)
        {
            category = Category;
            songs = Songs;
        }
    }

    public static class SongContainer
    {
        private static SongCache _songCache = new();
        private static SortedSongs _sortedSongs = new();
        private static SongEntry[] _songs = Array.Empty<SongEntry>();
        private static Dictionary<HashWrapper, List<SongEntry>> _songsByHash = new();
        // Normally there should never be a collision, but charters and devs often have
        // multiple versions of the same chart, which will have the same guid, so we
        // must accommodate that
        private static Dictionary<Guid, List<SongEntry>> _songsByGuid = new();
        private static Dictionary<string, List<SongEntry>> _songsByShortName = new();

        private static SongCategory[] _sortTitles = Array.Empty<SongCategory>();
        private static SongCategory[] _sortArtists = Array.Empty<SongCategory>();
        private static SongCategory[] _sortAlbums = Array.Empty<SongCategory>();
        private static SongCategory[] _sortGenres = Array.Empty<SongCategory>();
        private static SongCategory[] _sortSubgenres = Array.Empty<SongCategory>();
        private static SongCategory[] _sortYears = Array.Empty<SongCategory>();
        private static SongCategory[] _sortCharters = Array.Empty<SongCategory>();
        private static SongCategory[] _sortPlaylists = Array.Empty<SongCategory>();
        private static SongCategory[] _sortSources = Array.Empty<SongCategory>();
        private static SongCategory[] _sortArtistAlbums = Array.Empty<SongCategory>();
        private static SongCategory[] _sortSongLengths = Array.Empty<SongCategory>();
        private static SongCategory[] _sortDatesAdded = Array.Empty<SongCategory>();
        private static Dictionary<Instrument, SongCategory[]> _sortInstruments = new();
        private static SongCategory[] _sortAggregateDrums = Array.Empty<SongCategory>();
        private static SongCategory[] _sortFreeHarmony = Array.Empty<SongCategory>();

        private static SongCategory[] _playables = null;
        private static SongCategory[] _sortStars = Array.Empty<SongCategory>();
        private static readonly Dictionary<SongEntry, StarAmount> _runtimeStars = new();
        private static Guid _starsCacheProfileId = Guid.Empty;
        private static Instrument _starsCacheInstrument = Instrument.Band;
        private static Difficulty _starsCacheDifficulty = Difficulty.Easy;
        private static Guid _starsCacheEnginePreset = Guid.Empty;
        private static HighScoreHistoryMode _starsCacheHighScoreHistoryMode;
        private static bool _starsCacheUsesBandScores;
        private static VocalChartSelection _starsCacheVocalPreference;
        private static bool _starsCacheValid;

        public static IReadOnlyDictionary<string, List<SongEntry>> Titles => _sortedSongs.Titles;
        public static IReadOnlyDictionary<string, List<SongEntry>> Years => _sortedSongs.Years;
        public static IReadOnlyDictionary<string, List<SongEntry>> SongLengths => _sortedSongs.SongLengths;
        public static IReadOnlyDictionary<DateTime, List<SongEntry>> AddedDates => _sortedSongs.DatesAdded;
        public static IReadOnlyDictionary<SortString, List<SongEntry>> Artists => _sortedSongs.Artists;
        public static IReadOnlyDictionary<SortString, List<SongEntry>> Albums => _sortedSongs.Albums;
        public static IReadOnlyDictionary<SortString, List<SongEntry>> Genres => _sortedSongs.Genres;
        public static IReadOnlyDictionary<SortString, List<SongEntry>> Subgenres => _sortedSongs.Subgenres;
        public static IReadOnlyDictionary<SortString, List<SongEntry>> Charters => _sortedSongs.Charters;
        public static IReadOnlyDictionary<SortString, List<SongEntry>> Playlists => _sortedSongs.Playlists;
        public static IReadOnlyDictionary<SortString, List<SongEntry>> Sources => _sortedSongs.Sources;
        public static IReadOnlyDictionary<SortString, SortedDictionary<SortString, List<SongEntry>>> ArtistAlbums => _sortedSongs.ArtistAlbums;
        public static IReadOnlyDictionary<Instrument, SortedDictionary<int, List<SongEntry>>> Instruments => _sortedSongs.Instruments;
        public static IReadOnlyDictionary<int, List<SongEntry>> AggregateDrums => _sortedSongs.AggregateDrums;

        public static int Count => _songs.Length;
        public static int LibraryRevision { get; private set; }
        public static IReadOnlyDictionary<HashWrapper, List<SongEntry>> UnfilteredSongsByHash => _songCache.Entries;
        public static IReadOnlyDictionary<HashWrapper, List<SongEntry>> SongsByHash => _songsByHash;
        public static IReadOnlyDictionary<Guid, List<SongEntry>> SongsByGuid => _songsByGuid;
        public static IReadOnlyDictionary<string, List<SongEntry>> SongsByShortName => _songsByShortName;
        public static SongEntry[]                                       Songs       => _songs;

        public static SongEntry[] UnfilteredSongs
        {
            get
            {
                var songs = new List<SongEntry>();
                foreach (var entries in _songCache.Entries.Values)
                {
                    songs.AddRange(entries);
                }

                return songs.ToArray();
            }
        }

        public static SongRating GetEffectiveSongRating(SongEntry song)
        {
            SongRating rating = song.GetSongRating(SettingsManager.Settings.CensorMatureContent.Value);
            if (rating is SongRating.Unspecified or SongRating.No_Rating &&
                SettingsManager.Settings.UnratedSongRating.Value != SongRating.None)
            {
                return SettingsManager.Settings.UnratedSongRating.Value;
            }

            return rating;
        }

        private static bool AllowedByRating(SongEntry song) =>
            GetEffectiveSongRating(song) <= SettingsManager.Settings.MaxSongRating.Value;

#nullable enable
        public static async UniTask RunRefresh(bool quick, LoadingContext? context = null)
#nullable disable
        {
            var directories = new List<string>(SettingsManager.Settings.SongFolders);
            string setlistPath = PathHelper.SetlistPath;
            if (!string.IsNullOrEmpty(setlistPath) && !directories.Contains(setlistPath))
            {
                directories.Add(setlistPath);
            }

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var previousSongCache = _songCache;
            SongCache refreshedSongCache = null;
            var task = UniTask.RunOnThreadPool(() =>
            {
                refreshedSongCache = CacheHandler.RunScan(quick,
                    PathHelper.SongCachePath,
                    PathHelper.BadSongsPath,
                    SettingsManager.Settings.UseFullDirectoryForPlaylists.Value,
                    directories);
            });

            while (task.Status == UniTaskStatus.Pending)
            {
                if (context != null)
                {
                    UpdateSongUi(context);
                }
                await UniTask.NextFrame();
            }

            var updatedSongHashes = FindUpdatedSongHashes(previousSongCache, refreshedSongCache);
            PlaylistContainer.ReplaceUpdatedSongHashes(updatedSongHashes);
            _songCache = refreshedSongCache;

            if (SettingsManager.Settings.Genrelizer.Value is GenrelizerMode.Genrelize && !GlobalVariables.OfflineMode)
            {
                Genrelizer.GenrelizeAll(_songCache, false);
            }
            else if (SettingsManager.Settings.Genrelizer.Value is GenrelizerMode.Overgenrelize && !GlobalVariables.OfflineMode)
            {
                Genrelizer.GenrelizeAll(_songCache, true);
            }
            else
            {
                Genrelizer.DegenrelizeAll(_songCache);
            }
            SongSorting.SortEntries(_songCache, _sortedSongs);
            FillContainers();
            ScoreContainer.InvalidateScoreCache();
            ScoreContainer.ClassifyFreeHarmonyScores();
            // After FillContainers, so Setlist.Changed subscribers resolve songs against the new library
            Setlist.ReplaceUpdatedSongHashes(updatedSongHashes);
            stopwatch.Stop();

            YargLogger.LogFormatInfo("Scan time: {0}s", stopwatch.Elapsed.TotalSeconds);

            // TODO: These should really be event-driven, not called directly from here
            MusicLibraryMenu.SetReload(MusicLibraryReloadState.Full);
            SongSources.LoadSprites(context);
            CustomContentManager.Careers.RefreshSongEntries();
        }

        private static Dictionary<HashWrapper, HashWrapper> FindUpdatedSongHashes(
            SongCache previousCache, SongCache refreshedCache)
        {
            var previousByLocation = GetSongsByUniqueLocation(previousCache);
            var refreshedByLocation = GetSongsByUniqueLocation(refreshedCache);
            var replacements = new Dictionary<HashWrapper, HashWrapper>();
            var ambiguousHashes = new HashSet<HashWrapper>();

            foreach (var (location, previousSong) in previousByLocation)
            {
                if (!refreshedByLocation.TryGetValue(location, out var refreshedSong) ||
                    previousSong.Hash.Equals(refreshedSong.Hash) ||
                    refreshedCache.Entries.ContainsKey(previousSong.Hash) ||
                    ambiguousHashes.Contains(previousSong.Hash))
                {
                    continue;
                }

                // A hash can represent duplicate copies in different directories. If those
                // copies changed to different hashes, there is no unambiguous replacement.
                if (replacements.TryGetValue(previousSong.Hash, out var replacement))
                {
                    if (!replacement.Equals(refreshedSong.Hash))
                    {
                        replacements.Remove(previousSong.Hash);
                        ambiguousHashes.Add(previousSong.Hash);
                    }
                }
                else
                {
                    replacements.Add(previousSong.Hash, refreshedSong.Hash);
                }
            }

            return replacements;
        }

        private static Dictionary<string, SongEntry> GetSongsByUniqueLocation(SongCache songCache)
        {
            var songsByLocation = new Dictionary<string, SongEntry>(StringComparer.OrdinalIgnoreCase);
            var duplicateLocations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var entries in songCache.Entries.Values)
            {
                foreach (var song in entries)
                {
                    string location = song.SortBasedLocation;
                    if (duplicateLocations.Contains(location))
                    {
                        continue;
                    }

                    if (!songsByLocation.TryAdd(location, song))
                    {
                        songsByLocation.Remove(location);
                        duplicateLocations.Add(location);
                    }
                }
            }

            return songsByLocation;
        }

        public static SongCategory[] GetSortedCategory(SortAttribute sort)
        {
            var proposedSort = Array.Empty<SongCategory>();

            try
            {
                proposedSort = sort switch
                {
                    SortAttribute.Name         => _sortTitles,
                    SortAttribute.Artist       => _sortArtists,
                    SortAttribute.Album        => _sortAlbums,
                    SortAttribute.Genre        => _sortGenres,
                    SortAttribute.Subgenre     => _sortSubgenres,
                    SortAttribute.Year         => _sortYears,
                    SortAttribute.Charter      => _sortCharters,
                    SortAttribute.Folder       => _sortPlaylists,
                    SortAttribute.Source       => _sortSources,
                    SortAttribute.Artist_Album => _sortArtistAlbums,
                    SortAttribute.SongLength   => _sortSongLengths,
                    SortAttribute.DateAdded    => _sortDatesAdded,
                    SortAttribute.Playcount    => GetPlaycounts(),
                    SortAttribute.Playable     => GetPlayableSongs(),
                    SortAttribute.Stars        => GetStars(),
                    SortAttribute.Percentage   => GetPercentage(),
                    SortAttribute.Score        => GetScore(),
                    SortAttribute.Random       => GetRandomSort(),

                    SortAttribute.FiveFretGuitar => _sortInstruments[Instrument.FiveFretGuitar],
                    SortAttribute.FiveFretBass   => _sortInstruments[Instrument.FiveFretBass],
                    SortAttribute.FiveFretRhythm => _sortInstruments[Instrument.FiveFretRhythm],
                    SortAttribute.FiveFretCoop   => _sortInstruments[Instrument.FiveFretCoopGuitar],
                    SortAttribute.Keys           => _sortInstruments[Instrument.Keys],
                    SortAttribute.SixFretGuitar  => _sortInstruments[Instrument.SixFretGuitar],
                    SortAttribute.SixFretBass    => _sortInstruments[Instrument.SixFretBass],
                    SortAttribute.SixFretRhythm  => _sortInstruments[Instrument.SixFretRhythm],
                    SortAttribute.SixFretCoop    => _sortInstruments[Instrument.SixFretCoopGuitar],
                    SortAttribute.SixLaneKeys    => _sortInstruments[Instrument.SixLaneKeys],
                    SortAttribute.FourLaneDrums  => _sortInstruments[Instrument.FourLaneDrums],
                    SortAttribute.ProDrums       => _sortInstruments[Instrument.ProDrums],
                    SortAttribute.FiveLaneDrums  => _sortInstruments[Instrument.FiveLaneDrums],
                    SortAttribute.EliteDrums     => _sortInstruments[Instrument.EliteDrums],
                	SortAttribute.AggregateDrums => _sortAggregateDrums,
                    SortAttribute.ProGuitar_17   => _sortInstruments[Instrument.ProGuitar_17Fret],
                    SortAttribute.ProGuitar_22   => _sortInstruments[Instrument.ProGuitar_22Fret],
                    SortAttribute.ProBass_17     => _sortInstruments[Instrument.ProBass_17Fret],
                    SortAttribute.ProBass_22     => _sortInstruments[Instrument.ProBass_22Fret],
                    SortAttribute.ProKeys        => _sortInstruments[Instrument.ProKeys],
                    SortAttribute.Vocals         => _sortInstruments[Instrument.Vocals],
                    SortAttribute.Harmony        => _sortInstruments[Instrument.Harmony],
                    SortAttribute.Band           => _sortInstruments[Instrument.Band],
                    SortAttribute.FreeHarmony    => _sortFreeHarmony,
                    _                            => null
                };
            }
            catch (KeyNotFoundException)
            {
                YargLogger.LogFormatDebug("Invalid Sort Attribute: {0}", sort);
            }

            // Make life better when people go back a version and we
            // encounter sorts we don't understand by providing a
            // default rather than a blank song library
            if (proposedSort != null)
            {
                return proposedSort;
            }

            YargLogger.LogInfo("Invalid Sort Attribute. Defaulting to Name sort.");
            return _sortTitles;
        }

        public static bool HasInstrument(Instrument instrument)
        {
            return _sortInstruments.ContainsKey(instrument);
        }

        private static HashSet<GameMode> _playableGameModes;
        private static VocalChartSelection _playableVocalPreference;
        private static SongCategory[] GetPlayableSongs()
        {
            HashSet<GameMode> gameModes = new();
            foreach (var player in PlayerContainer.Players)
            {
                gameModes.Add(player.Profile.GameMode);
            }

            var vocalPreference = ScoreContainer.GetRequestedVocalChartSelection();
            if (_playables == null || !_playableGameModes.SetEquals(gameModes) || _playableVocalPreference != vocalPreference)
            {
                _playableGameModes = gameModes;
                _playableVocalPreference = vocalPreference;
                if (gameModes.Count == 0)
                {
                    _playables = _sortTitles;
                }
                else
                {
                    var queries = default(HashSet<SongEntry>);
                    foreach (var gameMode in gameModes)
                    {
                        var set = new HashSet<SongEntry>();
                        if (gameMode is GameMode.Vocals or GameMode.PartyVocals)
                        {
                            foreach (var song in _songs)
                            {
                                if (VocalChartSelector.TryResolve(song, vocalPreference, out _))
                                    set.Add(song);
                            }
                        }
                        else
                        {
                            foreach (var instrument in gameMode.PossibleInstruments())
                            {
                                if (HasInstrument(instrument))
                                {
                                    foreach (var songs in _sortedSongs.Instruments[instrument].Values)
                                        set.UnionWith(songs);
                                }
                            }
                        }

                        if (queries != null)
                        {
                            queries.IntersectWith(set);
                        }
                        else
                        {
                            queries = set;
                        }
                    }

                    var arr = new SongCategory[_sortTitles.Length];
                    int categoryCount = 0;
                    for (int i = 0; i < arr.Length; i++)
                    {
                        var node = _sortTitles[i];
                        var intersect = new SongEntry[node.Songs.Length];
                        int intersectCount = 0;
                        for (int songIndex = 0; songIndex < node.Songs.Length; ++songIndex)
                        {
                            if (queries.Contains(node.Songs[songIndex]))
                            {
                                intersect[intersectCount++] = node.Songs[songIndex];
                            }
                        }

                        if (intersectCount > 0)
                        {
                            arr[categoryCount++] = new SongCategory($"Playable [{node.Category}]", intersect[..intersectCount], node.Category);
                        }
                    }
                    _playables = arr[..categoryCount];
                }
            }
            return _playables;
        }

        public static SongEntry GetRandomSong()
        {
            return _songs.Pick();
        }

        public static void InvalidateStarsCache()
        {
            _starsCacheEnginePreset = Guid.Empty;
            _starsCacheValid = false;
            _sortStars = Array.Empty<SongCategory>();
            _runtimeStars.Clear();
        }

        private static YargPlayer GetFirstNonBotPlayer()
        {
            foreach (var player in PlayerContainer.Players)
            {
                if (!player.Profile.IsBot)
                {
                    return player;
                }
            }

            return null;
        }

        // Play count sorting is intentionally not cached, as it must be regenerated after
        // every play, when profiles change, and probably a bunch of other stuff
        private static SongCategory[] GetPlaycounts()
        {
            // This should never happen since play count shouldn't be selectable without
            // a non-bot profile and MusicLibraryMenu already checks for this, but let's double check
            if (PlayerContainer.OnlyHasBotsActive())
            {
                // Titles seems like a reasonable fallback
                return _sortTitles;
            }

            var player = GetFirstNonBotPlayer();

            if (player == null)
            {
                // This case should have been caught above, but just in case
                return _sortTitles;
            }

            YargProfile profile = player.Profile;
            Instrument instrument = profile.CurrentInstrument;
            var drumInstruments = MidiDrumkitHelper.GetInstruments(profile.GameMode);
            var vocalPreference = ScoreContainer.GetRequestedVocalChartSelection();
            IComparer<SongEntry> comparer = drumInstruments != null
                ? new AggregateDrumsIntensityComparer(drumInstruments)
                : GetSortIntensityComparer(instrument, vocalPreference);

            var counts = ScoreContainer.GetPlayedSongsForUserByPlaycount(player.Profile, SortOrdering.Descending);
            var categorySongs = new SortedDictionary<int, List<SongEntry>>(
                Comparer<int>.Create((left, right) => right.CompareTo(left)));
            foreach ((SongEntry song, int count) in counts)
            {
                int bucket = GetPlaycountBucket(count);
                if (!categorySongs.TryGetValue(bucket, out var songs))
                {
                    categorySongs.Add(bucket, songs = new List<SongEntry>());
                }

                InsertSorted(songs, song, comparer);
            }

            // Keep unplayed songs grouped and sorted by the previous library sort.
            var zeroPlayCategories = new List<SongCategory>();
            SortAttribute previousSort = SettingsManager.Settings.PreviousLibrarySort;
            if (previousSort == SortAttribute.Unspecified)
            {
                previousSort = SortAttribute.Name;
            }

            foreach (SongCategory category in GetSortedCategory(previousSort))
            {
                var zeroPlaySongs = new List<SongEntry>();
                foreach (SongEntry song in category.Songs)
                {
                    if (!counts.ContainsKey(song))
                    {
                        zeroPlaySongs.Add(song);
                    }
                }

                if (zeroPlaySongs.Count > 0)
                {
                    zeroPlayCategories.Add(new SongCategory(category.Category,
                        zeroPlaySongs.ToArray(), category.CategoryGroup));
                }
            }

            var categories = new SongCategory[categorySongs.Count + zeroPlayCategories.Count];

            // Build the played categories, highest first.
            int categoryIndex = 0;
            foreach ((int count, List<SongEntry> songs) in categorySongs)
            {
                string category = count == 1
                    ? Localize.Key("Menu.MusicLibrary.Sort.PlayCount.Singular")
                    : Localize.KeyFormat(count < 10
                        ? "Menu.MusicLibrary.Sort.PlayCount.Plural"
                        : "Menu.MusicLibrary.Sort.PlayCount.Bucket", count);
                categories[categoryIndex++] = new SongCategory(category, songs.ToArray(), category);
            }

            foreach (SongCategory category in zeroPlayCategories)
            {
                categories[categoryIndex++] = category;
            }

            return categories;
        }

        /// <summary>
        /// Groups play counts logarithmically. Within each order of magnitude, buckets advance
        /// by half of that magnitude from 1x through 5x, then by the full magnitude through 10x.
        /// </summary>
        private static int GetPlaycountBucket(int count)
        {
            if (count < 10)
                return count;

            return GetMagnitudeBucket(count, 10);
        }

        private static int GetMagnitudeBucket(int value, long magnitude)
        {
            while (value >= magnitude * 10)
            {
                magnitude *= 10;
            }

            long interval = value < magnitude * 5
                ? magnitude / 2
                : magnitude;
            return (int) (value / interval * interval);
        }

        private static SongCategory[] GetStars()
        {

            if (PlayerContainer.OnlyHasBotsActive())
            {
                // If the previous sort exists and is reasonable, use that, otherwise use titles
                var previousSort = SettingsManager.Settings.PreviousLibrarySort;
                if (previousSort != SortAttribute.Stars && previousSort != SortAttribute.Playcount &&
                    previousSort != SortAttribute.Playable)
                {
                    return GetSortedCategory(previousSort);
                }

                return _sortTitles;
            }

            YargPlayer player = GetFirstNonBotPlayer();
            if (player == null)
            {
                // This case should have been caught above, but just in case
                return _sortTitles;
            }

            var profile = player.Profile;
            bool useBandScores = ScoreContainer.UseBandHighScoresForCurrentPlayers;
            var vocalPreference = ScoreContainer.GetRequestedVocalChartSelection();
            var drumInstruments = MidiDrumkitHelper.GetInstruments(profile.GameMode);
            var cacheInstrument = drumInstruments != null
                ? drumInstruments[0]
                : profile.CurrentInstrument;
            if (_starsCacheValid &&
                _starsCacheProfileId == profile.Id &&
                _starsCacheInstrument == cacheInstrument &&
                _starsCacheDifficulty == profile.CurrentDifficulty &&
                _starsCacheEnginePreset == profile.EnginePreset &&
                _starsCacheHighScoreHistoryMode == SettingsManager.Settings.HighScoreHistory &&
                _starsCacheUsesBandScores == useBandScores &&
                _starsCacheVocalPreference == vocalPreference)
            {
                return _sortStars;
            }

            _runtimeStars.Clear();
            Dictionary<HashWrapper, StarAmount> bestStars =
                ScoreContainer.GetBestStarsForCurrentPlayers(profile);
            foreach (var song in _songs)
            {
                if (!bestStars.TryGetValue(song.Hash, out StarAmount stars))
                {
                    stars = StarAmount.None;
                }
                _runtimeStars[song] = stars;
            }

            Instrument instrument = player.Profile.CurrentInstrument;
            bool useAggregateDrums = drumInstruments != null;
            IComparer<SongEntry> comparer = useAggregateDrums
                ? new AggregateDrumsIntensityComparer(drumInstruments)
                : GetSortIntensityComparer(instrument, vocalPreference);

            // Use Dictionary instead of array due to complex enum values
            Dictionary<StarAmount, List<SongEntry>> grouped = new Dictionary<StarAmount, List<SongEntry>>();

            foreach (var song in _songs)
            {
                StarAmount key = StarAmount.NoPart;
                if (useAggregateDrums)
                {
                    var preferredInstrument = MidiDrumkitHelper.GetPreferredInstrumentForSong(song, drumInstruments);
                    if (preferredInstrument.HasValue && song[preferredInstrument.Value].IsActive())
                    {
                        if (!_runtimeStars.TryGetValue(song, out key))
                        {
                            key = StarAmount.None;
                        }
                    }
                }
                else if (HasSortPart(song, instrument, ResolveSortVocalSelection(song, instrument, vocalPreference)) &&
                    !_runtimeStars.TryGetValue(song, out key))
                {
                    key = StarAmount.None;
                }

                if (!grouped.TryGetValue(key, out List<SongEntry> list))
                {
                    list = new List<SongEntry>();
                    grouped[key] = list;
                }

                InsertSorted(list, song, comparer);
            }

            var sortedKeys = new List<StarAmount>(grouped.Keys);
            sortedKeys.Sort((a, b) => b.GetSortWeight().CompareTo(a.GetSortWeight()));

            SongCategory[] starCategories = new SongCategory[sortedKeys.Count];
            int i = 0;
            foreach (var key in sortedKeys)
            {
                List<SongEntry> list = grouped[key];
                string label = key.GetDisplayName();
                starCategories[i++] = new SongCategory(label, list.ToArray(), label);
            }

            _sortStars = starCategories;
            _starsCacheProfileId = profile.Id;
            _starsCacheInstrument = cacheInstrument;
            _starsCacheDifficulty = profile.CurrentDifficulty;
            _starsCacheEnginePreset = profile.EnginePreset;
            _starsCacheHighScoreHistoryMode = SettingsManager.Settings.HighScoreHistory;
            _starsCacheUsesBandScores = useBandScores;
            _starsCacheVocalPreference = vocalPreference;
            _starsCacheValid = true;
            return _sortStars;
        }

        private static SongCategory[] BuildFreeHarmonySort()
        {
            // Free Harmony (party vocals) plays harmony parts when available and
            // falls back to lead vocals otherwise; songs with neither go into a
            // localized "No Part" category. See HasSortPart / FreeHarmonyIntensityComparer.
            var intensities = new SortedDictionary<int, List<SongEntry>>();
            var noPart = new List<SongEntry>();
            foreach (var song in _songs)
            {
                if (!VocalChartSelector.TryResolve(song, VocalChartSelection.Harmonies, out var effective))
                {
                    noPart.Add(song);
                    continue;
                }

                var part = song[effective.ToSourceInstrument()];
                if (!intensities.TryGetValue(part.Intensity, out var songs))
                {
                    intensities.Add(part.Intensity, songs = new List<SongEntry>());
                }
                songs.Add(song);
            }

            foreach (var songs in intensities.Values)
            {
                songs.Sort(SongEntrySorting.MetadataComparer.Instance);
            }
            noPart.Sort(new FreeHarmonyIntensityComparer(VocalChartSelection.Harmonies));

            var categories = new SongCategory[intensities.Count + (noPart.Count > 0 ? 1 : 0)];
            int index = 0;
            for (int intensity = 0; intensity <= 6; intensity++)
            {
                if (!intensities.TryGetValue(intensity, out var songs))
                    continue;

                string label = YARG.Menu.Filters.FiltersMenu.GetIntensityLabel(intensity);
                categories[index++] = new SongCategory(label, songs.ToArray(), label);
            }

            foreach (var intensity in intensities)
            {
                if (intensity.Key is >= 0 and <= 6)
                    continue;

                string label = YARG.Menu.Filters.FiltersMenu.GetIntensityLabel(intensity.Key);
                categories[index++] = new SongCategory(label, intensity.Value.ToArray(), label);
            }

            if (noPart.Count > 0)
            {
                string label = Localize.Key("Menu.MusicLibrary.Sort.NoPart");
                categories[index++] = new SongCategory(label, noPart.ToArray(), label);
            }

            return categories;
        }

        private static SongCategory[] GetRandomSort()
        {
            var shuffled = new List<SongEntry>(_songs);
            shuffled.Shuffle();
            string category = SortAttribute.Random.ToLocalizedName();
            return new[] { new SongCategory(category, shuffled.ToArray(), category) };
        }

        private static SongCategory[] GetPercentage()
        {
            if (PlayerContainer.OnlyHasBotsActive())
            {
                return GetFallbackScoreSort();
            }

            YargPlayer player = GetFirstNonBotPlayer();
            if (player == null)
            {
                return _sortTitles;
            }

            YargProfile profile = player.Profile;
            Instrument instrument = profile.CurrentInstrument;
            var drumInstruments = MidiDrumkitHelper.GetInstruments(profile.GameMode);
            var vocalPreference = ScoreContainer.GetRequestedVocalChartSelection();
            IComparer<SongEntry> comparer = drumInstruments != null
                ? new AggregateDrumsIntensityComparer(drumInstruments)
                : GetSortIntensityComparer(instrument, vocalPreference);
            const int fullComboBucket = 1001;
            const int perfectBucket = 1000;
            bool showDecimals = SettingsManager.Settings.ShowPercentDecimals.Value;
            var buckets = new Dictionary<int, List<SongEntry>>();
            var unplayed = new List<SongEntry>();
            var noPart = new List<SongEntry>();
            var percentageRecords = new Dictionary<SongEntry, PlayerScoreRecord>();

            // Prime the cache once. Its validity criteria include the profile,
            // instrument, difficulty, and High Score History mode.
            if (_songs.Length > 0)
            {
                if (drumInstruments != null)
                    ScoreContainer.GetPreferredHighScoreForInstruments(
                        _songs[0].Hash, profile.Id, drumInstruments, allowCacheUpdate: true,
                        preferredEnginePresetId: ScoreContainer.GetPreferredEnginePresetId(profile));
                else
                    ScoreContainer.GetPreferredHighScore(
                        _songs[0].Hash, profile.Id, instrument, allowCacheUpdate: true,
                        preferredEnginePresetId: ScoreContainer.GetPreferredEnginePresetId(profile));
            }

            foreach (SongEntry song in _songs)
            {
                var selection = ResolveSortVocalSelection(song, instrument, vocalPreference);
                var hasPart = drumInstruments != null
                    ? MidiDrumkitHelper.GetPreferredInstrumentForSong(song, drumInstruments) is { } preferredInstrument &&
                        song[preferredInstrument].IsActive()
                    : HasSortPart(song, instrument, selection);
                if (!hasPart)
                {
                    InsertSorted(noPart, song, comparer);
                    continue;
                }

                PlayerScoreRecord record = drumInstruments != null
                    ? ScoreContainer.GetPreferredHighScoreForInstruments(
                        song.Hash, profile.Id, drumInstruments, allowCacheUpdate: false,
                        preferredEnginePresetId: ScoreContainer.GetPreferredEnginePresetId(profile))
                    : ScoreContainer.GetPreferredHighScoreForSelection(
                        song.Hash, profile.Id, instrument, selection, allowCacheUpdate: false,
                        preferredEnginePresetId: ScoreContainer.GetPreferredEnginePresetId(profile));
                if (record == null || record.GetPercent() <= 0f)
                {
                    InsertSorted(unplayed, song, comparer);
                    continue;
                }

                float percent = record.GetPercent();
                int bucket = record.IsFc ? fullComboBucket :
                    percent >= 1f ? perfectBucket : GetPercentageBucket(percent, showDecimals);
                if (!buckets.TryGetValue(bucket, out var songs))
                {
                    buckets.Add(bucket, songs = new List<SongEntry>());
                }

                percentageRecords[song] = record;
                songs.Add(song);
            }

            var result = new List<SongCategory>();
            var sortedBuckets = new List<int>(buckets.Keys);
            sortedBuckets.Sort();
            for (int index = sortedBuckets.Count - 1; index >= 0; index--)
            {
                int bucket = sortedBuckets[index];
                var songs = buckets[bucket];
                songs.Sort((x, y) =>
                {
                    PlayerScoreRecord xRecord = percentageRecords[x];
                    PlayerScoreRecord yRecord = percentageRecords[y];
                    int comparison = yRecord.GetPercent().CompareTo(xRecord.GetPercent());

                    // For equal percentages, show full combos first. Then break
                    // remaining ties by instrument intensity and title.
                    if (comparison == 0)
                    {
                        comparison = yRecord.IsFc.CompareTo(xRecord.IsFc);
                    }

                    return comparison != 0 ? comparison : comparer.Compare(x, y);
                });

                string label = bucket switch
                {
                    fullComboBucket => Localize.Key("Menu.MusicLibrary.Sort.Percentage.FullCombo"),
                    perfectBucket => Localize.Key("Menu.MusicLibrary.Sort.Percentage.100"),
                    _ => (bucket / 10f).ToString(showDecimals ? "0.0" : "0") +
                        (bucket >= (showDecimals ? 990 : 900) ? "%" : "%+"),
                };
                AddScoreCategory(result, songs, label);
            }

            AddScoreCategory(result, unplayed, Localize.Key("Menu.MusicLibrary.Sort.Unplayed"));
            AddScoreCategory(result, noPart, Localize.Key("Menu.MusicLibrary.Sort.NoPart"));
            return result.ToArray();
        }

        private static int GetPercentageBucket(float percent, bool showDecimals)
        {
            // Work in tenths of a percent, truncating the same way as the song rows.
            int tenths = percent > 0f ? Math.Min((int) (percent * 1000f), 999) : 0;
            int interval = tenths switch
            {
                >= 990 => 1,
                >= 950 => 5,
                >= 900 => 10,
                >= 500 => 50,
                _      => 100,
            };
            if (!showDecimals)
            {
                interval = Math.Max(interval, 10);
            }

            return tenths / interval * interval;
        }

        private static SongCategory[] GetScore()
        {
            if (PlayerContainer.OnlyHasBotsActive())
            {
                return GetFallbackScoreSort();
            }

            YargPlayer player = GetFirstNonBotPlayer();
            if (player == null)
            {
                return _sortTitles;
            }

            YargProfile profile = player.Profile;
            Instrument instrument = profile.CurrentInstrument;
            var drumInstruments = MidiDrumkitHelper.GetInstruments(profile.GameMode);
            var vocalPreference = ScoreContainer.GetRequestedVocalChartSelection();
            IComparer<SongEntry> comparer = drumInstruments != null
                ? new AggregateDrumsIntensityComparer(drumInstruments)
                : GetSortIntensityComparer(instrument, vocalPreference);
            const int minimumBucketMagnitude = 10_000;
            var categorySongs = new Dictionary<int, List<SongEntry>>();

            var unplayed = new List<SongEntry>();
            var noPart = new List<SongEntry>();
            var scoreRecords = new Dictionary<SongEntry, PlayerScoreRecord>();

            if (_songs.Length > 0)
            {
                if (drumInstruments != null)
                    ScoreContainer.GetPreferredHighScoreForInstruments(
                        _songs[0].Hash, profile.Id, drumInstruments, allowCacheUpdate: true,
                        preferredEnginePresetId: ScoreContainer.GetPreferredEnginePresetId(profile));
                else
                    ScoreContainer.GetPreferredHighScore(
                        _songs[0].Hash, profile.Id, instrument, allowCacheUpdate: true,
                        preferredEnginePresetId: ScoreContainer.GetPreferredEnginePresetId(profile));
            }

            foreach (SongEntry song in _songs)
            {
                var selection = ResolveSortVocalSelection(song, instrument, vocalPreference);
                var hasPart = drumInstruments != null
                    ? MidiDrumkitHelper.GetPreferredInstrumentForSong(song, drumInstruments) is { } preferredInstrument &&
                        song[preferredInstrument].IsActive()
                    : HasSortPart(song, instrument, selection);
                if (!hasPart)
                {
                    InsertSorted(noPart, song, comparer);
                    continue;
                }

                PlayerScoreRecord record = drumInstruments != null
                    ? ScoreContainer.GetPreferredHighScoreForInstruments(
                        song.Hash, profile.Id, drumInstruments, allowCacheUpdate: false,
                        preferredEnginePresetId: ScoreContainer.GetPreferredEnginePresetId(profile))
                    : ScoreContainer.GetPreferredHighScoreForSelection(
                        song.Hash, profile.Id, instrument, selection, allowCacheUpdate: false,
                        preferredEnginePresetId: ScoreContainer.GetPreferredEnginePresetId(profile));
                if (record == null || record.Score <= 0)
                {
                    InsertSorted(unplayed, song, comparer);
                    continue;
                }

                int bucket = record.Score < minimumBucketMagnitude
                    ? 1
                    : GetMagnitudeBucket(record.Score, minimumBucketMagnitude);
                if (!categorySongs.TryGetValue(bucket, out var songs))
                {
                    categorySongs.Add(bucket, songs = new List<SongEntry>());
                }

                scoreRecords[song] = record;
                songs.Add(song);
            }

            var result = new List<SongCategory>();
            var sortedBuckets = new List<int>(categorySongs.Keys);
            sortedBuckets.Sort();
            for (int index = sortedBuckets.Count - 1; index >= 0; index--)
            {
                int bucket = sortedBuckets[index];
                var songs = categorySongs[bucket];
                songs.Sort((x, y) =>
                {
                    int comparison = scoreRecords[y].Score.CompareTo(scoreRecords[x].Score);

                    // Break equal scores by instrument intensity, then title.
                    return comparison != 0 ? comparison : comparer.Compare(x, y);
                });
                string label = Localize.KeyFormat("Menu.MusicLibrary.Sort.Score.Bucket", bucket);
                AddScoreCategory(result, songs, label);
            }

            AddScoreCategory(result, unplayed, Localize.Key("Menu.MusicLibrary.Sort.Unplayed"));
            AddScoreCategory(result, noPart, Localize.Key("Menu.MusicLibrary.Sort.NoPart"));
            return result.ToArray();
        }

        private static SongCategory[] GetFallbackScoreSort()
        {
            SortAttribute previousSort = SettingsManager.Settings.PreviousLibrarySort;
            if (previousSort != SortAttribute.Stars && previousSort != SortAttribute.Playcount &&
                previousSort != SortAttribute.Playable && previousSort != SortAttribute.Percentage &&
                previousSort != SortAttribute.Score)
            {
                return GetSortedCategory(previousSort);
            }

            return _sortTitles;
        }

        private static void AddScoreCategory(List<SongCategory> result, List<SongEntry> songs, string label)
        {
            if (songs.Count > 0)
            {
                result.Add(new SongCategory(label, songs.ToArray(), label));
            }
        }

        private static VocalChartSelection? ResolveSortVocalSelection(SongEntry song, Instrument instrument,
            VocalChartSelection requested)
        {
            return instrument == Instrument.PartyVocals && VocalChartSelector.TryResolve(song, requested, out var selection)
                ? selection : null;
        }

        private static bool HasSortPart(SongEntry song, Instrument instrument, VocalChartSelection? selection)
        {
            return instrument == Instrument.PartyVocals ? selection.HasValue : song[instrument].IsActive();
        }

        private static IComparer<SongEntry> GetSortIntensityComparer(Instrument instrument, VocalChartSelection vocalPreference)
        {
            return instrument == Instrument.PartyVocals
                ? new FreeHarmonyIntensityComparer(vocalPreference)
                : new IntensityComparer(instrument);
        }

        private static void InsertSorted(List<SongEntry> songs, SongEntry song, IComparer<SongEntry> comparer)
        {
            int index = songs.BinarySearch(song, comparer);
            songs.SafeInsert(~index, song);
        }

        private static void UpdateSongUi(LoadingContext context)
        {
            var tracker = CacheHandler.Progress;

            string phrase = string.Empty;
            string subText = null;
            switch (tracker.Stage)
            {
                case ScanStage.LoadingCache:
                    phrase = "Loading song cache...";
                    break;
                case ScanStage.LoadingSongs:
                    phrase = "Loading songs...";
                    break;
                case ScanStage.Sorting:
                    phrase = "Sorting songs...";
                    break;
                case ScanStage.WritingCache:
                    phrase = "Writing song cache...";
                    break;
                case ScanStage.WritingBadSongs:
                    phrase = "Writing bad songs...";
                    break;
            }

            switch (tracker.Stage)
            {
                case ScanStage.LoadingCache:
                case ScanStage.LoadingSongs:
                    subText = $"Folders Scanned: {tracker.NumScannedDirectories}\n" +
                              $"Songs Scanned: {tracker.Count}\n" +
                              $"Errors: {tracker.BadSongCount}"; break;
            }
            context.SetLoadingText(phrase, subText);
        }

        private static void FillContainers()
        {
            InvalidateStarsCache();
            _songs = SetAllSongs(_songCache.Entries);

            _sortArtists      = Convert(_sortedSongs.Artists, SongAttribute.Artist);
            _sortAlbums       = Convert(_sortedSongs.Albums, SongAttribute.Album);
            _sortGenres       = Convert(_sortedSongs.Genres, SongAttribute.Genre);
            _sortSubgenres    = Convert(_sortedSongs.Subgenres, SongAttribute.Subgenre);
            _sortCharters     = Convert(_sortedSongs.Charters, SongAttribute.Charter);
            _sortPlaylists    = Convert(_sortedSongs.Playlists, SongAttribute.Playlist);
            _sortSources      = Convert(_sortedSongs.Sources, SongAttribute.Source);
            _sortArtistAlbums = Combine(_sortedSongs.ArtistAlbums);

            _sortTitles       = Cast(_sortedSongs.Titles);
            _sortYears        = Cast(_sortedSongs.Years);
            _sortSongLengths  = GetSongLengthSort();
            _playables = null;

            _sortDatesAdded = new SongCategory[_sortedSongs.DatesAdded.Count];
            {
                int index = 0;
                foreach (var node in _sortedSongs.DatesAdded)
                {
                    _sortDatesAdded[index++] = new(node.Key.ToLongDateString(), node.Value.ToArray(), node.Key.ToString("y"));
                }
            }

            _sortInstruments.Clear();
            foreach (var instrument in _sortedSongs.Instruments)
            {
                try
                {
                    var noPart = new List<SongEntry>();
                    foreach (var song in _songs)
                    {
                        if (!song[instrument.Key].IsActive())
                        {
                            noPart.Add(song);
                        }
                    }

                    noPart.Sort(new IntensityComparer(instrument.Key));

                    var arr = new SongCategory[instrument.Value.Count + (noPart.Count > 0 ? 1 : 0)];
                    int index = 0;
                    AddIntensityCategories(arr, ref index, instrument.Value);
                    AddNoPartCategory(arr, ref index, noPart);
                    _sortInstruments.Add(instrument.Key, arr);
                }
                catch (Exception ex)
                {
                    YargLogger.LogException(ex);
                }
            }

            var noAggregateDrumsPart = new List<SongEntry>();
            foreach (var song in _songs)
            {
                if (!MidiDrumkitHelper.HasAnyDrumPart(song))
                {
                    noAggregateDrumsPart.Add(song);
                }
            }

            noAggregateDrumsPart.Sort(new AggregateDrumsIntensityComparer(MidiDrumkitHelper.Instruments));
            _sortAggregateDrums = new SongCategory[
                _sortedSongs.AggregateDrums.Count + (noAggregateDrumsPart.Count > 0 ? 1 : 0)];
            _sortFreeHarmony = BuildFreeHarmonySort();
            {
                int index = 0;
                AddIntensityCategories(_sortAggregateDrums, ref index, _sortedSongs.AggregateDrums);
                AddNoPartCategory(_sortAggregateDrums, ref index, noAggregateDrumsPart);
            }

            static void AddIntensityCategories(SongCategory[] categories, ref int index,
                SortedDictionary<int, List<SongEntry>> intensities)
            {
                for (int intensity = 0; intensity <= 6; intensity++)
                {
                    if (!intensities.TryGetValue(intensity, out var songs))
                        continue;

                    string label = YARG.Menu.Filters.FiltersMenu.GetIntensityLabel(intensity);
                    categories[index++] = new SongCategory(label, songs.ToArray(), label);
                }

                foreach (var intensity in intensities)
                {
                    if (intensity.Key is >= 0 and <= 6)
                        continue;

                    string label = YARG.Menu.Filters.FiltersMenu.GetIntensityLabel(intensity.Key);
                    categories[index++] = new SongCategory(label, intensity.Value.ToArray(), label);
                }
            }

            static void AddNoPartCategory(SongCategory[] categories, ref int index, List<SongEntry> noPart)
            {
                if (noPart.Count == 0)
                    return;

                string label = Localize.Key("Menu.MusicLibrary.Sort.NoPart");
                categories[index++] = new SongCategory(label, noPart.ToArray(), label);
            }

            LibraryRevision++;

            static SongEntry[] SetAllSongs(Dictionary<HashWrapper, List<SongEntry>> entries)
            {
                _songsByHash.Clear();
                _songsByGuid.Clear();
                _songsByShortName.Clear();

                int songCount = 0;
                foreach (var node in entries)
                {
                    var count = node.Value.Count;
                    for (int i = 0; i < count; i++)
                    {
                        if (AllowedByRating(node.Value[i]))
                        {
                            songCount++;
                        }
                    }
                }

                SongEntry[] songs = new SongEntry[songCount];
                int index = 0;

                foreach (var node in entries)
                {
                    for (int i = 0; i < node.Value.Count; i++)
                    {
                        var song = node.Value[i];
                        if (AllowedByRating(node.Value[i]))
                        {
                            if (!_songsByHash.TryGetValue(node.Key, out var hashSongs))
                            {
                                hashSongs = new List<SongEntry>();
                                _songsByHash.Add(node.Key, hashSongs);
                            }

                            hashSongs.Add(song);

                            if (!string.IsNullOrEmpty(song.YargGuid) && Guid.TryParse(song.YargGuid, out var guid))
                            {
                                if (!_songsByGuid.TryGetValue(guid, out var guidSongs))
                                {
                                    guidSongs = new List<SongEntry>();
                                    _songsByGuid.Add(guid, guidSongs);
                                }

                                guidSongs.Add(song);
                            }

                            if (song is RBCONEntry rbconEntry && !string.IsNullOrEmpty(rbconEntry.RBSongId))
                            {
                                if (!_songsByShortName.TryGetValue(rbconEntry.RBSongId, out var shortNameSongs))
                                {
                                    shortNameSongs = new List<SongEntry>();
                                    _songsByShortName.Add(rbconEntry.RBSongId, shortNameSongs);
                                }

                                shortNameSongs.Add(song);
                            }

                            songs[index++] = song;
                        }
                    }
                }
                return songs;
            }

            static SongCategory[] Convert(SortedDictionary<SortString, List<SongEntry>> list, SongAttribute attribute)
            {
                var sections = new SongCategory[list.Count];

                int index = 0;
                foreach (var node in list)
                {
                    string key;
                    switch (attribute)
                    {
                        case SongAttribute.Artist:
                            key = node.Value[0].Artist;
                            break;
                        case SongAttribute.Album:
                            key = node.Value[0].Album;
                            break;
                        case SongAttribute.Charter:
                            key = node.Value[0].Charter;
                            break;
                        case SongAttribute.Genre:
                        {
                            var genre = node.Value[0].Genre;
                            if (genre.Length > 0 && char.IsLower(genre[0]))
                            {
                                key = genre[0].ToString();
                                if (genre.Length > 1)
                                {
                                    key += genre[1..];
                                }
                            }
                            else
                            {
                                key = genre;
                            }
                            break;
                        }
                        case SongAttribute.Subgenre:
                        {
                            var subgenre = string.IsNullOrEmpty(node.Value[0].Subgenre) ? node.Value[0].Genre : node.Value[0].Subgenre;
                            if (subgenre.Length > 0 && char.IsLower(subgenre[0]))
                            {
                                key = subgenre[0].ToString();
                                if (subgenre.Length > 1)
                                {
                                    key += subgenre[1..];
                                }
                            }
                            else
                            {
                                key = subgenre;
                            }
                            break;
                        }
                        case SongAttribute.Playlist:
                            key = node.Value[0].Playlist;
                            break;
                        case SongAttribute.Source:
                            key = node.Value[0].Source;
                            break;
                        default:
                            throw new ArgumentException(nameof(attribute));
                    }

                    string categoryGroupName = attribute switch
                    {
                        SongAttribute.Artist or
                        SongAttribute.Album or
                        SongAttribute.Charter => node.Key.Group switch
                        {
                            CharacterGroup.Empty or
                            CharacterGroup.AsciiSymbol => "*",
                            CharacterGroup.AsciiNumber => "0-9",
                            _ => char.ToUpperInvariant(node.Key.SortStr[0]).ToString(),
                        },
                        _ => key,
                    };
                    sections[index++] = new SongCategory(key, node.Value.ToArray(), categoryGroupName);
                }
                return sections;
            }

            static SongCategory[] GetSongLengthSort()
            {
                var labelMode = SettingsManager.Settings?.SongLengthLabels?.Value ?? SongLengthLabelMode.RangeLabels;
                if (labelMode == SongLengthLabelMode.RangeLabels)
                {
                    return Cast(_sortedSongs.SongLengths);
                }

                var groups = new SortedDictionary<int, List<SongEntry>>();

                // The range categories and their contents are already ordered by duration.
                foreach (var range in _sortedSongs.SongLengths.Values)
                {
                    foreach (var song in range)
                    {
                        int groupIndex = song.SongLengthMilliseconds switch
                        {
                            < 180000 => 0,
                            < 300000 => 1,
                            < 420000 => 2,
                            _        => 3,
                        };

                        if (!groups.TryGetValue(groupIndex, out var group))
                        {
                            groups.Add(groupIndex, group = new List<SongEntry>());
                        }
                        group.Add(song);
                    }
                }

                string[] labelKeys =
                {
                    "Menu.Filters.Length.Short",
                    "Menu.Filters.Length.Medium",
                    "Menu.Filters.Length.Long",
                    "Menu.Filters.Length.Epic",
                };

                var sections = new SongCategory[groups.Count];
                int index = 0;
                foreach (var (groupIndex, songs) in groups)
                {
                    string label = Localize.Key(labelKeys[groupIndex]);
                    sections[index++] = new SongCategory(label, songs.ToArray(), label);
                }
                return sections;
            }

            static SongCategory[] Cast(SortedDictionary<string, List<SongEntry>> list)
            {
                var sections = new SongCategory[list.Count];
                int index = 0;
                foreach (var (key, section) in list)
                {
                    sections[index++] = new SongCategory(key, section.ToArray(), key);
                }
                return sections;
            }

            static SongCategory[] Combine(SortedDictionary<SortString, SortedDictionary<SortString, List<SongEntry>>> artistAlbums)
            {
                int count = 0;
                foreach (var artist in artistAlbums)
                {
                    count += artist.Value.Count;
                }

                var sort = new SongCategory[count];
                int index = 0;
                foreach (var artist in artistAlbums)
                {
                    string categoryGroupName = artist.Key.Group switch
                    {
                        CharacterGroup.Empty or
                        CharacterGroup.AsciiSymbol => "*",
                        CharacterGroup.AsciiNumber => "0-9",
                        _ => char.ToUpperInvariant(artist.Key.SortStr[0]).ToString(),
                    };

                    foreach (var album in artist.Value)
                    {
                        sort[index++] = new SongCategory($"{album.Value[0].Artist} - {album.Value[0].Album}", album.Value.ToArray(), categoryGroupName);
                    }
                }
                return sort;
            }
        }

        public static void RequestContainerRefresh()
        {
            if (_songCache.Entries.Count == 0)
            {
                return;
            }

            SongSorting.SortEntries(_songCache, _sortedSongs);
            FillContainers();
        }

        readonly struct IntensityComparer : IComparer<SongEntry>
        {
            private readonly Instrument _instrument;

            public IntensityComparer(Instrument instrument)
            {
                _instrument = instrument;
            }

            public int Compare(SongEntry x, SongEntry y)
            {
                int intensityX = x[_instrument].Intensity;
                int intensityY = y[_instrument].Intensity;

                if (intensityX == intensityY)
                {
                    // MetadataComparer sorts by title first, with the remaining
                    // metadata providing a deterministic fallback for duplicate titles.
                    return SongEntrySorting.MetadataComparer.Instance.Compare(x, y);
                }
                else if (intensityX == -1)
                {
                    return 1;
                }
                else if (intensityY == -1)
                {
                    return -1;
                }

                return intensityX.CompareTo(intensityY);
            }
        }

        readonly struct FreeHarmonyIntensityComparer : IComparer<SongEntry>
        {
            private readonly VocalChartSelection _requestedSelection;

            public FreeHarmonyIntensityComparer(VocalChartSelection requestedSelection)
            {
                _requestedSelection = requestedSelection;
            }

            public int Compare(SongEntry x, SongEntry y)
            {
                int intensityX = GetIntensity(x);
                int intensityY = GetIntensity(y);

                if (intensityX == intensityY)
                {
                    return SongEntrySorting.MetadataComparer.Instance.Compare(x, y);
                }
                if (intensityX == -1)
                {
                    return 1;
                }
                if (intensityY == -1)
                {
                    return -1;
                }

                return intensityX.CompareTo(intensityY);
            }

            private int GetIntensity(SongEntry song)
            {
                return VocalChartSelector.TryResolve(song, _requestedSelection, out var effective)
                    ? song[effective.ToSourceInstrument()].Intensity : -1;
            }
        }

        readonly struct AggregateDrumsIntensityComparer : IComparer<SongEntry>
        {
            private readonly Instrument[] _instruments;

            public AggregateDrumsIntensityComparer(Instrument[] instruments)
            {
                _instruments = instruments;
            }

            public int Compare(SongEntry x, SongEntry y)
            {
                int intensityX = GetPreferredIntensity(x, _instruments);
                int intensityY = GetPreferredIntensity(y, _instruments);

                if (intensityX == intensityY)
                {
                    return SongEntrySorting.MetadataComparer.Instance.Compare(x, y);
                }
                else if (intensityX == -1)
                {
                    return 1;
                }
                else if (intensityY == -1)
                {
                    return -1;
                }

                return intensityX.CompareTo(intensityY);
            }

            private static int GetPreferredIntensity(SongEntry entry, Instrument[] instruments)
            {
                var instrument = MidiDrumkitHelper.GetPreferredInstrumentForSong(entry, instruments);
                return instrument.HasValue ? entry[instrument.Value].Intensity : -1;
            }
        }
    }
}
