using UnityEngine;
using UnityEngine.UI;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Menu.Settings;

namespace YARG.Settings.Preview
{
    /// <summary>
    /// Keeps a settings preview <see cref="RawImage"/> showing the camera preview texture
    /// without stretching. Refits the UV rect when the preview panel's layout changes, and
    /// recreates the preview texture when the window is resized so its aspect matches the screen.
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
            ShowCurrentTexture();
        }

        private void LateUpdate()
        {
            CameraPreviewTexture.SetAllPreviews(SettingsMenu.Instance.PreviewRenderScale);

            if (_rawImage.texture == CameraPreviewTexture.PreviewTexture)
            {
                return;
            }

            ShowCurrentTexture();
        }

        private void OnRectTransformDimensionsChange()
        {
            Fit();
        }

        private void ShowCurrentTexture()
        {
            _rawImage.texture = CameraPreviewTexture.PreviewTexture;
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
