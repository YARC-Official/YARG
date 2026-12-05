using UnityEngine;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Stretches a row's background fill across the row to show a live level between 0 and 1.
    /// </summary>
    internal sealed class LevelFill : MonoBehaviour
    {
        [SerializeField]
        private RectTransform _fill;

        public void SetLevel(float level)
        {
            _fill.anchorMax = new Vector2(Mathf.Clamp01(level), _fill.anchorMax.y);
        }
    }
}
