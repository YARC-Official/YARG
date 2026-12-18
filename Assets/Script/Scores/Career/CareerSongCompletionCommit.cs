using System;
using YARG.Core;

namespace YARG.Scores
{
    // Everything needed to commit a single career song completion.
    public class CareerSongCompletionCommit
    {
        public int CareerSaveId;
        public Guid CareerId;
        public Guid TierId;
        public int TierIndex;
        public Guid CareerSongId;
        public int SongIndex;
        public byte[] SongChecksum;
        public int GameRecordId;
        public int BandStars;
        public bool IsGold;
        public int BandScore;
        public Difficulty? LowestDifficulty;
        public DateTime CompletedAt;
        public CareerCompletionSource Source;
    }
}
