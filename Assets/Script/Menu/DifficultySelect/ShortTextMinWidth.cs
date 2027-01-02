using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace YARG.Menu.DifficultySelect
{
    public class ShortTextMinWidth : MonoBehaviour, ILayoutElement
    {
        [SerializeField]
        private TextMeshProUGUI _text;
        [SerializeField]
        private float _longestShortText;

        public float minWidth => Mathf.Min(_text.preferredWidth, _longestShortText);
        public float preferredWidth => -1f;
        public float flexibleWidth => -1f;
        public float minHeight => -1f;
        public float preferredHeight => -1f;
        public float flexibleHeight => -1f;
        public int layoutPriority => 1;

        public void CalculateLayoutInputHorizontal()
        {
        }

        public void CalculateLayoutInputVertical()
        {
        }
    }
}
