using System;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;
using YARG.Helpers;
using YARG.Localization;
using YARG.Settings;
using YARG.Venue.Instruments;

namespace YARG.Menu.Content.InstrumentSelect
{
    public class InstrumentPreviewPanel : MonoBehaviour
    {
        private const string HEADER_STYLE = "<size=100%><font-weight=800>{0}</font-weight></size>";
        private const string SUB_HEADER_STYLE = "<size=90%><alpha=#90><i><font-weight=600>{0}</font-weight></i></size>";
        private const string BODY_STYLE = "<size=80%><alpha=#66><i><font-weight=600>{0}</font-weight></i></size>";

        [SerializeField]
        private RawImage _previewImage;
        [SerializeField]
        private GameObject _placeholderContainer;
        [SerializeField]
        private TextMeshProUGUI _placeholderText;

        [Space]
        [SerializeField]
        private TextMeshProUGUI _nameText;
        [SerializeField]
        private TextMeshProUGUI _authorText;
        [SerializeField]
        private TextMeshProUGUI _descriptionText;

        private int     _iconGeneration;
        private Vector2 _lastPreviewSize;

        public float PreviewAspect => _previewImage != null && _previewImage.rectTransform.rect.height > 0.01f
            ? _previewImage.rectTransform.rect.width / _previewImage.rectTransform.rect.height
            : 16f / 9f;

        private void OnDisable()
        {
            Clear();
        }

        private void LateUpdate()
        {
            if (_previewImage == null || !_previewImage.gameObject.activeSelf)
            {
                return;
            }

            // The shared texture is released and recreated when the window is resized
            if (!ReferenceEquals(_previewImage.texture, CameraPreviewTexture.PreviewTexture))
            {
                BindTexture();
                return;
            }

            // The layout has not run yet the first time the texture is bound, so the crop follows the rect
            var size = _previewImage.rectTransform.rect.size;
            if ((size - _lastPreviewSize).sqrMagnitude < 0.01f)
            {
                return;
            }

            _lastPreviewSize = size;
            _previewImage.uvRect = CalculateCoverRect();
        }

        /// <summary>
        /// Points the preview image at the shared preview texture. The frame keeps the camera's 16:9 aspect, so the
        /// whole render is mapped onto it.
        /// </summary>
        public void BindTexture()
        {
            if (_previewImage == null)
            {
                return;
            }

            _previewImage.texture = CameraPreviewTexture.PreviewTexture;
            _previewImage.color = Color.white;
            _lastPreviewSize = _previewImage.rectTransform.rect.size;
            _previewImage.uvRect = CalculateCoverRect();
            _previewImage.gameObject.SetActive(true);
        }

        /// <summary>
        /// The portion of the preview render that fills the frame without stretching it: the render keeps the screen's
        /// aspect, the frame does not have to.
        /// </summary>
        private Rect CalculateCoverRect()
        {
            var texture = CameraPreviewTexture.PreviewTexture;
            var rect = _previewImage.rectTransform.rect;
            if (texture == null || texture.height == 0 || rect.height <= 0.01f || rect.width <= 0.01f)
            {
                return new Rect(0f, 0f, 1f, 1f);
            }

            float frameAspect = rect.width / rect.height;
            float textureAspect = texture.width / (float) texture.height;

            if (frameAspect < textureAspect)
            {
                float width = frameAspect / textureAspect;
                return new Rect((1f - width) * 0.5f, 0f, width, 1f);
            }

            float height = textureAspect / frameAspect;
            return new Rect(0f, (1f - height) * 0.5f, 1f, height);
        }

        public void ShowLoading(InstrumentDescriptor descriptor)
        {
            ++_iconGeneration;

            _previewImage.gameObject.SetActive(true);
            _placeholderText.text = descriptor?.DisplayName ?? string.Empty;
            _placeholderContainer.SetActive(true);

            _nameText.text = string.Empty;
            _authorText.text = string.Empty;
            _descriptionText.text = string.Empty;
        }

        /// <param name="descriptor">The selected instrument.</param>
        /// <param name="error">Replaces the description when the preview could not be built completely.</param>
        public void Show(InstrumentDescriptor descriptor, string error)
        {
            if (descriptor == null)
            {
                Clear();
                return;
            }

            _previewImage.gameObject.SetActive(true);
            _placeholderContainer.SetActive(false);

            _nameText.text = string.Format(HEADER_STYLE, descriptor.DisplayName);

            var author = string.IsNullOrWhiteSpace(descriptor.Author)
                ? Localize.Key("Menu.Content.InstrumentSelect.UnspecifiedAuthor")
                : descriptor.Author;
            _authorText.text = string.Format(SUB_HEADER_STYLE, author);

            var description = string.IsNullOrWhiteSpace(error) ? descriptor.Description : error;
            _descriptionText.text = string.IsNullOrWhiteSpace(description)
                ? string.Empty
                : string.Format(BODY_STYLE, description);
        }

        public void Clear()
        {
            ++_iconGeneration;

            _previewImage.gameObject.SetActive(false);

            _placeholderContainer.SetActive(false);
            _placeholderText.text = string.Empty;

            _nameText.text = string.Empty;
            _authorText.text = string.Empty;
            _descriptionText.text = string.Empty;
        }
    }
}
