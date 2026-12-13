using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Game;
using YARG.Player;
using YARG.Scores;
using YARG.Settings;
using YARG.Settings.Customization;

namespace YARG.Career
{
    /// <summary>
    /// The active band, and which save the career menu shows and a finished song is committed to. Without
    /// an active band, saves resolve by the set of players.
    /// </summary>
    public static class CareerBands
    {
        private static Guid? _activeBandId;
        private static bool _activeBandRestored;

        /// <summary>
        /// The band careers are played as; null plays as the current players. Kept in the settings file
        /// across game starts.
        /// </summary>
        public static Guid? ActiveBandId
        {
            get
            {
                RestoreActiveBand();
                return _activeBandId;
            }
            set
            {
                _activeBandRestored = true;
                if (_activeBandId == value)
                {
                    return;
                }

                _activeBandId = value;
                RememberActiveBand(value);
            }
        }

        private static void RestoreActiveBand()
        {
            // Settings and the score database may not have loaded yet: try again on the next read.
            if (_activeBandRestored || SettingsManager.Settings is null || ScoreContainer.Careers is null)
            {
                return;
            }

            _activeBandRestored = true;

            var remembered = SettingsManager.Settings.CareerActiveBandId;
            if (remembered is { } id && ScoreContainer.Careers.GetBand(id) is not null)
            {
                _activeBandId = id;
            }
            else if (remembered is not null)
            {
                RememberActiveBand(null);
            }
        }

        private static void RememberActiveBand(Guid? bandId)
        {
            if (SettingsManager.Settings is null || SettingsManager.Settings.CareerActiveBandId == bandId)
            {
                return;
            }

            SettingsManager.Settings.CareerActiveBandId = bandId;
            SettingsManager.SaveSettings();
        }

        /// <summary>Null if none is active or it no longer exists (which also clears it).</summary>
        public static CareerBand ActiveBand(CareerDatabase careers)
        {
            if (ActiveBandId is not { } id || careers is null)
            {
                return null;
            }

            var band = careers.GetBand(id);
            if (band is null)
            {
                ActiveBandId = null;
            }

            return band;
        }

        /// <summary>Default tours first.</summary>
        public static IEnumerable<TourPreset> AllTours()
        {
            return CustomContentManager.Careers is null
                ? Enumerable.Empty<TourPreset>()
                : CustomContentManager.Careers.DefaultPresets.Concat(CustomContentManager.Careers.CustomPresets);
        }

        /// <summary>
        /// Players not sitting out. Bots only count behind the dev switch (see <see
        /// cref="CareerBotCredit"/>).
        /// </summary>
        public static List<Guid> CurrentHumanPlayers()
        {
            return PlayerContainer.Players
                .Where(player => !player.SittingOut && (!player.Profile.IsBot || CareerBotCredit.Enabled))
                .Select(player => player.Profile.Id)
                .ToList();
        }

        public static CareerCredit Credit(CareerDatabase careers, Guid? bandId, IEnumerable<Guid> humanPlayers,
            bool hasBots)
        {
            IReadOnlyCollection<Guid> members = null;
            if (bandId is { } id && careers?.GetBand(id) is not null)
            {
                members = careers.GetBandMembers(id);
            }

            return CareerCredit.Decide(bandId, members, humanPlayers, hasBots);
        }

        public static CareerCredit CurrentCredit(CareerDatabase careers)
        {
            return Credit(careers, ActiveBand(careers)?.Id, CurrentHumanPlayers(), false);
        }

        /// <summary>
        /// 0 if there is no save yet. A band's save is found even when the current players would not earn
        /// it credit, so the menu still shows the band's progress.
        /// </summary>
        public static int FindSaveId(CareerDatabase careers, TourPreset tour, CareerCredit credit)
        {
            if (careers is null || tour is null)
            {
                return 0;
            }

            if (credit.BandId is { } bandId)
            {
                return credit.Block == CareerCreditBlock.BandMissing
                    ? 0
                    : careers.FindActiveSaveForBand(tour.Id, bandId)?.Id ?? 0;
            }

            return credit.Counts ? careers.FindActiveSaveForProfiles(tour.Id, credit.ProfileIds)?.Id ?? 0 : 0;
        }

        /// <summary>The credit must count.</summary>
        public static int GetOrCreateSaveId(CareerDatabase careers, TourPreset tour, CareerCredit credit)
        {
            if (!credit.Counts)
            {
                throw new InvalidOperationException($"Career: this result does not count ({credit.Block}).");
            }

            return credit.BandId is { } bandId
                ? careers.GetOrCreateSave(tour.Id, tour.Version, bandId)
                : careers.GetOrCreateSave(tour.Id, tour.Version, credit.ProfileIds.ToList());
        }

        /// <summary>Saves of tours that are no longer installed are skipped.</summary>
        public static int BandFans(CareerDatabase careers, Guid bandId, IEnumerable<TourPreset> allTours)
        {
            if (careers is null)
            {
                return 0;
            }

            var byId = new Dictionary<Guid, TourPreset>();
            foreach (var tour in allTours)
            {
                byId.TryAdd(tour.Id, tour);
            }

            var evaluations = new List<CareerEvaluation>();
            foreach (var save in careers.GetActiveSavesForBand(bandId))
            {
                if (byId.TryGetValue(save.TourId, out var tour))
                {
                    evaluations.Add(CareerEvaluation.Evaluate(tour, careers.LoadProgressSnapshot(save.Id)));
                }
            }

            return CareerFans.BandFans(evaluations);
        }

        /// <summary>In membership order; profiles that no longer exist are left out.</summary>
        public static List<string> MemberNames(CareerDatabase careers, Guid bandId)
        {
            return MemberProfiles(careers, bandId).Select(profile => profile.Name).ToList();
        }

        /// <summary>In membership order; profiles that no longer exist are left out.</summary>
        public static List<YargProfile> MemberProfiles(CareerDatabase careers, Guid bandId)
        {
            return careers.GetBandMembers(bandId)
                .Select(PlayerContainer.GetProfileById)
                .Where(profile => profile is not null)
                .ToList();
        }
    }
}
