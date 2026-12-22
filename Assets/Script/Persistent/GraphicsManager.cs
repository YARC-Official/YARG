using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using YARG.Core.Logging;
using YARG.Settings;

namespace YARG
{
    public enum StarPowerHighwayFxMode
    {
        On,
        Reduced,
        Off
    }

    public enum VenueAntiAliasingMethod
    {
        None,
        FXAA,
        MSAA,
        TAA,
    }

    public class GraphicsManager : MonoSingleton<GraphicsManager>
    {
        [SerializeField]
        private VolumeProfile postProcessingProfile = null;

        private Bloom bloom = null;
        private FilmGrain filmGrain = null;

        public float VenueRenderScale = 1.0f;
        public VenueAntiAliasingMethod VenueAntiAliasing = VenueAntiAliasingMethod.None;

        public bool BloomEnabled
        {
            set => bloom.active = value;
            get => bloom.active;
        }

        public bool FilmGrainEnabled
        {
            set => filmGrain.active = value;
            get => filmGrain.active;
        }

        private UniversalRenderPipelineAsset _originalPipeline;
        private UniversalRenderPipelineAsset _customPipeline;

        internal void ApplyQuality(SettingsManager.SettingContainer settings)
        {
            // Restore the previous level before switching. Unity keeps the pipeline
            // override on the quality level even while a different level is active.
            RestorePipeline();
            int level = settings.SceneDetail.Value == DetailLevel.High ? 1 : 0;
            if (QualitySettings.GetQualityLevel() != level)
            {
                int vSync = QualitySettings.vSyncCount;
                QualitySettings.SetQualityLevel(level, true);
                QualitySettings.vSyncCount = vSync;
            }

            var asset = QualitySettings.renderPipeline as UniversalRenderPipelineAsset;
            int samples = (int) settings.Multisampling.Value;
            int range = (int) settings.ShadowRange.Value;
            bool soft = settings.SoftShadows.Value;
            if (asset == null || (asset.msaaSampleCount == samples &&
                asset.shadowDistance == range && asset.supportsSoftShadows == soft))
            {
                return;
            }

            // Never write custom values into the shared project assets in the editor.
            _originalPipeline = asset;
            _customPipeline = Instantiate(asset);
            if (asset.supportsSoftShadows != soft)
            {
                // URP exposes only an internal setter for this serialized capability.
                JsonUtility.FromJsonOverwrite(soft
                    ? "{\"m_SoftShadowsSupported\":true}"
                    : "{\"m_SoftShadowsSupported\":false}", _customPipeline);
                if (_customPipeline.supportsSoftShadows != soft)
                {
                    YargLogger.LogWarning("The active render pipeline could not apply the soft shadow setting.");
                }
            }
            _customPipeline.msaaSampleCount = samples;
            _customPipeline.shadowDistance = range;
            QualitySettings.renderPipeline = _customPipeline;
        }

        private void RestorePipeline()
        {
            if (_customPipeline == null)
            {
                return;
            }

            QualitySettings.renderPipeline = _originalPipeline;
            Destroy(_customPipeline);
            _customPipeline = null;
            _originalPipeline = null;
        }

        protected override void SingletonDestroy()
        {
            RestorePipeline();
        }

        protected override void SingletonAwake()
        {
            if (!postProcessingProfile.TryGet(out bloom))
            {
                YargLogger.LogError("Could not find bloom component in the post process volume.");
            }
            if (!postProcessingProfile.TryGet(out filmGrain))
            {
                YargLogger.LogError("Could not find film grain component in the post process volume.");
            }
        }

        private void OnApplicationQuit()
        {
#if UNITY_EDITOR

            // For some reason, UNITY EDITOR SAVES THIS IN THE VOLUME PROFILE!!!!
            BloomEnabled = true;
            FilmGrainEnabled = true;
            RestorePipeline();
            QualitySettings.SetQualityLevel(1, true);

#endif
        }
    }
}
