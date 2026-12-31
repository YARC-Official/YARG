using System;
using TMPro;
using UnityEngine;
using YARG.Menu.Overshell;

namespace YARG.Menu.DifficultySelect
{
    public class SongOptionRow : MonoBehaviour
    {
        [SerializeField]
        private GameObject _highlight;
        [SerializeField]
        private TextMeshProUGUI _value;

        public event Action<int> Stepped;

        public void ShowFocus(bool selected, bool editing)
        {
            _highlight.SetActive(selected);
            _value.color = editing ? CardView.READY_COLOR : Color.white;
        }

        public void ShowValue(string value) => _value.text = value;

        public void Step(int direction) => Stepped?.Invoke(direction);
    }
}
