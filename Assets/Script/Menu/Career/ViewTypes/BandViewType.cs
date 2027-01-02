using System;
using YARG.Career;
using YARG.Localization;
using YARG.Scores;

namespace YARG.Menu.Career
{
    public class BandViewType : ViewType
    {
        public override BackgroundType Background => BackgroundType.Normal;

        public CareerBand Band { get; }

        private readonly Action _onClick;
        private readonly string _secondaryText;

        public BandViewType(CareerBand band, Action onClick)
        {
            Band = band;
            _onClick = onClick;
            _secondaryText = band is null
                ? Localize.Key("Menu.Career.Band.NewHint")
                : Localize.KeyFormat("Menu.Career.Band.Members", Localize.List(CareerBands.MemberNames(band.Id)));
        }

        public override string GetPrimaryText(bool selected)
        {
            return FormatAs(Band?.Name ?? Localize.Key("Menu.Career.Band.New"), TextType.Primary, selected);
        }

        public override string GetSecondaryText(bool selected)
        {
            return FormatAs(_secondaryText, TextType.Secondary, selected);
        }

        public override void ViewClick()
        {
            _onClick();
        }
    }
}