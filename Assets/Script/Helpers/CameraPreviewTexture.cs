using System.Collections.Generic;
using UnityEngine;

namespace YARG.Helpers
{
    public class CameraPreviewTexture : MonoBehaviour
    {
        public static RenderTexture PreviewTexture { get; private set; }

        private static readonly List<CameraPreviewTexture> _previews = new();

        private void Awake()
        {
            _previews.Add(this);
            UpdateRenderTexture();
        }

        private void OnDestroy()
        {
            _previews.Remove(this);
        }

        private void UpdateRenderTexture()
        {
            GetComponent<Camera>().targetTexture = PreviewTexture;
        }

        public static void SetAllPreviews(float scale = 1f)
        {
            if (Screen.width <= 0 || Screen.height <= 0)
            {
                return;
            }

            int width = Mathf.Max(1, Mathf.RoundToInt(Screen.width * scale));
            int height = Mathf.Max(1, Mathf.RoundToInt(Screen.height * scale));
            if (PreviewTexture != null && PreviewTexture.width == width && PreviewTexture.height == height)
            {
                return;
            }

            var previous = PreviewTexture;
            var descriptor = new RenderTextureDescriptor(width, height, RenderTextureFormat.ARGBHalf, 32);
            descriptor.mipCount = 0;
            PreviewTexture = new RenderTexture(descriptor);
            foreach (var script in _previews)
            {
                script.UpdateRenderTexture();
            }

            if (previous != null)
            {
                previous.Release();
                Destroy(previous);
            }
        }
    }
}
