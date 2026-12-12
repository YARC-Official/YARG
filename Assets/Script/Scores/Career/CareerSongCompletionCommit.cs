using System;
using YARG.Career;

namespace YARG.Scores
{
    // Everything needed to commit a single career song completion.
    public class CareerSongCompletionCommit
    {
        public int CareerSaveId;
        public Guid TourId;
        public Guid ShowId;
        public int ShowIndex;
        public Guid CareerSongId;
        public int SongIndex;
        public byte[] SongChecksum;
        public int GameRecordId;
        public int BandStars;
        public bool IsGold;
        public CareerContractType? ContractType;
        public bool ContractMet;
        public int BandScore;
        public DateTime CompletedAt;
        public CareerCompletionSource Source;
    }
}
