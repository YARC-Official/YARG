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
        private static bool _stripVisible;

        private RectTransform _rect;
        private Canvas _canvas;
        private IListMenuLayoutRefresh _listMenu;
        private bool _applying;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Insets.Clear();
            _stripVisible = false;
        }

        /// <summary>Called by <see cref="OvershellMenu"/> when the strip is shown or hidden.</summary>
        public static void SetStripVisible(bool visible)
        {
            if (_stripVisible == visible)
            {
                return;
            }

            _stripVisible = visible;
            ApplyAll();
        }

        public static void ApplyAll()
        {
            for (int i = Insets.Count - 1; i >= 0; i--)
            {
                var inset = Insets[i];
                if (inset == null)
                {
                    Insets.RemoveAt(i);
                    continue;
                }

                inset.Apply();
            }
        }

        private void Awake()
        {
            _rect = (RectTransform) transform;
            _canvas = GetComponentInParent<Canvas>();
            _listMenu = GetComponentInParent<IListMenuLayoutRefresh>();

            if (Debug.isDebugBuild && Mathf.Approximately(_rect.anchorMin.y, _rect.anchorMax.y))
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
            Restore();
        }

        private void OnRectTransformDimensionsChange()
        {
            if (!isActiveAndEnabled || _applying)
            {
                return;
            }

            Apply();
        }

        private void Apply()
        {
            if (_rect == null)
            {
                return;
            }

            float target = _margin + ChromeInMenuUnits();
            if (Mathf.Approximately(_rect.offsetMin.y, target))
            {
                return;
            }

            _applying = true;
            try
            {
                var min = _rect.offsetMin;
                min.y = target;
                _rect.offsetMin = min;

                if (!isActiveAndEnabled)
                {
                    return;
                }

                LayoutRebuilder.ForceRebuildLayoutImmediate(_rect);
                _listMenu?.OnViewportChanged();
            }
            finally
            {
                _applying = false;
            }
        }

        private void Restore()
        {
            if (_rect == null)
            {
                return;
            }

            var min = _rect.offsetMin;
            min.y = _margin;
            _rect.offsetMin = min;
        }

        private float ChromeInMenuUnits()
        {
            float chromePixels = _reserveHelpBar && HelpBar.Instance != null
                ? HelpBar.Instance.HeightPixels
                : 0f;

            if (_stripVisible && MenuManager.Instance != null && MenuManager.Instance.Overshell != null)
            {
                chromePixels += MenuManager.Instance.Overshell.StripHeightPixels;
            }

            float canvasScale = _canvas != null ? _canvas.scaleFactor : 1f;
            return chromePixels / Mathf.Max(canvasScale, 0.0001f);
        }
    }
}
