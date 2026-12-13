using System.Collections.Generic;
using System.Linq;
using YARG.Career;
using YARG.Localization;
using YARG.Player;

namespace YARG.Menu.Career
{
    public class CareerHeaderViewType : ViewType
    {
        public override BackgroundType Background => BackgroundType.Category;

        public override bool IsClickable => false;

        private readonly TourPreset _tour;
        private readonly CareerEvaluation _evaluation;
        private readonly CareerEvaluation.TourShowResult _currentShowResult;
        private readonly string _playerNames;

        public CareerHeaderViewType(TourPreset tour, CareerEvaluation evaluation)
        {
            _tour = tour;
            _evaluation = evaluation;
            _currentShowResult = FindCurrentShowResult(evaluation);
            _playerNames = ResolvePlayerNames();
        }

        public override CareerInfo? GetCareerInfo()
        {
            var (earned, available) = ShowStars(_currentShowResult);
            var (totalEarned, totalAvailable) = RunStars(_evaluation);

            return new CareerInfo
            {
                Kind               = CareerRowKind.CareerHeader,
                Unlocked           = true,
                Completed          = _evaluation?.ShowResults.All(t => t.Completed) ?? false,
                EarnedStars        = earned,
                AvailableStars     = available,
                TotalEarnedStars   = totalEarned,
                TotalAvailableStars = totalAvailable,
                PlayerNames        = _playerNames,
                ShowName           = ShowDisplayName(_currentShowResult),
            };
        }

        public override string GetPrimaryText(bool selected)
        {
            var names = string.IsNullOrEmpty(_playerNames)
                ? Localize.Key("Menu.Career.NoPlayers")
                : _playerNames;

            return FormatAs(Localize.KeyFormat("Menu.Career.HeaderPlayers", names),
                TextType.Primary, selected);
        }

        public override string GetSecondaryText(bool selected)
        {
            var show = ShowDisplayName(_currentShowResult);

            return FormatAs(string.IsNullOrEmpty(show)
                    ? _tour.Name
                    : Localize.KeyFormat("Menu.Career.HeaderShow", show),
                TextType.Secondary, selected);
        }

        private static CareerEvaluation.TourShowResult FindCurrentShowResult(CareerEvaluation evaluation)
        {
            if (evaluation?.ShowResults is null || evaluation.ShowResults.Count == 0)
            {
                return null;
            }

            var unlocked = evaluation.ShowResults.Where(showResult => showResult.Unlocked).ToList();
            if (unlocked.Count == 0)
            {
                return null;
            }

            return unlocked.FirstOrDefault(showResult => !showResult.Completed) ?? unlocked[^1];
        }

        private static (int earned, int available) ShowStars(CareerEvaluation.TourShowResult showResult)
        {
            if (showResult is null)
            {
                return (0, 0);
            }

            return (showResult.StarSum, showResult.Songs.Count * STARS_PER_SONG);
        }

        private static (int earned, int available) RunStars(CareerEvaluation evaluation)
        {
            if (evaluation?.ShowResults is null)
            {
                return (0, 0);
            }

            return (evaluation.ShowResults.Sum(showResult => showResult.StarSum),
                evaluation.ShowResults.Sum(showResult => showResult.Songs.Count) * STARS_PER_SONG);
        }

        private string ShowDisplayName(CareerEvaluation.TourShowResult showResult)
        {
            if (showResult is null)
            {
                return string.Empty;
            }

            return _tour.Shows[showResult.ShowIndex].Name;
        }

        private static string ResolvePlayerNames()
        {
            var names = PlayerContainer.Players
                .Where(player => !player.SittingOut && !player.Profile.IsBot)
                .Select(player => player.Profile.Name)
                .ToList();

            return names.Count == 0 ? string.Empty : Localize.List(names);
        }
    }
}
