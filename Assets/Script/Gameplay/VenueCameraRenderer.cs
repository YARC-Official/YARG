using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using static UnityEngine.Rendering.RenderGraphModule.Util.RenderGraphUtils;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using YARG.Core.Logging;
using YARG.Helpers.UI;
using YARG.Settings;
using YARG.Venue.VolumeComponents;

namespace YARG.Gameplay
{
    [ExecuteInEditMode]
    [RequireComponent(typeof(Camera))]
    public class VenueCameraRenderer : MonoBehaviour
    {
        [Range(0.01F, 1.0F)]
        public float renderScale = 1.0F;

        private Camera _renderCamera;
        private float _originalFactor;
        private UniversalRenderPipelineAsset UniversalRenderPipelineAsset;

        private static RawImage _venueOutput;
        private static RenderTexture _venueTexture;

        // Ping-pong pair for the trails effect. The venue post-processing shader
        // samples the previous frame while writing the new one, so the pass reads
        // and writes different textures.
        private static readonly RenderTexture[] _trailsTextures = new RenderTexture[2];
        private static readonly RTHandle[] _trailsTextureHandles = new RTHandle[2];
        private static int _trailsIndex;

        private static readonly int _trailsLengthId = Shader.PropertyToID("_YargTrailLength");
        private static readonly int _trailsTextureId = Shader.PropertyToID("_YargPrevFrame");
        private static readonly int _posterizeStepsId = Shader.PropertyToID("_YargPosterizeSteps");
        private static readonly int _scanlineIntensityId = Shader.PropertyToID("_YargScanlineIntensity");
        private static readonly int _scanlineSizeId = Shader.PropertyToID("_YargScanlineSize");
        private static readonly int _scanlineColor = Shader.PropertyToID("_YargScanlineColor");
        private static readonly int _scanlineEasingPower = Shader.PropertyToID("_YargScanlineEasingPower");
        private static readonly int _wipeTimeId = Shader.PropertyToID("_YargMirrorWipeLength");
        private static readonly int _startTimeId = Shader.PropertyToID("_YargMirrorStartTime");

        private static readonly string[] _mirrorKeywords = { "YARG_MIRROR_LEFT", "YARG_MIRROR_RIGHT", "YARG_MIRROR_CLOCK_CCW", "YARG_MIRROR_NONE" };

        private VenuePostPostProcessingPass _pass;
        private Material _alphaFixMaterial;

        public static float ActualFPS;
        public static float TargetFPS;
        public static bool IsRendered { get; private set; }

        private int _fps;
        private int FPS
        {
            get => _fps;
            set
            {
                _fps = value;
                TargetFPS = value;
            }
        }
        private int _effectiveFps;

        private int _venueLayerMask;

        // Positions in the High quality asset's renderer list
        private const int NO_AMBIENT_OCCLUSION_RENDERER = 1;
        private const int HALF_AMBIENT_OCCLUSION_RENDERER = 2;

        private static float _frameAccumulator = 0f;
        private static float _fpsWindowStart = 0f;
        private static int _fpsWindowFrames = 0;

        private void Awake()
        {
            _alphaFixMaterial = CreateMaterial("Hidden/YARG/VenueAlphaFix");
            _pass = new VenuePostPostProcessingPass(this);

            Shader.SetGlobalColor(_scanlineColor, Color.black);
            Shader.SetGlobalFloat(_scanlineEasingPower, 2.0f);

            renderScale = GraphicsManager.Instance.VenueRenderScale;
            _renderCamera = GetComponent<Camera>();
            // Disable the camera so we can control when it renders
            _renderCamera.enabled = false;

            _renderCamera.allowMSAA = false;
            var cameraData = _renderCamera.GetUniversalAdditionalCameraData();
            cameraData.antialiasing = AntialiasingMode.None;
            switch (GraphicsManager.Instance.VenueAntiAliasing)
            {
                case VenueAntiAliasingMethod.None:
                    break;
                case VenueAntiAliasingMethod.FXAA:
                    cameraData.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
                    break;
                case VenueAntiAliasingMethod.MSAA:
                    _renderCamera.allowMSAA = true;
                    cameraData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                    break;
                case VenueAntiAliasingMethod.TAA:
                    cameraData.antialiasing = AntialiasingMode.TemporalAntiAliasing;
                    break;
            }
            cameraData.SetRenderer(FindRendererIndexForAmbientOcclusion());
            UniversalRenderPipelineAsset = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            _originalFactor = UniversalRenderPipelineAsset.renderScale;

            FPS = SettingsManager.Settings.VenueFpsCap.Value;
            _venueLayerMask = LayerMask.GetMask("Venue");

            var venueOutputObject = GameObject.Find("Venue Output");
            if (venueOutputObject != null)
            {
                _venueOutput = venueOutputObject.GetComponent<RawImage>();
            }
        }

