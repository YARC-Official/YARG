using System;

namespace YARG.Menu.Career
{
    public class ButtonViewType : ViewType
    {
        public override BackgroundType Background => BackgroundType.Normal;

        private readonly string _primaryText;
        private readonly Action _onClick;

        public ButtonViewType(string primaryText, Action onClick)
        {
            _primaryText = primaryText;
            _onClick = onClick;
        }

        public override string GetPrimaryText(bool selected)
        {
            return FormatAs(_primaryText, TextType.Primary, selected);
        }

        public override string GetSecondaryText(bool selected)
        {
            return string.Empty;
        }

        public override void ViewClick()
        {
            _onClick();
        }
    }
}