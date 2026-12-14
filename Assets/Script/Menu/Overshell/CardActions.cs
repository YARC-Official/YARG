using YARG.Core.Game;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The card actions screen builders may ask for: navigating between a card's screens, refreshing it, and
    /// toggling its readiness or instrument picker. Implemented by the card's controller, which owns the view.
    /// </summary>
    internal interface CardActions
    {
        void PushScreen(CardScreen screen, RowKey openedFrom);
        void CloseScreen();
        void ShowHome(RowKey focus);
        void ShowResetScreen();
        void Refresh();
        void ToggleReady();
        void OpenInstrumentPicker();
        void ChooseProfile(YargProfile profile);
    }
}
