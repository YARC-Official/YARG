using System;
using SQLite;

namespace YARG.Scores
{
    // A named group of profiles that owns career saves (CareerSaves.BandId). Saves without a band belong to
    // the exact set of profiles that played them (CareerSaveProfiles).
    [Table("Bands")]
    public class CareerBand
    {
        [PrimaryKey]
        public Guid Id { get; set; }

        public string Name { get; set; }
        public string Hometown { get; set; }
        public DateTime CreatedAt { get; set; }

        public bool IsDeleted { get; set; }
    }
}
