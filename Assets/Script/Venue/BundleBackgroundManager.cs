using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using YARG.Core.IO;
using YARG.Gameplay;
using YARG.Venue.Instruments;
using YARG.Venue.VenueCamera;

#if UNITY_EDITOR
using System.Reflection;
#endif

namespace YARG.Venue
{
    public class BundleBackgroundManager : MonoBehaviour
    {
        private const string VENUE_LAYER_NAME = "Venue";

        private int _venueLayerNumber = -1;

        // DO NOT CHANGE the name of this! I *know* it doesn't follow naming conventions, but it will also break existing
        // venues if we do change it.
        //
        // ReSharper disable once InconsistentNaming
        [SerializeField]
        private Camera mainCamera;

        [Header("Ambient Light")]
        [Tooltip("Replaces the game's ambient light (a daylight sky) while the venue is loaded. Dark venues need this, " +
            "since no light in the venue can take ambient light away.")]
        [SerializeField]
        private bool _overrideAmbientLight;

        [SerializeField]
        private AmbientMode _ambientMode = AmbientMode.Flat;

        [Tooltip("The ambient colour in Flat mode, the colour from above in Trilight mode")]
        [ColorUsage(false, true)]
        [SerializeField]
        private Color _ambientSkyColor = new(0.02f, 0.02f, 0.03f);

        [ColorUsage(false, true)]
        [SerializeField]
        private Color _ambientEquatorColor = new(0.02f, 0.02f, 0.03f);

        [ColorUsage(false, true)]
        [SerializeField]
        private Color _ambientGroundColor = new(0.01f, 0.01f, 0.01f);

        private bool _gameAmbientLightSaved;
        private AmbientMode _gameAmbientMode;
        private Color _gameAmbientSkyColor;
        private Color _gameAmbientEquatorColor;
        private Color _gameAmbientGroundColor;
        private SphericalHarmonicsL2 _gameAmbientProbe;

        public AssetBundle       Bundle        { get; set; }
        public List<AssetBundle> ShaderBundles { get; set; } = new();
        public List<AssetBundle> CharacterBundles { get; set; } = new();
        public List<InstrumentBundle> InstrumentBundles { get; set; } = new();

        // A packaged venue's bundle reads out of this buffer, so the buffer has to outlive the unload
        public FixedArray<byte> BundleSection { get; set; }

        private void Awake()
        {
            // Move object out of the way, so its effects don't collide with the tracks
            transform.position += Vector3.forward * 10_000f;
            _venueLayerNumber = LayerMask.NameToLayer(VENUE_LAYER_NAME);

            ApplyVenueAmbientLight();
        }

        private void ApplyVenueAmbientLight()
        {
            if (!_overrideAmbientLight)
            {
                return;
            }

            _gameAmbientMode = RenderSettings.ambientMode;
            _gameAmbientSkyColor = RenderSettings.ambientSkyColor;
            _gameAmbientEquatorColor = RenderSettings.ambientEquatorColor;
            _gameAmbientGroundColor = RenderSettings.ambientGroundColor;
            _gameAmbientProbe = RenderSettings.ambientProbe;
            _gameAmbientLightSaved = true;

            RenderSettings.ambientMode = _ambientMode;
            RenderSettings.ambientSkyColor = _ambientSkyColor;
            RenderSettings.ambientEquatorColor = _ambientEquatorColor;
            RenderSettings.ambientGroundColor = _ambientGroundColor;
        }

        private void RestoreGameAmbientLight()
        {
            if (!_gameAmbientLightSaved)
            {
                return;
            }

            RenderSettings.ambientMode = _gameAmbientMode;
            RenderSettings.ambientSkyColor = _gameAmbientSkyColor;
            RenderSettings.ambientEquatorColor = _gameAmbientEquatorColor;
            RenderSettings.ambientGroundColor = _gameAmbientGroundColor;
            RenderSettings.ambientProbe = _gameAmbientProbe;
            _gameAmbientLightSaved = false;
        }

        public void SetupVenueCamera(GameObject bgInstance)
        {
            // If venue has a CameraManager, don't add VenueCameraRenderer, it will be taken care of
            if (bgInstance.GetComponentInChildren<CameraManager>() == null)
            {
                mainCamera.gameObject.AddComponent<VenueCameraRenderer>();
            }
        }

        public void LimitVenueLights(GameObject bgInstance)
        {
            if (_venueLayerNumber == -1)
            {
                return;
            }

            int venueLayer = 1 << _venueLayerNumber;

            Light[] lights = bgInstance.GetComponentsInChildren<Light>(true);

            foreach (var light in lights)
            {
                light.cullingMask = venueLayer;
            }
        }

        private void OnDestroy()
        {
            RestoreGameAmbientLight();

            if (Bundle != null)
            {
                Bundle.Unload(true);
            }

            BundleSection?.Dispose();
            BundleSection = null;

            if (ShaderBundles.Count > 0)
            {
                foreach (var bundle in ShaderBundles)
                {
                    if (bundle != null)
                    {
                        bundle.Unload(true);
                    }
                }

                ShaderBundles.Clear();
            }

            if (CharacterBundles.Count > 0)
            {
                foreach (var bundle in CharacterBundles)
                {
                    if (bundle != null)
                    {
                        bundle.Unload(true);
                    }
                }

                CharacterBundles.Clear();
            }

            if (InstrumentBundles.Count > 0)
            {
                foreach (var bundle in InstrumentBundles)
                {
                    bundle?.Dispose();
                }

                InstrumentBundles.Clear();
            }
        }


#if UNITY_EDITOR
        [ContextMenu("Export Background")]
        public void ExportBackground()
        {
            // The export window lives in the editor assembly, so it can only be reached by reflection
            System.Type windowType = System.Type.GetType("YARG.Editor.BackgroundExportWindow, Assembly-CSharp-Editor");
            MethodInfo show = windowType?.GetMethod("ShowWindowForSceneObject",
                BindingFlags.Public | BindingFlags.Static);

            if (show == null)
            {
                Debug.LogError("Export Background: the background export window could not be found.", this);
                return;
            }

            show.Invoke(null, new object[] { gameObject });
        }
#endif
    }
}
