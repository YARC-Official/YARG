namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The view operations a Card drives on its own card view: selection movement and confirmation,
    /// stepper editing, fitting, and the collapse/top-edge animations. Registered on the card when
    /// its view is bound; the card never touches view objects directly.
    /// </summary>
    internal interface CardDisplay
    {
        RowKey? SelectedRowKey { get; }
        RowKey? EditingRowKey { get; }
        bool SelectedIsStepper { get; }
        float TopEdge { get; }
        void SelectNext(bool isRepeat);
        void SelectPrevious(bool isRepeat);
        void ConfirmSelected();
        void SelectRow(RowKey? key);
        void StepSelectedStepper(int direction);
        bool StopEditing();
        void BeginEditingSelected();
        void Fit(bool collapsed);
        void AnimateFromTopEdge(float topEdge);
        void SlideDownAndCollapse(System.Action onComplete);
    }
}
