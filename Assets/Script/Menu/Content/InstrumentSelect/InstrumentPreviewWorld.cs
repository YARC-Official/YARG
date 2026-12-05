using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Venue.Characters;
using YARG.Venue.Instruments;

namespace YARG.Menu.Content.InstrumentSelect
{
    public class InstrumentPreviewWorld : MonoBehaviour
    {
        private const float TURN_SPEED = 20f;
        private const float FLOATING_VIEW_PITCH = 45f;
        private const float CHARACTER_VIEW_PITCH = 10f;
        private const float FRAMING_MARGIN = 1.04f;
        private const float SUBJECT_HEIGHT_FRACTION = 0.76f;

        [SerializeField]
        private Transform _characterContainer;
        [SerializeField]
        private Camera _previewCamera;

        private readonly List<InstrumentBundle>                 _instrumentBundles = new();
        private readonly List<AssetBundle>                      _shaderBundles     = new();
        private readonly List<AsyncOperationHandle<GameObject>> _handles           = new();

        private CustomInstrumentResolver _resolver;
        private PreviewCharacterAssembly _assembly;
        private Transform                _turntable;

        private static int _previewLayer = int.MinValue;

        private Vector3    _authoredCameraPosition;
        private Quaternion _authoredCameraRotation;
        private bool       _cameraAuthored;

        private static int PreviewLayer
        {
            get
            {
                if (_previewLayer == int.MinValue)
                {
                    _previewLayer = LayerMask.NameToLayer(CharacterAssembler.PREVIEW_LAYER_NAME);
                }

                return _previewLayer;
            }
        }

        private void Awake()
        {
            if (_previewCamera == null)
            {
                return;
            }

            _authoredCameraPosition = _previewCamera.transform.position;
            _authoredCameraRotation = _previewCamera.transform.rotation;
            _cameraAuthored = true;
        }

        public void Initialize()
        {
            _assembly = new PreviewCharacterAssembly(_characterContainer, _handles);
            _resolver = new CustomInstrumentResolver(_instrumentBundles, _shaderBundles, _handles);

            // Reallocates a full-screen render texture, so this happens once per menu visit and never per selection
            CameraPreviewTexture.SetAllPreviews();
        }

