using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RendererUtils;
using UnityEngine.Rendering.Universal;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.UI;
using YARG.Core.Logging;
using YARG.Gameplay.Player;
using YARG.Helpers.UI;
using YARG.Settings;

namespace YARG.Gameplay.Visuals
{
    [ExecuteInEditMode]
    [RequireComponent(typeof(Camera))]
    public class HighwayCameraRendering : MonoBehaviour
    {
        public const int MAX_MATRICES = 32;

        //For multiple lanes, cap the lane width to a percentage of the screen width, 1.0f = 100% of screen width
        private const float MAX_LANE_SCREEN_WIDTH_PERCENT = 0.45f;

        //For multiple lanes, cap the lane height to a percentage of the screen height, 1.0f = 100% of screen height
        private const float MAX_LANE_SCREEN_HEIGHT_PERCENT = 0.55f;

        //In single player, allow more height
        private const float MAX_LANE_HEIGHT_SP = 0.72f;

        // Static elements are authored around world x = STATIC_REGION_X (with the
        // left edge at STATIC_REGION_LEFT = -116, matching the 16:9 preview camera
        // at (-100, 100, -20) with ortho size 9). HighwayCameraRendering uploads
        // the static camera's view and left-aligned orthographic projection
        // matrices to highways.hlsl so 1 world unit stays square on screen at any
        // aspect ratio and left-edge elements stay anchored without moving in
        // world space. This x-region is added to the culling bounds in
        // RecalculateCameraBounds so statics survive frustum culling.
        public const float STATIC_REGION_X = -100f;
        public const float STATIC_REGION_HALF_WIDTH = 16f;
        public const float STATIC_REGION_LEFT = STATIC_REGION_X - STATIC_REGION_HALF_WIDTH;
        public const float STATIC_REGION_Y = 100f;
        public const float STATIC_REGION_HALF_HEIGHT = 9f;
        public const float STATIC_REGION_HEIGHT = STATIC_REGION_HALF_HEIGHT * 2f;
        public const float STATIC_REGION_BOTTOM = STATIC_REGION_Y - STATIC_REGION_HALF_HEIGHT;

        private static readonly Vector3 STATIC_CAMERA_POS = new(STATIC_REGION_X, STATIC_REGION_Y, -20f);
        private const float STATIC_CAMERA_NEAR = 0.3f;
        private const float STATIC_CAMERA_FAR = 100f;

        private static readonly Matrix4x4 StaticViewMatrix =
            Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.Translate(-STATIC_CAMERA_POS);
        private static readonly Matrix4x4 StaticInvViewMatrix = StaticViewMatrix.inverse;

        /// <summary>
        /// Screen pixels per world unit in the static region (identical on X and Y
        /// because the static ortho projection matches the output aspect ratio).
        /// </summary>
        public static float StaticPixelsPerWorldUnit => Screen.height / STATIC_REGION_HEIGHT;

        //This controls padding between lanes for multiple lanes by shrinking each lane from its full width
        //1.0f = no padding (full width), 0.9f means 90% of full width
        private const float MULTI_LANE_SCALE_FACTOR = 0.90f;

        [SerializeField]
        private RawImage _highwaysOutput;

        private readonly List<Camera> _cameras = new();
        private readonly List<Vector3> _highwayPositions = new();
        private readonly List<float> _raisedRotations = new();

        private Camera _renderCamera;
        private GameManager _gameManager;

        public RenderTexture HighwaysOutputTexture { get; private set; }
        public event Action<RenderTexture> OnHighwaysTextureCreated;
        private ScriptableRenderPass       _fadeCalcPass;
        private bool                       _allowTextureRecreation = true;
        private bool                       _needsInitialization    = true;
        private bool                       _needsCameraReset;
        private float                      _horizontalOffsetPx;
        private float                      _scaleMultiplier = 1f;
        private VocalTrack _vocalTrack;

        private readonly float[] _curveFactors = new float[MAX_MATRICES];
        private readonly float[] _zeroFadePositions = new float[MAX_MATRICES];
        private readonly float[] _fadeSize = new float[MAX_MATRICES];
        private readonly float[] _fadeParams = new float[MAX_MATRICES * 2];
        private readonly Matrix4x4[] _camViewMatrices = new Matrix4x4[MAX_MATRICES];
        private readonly Matrix4x4[] _camInvViewMatrices = new Matrix4x4[MAX_MATRICES];
        private readonly Matrix4x4[] _camProjMatrices = new Matrix4x4[MAX_MATRICES];
        private readonly float[] _laneScales = new float[MAX_MATRICES];
        private Matrix4x4 _staticProjMatrix;

        public static readonly int YargHighwaysNumberID = Shader.PropertyToID("_YargHighwaysN");
        public static readonly int YargHighwayCamViewMatricesID = Shader.PropertyToID("_YargCamViewMatrices");
        public static readonly int YargHighwayCamInvViewMatricesID = Shader.PropertyToID("_YargCamInvViewMatrices");
        public static readonly int YargHighwayCamProjMatricesID = Shader.PropertyToID("_YargCamProjMatrices");
        public static readonly int YargCurveFactorsID = Shader.PropertyToID("_YargCurveFactors");
        public static readonly int YargFadeParamsID = Shader.PropertyToID("_YargFadeParams");
        public static readonly int YargStaticViewMatrixID = Shader.PropertyToID("_YargStaticViewMatrix");
        public static readonly int YargStaticInvViewMatrixID = Shader.PropertyToID("_YargStaticInvViewMatrix");
        public static readonly int YargStaticProjMatrixID = Shader.PropertyToID("_YargStaticProjMatrix");

