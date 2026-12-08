using System;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.UI;
using YARG.Menu.ListMenu;
using YARG.Settings;

namespace YARG.Menu.Content.InstrumentSelect
{
    public class InstrumentView : ViewObject<InstrumentViewType>
    {
        [SerializeField]
        private Image _pinImage;
        [SerializeField]
        private Image _locationImage;

        [Space]
        [SerializeField]
        private Sprite _pinFilledSprite;
        [SerializeField]
        private Sprite _pinEmptySprite;
        [SerializeField]
        private Sprite _remoteSprite;
        [SerializeField]
        private Sprite _remoteDownloadedSprite;
        [SerializeField]
        private Sprite _localSprite;

        public void PrimaryButtonClick() => ViewType?.ViewClick();

        public override void Show(bool selected, InstrumentViewType viewType)
        {
            base.Show(selected, viewType);

            // Headers reuse this prefab, so nothing below may assume there is an instrument
            if (viewType?.Descriptor == null)
            {
                _locationImage.gameObject.SetActive(false);
                SetPin(InstrumentPinState.None);
                return;
            }

            _locationImage.gameObject.SetActive(true);
            SetPin(viewType.Pin);
            SetSourceSprite(viewType).Forget();
        }

        /// <summary>
        /// Filled pin = assigned for everyone, outline pin = held by profiles only, no pin = applies to nobody.
        /// Rows are pooled, so the hidden state has to be written too or a recycled row keeps the previous pin.
        /// </summary>
        private void SetPin(InstrumentPinState state)
        {
            var sprite = state switch
            {
                InstrumentPinState.Global  => _pinFilledSprite,
                InstrumentPinState.Profile => _pinEmptySprite,
                _                          => null,
            };

            _pinImage.gameObject.SetActive(sprite != null);
            if (sprite != null)
            {
                _pinImage.sprite = sprite;
            }
        }

        private async UniTaskVoid SetSourceSprite(InstrumentViewType viewType)
        {
            var info = viewType.Descriptor.Info;

            if (info.Source != CustomInstrumentSource.Addressable)
            {
                _locationImage.sprite = _localSprite;
                return;
            }

            AsyncOperationHandle<long> sizeHandle = default;
            try
            {
                sizeHandle = Addressables.GetDownloadSizeAsync(info.Identifier);
                var size = await sizeHandle.ToUniTask();

                // Rows are pooled: a slower check must not paint an icon onto a recycled row
                if (!ReferenceEquals(ViewType, viewType))
                {
                    return;
                }

                _locationImage.sprite = sizeHandle.Status == AsyncOperationStatus.Succeeded && size == 0
                    ? _remoteDownloadedSprite
                    : _remoteSprite;
            }
            catch (OperationCanceledException)
            {
                // The row was recycled, so there is nothing to paint
            }
            finally
            {
                if (sizeHandle.IsValid())
                {
                    sizeHandle.Release();
                }
            }
        }
    }
}
