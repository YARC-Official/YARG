using System;
using SQLite;
using YARG.Core;

namespace YARG.Scores
{
    [Table("CareerSongCompletions")]
    public class CareerSongCompletions
    {
        [PrimaryKey][AutoIncrement]
        public int Id { get; set; }

        [Indexed]
        public int CareerSaveId { get; set; }
        [Indexed]
        [Column("CareerId")]
        public Guid TourId { get; set; }

        [Column("TierId")]
        public Guid ShowId { get; set; }
        [Column("TierIndex")]
        public int ShowIndex { get; set; }

        public Guid CareerSongId { get; set; }
        public int SongIndex { get; set; }

        public byte[] SongChecksum { get; set; }
        public int GameRecordId { get; set; }

        public int BandStars { get; set; }
        // BandStars holds 5 for a gold result. False on rows written before the column existed.
        public bool IsGold { get; set; }
        public int BandScore { get; set; }

        // The lowest difficulty any player of the play chose. Null on rows written before the column
        // existed.
        public Difficulty? LowestDifficulty { get; set; }

        public DateTime CompletedAt { get; set; }

        // The kind of completion (single song, show playlist, debug grant)
        public CareerCompletionSource Source { get; set; }
    }
}