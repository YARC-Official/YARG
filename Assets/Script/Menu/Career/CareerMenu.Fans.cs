using System.Linq;
using YARG.Career;
using YARG.Localization;

namespace YARG.Menu.Career
{
    /// <summary>
    /// The career header (name and description on the left). Careers that use fans add the save's fan
    /// total under the name and the selected show's venue above the description; other careers show
    /// only their name and description, as before. When a band is active its name goes on the line
    /// under the career name (see CareerMenu.Bands.cs).
    /// </summary>
    public partial class CareerMenu
    {
        protected override void OnSelectedIndexChanged()
        {
            base.OnSelectedIndexChanged();

            if (_evaluation is { UsesFans: true } || HasContracts())
            {
                UpdateHeader();
            }
        }

        private CareerHeaderTitle _title;

        private bool HasContracts()
        {
            return _tour?.Shows.Any(show => show.Contract is not null)
                ?? false;
        }

        private void UpdateHeader()
        {
            if (_tour is null)
            {
                return;
            }

            var name = _tour.Name;
            var description = _tour.Description;

            // Second line: the band playing (if any), then the save's fans (fan careers only).
            var subtitle = BandHeaderText();

            // The selected row's contract, so it is known before the song is picked.
            if (CareerContractText.Line(SelectedContract(), _evaluation?.UsesFans ?? false) is { } contract)
            {

                description = $"<b>{Localize.KeyFormat("Menu.Career.Contract.Upcoming", contract)}</b>\n\n{description}";
            }

            if (_evaluation is { UsesFans: true })
            {
                var fans = Localize.KeyFormat("Menu.Career.HeaderFans", _evaluation.TotalFans.ToString("N0"));
                subtitle = string.IsNullOrEmpty(subtitle)
                    ? fans
                    : Localize.KeyFormat("Menu.Career.HeaderJoin", subtitle, fans);

                var venue = CareerBandSheetDialogs.VenueText(SelectedShow());
                if (!string.IsNullOrEmpty(venue) && IsHometown(SelectedShow()))
                {
                    venue = Localize.KeyFormat("Menu.Career.HeaderJoin", venue, Localize.Key("Menu.Career.Hometown"));
                }

                if (!string.IsNullOrEmpty(venue))
                {

                    description = $"<b>{venue}</b>\n\n{description}";
                }
            }

            if (!string.IsNullOrEmpty(subtitle))
            {
                name = $"{name}\n<size=70%>{subtitle}</size>";
            }

            SetText(_careerNameText, name);
            SetText(_careerDescriptionText, description);

            // The selected show's venue, contract and rules are on the map side of the screen.
            ShowBandHome(null);

            _title ??= new CareerHeaderTitle(this);
            // With song details open the header names the song, so the back arrow reads as leaving it.
            _title.ShowName(_showSongDetails && DetailsTitle() is { } song ? song : _tour.Name);
        }

        private TourShow SelectedShow()
        {
            return CurrentSelection switch
            {
                TourShowViewType header => header.Show,
                SongViewType song when song.ShowIndex < _tour.Shows.Count => _tour.Shows[song.ShowIndex],
                _ => null,
            };
        }

        private CareerContract SelectedContract()
        {
            return CurrentSelection switch
            {
                TourShowViewType header => header.Show.Contract is { IsActive: true } contract ? contract : null,
                SongViewType song when song.ShowIndex < _tour.Shows.Count =>
                    CareerContracts.For(_tour.Shows[song.ShowIndex]),
                _ => null,
            };
        }
    }
}
