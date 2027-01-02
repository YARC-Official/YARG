using TMPro;
using UnityEngine;

namespace YARG.Menu.DifficultySelect
{
    public class SongInfoChip : MonoBehaviour
    {
        [SerializeField]
        private TextMeshProUGUI _text;

        public void Show(string text, string missingText = null)
        {
            _text.text = text;
            bool isMissing = string.IsNullOrEmpty(text) || text == missingText;
            gameObject.SetActive(!isMissing);
        }
    }
}