        private static int FindRendererIndexForAmbientOcclusion()
        {
            // The Low quality asset's default renderer already has no ambient occlusion
            if (GraphicsManager.Instance.LowQuality)
            {
                return -1;
            }

            return GraphicsManager.Instance.VenueAmbientOcclusion switch
            {
                VenueAmbientOcclusionQuality.Off  => NO_AMBIENT_OCCLUSION_RENDERER,
                VenueAmbientOcclusionQuality.Half => HALF_AMBIENT_OCCLUSION_RENDERER,
                _                                 => -1,
            };
        }

        private void RecreateTextures()
        {
            if (_venueTexture != null)
            {
                _venueTexture.Release();
                _venueTexture.DiscardContents();
            }

            var outputWidth = (int)(Screen.width * renderScale);
            var outputHeight = (int)(Screen.height * renderScale);

            ScalableBufferManager.ResizeBuffers(renderScale, renderScale);

            if (_trailsTextures[0] != null)
            {
                ReleaseTrailsTextures();
            }

            var descriptor = new RenderTextureDescriptor(outputWidth, outputHeight, RenderTextureFormat.DefaultHDR, 16, 0);

            if (_venueOutput != null)
            {
                // Don't actually create the texture unless _venueOutput is set
                _venueTexture = new RenderTexture(descriptor);
                _venueTexture.Create();
                _venueOutput.texture = _venueTexture;
            }
            else
            {
                // We check again because it is possible for venue to load before the rest of the gameplay scene
                var venueOutputObject = GameObject.Find("Venue Output");
                if (venueOutputObject != null)
                {
                    _venueOutput = venueOutputObject.GetComponent<RawImage>();
                }
            }

            descriptor.depthBufferBits = 0;
            for (int i = 0; i < _trailsTextures.Length; i++)
            {
                var trails = new RenderTexture(descriptor);
                trails.filterMode = FilterMode.Bilinear;
                trails.wrapMode = TextureWrapMode.Clamp;
                trails.Create();
                _trailsTextures[i] = trails;
                _trailsTextureHandles[i] = RTHandles.Alloc(trails);
                Graphics.Blit(Texture2D.blackTexture, trails);
            }
            _trailsIndex = 0;
            Shader.SetGlobalTexture(_trailsTextureId, _trailsTextures[_trailsIndex]);
        }

        private static void ResetRenderState()
        {
            _frameAccumulator = 0f;
            _fpsWindowStart = 0f;
            _fpsWindowFrames = 0;
        }

        private void OnEnable()
        {
            FPS = SettingsManager.Settings.VenueFpsCap.Value;
            ResetRenderState();
            RenderPipelineManager.beginCameraRendering += OnPreCameraRender;
            RenderPipelineManager.endCameraRendering += OnEndCameraRender;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnPreCameraRender;
            RenderPipelineManager.endCameraRendering -= OnEndCameraRender;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
        }

        private void OnDestroy()
        {
            if (_venueTexture != null)
            {
                _venueTexture.Release();
                Destroy(_venueTexture);
                _venueTexture = null;
            }

            if (_trailsTextures[0] != null)
            {
                ReleaseTrailsTextures();
            }

            if (_alphaFixMaterial != null)
            {
                CoreUtils.Destroy(_alphaFixMaterial);
                _alphaFixMaterial = null;
            }

            _venueOutput = null;
            IsRendered = false;
        }

