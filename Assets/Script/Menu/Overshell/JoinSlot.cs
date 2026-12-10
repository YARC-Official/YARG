using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// An empty band seat that shows the join prompt, or a small add tab for the spare seat, and joins a player into
    /// its seat when clicked.
    /// </summary>
    internal sealed class JoinSlot : MonoBehaviour
    {
        private const string ADD_TAB_TEXT = "+";
        private const float ADD_TAB_FONT_SIZE = 36f;

        [SerializeField]
        private RectTransform _card;
        [SerializeField]
        private TextMeshProUGUI _label;
        [SerializeField]
        private Button _button;

        private float _promptFontSize;

        public RectTransform Root => (RectTransform) transform;
        public RectTransform Card => _card;
        public int Seat { get; set; }
        public bool IsAddTab { get; private set; }

        public event Action<int> Clicked;

        private void Awake()
        {
            _promptFontSize = _label.fontSize;
            _button.onClick.AddListener(() => Clicked?.Invoke(Seat));
        }

        public void ShowPrompt(string text)
        {
            IsAddTab = false;
            _label.text = text;
            _label.fontSize = _promptFontSize;
        }

        public void ShowAddTab()
        {
            IsAddTab = true;
            _label.text = ADD_TAB_TEXT;
            _label.fontSize = ADD_TAB_FONT_SIZE;
        }
    }
}
