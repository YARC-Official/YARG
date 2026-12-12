using System.Collections.Generic;
using System.Linq;

namespace YARG.Scores
{
    // Retail mode (see YARG.Career.RetailMode): which songs career play has unlocked for quickplay,
    // and the finales of shows.
    public partial class CareerDatabase
    {
        private class ChecksumRow
        {
            public byte[] SongChecksum { get; set; }
        }

        /// <summary>
        /// The checksum of every song ever completed in a career, by anyone, in any save (reset ones
        /// too): songs of the setlists, songs played in place of a bonus show's song, and finales.
        /// </summary>
        public List<byte[]> GetCareerSongChecksums()
        {
            return _db.Query<ChecksumRow>(
                    @"SELECT DISTINCT SongChecksum FROM CareerSongCompletions WHERE SongChecksum IS NOT NULL
                      UNION
                      SELECT DISTINCT SongChecksum FROM CareerClosers WHERE SongChecksum IS NOT NULL")
                .Select(row => row.SongChecksum)
                .Where(checksum => checksum is { Length: > 0 })
                .ToList();
        }

        /// <summary>
        /// The finale of the show in this save, or null if none has been played yet.
        /// </summary>
        public CareerFinale GetFinale(int careerSaveId, System.Guid showId)
        {
            return _db.FindWithQuery<CareerFinale>(
                "SELECT * FROM CareerClosers WHERE CareerSaveId = ? AND TierId = ? ORDER BY Id LIMIT 1",
                careerSaveId, showId);
        }

        public List<CareerFinale> GetFinales(int careerSaveId)
        {
            return _db.Query<CareerFinale>("SELECT * FROM CareerClosers WHERE CareerSaveId = ? ORDER BY Id", careerSaveId);
        }

        /// <summary>
        /// Records the show's finale. A show has one: a later play of another song does not replace it
        /// (a replay of the same song updates its result if better). Returns the row that stands.
        /// </summary>
        public CareerFinale CommitFinale(CareerFinale finale)
        {
            var existing = GetFinale(finale.CareerSaveId, finale.ShowId);
            if (existing is null)
            {
                _db.Insert(finale);
                return finale;
            }

            if (existing.SongChecksum is not null && finale.SongChecksum is not null &&
                existing.SongChecksum.SequenceEqual(finale.SongChecksum) &&
                (finale.IsGold && !existing.IsGold || finale.BandStars > existing.BandStars))
            {
                existing.BandStars = finale.BandStars;
                existing.IsGold = finale.IsGold;
                existing.GameRecordId = finale.GameRecordId;
                existing.PlayedAt = finale.PlayedAt;
                _db.Update(existing);
            }

            return existing;
        }
    }
}
