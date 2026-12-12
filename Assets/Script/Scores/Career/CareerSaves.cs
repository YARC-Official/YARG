using System;
using SQLite;

namespace YARG.Scores
{
    // One instance of a career run.
    // There may be multiple runs, either by different profiles or the same profile playing the career again.
    [Table("CareerSaves")]
    public class CareerSaves
    {
        [PrimaryKey][AutoIncrement]
        public int Id { get; set; }

        [Indexed]
        [Column("CareerId")]
        public Guid TourId { get; set; }

        [Column("CareerVersion")]
        public int TourVersion { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? LastPlayedAt { get; set; }
        public DateTime? CompletedAt { get; set; }

        // "New career" is a soft delete: progress history is preserved for comparison, the save just stops being active.
        public bool IsDeleted { get; set; }

        // The band that owns this save. Null for a save owned by the set of profiles in CareerSaveProfiles.
        [Indexed]
        public Guid? BandId { get; set; }

        public bool IsCompleted => CompletedAt.HasValue;
    }
}