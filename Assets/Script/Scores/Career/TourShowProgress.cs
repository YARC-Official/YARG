using System;
using SQLite;

namespace YARG.Scores
{
    [Table("CareerTierProgress")]
    public class TourShowProgress
    {
        [PrimaryKey][AutoIncrement]
        public int Id { get; set; }

        [Indexed]
        public int CareerSaveId { get; set; }

        [Indexed]
        [Column("TierId")]
        public Guid ShowId { get; set; }

        [Column("TierIndex")]
        public int ShowIndex { get; set; }

        public DateTime? UnlockedAt { get; set; }
        public DateTime? CompletedAt { get; set; }

        public bool IsUnlocked => UnlockedAt.HasValue;
        public bool IsCompleted => CompletedAt.HasValue;

        // UI state: has the player seen the unlock for this show (e.g. a "new show unlocked" presentation)
        public bool UnlockSeen { get; set; }
        public bool CompletionBonusSeen { get; set; }
    }
}