        private static void ReleaseTrailsTextures()
        {
            for (int i = 0; i < _trailsTextures.Length; i++)
            {
                _trailsTextureHandles[i]?.Release();
                _trailsTextureHandles[i] = null;

                _trailsTextures[i].Release();
                Destroy(_trailsTextures[i]);
                _trailsTextures[i] = null;
            }
        }

        private void OnSceneUnloaded(Scene scene)
        {
            if (_venueTexture != null)
            {
                _venueTexture.Release();
                Destroy(_venueTexture);
                _venueTexture = null;
            }

            if (_trailsTextures[0] != null)
            {
                ReleaseTrailsTextures();
            }

            _venueOutput = null;
        }

        private void Update()
        {
            if (ScreenSizeDetector.HasScreenSizeChanged || _venueTexture == null)
            {
                RecreateTextures();
                // Force a render this frame to avoid flickering when resizing
                ResetRenderState();
            }

            // Update the global volume stack with venue effects so SlowFPS
            // (and any other effects read in Update()) can access them.
            VolumeManager.instance.Update(_renderCamera.gameObject.transform, _venueLayerMask);

            _effectiveFps = FPS;

            var stack = VolumeManager.instance.stack;
            var fpsEffect = stack.GetComponent<SlowFPSComponent>();

            if (fpsEffect.IsActive())
            {
                // Divisor is relative to 60 FPS, so target is always 60/divisor
                _effectiveFps = Mathf.RoundToInt(60f / fpsEffect.Divisor.value);
                // Clamp to FPS cap if non-zero (no cap when FPS=0)
                if (FPS > 0)
                {
                    _effectiveFps = Mathf.Min(FPS, _effectiveFps);
                }
            }

            // Increment wall clock time regardless of whether we render a frame
            var currentFrameTime = Time.unscaledTime;

            // Accumulator-based FPS limiting: smooths quantization over time.
            // Add dt each frame, when accumulator >= frameInterval, render and subtract.
            // This averages to the exact target FPS regardless of Update() frequency.
            float frameInterval = _effectiveFps > 0 ? 1f / _effectiveFps : 0f;
            _frameAccumulator += Time.unscaledDeltaTime;

            if (_effectiveFps == 0 || _frameAccumulator >= frameInterval)
            {
                // Sliding window: reset every ~1 second, compute FPS from frame count / elapsed time.
                if (_fpsWindowStart > 0f && currentFrameTime - _fpsWindowStart > 1.0f)
                {
                    ActualFPS = _fpsWindowFrames / (currentFrameTime - _fpsWindowStart);
                    _fpsWindowStart = currentFrameTime;
                    _fpsWindowFrames = 0;
                }

                _fpsWindowFrames++;
                if (_fpsWindowFrames == 1)
                {
                    _fpsWindowStart = currentFrameTime;
                }

                Render();
                _frameAccumulator -= frameInterval;
            }
        }

        private void OnEndCameraRender(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam != _renderCamera)
            {
                return;
            }

            // Disable the camera after rendering so it only renders when explicitly triggered
            _renderCamera.enabled = false;
            _renderCamera.targetTexture = null;

            Shader.SetGlobalInteger(_posterizeStepsId, 0);
            Shader.SetGlobalFloat(_startTimeId, 0);
            Shader.SetGlobalInt(_scanlineSizeId, 0);
            Shader.SetGlobalFloat(_trailsLengthId, 0);
        }

        private void OnPreCameraRender(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam != _renderCamera)
            {
                return;
            }

            // URP replaces VolumeManager.instance.stack with either the global stack
            // or the camera's local volumeStack during rendering setup, depending on
            // the volume framework update mode. We need to update the same stack that
            // URP is using, so we update it here (after URP's setup) before reading.
            VolumeManager.instance.Update(VolumeManager.instance.stack, _renderCamera.gameObject.transform, _venueLayerMask);

            var stack = VolumeManager.instance.stack;

            var posterizeEffect = stack.GetComponent<PosterizeComponent>();
            if (posterizeEffect.IsActive())
            {
                YargLogger.LogFormatTrace("Venue PP: posterize, steps: {0}", posterizeEffect.Steps.value);
                Shader.SetGlobalInteger(_posterizeStepsId, posterizeEffect.Steps.value);
            }

