using UnityEngine;
using UnityEngine.UI;
using YARG.Helpers.Extensions;

namespace YARG.Settings.Preview
{
    /// <summary>
    /// Keeps a settings preview <see cref="RawImage"/>'s UV rect matched to its on-screen size,
    /// so the camera preview texture doesn't stretch when the preview panel's layout changes
    /// after the preview was built (panel width changes, setting description header resizes).
    /// </summary>
    [RequireComponent(typeof(RawImage))]
    public class PreviewTextureFitter : MonoBehaviour
    {
        private const float PREVIEW_SCALE = 0.9f;

        private RawImage _rawImage;

        private void Awake()
        {
            _rawImage = GetComponent<RawImage>();
        }

        private void OnEnable()
        {
            Fit();
        }

        private void OnRectTransformDimensionsChange()
        {
            Fit();
        }

        /// <summary>
        /// Recomputes the UV rect from the image's current viewport-space size.
        /// </summary>
        public void Fit()
        {
            var rect = _rawImage.rectTransform.ToViewportSpaceCentered(v: false, scale: PREVIEW_SCALE);
            rect.y = 0f;
            _rawImage.uvRect = rect;
        }
    }
}