        private void OnEnable()
        {
            _gameManager = FindAnyObjectByType<GameManager>();
            _renderCamera = GetComponent<Camera>();
            _fadeCalcPass ??= new FadePass();
            _horizontalOffsetPx = 0f;
            _scaleMultiplier = 1f;

            // The settings preview uses CameraPreviewTexture for its output.
            if (_highwaysOutput != null)
            {
                RecreateHighwayOutputTexture();
            }

            UpdateStaticProjectionMatrix();
            Shader.SetGlobalInteger(YargHighwaysNumberID, 0);
            RenderPipelineManager.beginCameraRendering += OnPreCameraRender;
            RenderPipelineManager.endCameraRendering += OnEndCameraRender;
        }

        private void ResetCameras()
        {
            if (_cameras.Count == 0)
            {
                return;
            }

            RecalculateScaleFactors();
            UpdateCameraProjectionMatrices();
            RecalculateCameraBounds();
        }

        private void RecreateHighwayOutputTexture()
        {
            if (HighwaysOutputTexture != null)
            {
                HighwaysOutputTexture.Release();
                HighwaysOutputTexture.DiscardContents();
            }

            var descriptor = new RenderTextureDescriptor(Screen.width, Screen.height, RenderTextureFormat.DefaultHDR, 32, 0);

            HighwaysOutputTexture = new RenderTexture(descriptor);
            _highwaysOutput.texture = HighwaysOutputTexture;

            if (_renderCamera != null)
            {
                _renderCamera.targetTexture = HighwaysOutputTexture;
            }
            OnHighwaysTextureCreated?.Invoke(HighwaysOutputTexture);
        }

        public Vector2 WorldToViewport(Vector3 positionWs, int index)
        {
            Vector4 clipSpacePos = (_camProjMatrices[index] * _camViewMatrices[index]) * new Vector4(positionWs.x, positionWs.y, positionWs.z, 1.0f);
            // Perspective divide to get NDC
            float ndcX = clipSpacePos.x / clipSpacePos.w;
            float ndcY = clipSpacePos.y / clipSpacePos.w;

            // NDC [-1, 1] → Viewport [0, 1]
            float viewportX = (ndcX + 1.0f) * 0.5f;
            float viewportY = (ndcY + 1.0f) * 0.5f;

            Vector2 viewportPos = new Vector2(viewportX, viewportY);
            return viewportPos;
        }

        private Vector2 CalculateFadeParams(int index, Vector3 trackPosition, float zeroFadePosition, float fadeSize)
        {
            // Tracks are always spawned at Z = 0, with Z increasing along the highway and
            // we never rotate highways. Use fade parameters as simple threshold
            // for elements' Z coordinate
            return new Vector2(zeroFadePosition - fadeSize, zeroFadePosition);
        }

        private void RecalculateCameraBounds()
        {
            float maxWorld = float.NaN;
            float minWorld = float.NaN;
            foreach (var position in _highwayPositions)
            {
                // This doesn't matter too much as long
                // as everything fits. This is just for frustrum culling.
                var x = position.x;
                if (float.IsNaN(maxWorld) || maxWorld < x + 1)
                {
                    maxWorld = x + 5;
                }
                if (float.IsNaN(minWorld) || minWorld > x - 1)
                {
                    minWorld = x - 5;
                }
            }

            // Always include the static-element region (around x = STATIC_REGION_X)
            // so those meshes are not frustum-culled before highways.hlsl projects
            // them through the static ortho camera. Highway visuals are driven by
            // the shader's own matrices, so enlarging the culling bounds here does
            // not change how the highways themselves look.
            float staticWidth = STATIC_REGION_HEIGHT * Mathf.Max(_renderCamera.pixelWidth, 1f) /
                                Mathf.Max(_renderCamera.pixelHeight, 1f);
            minWorld = Math.Min(minWorld, STATIC_REGION_LEFT);
            maxWorld = Math.Max(maxWorld, STATIC_REGION_LEFT + staticWidth);

            _renderCamera.transform.position = _renderCamera.transform.position.WithX((minWorld + maxWorld) / 2);
            float safeAspect = Mathf.Max(_renderCamera.aspect, 0.001f);
            // This camera looks straight down -Y (right = world X, up = world Z), so
            // orthographicSize is the world-Z half-extent and the horizontal span
            // (orthographicSize * aspect) is the world-X half-extent. Widening the X
            // span via requiredHalfWidth is what keeps the x = -100 statics inside the
            // frustum. Statics live on the highway plane (y = 100) so they already fall
            // inside the camera's near/far depth slab along Y.
            float requiredHalfWidth = Math.Max(25, (maxWorld - minWorld) / safeAspect / 2f);
            _renderCamera.orthographicSize = requiredHalfWidth;
        }

        public int HighwayCount()
        {
            return _cameras.Count - (_vocalTrack != null ? 1 : 0);
        }

