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

        public BandViewType(CareerBand band, Action onClick)
        {
            Band = band;
            _onClick = onClick;
        }

        public override string GetPrimaryText(bool selected)
        {
            return FormatAs(Band?.Name ?? Localize.Key("Menu.Career.Band.New"), TextType.Primary, selected);
        }

        public override string GetSecondaryText(bool selected)
        {
            var text = Band is null
                ? Localize.Key("Menu.Career.Band.NewHintNone")
                : Localize.KeyFormat("Menu.Career.Band.Members", Localize.List(CareerBands.MemberNames(Band.Id)));
            return FormatAs(text, TextType.Secondary, selected);
        }

        public override void ViewClick()
        {
            _onClick();
        }
    }
}