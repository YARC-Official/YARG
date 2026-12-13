using YARG.Career;
using YARG.Localization;
using YARG.Scores;

namespace YARG.Menu.Career
{
    public partial class CareerMenu
    {
        private CareerEvaluation _bandTextEvaluation;
        private string _bandText;
        private string _bandHometown;

        private bool IsHometown(TourShow show)
        {
            BandHeaderText();
            return show is not null &&
                (IsOpeningShow(show) || CareerBandSheet.IsHometown(show.City, _bandHometown));
        }

        /// <summary>A tour's first show is always played in the band's hometown, when it has one.</summary>
        private bool IsOpeningShow(TourShow show)
        {
            BandHeaderText();
            return !string.IsNullOrWhiteSpace(_bandHometown) && _tour is { Shows: { Count: > 0 } } &&
                ReferenceEquals(_tour.Shows[0], show);
        }

        /// <summary>
        /// "Band: Name", with a warning when no member is among the players. Null when no band is active.
        /// </summary>
        private string BandHeaderText()
        {
            if (_bandTextEvaluation == _evaluation && _bandTextEvaluation is not null)
            {
                return _bandText;
            }

            _bandTextEvaluation = _evaluation;
            _bandText = null;
            _bandHometown = null;

            var careers = ScoreContainer.Careers;
            var band = CareerBands.ActiveBand(careers);
            if (band is null)
            {
                return null;
            }

            _bandHometown = band.Hometown;

            var credit = CareerBands.CurrentCredit(careers);
            _bandText = credit.Block == CareerCreditBlock.NoMemberPlaying
                ? Localize.KeyFormat("Menu.Career.HeaderBandNoMember", band.Name)
                : Localize.KeyFormat("Menu.Career.HeaderBand", band.Name);
            return _bandText;
        }
    }
}
