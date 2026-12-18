using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// An empty band seat that shows the join prompt, or a small add tab for the spare seat, and
    /// joins a player into its seat when clicked.
    /// </summary>
    internal sealed class JoinSlotView : MonoBehaviour
    {
        [SerializeField]
        private RectTransform _card;
        [SerializeField]
        private TextMeshProUGUI _label;
        [SerializeField]
        private TextMeshProUGUI _addTabLabel;
        [SerializeField]
        private Button _button;

        public RectTransform Root => (RectTransform) transform;
        public RectTransform Card => _card;
        public int SeatIndex { get; internal set; }

        public event Action<int> JoinClicked;

        private void Awake()
        {
            _button.onClick.AddListener(() => JoinClicked?.Invoke(SeatIndex));
        }

        public void ShowPrompt(string text)
        {
            _label.text = text;
            _label.gameObject.SetActive(true);
            _addTabLabel.gameObject.SetActive(false);
        }

        public void ShowAddTab()
        {
            _label.gameObject.SetActive(false);
            _addTabLabel.gameObject.SetActive(true);
        }
    }
}
