using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using YARG.Menu.ListMenu;
using YARG.Menu.Persistent;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Reserves the bottom chrome (HelpBar and, while shown, the overshell strip) below the vertically
    /// stretched RectTransform this is attached to. The authored bottom offset is used as the margin.
    /// </summary>
    [RequireComponent(typeof(RectTransform))]
    public sealed class OvershellInset : MonoBehaviour
    {
        [SerializeField]
        private float _margin;

        [Tooltip("Also reserve the HelpBar. Disable for surfaces authored to overlap it (MusicLibrary sidebar).")]
        [SerializeField]
        private bool _reserveHelpBar = true;

        private static readonly List<OvershellInset> Insets = new();

        private Canvas _canvas;
        private IListMenuLayoutRefresh _listMenu;
        private bool _applying;

        private RectTransform Rect => (RectTransform) transform;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Insets.Clear();
        }

        /// <summary>Called by <see cref="OvershellStrip"/> when the strip is shown or hidden.</summary>
        public static void ApplyAll()
        {
            foreach (var inset in Insets.ToArray())
            {
                inset.Apply();
            }
        }

        private void Awake()
        {
            _canvas = GetComponentInParent<Canvas>();
            _listMenu = GetComponentInParent<IListMenuLayoutRefresh>();

            if (Debug.isDebugBuild && Mathf.Approximately(Rect.anchorMin.y, Rect.anchorMax.y))
            {
                Debug.LogError($"{name}: OvershellInset needs a vertically stretched RectTransform.", this);
            }
        }

        private void OnEnable()
        {
            Insets.Add(this);
            Apply();
        }

        private void OnDisable()
        {
            Insets.Remove(this);
            SetBottom(_margin);
        }

        private void OnRectTransformDimensionsChange()
        {
            if (!isActiveAndEnabled || _applying)
            {
                return;
            }

            Apply();
        }

        private void Apply() => SetBottom(_margin + ChromeInMenuUnits());

        private void SetBottom(float target)
        {
            var rect = Rect;
            if (Mathf.Approximately(rect.offsetMin.y, target))
            {
                return;
            }

            _applying = true;
            try
            {
                var min = rect.offsetMin;
                min.y = target;
                rect.offsetMin = min;

                if (!isActiveAndEnabled)
                {
                    return;
                }

                LayoutRebuilder.ForceRebuildLayoutImmediate(rect);
                _listMenu?.OnViewportChanged();
            }
            finally
            {
                _applying = false;
            }
        }

        private float ChromeInMenuUnits()
        {
            float helpBarPixels = _reserveHelpBar && HelpBar.Instance != null
                ? HelpBar.Instance.HeightPixels
                : 0f;

            float overshellStripPixels = 0f;
            var overshell = MenuManager.Instance != null ? MenuManager.Instance.Overshell : null;
            if (overshell != null && overshell.IsStripVisible)
            {
                overshellStripPixels = overshell.StripHeightPixels;
            }

            float totalChromePixels = helpBarPixels + overshellStripPixels;
            float canvasScaleFactor = OvershellStrip.CanvasScaleFactor(_canvas);
            return totalChromePixels / Mathf.Max(canvasScaleFactor, 0.0001f);
        }
    }
}
