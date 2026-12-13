using System.Collections.Generic;
using System.Linq;

namespace YARG.Scores
{
    // Retail mode (see YARG.Career.RetailMode).
    public partial class CareerDatabase
    {
        private class ChecksumRow
        {
            public byte[] SongChecksum { get; set; }
        }

        /// <summary>
        /// The checksum of every song ever completed in a career, by anyone, in any save (reset ones too).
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
        /// A show has one finale: a later play of another song does not replace it, and a replay of the
        /// same song updates its result if better. Returns the row that stands.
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
