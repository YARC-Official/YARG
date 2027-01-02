using System;
using TMPro;
using UnityEngine.EventSystems;
using YARG.Core.Input;

namespace YARG.Menu.Navigation
{
    internal sealed class InputFieldNavigation
    {
        private NavigationScheme _numericEditScheme;
        private TMP_InputField _editingInput;

        public void Begin(TMP_InputField input, Action<int> adjust)
        {
            if (adjust != null)
                BeginNumericEdit(input, adjust);
            else
                BeginTextEdit(input);
        }

        public void Close()
        {
            EndNumericEdit();
            _editingInput?.DeactivateInputField();
        }

        private void BeginNumericEdit(TMP_InputField input, Action<int> adjust)
        {
            EndNumericEdit();
            _numericEditScheme = NavigationScheme.NumericEdit(adjust);
            input.onSelect.AddListener(OnNumericFieldSelected);
            _numericEditScheme.PopCallback = () =>
            {
                input.onSelect.RemoveListener(OnNumericFieldSelected);
                _numericEditScheme = null;
            };
            Navigator.Instance.PushSchemeImmediate(_numericEditScheme);
        }

        private void OnNumericFieldSelected(string _) => EndNumericEdit();

        public void EndNumericEdit()
        {
            if (_numericEditScheme != null)
                Navigator.Instance?.RemoveScheme(_numericEditScheme);
        }

        private void BeginTextEdit(TMP_InputField input)
        {
            _editingInput = input;
            input.onEndEdit.AddListener(EndTextEdit);
            var scheme = new NavigationScheme(
                entries: new()
                {
                    new NavigationScheme.Entry(
                        action: MenuAction.Green,
                        localizationKey: "Menu.Common.Confirm",
                        handler: FinishTextEdit),
                    new NavigationScheme.Entry(
                        action: MenuAction.Red,
                        localizationKey: "Menu.Common.Back",
                        handler: FinishTextEdit),
                },
                allowsMusicPlayer: null,
                popCallback: () =>
                {
                    input.onEndEdit.RemoveListener(EndTextEdit);
                    _editingInput = null;
                });
            Navigator.Instance.PushTextInputScheme(scheme);
            input.Select();
            input.ActivateInputField();
        }

        private void FinishTextEdit()
        {
            var input = _editingInput;
            if (input == null)
                return;

            input.DeactivateInputField();
            if (EventSystem.current?.currentSelectedGameObject == input.gameObject)
            {
                EventSystem.current.SetSelectedGameObject(null);
            }
            if (_editingInput == input)
            {
                Navigator.Instance.PopScheme();
            }
        }

        private void EndTextEdit(string _) => Navigator.Instance.PopScheme();
    }
}
