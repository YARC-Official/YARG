using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Forwards pointer clicks on an element to a C# event.
    /// </summary>
    internal sealed class PointerClickRelay : MonoBehaviour, IPointerClickHandler
    {
        public event Action<PointerEventData> Clicked;
        public void OnPointerClick(PointerEventData eventData) => Clicked?.Invoke(eventData);
    }
}
