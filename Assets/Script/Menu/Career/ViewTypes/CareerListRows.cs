using System;
using YARG.Career;
using YARG.Localization;
using YARG.Scores;

namespace YARG.Menu.Career
{
    /// <summary>
    /// A band to play careers as (the first step of the career list). Dimmed while none of its members
    /// is connected; with some but not all connected, it says how many.
    /// </summary>
    public class BandChoiceViewType : ViewType
    {
        // CareerBandHome's warning colour.
        private const string MISSING_COLOR = "#FFBF4D";

        public override BackgroundType Background => BackgroundType.Normal;

        public CareerBand Band { get; }

        public override bool Dimmed => _connected == 0;

        private readonly string _description;
        private readonly int _connected;
        private readonly int _members;
        private readonly Action<CareerBand> _onSelect;

        public BandChoiceViewType(CareerBand band, int connected, int members, Action<CareerBand> onSelect)
        {
            Band = band;
            _connected = connected;
            _members = members;
            _onSelect = onSelect;
            _description = BandViewType.Describe(ScoreContainer.Careers, band);
        }

        public override string GetPrimaryText(bool selected)
        {
            var name = FormatAs(Band.Name, TextType.Primary, selected);
            if (_connected >= _members)
            {
                return name;
            }

            var missing = Localize.KeyFormat("Menu.Career.Band.ProfilesConnected", _connected, _members);
            return $"{name}  <size=60%><color={MISSING_COLOR}>{missing}</color></size>";
        }

        public override string GetSecondaryText(bool selected) => FormatAs(_description, TextType.Secondary, selected);

        public override void ViewClick() => _onSelect?.Invoke(Band);

        public override RowIcon CareerIcon => RowIcon.Band;

        public override UnityEngine.Sprite CustomIcon => CareerIcons.BandIcon(Band.Id);

        public override string CareerIconText => CareerBandHomeLayout.BandInitials(Band.Name);
    }

    /// <summary>
    /// A row that does something when confirmed ("New band...", "Continue", ...).
    /// </summary>
    public class CareerActionViewType : ViewType
    {
        public override BackgroundType Background => _background;

        private readonly BackgroundType _background;
        private readonly string _primary;
        private readonly string _secondary;
        private readonly string _side;
        private readonly Action _onClick;

        /// <param name="side">With <see cref="BaseViewType.BackgroundType.Button"/>: the text on the
        /// row's right edge, as the music library's "Playlist Manager" row has.</param>
        public CareerActionViewType(string primary, string secondary, Action onClick,
            BackgroundType background = BackgroundType.Normal, string side = null)
        {
            _primary = primary;
            _secondary = secondary;
            _onClick = onClick;
            _background = background;
            _side = side;
        }

        public override string GetPrimaryText(bool selected) =>
            FormatAs(_primary, _background == BackgroundType.Button ? TextType.Bright : TextType.Primary, selected);

        public override string GetSideText(bool selected) => _side;

        /// <summary>
        /// The band whose icon the row shows (the lineup's band row), or null for none.
        /// </summary>
        public Guid? IconBand { get; set; }

        public override RowIcon CareerIcon => IconBand is null ? RowIcon.None : RowIcon.Band;

        public override UnityEngine.Sprite CustomIcon => IconBand is { } id ? CareerIcons.BandIcon(id) : null;

        public override string GetSecondaryText(bool selected) => FormatAs(_secondary ?? string.Empty, TextType.Secondary, selected);

        public override void ViewClick() => _onClick?.Invoke();
    }
}
