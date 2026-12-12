using System;
using YARG.Career;
using YARG.Localization;

namespace YARG.Menu.Career
{
    /// <summary>
    /// The first row under a show played as a full set (<see cref="CareerCompletionMode.ShowSetlist"/>):
    /// starts the whole set (see <see cref="CareerFullSet"/>). Drawn like a song row, without stars.
    /// </summary>
    public class TourShowPlayViewType : ViewType
    {
        public override BackgroundType Background => BackgroundType.Normal;

        private readonly string _primary;
        private readonly string _secondary;
        private readonly bool _lastInShow;
        private readonly Action _onClick;

        public Guid ShowId { get; }

        /// <summary>
        /// Driven by <see cref="CareerMenu"/> while the show expands or collapses.
        /// </summary>
        public float Reveal { get; set; } = 1f;

        public TourShowPlayViewType(Guid showId, string primary, string secondary, bool lastInShow, Action onClick)
        {
            ShowId = showId;
            _primary = primary;
            _secondary = secondary;
            _lastInShow = lastInShow;
            _onClick = onClick;
        }

        public override CareerInfo? GetCareerInfo()
        {
            return new CareerInfo
            {
                Kind = CareerRowKind.Song,
                Unlocked = true,
                NoStars = true,
                LastInGroup = _lastInShow,
                Reveal = Reveal,
            };
        }

        public override string GetPrimaryText(bool selected)
        {
            return FormatAs(_primary, TextType.Primary, selected);
        }

        public override string GetSecondaryText(bool selected)
        {
            return FormatAs(_secondary, TextType.Secondary, selected);
        }

        public override void ViewClick()
        {
            _onClick?.Invoke();
        }

        /// <summary>"Play the full set" / "4 songs, one after another".</summary>
        public static TourShowPlayViewType FullSet(TourShow show, int songCount, bool lastInShow, Action onClick)
        {
            return new TourShowPlayViewType(show.Id, Localize.Key("Menu.Career.Show.Play"),
                Localize.KeyFormat("Menu.Career.Show.PlayDetail", songCount), lastInShow, onClick);
        }
    }
}
