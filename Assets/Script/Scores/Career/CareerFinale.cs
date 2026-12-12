using System;
using SQLite;

namespace YARG.Scores
{
    /// <summary>
    /// Retail mode: the song the players picked to close out a show (see YARG.Career.RetailMode). One
    /// per show of a save; it is not part of the setlist, it only unlocks its song for quickplay.
    /// </summary>
    [Table("CareerClosers")]
    public class CareerFinale
    {
        [PrimaryKey][AutoIncrement]
        public int Id { get; set; }

        [Indexed]
        public int CareerSaveId { get; set; }
        [Column("CareerId")]
        public Guid TourId { get; set; }
        [Column("TierId")]
        public Guid ShowId { get; set; }

        public byte[] SongChecksum { get; set; }
        public int GameRecordId { get; set; }
        public int BandStars { get; set; }
        public bool IsGold { get; set; }
        public DateTime PlayedAt { get; set; }
    }
}
