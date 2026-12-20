using TMPro;
using UnityEngine;
using UnityEngine.Events;
using YARG.Menu.Navigation;

namespace YARG.Menu.Common
{
    public class PopupMenuItem : MonoBehaviour
    {
        [SerializeField]
        private TextMeshProUGUI _body;

        [SerializeField]
        private GameObject _inUseIndicator;

        [field: SerializeField]
        public NavigatableButton Button { get; private set; }

        public void Initialize(string body, UnityAction action, bool inUse = false)
        {
            _body.text = body;
            Button.SetOnClickEvent(action);
            SetInUse(inUse);
        }

        public void SetInUse(bool inUse)
        {
            if (_inUseIndicator != null)
            {
                _inUseIndicator.SetActive(inUse);
            }
        }
    }
}
