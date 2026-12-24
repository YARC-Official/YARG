using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Localization;
using YARG.Menu.Overshell;

namespace YARG.ContentBrowser.CharacterSelect
{
    /// <summary>
    /// Owns the standard menu chrome shown around the character carousel.
    /// </summary>
    public sealed class CharacterSelectChrome : MonoBehaviour
    {
        [SerializeField]
        private TextMeshProUGUI _heading;
        [SerializeField]
        private Button _backButton;
        [SerializeField]
        private OvershellStrip _overshell;

        public event Action BackRequested;

        private void Awake()
        {
            _heading.text = Localize.Key("Menu.Content.Options.Character");
            _backButton.onClick.AddListener(RequestBack);
        }

        private void Start()
        {
            _overshell.OpenMenuStrip();
        }

        private void OnDisable()
        {
            if (_overshell != null)
            {
                _overshell.CloseStrip();
            }
        }

        private void OnDestroy()
        {
            _backButton.onClick.RemoveListener(RequestBack);
        }

        private void RequestBack() => BackRequested?.Invoke();
    }
}