        public void RecalculateScaleFactors()
        {
            if (_cameras.Count == 0)
            {
                return;
            }

            foreach (var camera in _cameras)
            {
                camera.aspect = (float)Screen.width / Screen.height;
            }

            //First pass, just scale according to aspect ratio, then recalculate matrices
            for (int i = 0; i < _cameras.Count; i++)
            {
                //This works best for fake track player, but doesn't matter too much otherwise
                var aspectScaleWidth = Screen.width / (float)Screen.height / (16f / 9f);
                _laneScales[i] = _allowTextureRecreation ? aspectScaleWidth : Math.Min(aspectScaleWidth, 1.0f);
            }
            UpdateCameraProjectionMatrices();

            // Second pass, use screen width and height of the lane to adjust scale again
            for (int i = 0; i < _cameras.Count; i++)
            {
                var trackBounds = GetTrackBoundsScreenSpaceRaised(i);
                float trackWidth = trackBounds.width;
                float trackHeight = trackBounds.height;

                float targetScreenWidth = HighwayCount() == 1
                    // Special case for single non-vocals highway
                    ? Math.Min(Screen.width, trackWidth)
                    // For multiple lanes, cap to a percentage of screen width and the scale factor to ensure padding
                    : Math.Min(Screen.width * MAX_LANE_SCREEN_WIDTH_PERCENT, (float)Screen.width / HighwayCount() * MULTI_LANE_SCALE_FACTOR);

                //Factor in scale multiplier (from hud scaling)
                targetScreenWidth = Math.Min(Screen.width, targetScreenWidth * _scaleMultiplier);

                float scaleFactorWidth = targetScreenWidth / trackWidth;

                // Also calculate scale factor needed to fit within 50% of screen height
                // This single player special case is different because here we care if vocals are present
                float targetScreenHeight = _gameManager?.TotalPlayers < 2
                    ? Screen.height * MAX_LANE_HEIGHT_SP
                    // Track height can be taller if there is only one player
                    : Screen.height * MAX_LANE_SCREEN_HEIGHT_PERCENT;

                //Factor in scale multiplier (from hud scaling)
                targetScreenHeight = Math.Min(Screen.height, targetScreenHeight * _scaleMultiplier);

                float scaleFactorHeight = targetScreenHeight / trackHeight;

                // Use the more restrictive scale factor
                float scaleFactor = Math.Min(scaleFactorWidth, scaleFactorHeight);
                _laneScales[i] *= scaleFactor;
            }
        }

        public void SetScaleMultiplier(float scaleMultiplier)
        {
            if (Mathf.Approximately(_scaleMultiplier, scaleMultiplier))
            {
                return;
            }
            _scaleMultiplier = scaleMultiplier;
            ResetCameras();
        }

        // This is only directly used for fake track player really
        // Rest should go through AddPlayer
        public void AddPlayerParams(Vector3 position, Camera trackCamera, float curveFactor, float zeroFadePosition, float fadeSize, float raisedRotation, bool allowTextureRecreation = true)
        {
            _allowTextureRecreation = allowTextureRecreation;
            var index = _cameras.Count;
            _cameras.Add(trackCamera);
            _raisedRotations.Add(raisedRotation);
            _highwayPositions.Add(position);
            UpdateCurveFactor(curveFactor, index);
            UpdateFadeParams(index, zeroFadePosition, fadeSize);
            _needsCameraReset = true;
        }

        public void UpdateCurveFactor(float curveFactor, int index)
        {
            _curveFactors[index] = curveFactor;
            Shader.SetGlobalFloatArray(YargCurveFactorsID, _curveFactors);
        }

        private void RecalculateFadeParams()
        {
            for (int index = 0; index < _cameras.Count; ++index)
            {
                var fadeParams = CalculateFadeParams(index, _highwayPositions[index], _zeroFadePositions[index], _fadeSize[index]);
                _fadeParams[index * 2] = fadeParams.x;
                _fadeParams[index * 2 + 1] = fadeParams.y;
            }
            Shader.SetGlobalFloatArray(YargFadeParamsID, _fadeParams);
        }

        public void UpdateFadeParams(int index, float zeroFadePosition, float fadeSize)
        {
            _fadeSize[index] = fadeSize > 0.0 ? fadeSize : 0.0001f;
            _zeroFadePositions[index] = zeroFadePosition;
            RecalculateFadeParams();
        }

        public void AddTrackPlayer(TrackPlayer trackPlayer)
        {
            // This effectively disables rendering it but keeps components active
            var cameraData = trackPlayer.TrackCamera.GetUniversalAdditionalCameraData();
            cameraData.renderType = CameraRenderType.Overlay;
            AddPlayerParams(trackPlayer.transform.position, trackPlayer.TrackCamera, trackPlayer.Player.CameraPreset.CurveFactor, trackPlayer.ZeroFadePosition, trackPlayer.FadeSize, trackPlayer.Player.CameraPreset.Rotation);
        }

        public void AddVocalTrack(VocalTrack vocalTrack, int highwayIndex)
        {
            var camera = vocalTrack.GetTrackCamera();
            var cameraData = camera.GetUniversalAdditionalCameraData();
            cameraData.renderType = CameraRenderType.Overlay;
            _vocalTrack = vocalTrack;
            // Vocals have no curve or tilt — use 0 for curveFactor and raisedRotation.
            AddPlayerParams(vocalTrack.transform.position, camera, 0f, float.MaxValue, 0.0f, 0f);
        }

