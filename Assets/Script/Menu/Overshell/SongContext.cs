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
    public sealed class SongContext
    {
        public readonly IReadOnlyList<SongEntry> Songs;
        public readonly SongEntry CurrentSong;
        public readonly bool IsCareer;

        internal static readonly SongContext NONE = new(new List<SongEntry>(), currentSong: null, isCareer: false);

        public SongContext(IReadOnlyList<SongEntry> songs, SongEntry currentSong, bool isCareer)
        {
            Songs = songs;
            CurrentSong = currentSong;
            IsCareer = isCareer;
        }
    }

    /// <summary>
    /// The song payload of a song-mode session: its context and pickable instruments. Replaced whole when the
    /// session opens for a song; <see cref="None"/> while closed or in everywhere mode, where the session state
    /// alone says whether and how the session is open.
    /// </summary>
    internal readonly struct SongSession
    {
        public readonly SongContext Song;
        public readonly List<Instrument> Instruments;

        private SongSession(SongContext song, List<Instrument> instruments)
        {
            Song = song;
            Instruments = instruments;
        }

        public static readonly SongSession None = new(SongContext.NONE, new List<Instrument>());

        public static SongSession ForSong(SongContext song, List<Instrument> instruments) =>
            new(song, instruments);
    }
}
