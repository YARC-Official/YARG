using System;
using System.Collections.Generic;
using YARG.Core.Song;
using YARG.Song;

namespace YARG.Playlists
{
    public class Playlist
    {
        /// <summary>
        /// The display name of the playlist.
        /// </summary>
        public string Name;

        /// <summary>
        /// The author of the playlists.
        /// </summary>
        public string Author;

        /// <summary>
        /// The unique ID of the playlist.
        /// </summary>
        public Guid Id;

        /// <summary>
        /// The song hashes within the playlist.
        /// </summary>
        public List<HashWrapper> SongHashes;
        public readonly bool Ephemeral;

        internal string FileName { get; set; }

        public int Count => SongHashes.Count;

        /// <summary>
        /// Raised after each editing call on this class, even one that changes nothing (such as removing a song
        /// that isn't there); <see cref="Clear"/> raises it only when it removed something.
        /// Writes straight to <see cref="SongHashes"/> don't raise it.
        /// </summary>
        public event Action Edited;

        public Playlist(bool ephemeral)
        {
            Ephemeral = ephemeral;
            SongHashes = new List<HashWrapper>();
            Author = "You";
            Name = "Setlist";
            Id = Guid.NewGuid();
        }

        public Playlist() {}

        public void AddSong(SongEntry song)
        {
            if (!ContainsSong(song))
            {
                SongHashes.Add(song.Hash);
                OnEdited();
            }
        }

        public void RemoveSong(SongEntry song)
        {
            SongHashes.Remove(song.Hash);
            OnEdited();
        }

        public bool ContainsSong(SongEntry song)
        {
            return SongHashes.Contains(song.Hash);
        }

        public List<SongEntry> ToList()
        {
            var songlist = new List<SongEntry>();
            ResolveInto(songlist);
            return songlist;
        }

        /// <summary>
        /// Replaces the contents of <paramref name="songs"/> with this playlist's songs that resolve in the current
        /// library, in order. Allocates only when <paramref name="songs"/> has to grow.
        /// </summary>
        public void ResolveInto(List<SongEntry> songs)
        {
            songs.Clear();

            foreach (var hash in SongHashes)
            {
                if (SongContainer.SongsByHash.TryGetValue(hash, out var song))
                {
                    songs.Add(song[0]);
                }
            }
        }

        public void MoveSongUp(SongEntry song)
        {
            // Get the index of the song
            var index = SongHashes.IndexOf(song.Hash);

            if (index <= 0)
            {
                return;
            }

            // If the song is not at the top, swap it with the previous song
            int previousIndex = SongHashes.FindLastIndex(index - 1, IsInLibrary);
            if (previousIndex >= 0)
            {
                SwapSongs(previousIndex, index);
            }
        }

        public void MoveSongDown(SongEntry song)
        {
            // Get the index of the song
            var index = SongHashes.IndexOf(song.Hash);

            // If the song is not at the bottom, swap it with the next song
            int nextIndex = SongHashes.FindIndex(index + 1, IsInLibrary);
            if (nextIndex >= 0)
            {
                SwapSongs(nextIndex, index);
            }
        }

        private void SwapSongs(int first, int second)
        {
            (SongHashes[first], SongHashes[second]) = (SongHashes[second], SongHashes[first]);
            OnEdited();
        }

        private static bool IsInLibrary(HashWrapper hash) => SongContainer.SongsByHash.ContainsKey(hash);

        public void Clear()
        {
            if (SongHashes.Count == 0)
            {
                return;
            }

            SongHashes.Clear();
            Edited?.Invoke();
        }

        public void SortByName(bool ascending = true)
        {
            SortSongs((a, b) => CompareSongsByName(a, b, ascending));
        }

        public void SortByArtist(bool ascending = true)
        {
            SortSongs((a, b) => CompareSongsByArtist(a, b, ascending));
        }

        private void SortSongs(Comparison<SongEntry> comparison)
        {
            var songs = ToList();
            songs.Sort(comparison);
            var hiddenHashes = SongHashes.FindAll(hash => !IsInLibrary(hash));

            SongHashes.Clear();
            foreach (var song in songs)
            {
                SongHashes.Add(song.Hash);
            }
            SongHashes.AddRange(hiddenHashes);

            OnEdited();
        }

        private void OnEdited()
        {
            if (!Ephemeral)
            {
                PlaylistContainer.RemoveDeadHashes(this, SongContainer.UnfilteredSongsByHash);
                PlaylistContainer.SavePlaylist(this);
            }

            Edited?.Invoke();
        }

        private static int CompareSongsByName(SongEntry lhs, SongEntry rhs, bool ascending)
        {
            int result = CompareSortStrings(lhs.Name, rhs.Name);
            if (result == 0)
            {
                result = CompareSortStrings(lhs.Artist, rhs.Artist);
            }
            if (result == 0)
            {
                result = lhs.SortBasedLocation.CompareTo(rhs.SortBasedLocation);
            }

            return ascending ? result : -result;
        }

        private static int CompareSongsByArtist(SongEntry lhs, SongEntry rhs, bool ascending)
        {
            int result = CompareSortStrings(lhs.Artist, rhs.Artist);
            if (result == 0)
            {
                result = CompareSortStrings(lhs.Name, rhs.Name);
            }
            if (result == 0)
            {
                result = lhs.SortBasedLocation.CompareTo(rhs.SortBasedLocation);
            }

            return ascending ? result : -result;
        }

        private static int CompareSortStrings(SortString lhs, SortString rhs)
        {
            int result = lhs.CompareTo(rhs);
            if (result == 0)
            {
                result = string.Compare(lhs.Original, rhs.Original, StringComparison.OrdinalIgnoreCase);
            }

            return result;
        }
    }
}
