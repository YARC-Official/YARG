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

        //This controls padding between lanes for multiple lanes by shrinking each lane from its full width
        //1.0f = no padding (full width), 0.9f means 90% of full width
        private const float MULTI_LANE_SCALE_FACTOR = 0.90f;

        private const float PLAYABLE_AREA_MARGIN = 0.4f;
        private const float TRACK_BOTTOM_DISTANCE = 0.72f;

        private static readonly HighwayLaneLayout DefaultLayout =
            new(MULTI_LANE_SCALE_FACTOR, MAX_LANE_SCREEN_HEIGHT_PERCENT, 0f, 0f);

        [SerializeField]
        private RawImage _highwaysOutput;

        private readonly List<Camera> _cameras = new();
        private readonly List<Vector3> _highwayPositions = new();
        private readonly List<float> _raisedRotations = new();
        private readonly List<HighwayOccluder> _occluders = new();
        private readonly float[] _trackBottomExtensions = new float[MAX_MATRICES];

        private Camera _renderCamera;
        private GameManager _gameManager;
        private HighwayReadabilityMode _appliedReadabilityMode;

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

        public static readonly int YargHighwaysNumberID = Shader.PropertyToID("_YargHighwaysN");
        public static readonly int YargHighwayOrderedDepthID = Shader.PropertyToID("_YargHighwayOrderedDepth");
        public static readonly int YargHighwayCamViewMatricesID = Shader.PropertyToID("_YargCamViewMatrices");
        public static readonly int YargHighwayCamInvViewMatricesID = Shader.PropertyToID("_YargCamInvViewMatrices");
        public static readonly int YargHighwayCamProjMatricesID = Shader.PropertyToID("_YargCamProjMatrices");
        public static readonly int YargCurveFactorsID = Shader.PropertyToID("_YargCurveFactors");
        public static readonly int YargFadeParamsID = Shader.PropertyToID("_YargFadeParams");

        private void OnEnable()
        {
            _gameManager = FindAnyObjectByType<GameManager>();
            _renderCamera = GetComponent<Camera>();
            _fadeCalcPass ??= new FadePass();
            _horizontalOffsetPx = 0f;
            _scaleMultiplier = 1f;

            RecreateHighwayOutputTexture();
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
            if (_highwaysOutput != null)
            {
                _highwaysOutput.texture = HighwaysOutputTexture;
            }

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

            _renderCamera.transform.position = _renderCamera.transform.position.WithX((minWorld + maxWorld) / 2);
            float safeAspect = Mathf.Max(_renderCamera.aspect, 0.001f);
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

            for (int i = 0; i < _cameras.Count; i++)
            {
                _trackBottomExtensions[i] = GetTrackBottomExtension(i);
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
            var layout = CurrentLayout;
            for (int i = 0; i < _cameras.Count; i++)
            {
                var trackBounds = GetTrackBoundsScreenSpaceRaised(i);
                float trackWidth = trackBounds.width;
                float trackHeight = trackBounds.height;

                float targetScreenWidth = HighwayCount() == 1
                    // Special case for single non-vocals highway
                    ? Math.Min(Screen.width, trackWidth)
                    // For multiple lanes, cap to a percentage of screen width and the scale factor to ensure padding
                    : Math.Min(Screen.width * MAX_LANE_SCREEN_WIDTH_PERCENT, (float)Screen.width / HighwayCount() * layout.ScaleFactor);

                //Factor in scale multiplier (from hud scaling)
                targetScreenWidth = Math.Min(Screen.width, targetScreenWidth * _scaleMultiplier);

                float scaleFactorWidth = targetScreenWidth / trackWidth;

                // Also calculate scale factor needed to fit within 50% of screen height
                // This single player special case is different because here we care if vocals are present
                float targetScreenHeight = _gameManager?.TotalPlayers < 2
                    ? Screen.height * MAX_LANE_HEIGHT_SP
                    // Track height can be taller if there is only one player
                    : Screen.height * layout.HeightPercent;

                //Factor in scale multiplier (from hud scaling)
                targetScreenHeight = Math.Min(Screen.height, targetScreenHeight * _scaleMultiplier);

                float scaleFactorHeight = targetScreenHeight / trackHeight;

                // Use the more restrictive scale factor
                float scaleFactor = Math.Min(scaleFactorWidth, scaleFactorHeight);
                _laneScales[i] *= scaleFactor;
            }

            if (UsingOverlap)
            {
                SeparateHighways();
            }
        }

        private bool IsVocalCamera(int cameraIndex)
        {
            return _vocalTrack != null && _cameras[cameraIndex] == _vocalTrack.GetTrackCamera();
        }

        private HighwayReadabilityMode ReadabilityMode =>
            HighwayCount() >= HighwayLaneLayout.MIN_ADJUSTED_HIGHWAYS
                ? SettingsManager.Settings.HighwayReadability.Value
                : HighwayReadabilityMode.Off;

        private bool UsingOverlap => ReadabilityMode != HighwayReadabilityMode.Off;

        private bool UsingCameraAdjustments => ReadabilityMode == HighwayReadabilityMode.OverlapAndCameraAdjustments;

        private HighwayLaneLayout CurrentLayout => ReadabilityMode switch
        {
            HighwayReadabilityMode.Overlap => DefaultLayout.WithScaleFactor(
                HighwayLaneLayout.GetAdjusted(HighwayCount()).ScaleFactor),
            HighwayReadabilityMode.OverlapAndCameraAdjustments => HighwayLaneLayout.GetAdjusted(HighwayCount()),
            _ => DefaultLayout,
        };

        private void ApplyMultiplayerOffset(int cameraIndex, int highwayIndex)
        {
            float multiplayerXOffset = GetMultiplayerXOffset(highwayIndex, HighwayCount(),
                -1f * SettingsManager.Settings.HighwayTiltMultiplier.Value);
            OffsetLocalPosition(_cameras[cameraIndex].transform, multiplayerXOffset);
        }

        private static Matrix4x4 GetBaseProjectionMatrix(Camera camera)
        {
            if (!camera.orthographic)
            {
                return camera.projectionMatrix;
            }

            // For orthographic cameras, build the projection matrix explicitly
            // with Matrix4x4.Ortho instead of using camera.projectionMatrix.
            // The post-projection NDC tiling in GetModifiedProjectionMatrix
            // performs clip.xy = clip.xy * scale + offset * clip.w, which requires
            // clip.w == 1 for ortho. Building the matrix here guarantees that
            // regardless of the convention camera.projectionMatrix returns
            // internally (this project also runs the matrix through
            // GL.GetGPUProjectionMatrix afterwards, same as the perspective path).
            float halfHeight = camera.orthographicSize;
            float halfWidth = halfHeight * Math.Max(Screen.width, 0.001f) / Math.Max(Screen.height, 0.001f);
            return Matrix4x4.Ortho(-halfWidth, halfWidth, -halfHeight, halfHeight,
                camera.nearClipPlane, camera.farClipPlane);
        }

        private void RefreshReadabilityMode()
        {
            var mode = ReadabilityMode;
            if (mode == _appliedReadabilityMode)
            {
                return;
            }

            _appliedReadabilityMode = mode;
            _needsCameraReset = true;
            RefreshOccluders();
        }

        private void RefreshOccluders()
        {
            bool enabled = UsingOverlap;
            foreach (var highwayOccluder in _occluders)
            {
                highwayOccluder.gameObject.SetActive(enabled);
            }
        }

        private void SeparateHighways()
        {
            var cameraIndices = new List<int>();
            for (int i = 0; i < _cameras.Count; i++)
            {
                if (IsVocalCamera(i))
                {
                    continue;
                }

                ApplyMultiplayerOffset(i, cameraIndices.Count);
                cameraIndices.Add(i);
            }

            var extents = new HighwayOverlap.Extent?[cameraIndices.Count];
            var factors = new float[cameraIndices.Count];
            for (int pass = 0; pass < HighwayOverlap.MAX_SEPARATION_PASSES; pass++)
            {
                UpdateCameraProjectionMatrices();

                for (int h = 0; h < cameraIndices.Count; h++)
                {
                    extents[h] = GetPlayableExtent(cameraIndices[h]);
                }

                if (!HighwayOverlap.TryGetShrinkFactors(extents, factors))
                {
                    return;
                }

                for (int h = 0; h < cameraIndices.Count; h++)
                {
                    _laneScales[cameraIndices[h]] *= factors[h];
                }
            }
        }

        private HighwayOverlap.Extent? GetPlayableExtent(int cameraIndex)
        {
            float strikeLineToTop = _zeroFadePositions[cameraIndex] - TrackPlayer.STRIKE_LINE_POS;
            if (strikeLineToTop <= 0f)
            {
                return null;
            }

            float y = -PLAYABLE_AREA_MARGIN / strikeLineToTop;
            var leftEdge = GetTrackPositionScreenSpaceRaised(cameraIndex, 0f, y);
            var rightEdge = GetTrackPositionScreenSpaceRaised(cameraIndex, 1f, y);
            if (!leftEdge.HasValue || !rightEdge.HasValue)
            {
                return null;
            }

            return new HighwayOverlap.Extent(
                left: Mathf.Min(leftEdge.Value.x, rightEdge.Value.x),
                right: Mathf.Max(leftEdge.Value.x, rightEdge.Value.x));
        }

        private Matrix4x4 GetViewMatrix(int index)
        {
            if (IsVocalCamera(index))
            {
                return _cameras[index].worldToCameraMatrix;
            }

            var pivot = new Vector3(0f, _highwayPositions[index].y, TrackPlayer.STRIKE_LINE_POS);
            return _cameras[index].worldToCameraMatrix * CurrentLayout.GetPitchMatrix(pivot);
        }

        private float GetTrackBottom(int index)
        {
            return UsingCameraAdjustments && !IsVocalCamera(index)
                ? TrackPlayer.STRIKE_LINE_POS - TRACK_BOTTOM_DISTANCE
                : FindTrackBottom(_cameras[index], _highwayPositions[index]);
        }

        private float GetTrackBottomExtension(int index)
        {
            if (IsVocalCamera(index) || !UsingCameraAdjustments)
            {
                return 0f;
            }

            var camera = _cameras[index];
            var trackPosition = _highwayPositions[index];
            var originalRotation = camera.transform.localRotation;
            camera.transform.localRotation = Quaternion.Euler(new Vector3().WithX(_raisedRotations[index]));

            try
            {
                var clipPosition = GetBaseProjectionMatrix(camera) * GetViewMatrix(index) *
                    new Vector4(trackPosition.x, trackPosition.y, GetTrackBottom(index), 1f);
                return clipPosition.w > 0f ? -1f - clipPosition.y / clipPosition.w : 0f;
            }
            finally
            {
                camera.transform.localRotation = originalRotation;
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

            var occluder = HighwayOccluder.Create(trackPlayer);
            if (occluder != null)
            {
                _occluders.Add(occluder);
            }

            RefreshOccluders();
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

            RefreshReadabilityMode();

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
                bool isVocal = IsVocalCamera(i);
                if (!isVocal)
                {
                    ApplyMultiplayerOffset(i, highwayIndex);
                    highwayIndex++;
                }

                _camViewMatrices[i] = GetViewMatrix(i);
                _camInvViewMatrices[i] = camera.cameraToWorldMatrix;
            }

            Shader.SetGlobalMatrixArray(YargHighwayCamViewMatricesID, _camViewMatrices);
            Shader.SetGlobalMatrixArray(YargHighwayCamInvViewMatricesID, _camInvViewMatrices);
            Shader.SetGlobalInteger(YargHighwaysNumberID, _cameras.Count);
            Shader.SetGlobalFloat(YargHighwayOrderedDepthID, UsingOverlap ? 1f : 0f);
            var renderer = _renderCamera.GetUniversalAdditionalCameraData().scriptableRenderer;
            renderer.EnqueuePass(_fadeCalcPass);
        }
        private void LateUpdate()
        {
            if (!_allowTextureRecreation)
            {
                return;
            }

            if (ScreenSizeDetector.HasScreenSizeChanged || _needsInitialization)
            {
                RecreateHighwayOutputTexture();
                _needsInitialization = false;
            }
        }

        public void UpdateCameraProjectionMatrices()
        {
            var layout = CurrentLayout;
            int highwayIndex = 0;
            for (int i = 0; i < _cameras.Count; ++i)
            {
                var camera = _cameras[i];
                _camViewMatrices[i] = GetViewMatrix(i);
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
                    projMatrix = GetModifiedProjectionMatrix(GetBaseProjectionMatrix(camera),
                        highwayIndex, HighwayCount(), _laneScales[i], horizontalOffsetNdc, layout.TaperReduction,
                        _trackBottomExtensions[i]);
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
            float horizontalOffsetNdc = 0f, float taperReduction = 0f, float bottomExtensionNdc = 0f)
        {
            if (highwayCount < 1)
                return Matrix4x4.identity;

            float bottomNdc = -1.0f - bottomExtensionNdc;

            // Divide screen into N equal regions: [-1, 1] => 2.0 width
            float laneWidth = 2.0f / highwayCount; // NDC horizontal span is [-1, 1] → 2.0
            float centerX = -1.0f + laneWidth * (index + 0.5f);
            float offsetX = centerX + GetMultiplayerXOffset(index, highwayCount,
                -1f * SettingsManager.Settings.HighwayTiltMultiplier.Value / highwayCount) + horizontalOffsetNdc;
            float offsetY = -1.0f - highwayScale * bottomNdc; // Offset down if scaled vertically

            float wFromY = -taperReduction;
            float wFromW = 1f + taperReduction * bottomNdc;

            // This matrix modifies the output of clip space before perspective divide
            // Performs: clip.xy = clip.xy * scale + offset * clip.w
            Matrix4x4 postProj = Matrix4x4.identity;

            postProj.m00 = highwayScale;
            postProj.m01 = offsetX * wFromY;
            postProj.m03 = offsetX * wFromW;
            postProj.m11 = highwayScale + offsetY * wFromY;
            postProj.m13 = offsetY * wFromW;

            postProj.m21 = wFromY;
            postProj.m23 = wFromW - 1f;

            postProj.m31 = wFromY;
            postProj.m33 = wFromW;

            return postProj;
        }

        /// <summary>
        /// Generates the modified projection matrix (postProj * camProj).
        /// </summary>
        public static Matrix4x4 GetModifiedProjectionMatrix(Matrix4x4 camProj, int index, int highwayCount,
            float highwayScale, float horizontalOffsetNdc = 0f, float taperReduction = 0f,
            float bottomExtensionNdc = 0f)
        {
            Matrix4x4 postProj = GetPostProjectionMatrix(index, highwayCount, highwayScale, horizontalOffsetNdc,
                taperReduction, bottomExtensionNdc);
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
                _camViewMatrices[trackIndex] = GetViewMatrix(trackIndex);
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
                _camViewMatrices[trackIndex] = GetViewMatrix(trackIndex);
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
                _camViewMatrices[cameraIndex] = GetViewMatrix(cameraIndex);
            }

            try
            {
                float halfWidth = TrackPlayer.TRACK_WIDTH / 2f;
                var trackBottom = GetTrackBottom(cameraIndex);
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
                _camViewMatrices[cameraIndex] = GetViewMatrix(cameraIndex);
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
