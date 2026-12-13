using System;
using System.Collections.Generic;
using System.Linq;

namespace YARG.Scores
{
    /// <summary>
    /// A band save has <see cref="CareerSaves.BandId"/> set and no <see cref="CareerSaveProfiles"/> rows:
    /// who may play it is the band's membership, not a fixed set of profiles.
    /// </summary>
    public partial class CareerDatabase
    {
        #region Bands

        public CareerBand CreateBand(string name, string hometown, IEnumerable<Guid> memberIds)
        {
            var band = new CareerBand
            {
                Id = Guid.NewGuid(),
                Name = name,
                Hometown = hometown ?? string.Empty,
                CreatedAt = DateTime.Now,
            };

            _db.RunInTransaction(() =>
            {
                _db.Insert(band);
                foreach (var profileId in memberIds.Distinct())
                {
                    InsertMember(band.Id, profileId);
                }
            });

            return band;
        }

        public void RenameBand(Guid bandId, string name)
        {
            _db.Execute("UPDATE Bands SET Name = ? WHERE Id = ?", name, bandId);
        }

        public void SetBandHometown(Guid bandId, string hometown)
        {
            _db.Execute("UPDATE Bands SET Hometown = ? WHERE Id = ?", hometown ?? string.Empty, bandId);
        }

        /// <summary>
        /// The band stops being listed and its saves stop being reachable, but nothing is removed.
        /// </summary>
        public void SoftDeleteBand(Guid bandId)
        {
            _db.Execute("UPDATE Bands SET IsDeleted = 1 WHERE Id = ?", bandId);
        }

        /// <summary>Null if the band does not exist or was deleted.</summary>
        public CareerBand GetBand(Guid bandId)
        {
            return _db.FindWithQuery<CareerBand>("SELECT * FROM Bands WHERE Id = ? AND IsDeleted = 0", bandId);
        }

        /// <summary>Oldest first, without the deleted ones.</summary>
        public List<CareerBand> GetBands()
        {
            return _db.Query<CareerBand>("SELECT * FROM Bands WHERE IsDeleted = 0 ORDER BY CreatedAt, rowid");
        }

        /// <summary>Oldest first, without the deleted ones.</summary>
        public List<CareerBand> GetBandsForProfile(Guid profileId)
        {
            return _db.Query<CareerBand>(
                @"SELECT b.* FROM Bands b
                  INNER JOIN BandMembers bm ON bm.BandId = b.Id
                  WHERE bm.ProfileId = ? AND b.IsDeleted = 0
                  ORDER BY b.CreatedAt, b.rowid",
                profileId);
        }

        public List<Guid> GetBandMembers(Guid bandId)
        {
            return _db.Query<CareerBandMember>("SELECT * FROM BandMembers WHERE BandId = ? ORDER BY JoinedAt, Id", bandId)
                      .Select(member => member.ProfileId)
                      .Distinct()
                      .ToList();
        }

        public void AddBandMember(Guid bandId, Guid profileId)
        {
            var existing = _db.ExecuteScalar<int>(
                "SELECT COUNT(*) FROM BandMembers WHERE BandId = ? AND ProfileId = ?", bandId, profileId);
            if (existing == 0)
            {
                InsertMember(bandId, profileId);
            }
        }

        public void RemoveBandMember(Guid bandId, Guid profileId)
        {
            _db.Execute("DELETE FROM BandMembers WHERE BandId = ? AND ProfileId = ?", bandId, profileId);
        }

        private void InsertMember(Guid bandId, Guid profileId)
        {
            _db.Insert(new CareerBandMember
            {
                BandId = bandId,
                ProfileId = profileId,
                JoinedAt = DateTime.Now,
            });
        }

        #endregion

        #region Band saves

        /// <summary>
        /// Null if there is none. There is at most one: a new save is only created when none is active.
        /// </summary>
        public CareerSaves FindActiveSaveForBand(Guid tourId, Guid bandId)
        {
            return _db.FindWithQuery<CareerSaves>(
                @"SELECT * FROM CareerSaves
                  WHERE CareerId = ? AND BandId = ? AND IsDeleted = 0
                  ORDER BY Id DESC",
                tourId, bandId);
        }

        public int GetOrCreateSave(Guid tourId, int tourVersion, Guid bandId)
        {
            var existing = FindActiveSaveForBand(tourId, bandId);
            if (existing is not null)
            {
                return existing.Id;
            }

            var save = new CareerSaves
            {
                TourId = tourId,
                TourVersion = tourVersion,
                CreatedAt = DateTime.Now,
                BandId = bandId,
            };
            _db.Insert(save);

            return save.Id;
        }

        public List<CareerSaves> GetActiveSavesForBand(Guid bandId)
        {
            return _db.Query<CareerSaves>("SELECT * FROM CareerSaves WHERE BandId = ? AND IsDeleted = 0", bandId);
        }

        /// <summary>
        /// Hands a profile-set save over to a band: from now on it is found through the band and no longer
        /// by its player set. Returns false if the band already has an active save for that tour.
        /// </summary>
        public bool AdoptSave(int careerSaveId, Guid bandId)
        {
            var save = _db.FindWithQuery<CareerSaves>(
                "SELECT * FROM CareerSaves WHERE Id = ? AND IsDeleted = 0 AND BandId IS NULL", careerSaveId);
            if (save is null || FindActiveSaveForBand(save.TourId, bandId) is not null)
            {
                return false;
            }

            _db.Execute("UPDATE CareerSaves SET BandId = ? WHERE Id = ?", bandId, careerSaveId);
            return true;
        }

        #endregion

        #region Band records

        /// <summary>
        /// The game records behind the completion rows of the band's active saves. Debug grants have none.
        /// </summary>
        public List<GameRecord> GetBandGameRecords(Guid bandId)
        {
            return _db.Query<GameRecord>(
                @"SELECT DISTINCT g.* FROM GameRecords g
                  INNER JOIN CareerSongCompletions c ON c.GameRecordId = g.Id
                  INNER JOIN CareerSaves s ON s.Id = c.CareerSaveId
                  WHERE s.BandId = ? AND s.IsDeleted = 0",
                bandId);
        }

        /// <summary>Every player's score row of those game records, members and sit-ins alike.</summary>
        public List<PlayerScoreRecord> GetBandPlayerScores(Guid bandId)
        {
            return _db.Query<PlayerScoreRecord>(
                @"SELECT DISTINCT p.* FROM PlayerScores p
                  INNER JOIN CareerSongCompletions c ON c.GameRecordId = p.GameRecordId
                  INNER JOIN CareerSaves s ON s.Id = c.CareerSaveId
                  WHERE s.BandId = ? AND s.IsDeleted = 0 AND c.GameRecordId > 0",
                bandId);
        }

        public List<PlayerScoreRecord> GetSavePlayerScores(int careerSaveId)
        {
            return _db.Query<PlayerScoreRecord>(
                @"SELECT DISTINCT p.* FROM PlayerScores p
                  INNER JOIN CareerSongCompletions c ON c.GameRecordId = p.GameRecordId
                  WHERE c.CareerSaveId = ? AND c.GameRecordId > 0
                  ORDER BY p.Id",
                careerSaveId);
        }

        #endregion
    }
}
