using UnityEngine;
using YARG.Menu.Persistent;

namespace YARG.Menu.Career
{
    /// <summary>
    /// Keeps a rect's bottom edge just above the screen's help bar, which rises while the Overshell's join strip
    /// shows. The rect's parent runs on to the bottom of the screen.
    /// </summary>
    public class AboveHelpBar : MonoBehaviour
    {
        private const float GAP = 7f;
        private const float FALLBACK_INSET = 60f;

        private RectTransform _rect;

        public static void Attach(RectTransform rect)
        {
            rect.gameObject.AddComponent<AboveHelpBar>()._rect = rect;
            SetInset(rect);
        }

        private void LateUpdate() => SetInset(_rect);

        private static void SetInset(RectTransform rect)
        {
            float inset = BottomInset();
            if (!Mathf.Approximately(rect.offsetMin.y, inset))
            {
                rect.offsetMin = new Vector2(rect.offsetMin.x, inset);
            }
        }

        private static float BottomInset()
        {
            if (HelpBar.Instance == null)
            {
                return FALLBACK_INSET;
            }

            var bar = (RectTransform) HelpBar.Instance.transform;
            return bar.anchoredPosition.y + bar.rect.height + GAP;
        }
    }
}