        public void SetHorizontalOffsetPx(float horizontalOffsetPx)
        {
            if (_cameras.Count != 1)
            {
                return;
            }

            if (Mathf.Approximately(_horizontalOffsetPx, horizontalOffsetPx))
            {
                return;
            }

            _horizontalOffsetPx = horizontalOffsetPx;
            UpdateCameraProjectionMatrices();
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= OnPreCameraRender;
            RenderPipelineManager.endCameraRendering -= OnEndCameraRender;

            if (HighwaysOutputTexture != null)
            {
                HighwaysOutputTexture.Release();
                HighwaysOutputTexture.DiscardContents();
                HighwaysOutputTexture = null;
            }
        }

        private void OnEndCameraRender(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam != _renderCamera)
            {
                return;
            }
            Shader.SetGlobalInteger(YargHighwaysNumberID, 0);
        }

        private void OnPreCameraRender(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam != _renderCamera)
            {
                return;
            }

            if (_cameras.Count == 0)
            {
                return;
            }

            if (ScreenSizeDetector.HasScreenSizeChanged || _needsCameraReset)
            {
                ResetCameras();
                _needsCameraReset = false;
            }

            RecalculateFadeParams();

            int highwayIndex = 0;
            for (int i = 0; i < _cameras.Count; ++i)
            {
                var camera = _cameras[i];

                // The vocal track is an orthographic camera but must not receive the
                // multiplayer tilt offset, and must not be counted in highwayIndex
                // (which indexes players only, matching HighwayCount()). Otherwise
                // vocals shift sideways and players after the vocal slot get an
                // off-by-one world offset vs their NDC tile.
                bool isVocal = _vocalTrack != null && camera == _vocalTrack.GetTrackCamera();
                if (!isVocal)
                {
                    float multiplayerXOffset = GetMultiplayerXOffset(highwayIndex, HighwayCount(),
                        -1f * SettingsManager.Settings.HighwayTiltMultiplier.Value);
                    OffsetLocalPosition(camera.transform, multiplayerXOffset);
                    highwayIndex++;
                }

                _camViewMatrices[i] = camera.worldToCameraMatrix;
                _camInvViewMatrices[i] = camera.cameraToWorldMatrix;
            }

