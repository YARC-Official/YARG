using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace YARG.Menu.Overshell
{
    internal sealed class PointerClickRelay : MonoBehaviour, IPointerClickHandler
    {
        public event Action<PointerEventData> Clicked;

        public void OnPointerClick(PointerEventData eventData) => Clicked?.Invoke(eventData);
    }
}
