using System;
using SQLite;

namespace YARG.Scores
{
    [Table("Bands")]
    public class CareerBand
    {
        [PrimaryKey]
        public Guid Id { get; set; }

        public string Name { get; set; }
        public DateTime CreatedAt { get; set; }

        public bool IsDeleted { get; set; }
    }
}