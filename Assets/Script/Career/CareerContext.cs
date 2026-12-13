using System;
using YARG.Scores;

namespace YARG.Career
{
    // Identifies the career context for an in-progress game. Carried from the career menu through
    // gameplay to the score-save path, so a score can be linked to a committed career completion.
    // The save itself is resolved at commit time from the set of players who actually played, so no
    // save ID is carried here.
    public class CareerContext
    {
        public Guid TourId;
        public Guid ShowId;
        public int ShowIndex;
        public string VenueHint;
        public Guid CareerSongId;
        public int SongIndex;

        // Null credits the save of the exact set of players who played.
        public Guid? BandId;

        public CareerCompletionSource Source;

        // Retail mode. Finale: any library song the players pick, recorded on its own (CareerSongId and
        // SongIndex are not used). Substitute: played in place of the bonus show's song the context names.
        public bool Finale;
        public bool Substitute;
    }
}
