using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YARG.Helpers;
using YARG.Player;
using YARG.Scores;
using YARG.Settings.Customization;

namespace YARG.Career
{
    public static class CareerBands
    {
        public static CareerBand Active { get; set; }

        public static bool HasMemberPlaying(CareerBand band)
        {
            var members = ScoreContainer.Careers.GetBandMembers(band.Id);
            return PlayerContainer.Players.Any(player =>
                !player.SittingOut && !player.Profile.IsBot && members.Contains(player.Profile.Id));
        }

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
                .Select(pair =>
                    CareerEvaluation.Evaluate(pair.career, ScoreContainer.Careers.LoadProgressSnapshot(pair.Id)))
                .ToList();
        }

        public static string LogoPath(Guid bandId)
        {
            return Path.Combine(PathHelper.PersistentDataPath, "bands", bandId.ToString());
        }

        public static void ChooseLogo(Guid bandId, Action onChosen)
        {
            FileExplorerHelper.OpenChooseFile(null, new[] { "png", "jpg", "jpeg" }, path =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogoPath(bandId)));
                File.Copy(path, LogoPath(bandId), true);
                onChosen();
            });
        }
    }
}