            Shader.SetGlobalMatrixArray(YargHighwayCamViewMatricesID, _camViewMatrices);
            Shader.SetGlobalMatrixArray(YargHighwayCamInvViewMatricesID, _camInvViewMatrices);
            Shader.SetGlobalMatrix(YargStaticViewMatrixID, StaticViewMatrix);
            Shader.SetGlobalMatrix(YargStaticInvViewMatrixID, StaticInvViewMatrix);
            Shader.SetGlobalMatrix(YargStaticProjMatrixID, _staticProjMatrix);
            Shader.SetGlobalInteger(YargHighwaysNumberID, _cameras.Count);
            var renderer = _renderCamera.GetUniversalAdditionalCameraData().scriptableRenderer;
            renderer.EnqueuePass(_fadeCalcPass);
        }
        private void LateUpdate()
        {
            // LateUpdate can run before FakeTrackPlayer.Start disables texture recreation.
            if (_highwaysOutput == null || !_allowTextureRecreation)
            {
                return;
            }

            if (ScreenSizeDetector.HasScreenSizeChanged || _needsInitialization)
            {
                RecreateHighwayOutputTexture();
                UpdateStaticProjectionMatrix();
                _needsInitialization = false;
            }
        }

        private void UpdateStaticProjectionMatrix()
        {
            float width = _renderCamera != null ? _renderCamera.pixelWidth : Screen.width;
            float height = _renderCamera != null ? _renderCamera.pixelHeight : Screen.height;
            float staticWidth = STATIC_REGION_HEIGHT * Mathf.Max(width, 1f) / Mathf.Max(height, 1f);
            var proj = Matrix4x4.Ortho(
                -STATIC_REGION_HALF_WIDTH, -STATIC_REGION_HALF_WIDTH + staticWidth,
                -STATIC_REGION_HALF_HEIGHT, STATIC_REGION_HALF_HEIGHT,
                STATIC_CAMERA_NEAR, STATIC_CAMERA_FAR);
            _staticProjMatrix = GL.GetGPUProjectionMatrix(proj, SystemInfo.graphicsUVStartsAtTop);
        }

        public void UpdateCameraProjectionMatrices()
        {
            UpdateStaticProjectionMatrix();
            int highwayIndex = 0;
            for (int i = 0; i < _cameras.Count; ++i)
            {
                var camera = _cameras[i];
                _camViewMatrices[i] = camera.worldToCameraMatrix;
                _camInvViewMatrices[i] = camera.cameraToWorldMatrix;

                float safeScreenWidth = Mathf.Max(Screen.width, 0.001f);
                float horizontalOffsetNdc = _horizontalOffsetPx / safeScreenWidth * 2f;
                var projMatrix = camera.projectionMatrix;
                if (_vocalTrack != null && camera == _vocalTrack.GetTrackCamera())
                {
                    projMatrix = GetOrthographicProjectionMatrix(camera, _vocalTrack.GetVocalLayoutRect());
                    camera.projectionMatrix = projMatrix;
                }
                else
                {
                    // For orthographic cameras, build the projection matrix explicitly
                    // with Matrix4x4.Ortho instead of using camera.projectionMatrix.
                    // The post-projection NDC tiling in GetModifiedProjectionMatrix
                    // performs clip.xy = clip.xy * scale + offset * clip.w, which requires
                    // clip.w == 1 for ortho. Building the matrix here guarantees that
                    // regardless of the convention camera.projectionMatrix returns
                    // internally (this project also runs the matrix through
                    // GL.GetGPUProjectionMatrix afterwards, same as the perspective path).
                    if (camera.orthographic)
                    {
                        float halfHeight = camera.orthographicSize;
                        float halfWidth = halfHeight * Math.Max(Screen.width, 0.001f) /
                                          Math.Max(Screen.height, 0.001f);
                        projMatrix = Matrix4x4.Ortho(
                            -halfWidth, halfWidth, -halfHeight, halfHeight,
                            camera.nearClipPlane, camera.farClipPlane);
                    }
                    projMatrix = GetModifiedProjectionMatrix(projMatrix,
                        highwayIndex, HighwayCount(), _laneScales[i], horizontalOffsetNdc);
                    highwayIndex++;
                }
                _camProjMatrices[i] = GL.GetGPUProjectionMatrix(projMatrix, SystemInfo.graphicsUVStartsAtTop);
                Shader.SetGlobalMatrixArray(YargHighwayCamProjMatricesID, _camProjMatrices);
            }
        }

        private static Matrix4x4 GetOrthographicProjectionMatrix(Camera camera, Rect layoutRect)
        {
            // Calculate the "Actual" screen aspect ratio
            float screenAspect = (float)Screen.width / Screen.height;

            // Determine the TOTAL world height needed so that the 'heightNormalized'
            // slice of the screen equals your desired camera framing (orthographicSize * 2).
            float totalWorldHeight = (camera.orthographicSize * 2.0f) / layoutRect.height;

            // Derive the TOTAL world width based on the SCREEN aspect ratio.
            // This is the step that prevents horizontal squishing or "too small" rendering.
            float totalWorldWidth = totalWorldHeight * screenAspect;

            // Calculate the center of the target Rect in 0-1 space
            float centerX = layoutRect.x + layoutRect.width / 2.0f;
            float centerY = layoutRect.y + layoutRect.height / 2.0f;

            // Define the planes.
            // We shift the 'center' of the world (0,0) to align with the center of the UI Rect.
            float left = -centerX * totalWorldWidth;
            float right = totalWorldWidth * (1.0f - centerX);
            float bottom = -centerY * totalWorldHeight;
            float top = totalWorldHeight * (1.0f - centerY);

            // Apply the matrix
            return Matrix4x4.Ortho(
                left,
                right,
                bottom,
                top,
                camera.nearClipPlane,
                camera.farClipPlane
            );
        }

        /// <summary>
        /// Builds a post-projection matrix that applies NDC-space scaling and offset,
        /// used to tile multiple viewports side-by-side in clip space.
        /// </summary>
        /// <param name="index">The index of the highway [0, N-1]</param>
        /// <param name="highwayCount">Total number of highways (N)</param>
        /// <param name="highwayScale">Scale of each highway in NDC (e.g. 1.0 means full size)</param>
        /// <param name="horizontalOffsetNdc">Additional x-offset in NDC units.</param>
        public static Matrix4x4 GetPostProjectionMatrix(int index, int highwayCount, float highwayScale,
            float horizontalOffsetNdc = 0f)
        {
            if (highwayCount < 1)
                return Matrix4x4.identity;

            // Divide screen into N equal regions: [-1, 1] => 2.0 width
            float laneWidth = 2.0f / highwayCount; // NDC horizontal span is [-1, 1] → 2.0
            float centerX = -1.0f + laneWidth * (index + 0.5f);
            float offsetX = centerX + GetMultiplayerXOffset(index, highwayCount,
                -1f * SettingsManager.Settings.HighwayTiltMultiplier.Value / highwayCount) + horizontalOffsetNdc;
            float offsetY = -1.0f + highwayScale; // Offset down if scaled vertically

            // This matrix modifies the output of clip space before perspective divide
            // Performs: clip.xy = clip.xy * scale + offset * clip.w
            Matrix4x4 postProj = Matrix4x4.identity;

            postProj.m00 = highwayScale;
            postProj.m11 = highwayScale;
            postProj.m03 = offsetX;
            postProj.m13 = offsetY;

            return postProj;
        }

        /// <summary>
        /// Generates the modified projection matrix (postProj * camProj).
        /// </summary>
        public static Matrix4x4 GetModifiedProjectionMatrix(Matrix4x4 camProj, int index, int highwayCount,
            float highwayScale, float horizontalOffsetNdc = 0f)
        {
            Matrix4x4 postProj = GetPostProjectionMatrix(index, highwayCount, highwayScale, horizontalOffsetNdc);
            return postProj * camProj; // HLSL-style: mul(postProj, proj)
        }

        // Renders the highway fade mask and blends it into the alpha channel of the
        // highways output render texture. Runs after post-processing so that UberPost
        // has already written the final color and the scene alpha into the camera
        // target, and so the fade no longer depends on post-processing being enabled.
        private sealed class FadePass : ScriptableRenderPass
        {
            private static readonly ProfilingSampler s_MaskSampler  = new ProfilingSampler("CalcFadeAlphaMask");
            private static readonly ProfilingSampler s_ApplySampler = new ProfilingSampler("ApplyFadeAlphaMask");

            private readonly Material               _material;
            private readonly ShaderTagId[]          _shaderTagIds = { new ShaderTagId("SRPDefaultUnlit"), new ShaderTagId("UniversalForward"), new ShaderTagId("UniversalForwardOnly") };

            public static readonly int LayerMask = ~(1 << UnityEngine.LayerMask.NameToLayer("FadeExclude"));

            public FadePass()
            {
                // Must run after post-processing so that the final color (and its
                // alpha output) has already been written into the camera target.
                renderPassEvent = RenderPassEvent.AfterRendering;
                _material = new Material(Shader.Find("HighwaysAlphaMask"));
            }

            public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
            {
                var resourceData  = frameData.Get<UniversalResourceData>();
                var cameraData    = frameData.Get<UniversalCameraData>();
                var renderingData = frameData.Get<UniversalRenderingData>();

                // Pass 1: render the fade coverage mask into a transient R8 texture.
                // Blending is max (Blend One One / BlendOp Max), which is what lets
                // the vocal track (alpha = 1 everywhere) override the highway fade
                // instead of the highway punching holes into it.
                TextureHandle maskHandle;
                using (var builder = renderGraph.AddRasterRenderPass<MaskPassData>("CalcFadeAlphaMask", out var maskData, s_MaskSampler))
                {
                    var descriptor = new TextureDesc(cameraData.cameraTargetDescriptor.width, cameraData.cameraTargetDescriptor.height)
                    {
                        colorFormat  = GraphicsFormat.R8_UNorm,
                        clearBuffer = true,
                        clearColor  = Color.clear,
                        filterMode  = FilterMode.Bilinear,
                        name        = "HighwaysAlphaMask",
                    };
                    maskHandle = renderGraph.CreateTexture(descriptor);

                    // Write, not WriteAll: WriteAll implies Discard, which drops the
                    // descriptor's clear. The transient is recycled from the graph's pool,
                    // so a non-cleared mask would be max-blended on top of stale contents.
                    builder.SetRenderAttachment(maskHandle, 0, AccessFlags.Write);
                    builder.AllowPassCulling(false);

                    // Create renderer list for transparents
                    var transparentDesc = new RendererListDesc(_shaderTagIds, renderingData.cullResults, cameraData.camera)
                    {
                        renderQueueRange          = RenderQueueRange.transparent,
                        overrideMaterial          = _material,
                        overrideMaterialPassIndex = 0,
                        layerMask                 = LayerMask,
                    };
                    maskData.transparentRendererList = renderGraph.CreateRendererList(transparentDesc);
                    builder.UseRendererList(maskData.transparentRendererList);

                    // Create renderer list for opaques
                    var opaqueDesc = new RendererListDesc(_shaderTagIds, renderingData.cullResults, cameraData.camera)
                    {
                        renderQueueRange          = RenderQueueRange.opaque,
                        overrideMaterial          = _material,
                        overrideMaterialPassIndex = 0,
                        layerMask                 = LayerMask,
                    };
                    maskData.opaqueRendererList = renderGraph.CreateRendererList(opaqueDesc);
                    builder.UseRendererList(maskData.opaqueRendererList);

                    builder.SetRenderFunc<MaskPassData>((MaskPassData data, RasterGraphContext context) =>
                    {
                        context.cmd.DrawRendererList(data.transparentRendererList);
                        context.cmd.DrawRendererList(data.opaqueRendererList);
                    });
                }

                // Pass 2: min-blend the mask into the alpha channel of the camera
                // target (ColorMask A + BlendOp Min), leaving the post-processed RGB
                // untouched. finalAlpha = min(sceneAlpha, mask), which is what the
                // old UberPP fork computed.
                using (var builder = renderGraph.AddRasterRenderPass<ApplyPassData>("ApplyFadeAlphaMask", out var applyData, s_ApplySampler))
                {
                    applyData.material    = _material;
                    applyData.maskTexture = maskHandle;

                    builder.UseTexture(maskHandle, AccessFlags.Read);
                    builder.SetRenderAttachment(resourceData.activeColorTexture, 0, AccessFlags.ReadWrite);
                    builder.AllowPassCulling(false);

                    builder.SetRenderFunc<ApplyPassData>((ApplyPassData data, RasterGraphContext context) =>
                    {
                        Blitter.BlitTexture(context.cmd, data.maskTexture, new Vector4(1f, 1f, 0f, 0f), data.material, 1);
                    });
                }
            }

            private class MaskPassData
            {
                public RendererListHandle transparentRendererList;
                public RendererListHandle opaqueRendererList;
            }

            private class ApplyPassData
            {
                public Material material;
                public TextureHandle maskTexture;
            }
        }

        // Offset is defined from -1f to 1f
        public static float GetMultiplayerXOffset(int playerIndex, int totalPlayers, float magnitude)
        {
            // No need to offset if only one or fewer players
            if (totalPlayers < 2)
            {
                return 0f;
            }

            // Take segments = (n - 1); e.g., if 3 players, have 3 highways with 2 separations
            float segmentSize = 2f / (totalPlayers - 1);

            // Offset so that the second player out three players is centered
            return magnitude * (-1f + playerIndex * segmentSize);
        }

        public static void OffsetLocalPosition(Transform transform, float xOffset)
        {
            transform.localPosition = new Vector3(xOffset, transform.localPosition.y, transform.localPosition.z);
        }

        /// <summary>
        /// Calculates the screen space position of any normalized coordinate on the track, from the strikeline.
        /// </summary>
        /// <param name="trackIndex">The index of the highway to get the position for. 0 is leftmost highway</param>
        /// <param name="x">The normalized position across the track width (0.0 is leftmost track edge. 1.0 is rightmost track edge)</param>
        /// <param name="y">The normalized position up the track (0.0 is the strikeline, 1.0 is zero fade position)</param>
        /// <param name="camRotation">Optional camera rotation (X-axis) to apply during calculation.</param>
        public Vector2? GetTrackPositionScreenSpace(int trackIndex, float x, float y, float? camRotation = null)
        {
            if (trackIndex < 0 || trackIndex >= _cameras.Count)
            {
                YargLogger.LogFormatError("Invalid track index: {0}", trackIndex);
                return Vector2.zero;
            }

            var camera = _cameras[trackIndex];
            var originalRotation = camera.transform.localRotation;

            if (camRotation.HasValue)
            {
                camera.transform.localRotation = Quaternion.Euler(new Vector3().WithX(camRotation.Value));
                _camViewMatrices[trackIndex] = camera.worldToCameraMatrix;
            }

            try
            {
                var trackPosition = _highwayPositions[trackIndex];

                // Calculate Z position (depth along the track)
                float strikelineZ = TrackPlayer.STRIKE_LINE_POS;
                float zeroFadeZ = _zeroFadePositions[trackIndex];
                float zPositionAtPercent = Mathf.LerpUnclamped(strikelineZ, zeroFadeZ, y);

                // Calculate X position (position across the track width)
                float trackWidth = TrackPlayer.TRACK_WIDTH;
                float xOffset = Mathf.LerpUnclamped(-trackWidth / 2f, trackWidth / 2f, x);

                // Calculate screen space from world position
                var worldPositionAtPercent = new Vector3(
                    trackPosition.x + xOffset,
                    trackPosition.y,
                    zPositionAtPercent
                );

                var viewportPosition = WorldToViewport(worldPositionAtPercent, trackIndex);
                if (viewportPosition.HasNaN())
                {
                    return null;
                }

                return ViewportToScreen(viewportPosition);
            }
            finally
            {
                camera.transform.localRotation = originalRotation;
                _camViewMatrices[trackIndex] = camera.worldToCameraMatrix;
            }
        }

        /// <summary>
        /// Calculates track position using the configured raised camera rotation for this highway.
        /// </summary>
        /// <param name="trackIndex">The index of the highway to get the position for. 0 is leftmost highway</param>
        /// <param name="x">The normalized position across the track width (0.0 is leftmost track edge. 1.0 is rightmost track edge)</param>
        /// <param name="y">The normalized position up the track (0.0 is the strikeline, 1.0 is zero fade position)</param>
        /// <returns>A Vector2 in screen pixels, or Vector2.zero if unavailable.</returns>
        public Vector2? GetTrackPositionScreenSpaceRaised(int trackIndex, float x, float y) =>
            GetTrackPositionScreenSpace(trackIndex, x, y, _raisedRotations[trackIndex]);

        /// <summary>
        /// Calculates the screen x position where the track center line meets the bottom of the screen.
        /// Uses the top point to determine the track's angle, projecting the slanted center line from the strike line down to screen Y = 0.
        /// </summary>
        /// <param name="trackIndex">The index of the highway to get the position for. 0 is leftmost highway</param>
        /// <returns>The x position in screen pixels, or null if the track cannot be projected.</returns>
        public float? GetTrackBottomScreenX(int trackIndex)
        {
            var bottom = GetTrackPositionScreenSpaceRaised(trackIndex, x: 0.5f, y: 0f);
            var top = GetTrackPositionScreenSpaceRaised(trackIndex, x: 0.5f, y: 1f);
            if (!bottom.HasValue || !top.HasValue)
            {
                return null;
            }

            var direction = top.Value - bottom.Value;
            if (Mathf.Approximately(direction.y, 0f))
            {
                return bottom.Value.x;
            }

            return bottom.Value.x - (bottom.Value.y * direction.x / direction.y);
        }

        /// <summary>
        /// Calculates an axis-aligned screen-space bounds rectangle for the visible track.
        /// This uses the same top and bottom world-space points as <see cref="GetTrackScreenSize"/>.
        /// </summary>
        /// <param name="cameraIndex">The index of the highway camera to use.</param>
        /// <param name="camRotation">Optional camera rotation (X-axis) to apply during calculation.</param>
        /// <returns>A bounds rect in screen pixels, or null if unavailable.</returns>
        public Rect? GetTrackBoundsScreenSpace(int cameraIndex, float? camRotation = null)
        {
            if (cameraIndex < 0 || cameraIndex >= _cameras.Count)
            {
                YargLogger.LogFormatError("Invalid camera index: {0}", cameraIndex);
                return null;
            }

            var camera = _cameras[cameraIndex];
            var trackPosition = _highwayPositions[cameraIndex];
            var originalRotation = camera.transform.localRotation;

            if (camRotation.HasValue)
            {
                camera.transform.localRotation = Quaternion.Euler(new Vector3().WithX(camRotation.Value));
                _camViewMatrices[cameraIndex] = camera.worldToCameraMatrix;
            }

            try
            {
                float halfWidth = TrackPlayer.TRACK_WIDTH / 2f;
                var trackBottom = FindTrackBottom(camera, trackPosition);
                var trackTop = _zeroFadePositions[cameraIndex];

                // World space corners for the visible track segment
                Vector3 bottomLeft = new Vector3(trackPosition.x - halfWidth, trackPosition.y, trackBottom);
                Vector3 bottomRight = new Vector3(trackPosition.x + halfWidth, trackPosition.y, trackBottom);
                Vector3 topLeft = new Vector3(trackPosition.x - halfWidth, trackPosition.y, trackTop);
                Vector3 topRight = new Vector3(trackPosition.x + halfWidth, trackPosition.y, trackTop);

                // Viewport space
                Vector2 viewportBottomLeft = WorldToViewport(bottomLeft, cameraIndex);
                Vector2 viewportBottomRight = WorldToViewport(bottomRight, cameraIndex);
                Vector2 viewportTopLeft = WorldToViewport(topLeft, cameraIndex);
                Vector2 viewportTopRight = WorldToViewport(topRight, cameraIndex);

                if (viewportBottomLeft.HasNaN() ||
                    viewportBottomRight.HasNaN() ||
                    viewportTopLeft.HasNaN() ||
                    viewportTopRight.HasNaN())
                {
                    return null;
                }

                // Screen space (same Y conversion as GetTrackPositionScreenSpace)
                Vector2 screenBottomLeft = ViewportToScreen(viewportBottomLeft);
                Vector2 screenBottomRight = ViewportToScreen(viewportBottomRight);
                Vector2 screenTopLeft = ViewportToScreen(viewportTopLeft);
                Vector2 screenTopRight = ViewportToScreen(viewportTopRight);

                return GetBoundsRect(screenBottomLeft, screenBottomRight, screenTopLeft, screenTopRight);
            }
            finally
            {
                //Reset camera rotation to original position
                camera.transform.localRotation = originalRotation;
                _camViewMatrices[cameraIndex] = camera.worldToCameraMatrix;
            }
        }

        /// <summary>
        /// Calculates track bounds using the configured raised camera rotation for this highway.
        /// </summary>
        /// <param name="cameraIndex">The index of the highway camera to use.</param>
        /// <returns>A bounds rect in screen pixels, or Rect.zero if unavailable.</returns>
        public Rect GetTrackBoundsScreenSpaceRaised(int cameraIndex)
        {
            if (cameraIndex < 0 || cameraIndex >= _raisedRotations.Count)
            {
                YargLogger.LogFormatError("Invalid camera index: {0}", cameraIndex);
                return Rect.zero;
            }

            return GetTrackBoundsScreenSpace(cameraIndex, _raisedRotations[cameraIndex]) ?? Rect.zero;
        }

        // Find the actual bottom z value of the track by raycasting from the bottom center of the screen.
        // Some camera presets might have the bottom of the track off-screen.
        private static float FindTrackBottom(Camera camera, Vector3 trackPosition)
        {
            var trackPlane = new Plane(Vector3.up, new Vector3(0, trackPosition.y, 0));
            var bottomRay = camera.ViewportPointToRay(new Vector3(trackPosition.x, 0f, 0f));
            if (!trackPlane.Raycast(bottomRay, out var enter))
            {
                // Track is off the screen at bottom position, default to best guess
                return -2f;
            }
            var bottomIntersection = bottomRay.GetPoint(enter);
            return bottomIntersection.z;
        }

        private static Vector2 ViewportToScreen(Vector2 viewportPosition)
        {
            return new Vector2(viewportPosition.x * Screen.width, (1f - viewportPosition.y) * Screen.height);
        }

        /// <summary>
        /// Converts a world position in the static region (around
        /// (STATIC_REGION_X, STATIC_REGION_Y)) to a screen point. The static
        /// orthographic camera (see highways.hlsl) maps the whole region onto
        /// the full highway output, which is displayed full-screen.
        /// </summary>
        public static Vector2 StaticWorldToScreenPoint(Vector2 worldPos)
        {
            float pxPerUnit = StaticPixelsPerWorldUnit;
            return new Vector2(
                (worldPos.x - STATIC_REGION_LEFT) * pxPerUnit,
                (worldPos.y - STATIC_REGION_BOTTOM) * pxPerUnit);
        }

        /// <summary>
        /// Inverse of StaticWorldToScreenPoint (at static-region depth z = 0).
        /// </summary>
        public static Vector2 StaticScreenPointToWorld(Vector2 screenPoint)
        {
            float pxPerUnit = Mathf.Max(StaticPixelsPerWorldUnit, 0.0001f);
            return new Vector2(
                STATIC_REGION_LEFT + screenPoint.x / pxPerUnit,
                STATIC_REGION_BOTTOM + screenPoint.y / pxPerUnit);
        }

        /// <summary>
        /// Builds a rect that bounds the 4 points
        /// </summary>
        private static Rect GetBoundsRect(Vector2 bottomLeft, Vector2 bottomRight, Vector2 topLeft, Vector2 topRight)
        {
            var min = Vector2.Min(
                Vector2.Min(bottomLeft, bottomRight),
                Vector2.Min(topLeft, topRight)
                );
            var max = Vector2.Max(
                Vector2.Max(bottomLeft, bottomRight),
                Vector2.Max(topLeft, topRight)
                );
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

    }

    internal static class HighwayCameraRenderingVector2Extensions
    {
        public static bool HasNaN(this Vector2 point)
        {
            return float.IsNaN(point.x) || float.IsNaN(point.y);
        }
    }
}