            var mirrorEffect = stack.GetComponent<MirrorComponent>();
            if (mirrorEffect.IsActive() && _alphaFixMaterial != null)
            {
                // The mirror keywords are multi_compile_local, so they must be
                // enabled on the material that runs the pass. Enabling them
                // globally does not affect local keywords.
                for (int i = 0; i < _mirrorKeywords.Length; ++i)
                {
                    if (i == mirrorEffect.wipeIndex.value)
                    {
                        _alphaFixMaterial.EnableKeyword(_mirrorKeywords[i]);
                    }
                    else
                    {
                        _alphaFixMaterial.DisableKeyword(_mirrorKeywords[i]);
                    }
                }
                YargLogger.LogFormatTrace("Venue PP: mirror, wipeStart: {0}", mirrorEffect.startTime.value);
                Shader.SetGlobalFloat(_wipeTimeId, mirrorEffect.wipeTime.value);
                Shader.SetGlobalFloat(_startTimeId, mirrorEffect.startTime.value);
            }

            var scanlineEffect = stack.GetComponent<ScanlineComponent>();
            if (scanlineEffect.IsActive())
            {
                YargLogger.LogFormatTrace("Venue PP: scanline, line count: {0}", scanlineEffect.scanlineCount.value);
                Shader.SetGlobalFloat(_scanlineIntensityId, scanlineEffect.intensity.value);
                Shader.SetGlobalInt(_scanlineSizeId, scanlineEffect.scanlineCount.value);
            }

            var trailsEffect = stack.GetComponent<TrailsComponent>();
            if (trailsEffect.IsActive() )
            {
                YargLogger.LogFormatTrace("Venue PP: trails, length: {0}", trailsEffect.length.value);
                var adjustedLength = Mathf.Pow(trailsEffect.Length, ActualFPS / 60f);
                Shader.SetGlobalFloat(_trailsLengthId, adjustedLength);
            }

            var renderer = _renderCamera.GetUniversalAdditionalCameraData().scriptableRenderer;
            renderer.EnqueuePass(_pass);
        }

        private void Render()
        {
            // Set target texture and enable the camera so it renders through the normal pipeline
            _renderCamera.targetTexture = _venueTexture;
            _renderCamera.enabled = true;

            if (!IsRendered)
            {
                IsRendered = true;
            }
        }

        private Material CreateMaterial(string shaderName)
        {
            var shader = Shader.Find(shaderName);
            if (shader == null)
            {
                YargLogger.LogFormatError("Failed to find shader {0}", shaderName);
                return null;
            }

            return CoreUtils.CreateEngineMaterial(shader);
        }

        private sealed class VenuePostPostProcessingPass : ScriptableRenderPass
        {
            private readonly Material _alphaFixMaterial;

            public VenuePostPostProcessingPass(VenueCameraRenderer vcr)
            {
                renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
                _alphaFixMaterial = vcr._alphaFixMaterial;
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                UniversalResourceData resourceData = frameData.Get<UniversalResourceData>();

                TextureHandle source = resourceData.activeColorTexture;
                TextureHandle currTrails = renderGraph.ImportTexture(_trailsTextureHandles[1 - _trailsIndex]);

                // The trails effect samples the previous frame, so point _YargPrevFrame
                // at the ping-pong texture that holds it, while this pass writes the new
                // frame into the other one. Reading and writing the same texture in one
                // pass would be undefined behavior.
                Shader.SetGlobalTexture(_trailsTextureId, _trailsTextures[_trailsIndex]);

                // Blit through the venue post-processing shader (mirror, posterize,
                // scanlines, trails), which also forces alpha to 1.0, preventing
                // transparency artifacts when the venue is composited over the background.
                var blitParams = new BlitMaterialParameters(source, currTrails, _alphaFixMaterial, 0);
                renderGraph.AddBlitPass(blitParams, passName: "Venue Post Processing / Trails Copy");

                // Update cameraColor so the final blit uses the processed texture.
                resourceData.cameraColor = currTrails;

                // The next render reads from the texture this pass just wrote.
                _trailsIndex = 1 - _trailsIndex;
            }
        }

    }
}
