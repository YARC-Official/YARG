using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// An empty band seat that shows the join prompt and joins a player into its seat when clicked.
    /// </summary>
    internal sealed class JoinSlot : MonoBehaviour
    {
        [SerializeField]
        private RectTransform _card;
        [SerializeField]
        private TextMeshProUGUI _label;
        [SerializeField]
        private Button _button;

        public RectTransform Root => (RectTransform) transform;
        public RectTransform Card => _card;
        public int Seat { get; set; }

        public event Action<int> Clicked;

        private void Awake()
        {
            _button.onClick.AddListener(() => Clicked?.Invoke(Seat));
        }

        public void SetPrompt(string text) => _label.text = text;
    }
}