        /// <summary>
        /// Rebuilds the preview for <paramref name="descriptor"/>. Returns what to show instead of the description, or
        /// null when everything is as authored.
        /// </summary>
        public async UniTask<string> ShowAsync(InstrumentDescriptor descriptor, float previewAspect,
            CancellationToken cancellationToken)
        {
            Teardown();

            var (instrumentPrefab, instrumentError) =
                await _resolver.LoadPrefabAsync(descriptor.Info, descriptor.Role);
            if (cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            var character = await _assembly.ResolveCharacterAsync(descriptor.Role, cancellationToken);
            if (cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            // Gameplay refuses a custom microphone without an authored attach point, and the legacy fallback would put
            // it on the character's fist, so the preview must refuse it too
            if (descriptor.Role == VenueCharacter.CharacterType.Vocals &&
                character.Prefab != null && instrumentPrefab != null &&
                !_resolver.HasMicAttachPoint(character.Prefab.GetComponent<VenueCharacter>(), warnIfMissing: false))
            {
                instrumentPrefab = null;
                instrumentError = "This microphone needs an enabled VocalsMic attach point on the character.";
            }

            if (character.Prefab != null)
            {
                var result = _assembly.Build(descriptor.Role, character.Prefab, instrumentPrefab);
                if (result.Character != null)
                {
                    // The bind pose is not what the preview shows, and an idle can stand taller or further forward
                    await UniTask.NextFrame(cancellationToken: cancellationToken);
                    if (cancellationToken.IsCancellationRequested)
                    {
                        return null;
                    }

                    FrameAssembly(result.Character, previewAspect);

                    if (instrumentPrefab != null && !result.MountedInstrument && instrumentError == null)
                    {
                        instrumentError = "The instrument could not be mounted on this character.";
                    }

                    return character.Error ?? result.Error ?? instrumentError;
                }

                instrumentError ??= result.Error;
            }

            if (instrumentPrefab == null)
            {
                return instrumentError ?? character.Error;
            }

            BuildFloatingInstrument(instrumentPrefab, previewAspect);
            return instrumentError ?? character.Error;
        }

        public void Teardown()
        {
            _assembly?.Teardown();

            if (_turntable != null)
            {
                Destroy(_turntable.gameObject);
                _turntable = null;
            }
        }

        private void Update()
        {
            if (_turntable != null)
            {
                _turntable.Rotate(Vector3.up, TURN_SPEED * Time.unscaledDeltaTime, Space.World);
            }
        }

        private void OnDestroy()
        {
            Teardown();

            _assembly?.Dispose();
            _assembly = null;

            // Only now that every instance is gone may the bundles go
            foreach (var bundle in _instrumentBundles)
            {
                bundle?.Dispose();
            }

            _instrumentBundles.Clear();

            foreach (var bundle in _shaderBundles)
            {
                if (bundle != null)
                {
                    bundle.Unload(true);
                }
            }

            _shaderBundles.Clear();

            foreach (var handle in _handles)
            {
                if (handle.IsValid())
                {
                    Addressables.Release(handle);
                }
            }

            _handles.Clear();
        }

        private void BuildFloatingInstrument(GameObject prefab, float previewAspect)
        {
            var turntable = new GameObject("Floating Instrument");
            turntable.transform.SetParent(transform, false);
            turntable.transform.SetPositionAndRotation(_characterContainer.position, _characterContainer.rotation);
            turntable.layer = PreviewLayer;

            var instance = Instantiate(prefab, turntable.transform, worldPositionStays: false);
            if (PreviewLayer >= 0)
            {
                instance.transform.SetLayerRecursive(PreviewLayer);
            }

            if (TryGetBounds(instance, out var bounds))
            {
                instance.transform.position -= bounds.center - turntable.transform.position;

                float radius = new Vector2(bounds.extents.x, bounds.extents.z).magnitude;
                var swept = new Bounds(turntable.transform.position,
                    new Vector3(radius * 2f, bounds.extents.y * 2f, radius * 2f));
                FrameBounds(swept, previewAspect, ViewRotation(FLOATING_VIEW_PITCH));
            }
            else
            {
                ResetCamera();
            }

            _turntable = turntable.transform;
        }

        /// <summary>
        /// Frames the subject from its own renderers, so a character of any authored scale is fully visible.
        /// </summary>
        private void FrameAssembly(GameObject assembly, float previewAspect)
        {
            if (TryGetBounds(assembly, out var bounds))
            {
                FrameBounds(bounds, previewAspect, ViewRotation(CHARACTER_VIEW_PITCH));
            }
            else
            {
                ResetCamera();
            }
        }

        private Quaternion AuthoredCameraRotation =>
            _cameraAuthored ? _authoredCameraRotation : _previewCamera.transform.rotation;

        /// <summary>
        /// The authored yaw with a downward pitch, so the camera looks at the subject from above.
        /// </summary>
        private Quaternion ViewRotation(float pitch) =>
            Quaternion.Euler(pitch, AuthoredCameraRotation.eulerAngles.y, 0f);

        /// <summary>
        /// Fits the subject's bounds into the part of the preview frame the metadata block leaves free.
        /// </summary>
        private void FrameBounds(Bounds bounds, float previewAspect, Quaternion rotation)
        {
            if (_previewCamera == null)
            {
                return;
            }

            var forward = rotation * Vector3.forward;
            var up = rotation * Vector3.up;

            float tanHalfFov = Mathf.Tan(_previewCamera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float textureAspect = _previewCamera.aspect > 0f ? _previewCamera.aspect : 16f / 9f;
            if (previewAspect <= 0f)
            {
                previewAspect = textureAspect;
            }

            // The frame shows a centred part of the render (the rest is cropped), and the metadata block covers the
            // bottom of that part
            float visibleWidth = Mathf.Min(1f, previewAspect / textureAspect);
            float visibleHeight = Mathf.Min(1f, textureAspect / previewAspect);
            float bandHeight = visibleHeight * SUBJECT_HEIGHT_FRACTION;
            float bandCenterY = 0.5f + 0.5f * visibleHeight - 0.5f * bandHeight;

            float targetWidth = visibleWidth / FRAMING_MARGIN;
            float targetHeight = bandHeight / FRAMING_MARGIN;

            var aim = bounds.center;
            float distance = Mathf.Max(bounds.extents.magnitude, 0.05f) /
                Mathf.Max(tanHalfFov * Mathf.Min(visibleWidth, visibleHeight), 0.01f);

            for (int i = 0; i < 6; i++)
            {
                _previewCamera.transform.SetPositionAndRotation(aim - forward * distance, rotation);

                ProjectBounds(bounds, out var min, out var max);

                float width = max.x - min.x;
                float height = max.y - min.y;
                if (width <= 0f || height <= 0f)
                {
                    break;
                }

                distance *= Mathf.Max(width / targetWidth, height / targetHeight);

                // Move the aim the other way so the subject ends up centred in the band above the block
                float viewportCenterY = 0.5f * (min.y + max.y);
                float worldPerViewport = 2f * distance * tanHalfFov * visibleHeight;
                aim -= up * ((bandCenterY - viewportCenterY) * worldPerViewport);
            }

            _previewCamera.transform.SetPositionAndRotation(aim - forward * distance, rotation);
        }

        private void ProjectBounds(Bounds bounds, out Vector2 min, out Vector2 max)
        {
            min = new Vector2(float.MaxValue, float.MaxValue);
            max = new Vector2(float.MinValue, float.MinValue);

            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3(
                    (i & 1) == 0 ? bounds.min.x : bounds.max.x,
                    (i & 2) == 0 ? bounds.min.y : bounds.max.y,
                    (i & 4) == 0 ? bounds.min.z : bounds.max.z);
                var viewport = _previewCamera.WorldToViewportPoint(corner);
                min = Vector2.Min(min, viewport);
                max = Vector2.Max(max, viewport);
            }
        }

        private void ResetCamera()
        {
            if (_previewCamera == null || !_cameraAuthored)
            {
                return;
            }

            _previewCamera.transform.SetPositionAndRotation(_authoredCameraPosition, _authoredCameraRotation);
        }

        private static bool TryGetBounds(GameObject root, out Bounds bounds)
        {
            bounds = default;
            var renderers = root.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0)
            {
                return false;
            }

            bounds = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
            {
                bounds.Encapsulate(renderers[i].bounds);
            }

            return true;
        }
    }
}
