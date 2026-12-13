using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Player;
using YARG.Scores;
using YARG.Settings.Customization;

namespace YARG.Career
{
    public static class CareerBands
    {
        public static CareerBand Active { get; set; }

        public static List<string> MemberNames(Guid bandId)
        {
            return ScoreContainer.Careers.GetBandMembers(bandId)
                .Select(PlayerContainer.GetProfileById)
                .Where(profile => profile is not null)
                .Select(profile => profile.Name)
                .ToList();
        }

        public static List<CareerEvaluation> Evaluations(Guid bandId)
        {
            return ScoreContainer.Careers.GetActiveSavesForBand(bandId)
                .Select(save => (career: CustomContentManager.Careers.GetPresetById(save.CareerId), save.Id))
                .Where(pair => pair.career is not null)
                .Select(pair => CareerEvaluation.Evaluate(pair.career, ScoreContainer.Careers.LoadProgressSnapshot(pair.Id)))
                .ToList();
        }

        public static int Fans(Guid bandId)
        {
            return CareerFans.Total(Evaluations(bandId).Select(evaluation => evaluation.TotalFans));
        }
    }
}