using YARG.Career;
using YARG.Localization;

namespace YARG.Menu.Career
{
    /// <summary>
    /// The career header: the tour's name and description, the active band and the save's fans.
    /// </summary>
    public partial class CareerMenu
    {
        protected override void OnSelectedIndexChanged()
        {
            base.OnSelectedIndexChanged();

            // Orange depends on the selected song: a completed one no longer offers another in its place.
            RefreshNavigationForShow();

            if (_evaluation is { UsesFans: true })
            {
                UpdateHeader();
            }
        }

        private CareerHeaderTitle _title;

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

            // The selected show's venue and rules are on the map side of the screen.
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
    }
}
