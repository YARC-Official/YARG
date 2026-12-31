using System.Collections.Generic;
using YARG.Core;
using YARG.Core.Song;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The song a song-mode Overshell is setting up: the chosen song, the song set it was picked from
    /// (more than one for setlists), and whether this is a career run. The menu-strip Overshell uses
    /// <see cref="NONE"/>, which has no songs.
    /// </summary>
    public sealed class SongChoice
    {
        public readonly IReadOnlyList<SongEntry> Songs;
        public readonly SongEntry CurrentSong;
        public readonly bool IsCareer;

        internal static readonly SongChoice NONE = new(new List<SongEntry>(), currentSong: null, isCareer: false);

        public SongChoice(IReadOnlyList<SongEntry> songs, SongEntry currentSong, bool isCareer)
        {
            Songs = songs;
            CurrentSong = currentSong;
            IsCareer = isCareer;
        }
    }

}
