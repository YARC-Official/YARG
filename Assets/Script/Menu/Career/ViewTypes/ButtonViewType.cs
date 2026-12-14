using System;

namespace YARG.Menu.Career
{
    public class ButtonViewType : ViewType
    {
        public override BackgroundType Background => BackgroundType.Normal;

        private readonly string _primaryText;
        private readonly string _secondaryText;
        private readonly Action _onClick;

        public ButtonViewType(string primaryText, string secondaryText, Action onClick)
        {
            _primaryText = primaryText;
            _secondaryText = secondaryText;
            _onClick = onClick;
        }

        public override string GetPrimaryText(bool selected)
        {
            return FormatAs(_primaryText, TextType.Primary, selected);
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