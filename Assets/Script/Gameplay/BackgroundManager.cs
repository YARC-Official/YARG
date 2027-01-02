using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cinemachine;
using Cysharp.Threading.Tasks;
using UniHumanoid;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Animations;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.UI;
using YARG.Core.IO;
using YARG.Core.Song;
using YARG.Core.Venue;
using YARG.Helpers.Extensions;
using YARG.Settings;
using YARG.Venue;
using YARG.Venue.Characters;
using YARG.Venue.Instruments;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Player;
using YARG.Song;
using UnityEngine.SceneManagement;
using Random = UnityEngine.Random;

#if UNITY_EDITOR
using UnityEditor.SceneManagement;
#endif

namespace YARG.Gameplay
{
    public class BackgroundManager : GameplayBehaviour, IDisposable
    {
        private const string DEFAULT_TEMP_VIDEO_EXTENSION = ".mp4";
        private const string TEMP_VIDEO_PREFIX            = "yarg-video-";
        private const int    TEMP_VIDEO_COPY_BUFFER_SIZE  = 1024 * 1024;

        private static readonly TimeSpan STALE_TEMP_VIDEO_AGE = TimeSpan.FromDays(1);
        private static          bool     _sweptStaleTempVideos;

        private string _tempVideoPath;

        [SerializeField]
        private YargVideoPlayer _videoPlayer;

        [SerializeField]
        private RawImage _backgroundImage;

        [SerializeField]
        private Image _backgroundDimmer;

        [SerializeField]
        private RawImage _venueOutput;

        [SerializeField]
        private Image _venueFadeOverlay;

        private BackgroundType _type;
        private VenueSource _source;

        // Set once a video background is loaded.
        private BackgroundVideoController _video;

        internal const float FADE_DURATION = 0.5f;

        private float YARGROUND_OFFSET = 50f;

        private readonly List<AsyncOperationHandle<GameObject>> _handles = new();
        private          bool                                   loadedAddressable;

        // Survives across songs so the random rotation doesn't play the same global venue twice in a row
        private static string _mostRecentGlobal;

        private AssetBundle _characterBundle;

        private BundleBackgroundManager _bundleBackgroundManager;

        // Null until the venue's BundleBackgroundManager exists: custom instruments register their bundles with it
        private CustomInstrumentResolver _customInstrumentResolver;

        private bool _charactersReady;

        private bool IsGameplaySceneGone => this == null || !gameObject.scene.isLoaded;

        protected override bool DisableUntilSongStarts => false;

        private readonly UniTaskCompletionSource _venueReady = new();
        public UniTask VenueReady => _venueReady.Task;

#if UNITY_EDITOR
        private          bool             _usingEditorVenue;
        private          Scene            _editorVenueScene;
#endif

        protected override void OnSongLoaded()
        {
            enabled = false;
            ResolveVenueAsync(GameManager.Song.VocalGender).Forget();
        }

        private void Start()
        {
            // We don't need to update unless we're using a video
            enabled = false;
        }

#if UNITY_EDITOR
        private async UniTask<bool> TryLoadEditorVenueAsync()
        {
            if (!VenueEditorHelper.IsSceneEnabled())
            {
                return false;
            }

            if (!VenueEditorHelper.TryGetScenePath(out var path) || !File.Exists(path))
            {
                YargLogger.LogFormatWarning("Editor venue scene \"{0}\" was not found, using the normal background. " +
                    "Select another scene or turn off YARG > Venue > Enable Editor Venue.", path);
                return false;
            }

            var scene = SceneManager.GetSceneByName(path);
            if (!scene.IsValid() || !scene.isLoaded)
            {
                var operation = EditorSceneManager.LoadSceneAsyncInPlayMode(
                    path, new LoadSceneParameters(LoadSceneMode.Additive));
                if (operation != null)
                {
                    await operation;
                }

                scene = SceneManager.GetSceneByPath(path);
            }

            if (!scene.IsValid() || !scene.isLoaded)
            {
                YargLogger.LogFormatWarning("Failed to load editor venue scene {0}, using the normal background", path);
                return false;
            }

            if (IsGameplaySceneGone)
            {
                SceneManager.UnloadSceneAsync(scene);
                return false;
            }

            var editorBg = FindEditorVenueManager(scene);
            if (editorBg == null)
            {
                YargLogger.LogFormatWarning(
                    "Editor venue scene {0} is missing a BundleBackgroundManager, using the normal background", path);
                await SceneManager.UnloadSceneAsync(scene);
                return false;
            }

            _editorVenueScene = scene;
            _usingEditorVenue = true;
            SetUpEditorVenue(editorBg);
            return true;
        }

        private static BundleBackgroundManager FindEditorVenueManager(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.TryGetComponent<BundleBackgroundManager>(out var manager))
                {
                    return manager;
                }
            }

            return null;
        }

        private void SetUpEditorVenue(BundleBackgroundManager editorBg)
        {
            ShowVenue();

            var editorRenderers = editorBg.GetComponentsInChildren<Renderer>(true);

            // Song specific textures
            var tm = GetComponent<TextureManager>();
            var songBg = GameManager.Song.LoadBackground(true);

            foreach (var renderer in editorRenderers)
            {
                var materials = renderer.materials;

                foreach (var material in materials)
                {
                    tm.ProcessMaterial(material, songBg?.Type);
                }

                renderer.materials = materials;
            }

            editorBg.SetupVenueCamera(editorBg.gameObject);
            editorBg.LimitVenueLights(editorBg.gameObject);

            if (_videoPlayer != null && _videoPlayer.targetCamera != null)
            {
                Destroy(_videoPlayer.targetCamera.gameObject);
            }

            _type = BackgroundType.Yarground;

            // Initialize CharacterManager, if it exists
            var characterManager = editorBg.GetComponentInChildren<CharacterManager>();
            if (characterManager != null)
            {
                characterManager.Initialize();
            }
        }
#endif

        private async UniTask ResolveVenueAsync(VocalGender vocalGender)
        {
            // TODO: rework this so the try block isn't necessary to ensure venue load is always eventually considered complete
            try
            {
#if UNITY_EDITOR
                if (await TryLoadEditorVenueAsync())
                {
                    return;
                }

                if (IsGameplaySceneGone)
                {
                    return;
                }
#endif

                _backgroundDimmer.color = _backgroundDimmer.color.WithAlpha(
                    1 - SettingsManager.Settings.SongBackgroundOpacity.Value);

                // 1. Curated career venue, unless the user disabled it
                if (await TryLoadHintedVenueAsync(GlobalVariables.State.CurrentCareer?.VenueHint, vocalGender))
                {
                    _mostRecentGlobal = null;
                    return;
                }

                if (IsGameplaySceneGone)
                {
                    return;
                }

                // 2. Per-song local background
                using (var songBackground = VenueLoader.LoadPerSongBackground(GameManager.Song))
                {
                    if (songBackground != null && await TryLoadLocalBackgroundAsync(songBackground, VenueSource.Song))
                    {
                        _mostRecentGlobal = null;
                        return;
                    }
                }

                if (IsGameplaySceneGone)
                {
                    return;
                }

                // 3. Per-song venue hint
                if (await TryLoadHintedVenueAsync(GameManager.Song.VenueHint, vocalGender))
                {
                    _mostRecentGlobal = null;
                    return;
                }

                if (IsGameplaySceneGone)
                {
                    return;
                }

                // 4. Global backgrounds, which the user can disable entirely (this also beats the pinned venue)
                if (!SettingsManager.Settings.DisableGlobalBackgrounds.Value)
                {
                    if (await TryLoadPinnedVenueAsync(vocalGender))
                    {
                        return;
                    }

                    if (IsGameplaySceneGone)
                    {
                        return;
                    }

                    if (await TryLoadRandomGlobalVenueAsync(vocalGender))
                    {
                        return;
                    }

                    if (IsGameplaySceneGone)
                    {
                        return;
                    }
                }

                // 5. Default venue, which venue selection never touches
                using (var defaultBackground = VenueLoader.LoadDefaultVenue())
                {
                    if (defaultBackground != null &&
                        await TryLoadLocalBackgroundAsync(defaultBackground, VenueSource.Default))
                    {
                        _mostRecentGlobal = null;
                    }
                }
            }
            finally
            {
                _venueReady.TrySetResult();
            }
        }

        private async UniTask<bool> TryLoadHintedVenueAsync(string hint, VocalGender vocalGender)
        {
            if (string.IsNullOrWhiteSpace(hint))
            {
                return false;
            }

            var key = await VenueRegistry.FindAddressableVenueKeyAsync(hint);
            if (key == null || VenueRegistry.IsHidden(CreateAddressableVenueInfo(key)))
            {
                return false;
            }

            return await LoadAddressableYarground(key, vocalGender);
        }

        private async UniTask<bool> TryLoadPinnedVenueAsync(VocalGender vocalGender)
        {
            var pinned = SettingsManager.Settings.PinnedVenue;
            if (pinned.Source == VenueEntrySource.None || VenueRegistry.IsHidden(pinned))
            {
                return false;
            }

            if (pinned.Source == VenueEntrySource.Addressable)
            {
                var key = await VenueRegistry.FindAddressableVenueKeyAsync(pinned.Identifier);
                if (key == null || !await LoadAddressableYarground(key, vocalGender))
                {
                    return false;
                }

                _mostRecentGlobal = "addr:" + key;
                return true;
            }

            var filePath = VenueRegistry.ResolveLocalFilePath(pinned);
            if (filePath == null)
            {
                return false;
            }

            var candidate = new LocalGlobalVenueCandidate(filePath, BackgroundType.Yarground);
            using var result = VenueLoader.OpenLocalCandidate(candidate);
            if (result == null || !await TryLoadLocalBackgroundAsync(result, VenueSource.Global))
            {
                return false;
            }

            _mostRecentGlobal = candidate.CacheKey;
            return true;
        }

        private readonly struct GlobalVenueCandidate
        {
            public readonly string                    CacheKey;
            public readonly string                    AddressableKey;
            public readonly LocalGlobalVenueCandidate Local;

            private GlobalVenueCandidate(string cacheKey, string addressableKey, LocalGlobalVenueCandidate local)
            {
                CacheKey = cacheKey;
                AddressableKey = addressableKey;
                Local = local;
            }

            public static GlobalVenueCandidate FromAddressable(string key)
            {
                return new GlobalVenueCandidate("addr:" + key, key, default);
            }

            public static GlobalVenueCandidate FromLocal(LocalGlobalVenueCandidate local)
            {
                return new GlobalVenueCandidate(local.CacheKey, null, local);
            }
        }

        private async UniTask<bool> TryLoadRandomGlobalVenueAsync(VocalGender vocalGender)
        {
            var candidates = new List<GlobalVenueCandidate>();

            // Remote venues are already filtered out when remote content is unavailable
            foreach (var venue in await VenueRegistry.GetAddressableVenuesAsync())
            {
                if (VenueRegistry.IsEligibleForRandomPool(CreateAddressableVenueInfo(venue.PrimaryKey),
                    venue.ExcludeFromRandomByDefault))
                {
                    candidates.Add(GlobalVenueCandidate.FromAddressable(venue.PrimaryKey));
                }
            }

            foreach (var venue in VenueLoader.GetGlobalLocalCandidates())
            {
                candidates.Add(GlobalVenueCandidate.FromLocal(venue));
            }

            if (candidates.Count > 1 && _mostRecentGlobal != null)
            {
                candidates.RemoveAll(candidate => candidate.CacheKey == _mostRecentGlobal);
            }

            while (candidates.Count > 0)
            {
                int index = Random.Range(0, candidates.Count);
                var candidate = candidates[index];

                if (await TryLoadGlobalCandidateAsync(candidate, vocalGender))
                {
                    _mostRecentGlobal = candidate.CacheKey;
                    return true;
                }

                candidates.RemoveAt(index);
            }

            return false;
        }

        private async UniTask<bool> TryLoadGlobalCandidateAsync(GlobalVenueCandidate candidate, VocalGender vocalGender)
        {
            if (candidate.AddressableKey != null)
            {
                return await LoadAddressableYarground(candidate.AddressableKey, vocalGender);
            }

            using var result = VenueLoader.OpenLocalCandidate(candidate.Local);
            return result != null && await TryLoadLocalBackgroundAsync(result, VenueSource.Global);
        }

        private async UniTask<bool> TryLoadLocalBackgroundAsync(BackgroundResult result, VenueSource source)
        {
            var previousSource = _source;
            var previousType = _type;

            // A failed candidate must not leave the reported source/type pointing at it
            void RestorePreviousSelection()
            {
                _source = previousSource;
                _type = previousType;
            }

            _source = source;
            _type = result.Type;

            switch (_type)
            {
                case BackgroundType.Yarground:
                    if (!await LoadYarground(result))
                    {
                        RestorePreviousSelection();
                        return false;
                    }

                    GameManager.CrowdEventHandler?.Start();
                    return true;
                case BackgroundType.Video:
                    // The video player can only play from a path, so the stream has to be one it can name
                    if (result.Stream is not (FileStream or SngFileStream))
                    {
                        YargLogger.LogWarning("Video background is not backed by a file or song stream");
                        RestorePreviousSelection();
                        return false;
                    }

                    try
                    {
                        LoadVideoBackground(result);
                    }
                    catch (Exception ex)
                    {
                        YargLogger.LogWarning($"Failed to load video background: {ex.Message}");
                        RestorePreviousSelection();
                        return false;
                    }

                    GameManager.CrowdEventHandler?.Start();
                    return true;
                case BackgroundType.Image:
                    if (result.Image == null)
                    {
                        RestorePreviousSelection();
                        return false;
                    }

                    Texture2D texture;
                    try
                    {
                        texture = result.Image.LoadTexture(false);
                    }
                    catch (Exception ex)
                    {
                        YargLogger.LogWarning($"Failed to load image background: {ex.Message}");
                        RestorePreviousSelection();
                        return false;
                    }

                    _backgroundImage.texture = texture;
                    _backgroundImage.uvRect = new Rect(0f, 0f, 1f, -1f);
                    _backgroundImage.gameObject.SetActive(true);
                    GameManager.CrowdEventHandler?.Start();
                    return true;
                default:
                    RestorePreviousSelection();
                    return false;
            }
        }

        private static VenueSelectionInfo CreateAddressableVenueInfo(string key)
        {
            return new VenueSelectionInfo
            {
                Source = VenueEntrySource.Addressable,
                Identifier = key,
            };
        }

        private async UniTask<bool> LoadAddressableYarground(string key, VocalGender gender)
        {
            AsyncOperationHandle<GameObject> handle = default;
            try
            {
                handle = Addressables.LoadAssetAsync<GameObject>(key);
                await handle.Task;

                if (IsGameplaySceneGone || handle.Status != AsyncOperationStatus.Succeeded || handle.Result == null
                    || handle.Result.GetComponent<BundleBackgroundManager>() == null)
                {
                    if (!IsGameplaySceneGone)
                    {
                        YargLogger.LogFormatWarning("Failed to load addressable venue {0}", key);
                    }

                    if (handle.IsValid())
                    {
                        Addressables.Release(handle);
                    }

                    return false;
                }
            }
            catch (Exception ex)
            {
                if (!IsGameplaySceneGone)
                {
                    YargLogger.LogWarning($"Failed to load addressable venue {key}: {ex.Message}");
                }

                if (handle.IsValid())
                {
                    Addressables.Release(handle);
                }

                return false;
            }

            _handles.Add(handle);
            loadedAddressable = true;
            _type = BackgroundType.Yarground;
            _source = VenueSource.Addressable;

            await LoadCustomAudioAssetsAddressable(key);
            if (!await LoadYargroundPrefab(handle.Result, gender))
            {
                return false;
            }

            GameManager.CrowdEventHandler?.Start();
            return true;
        }

        private async UniTask<bool> LoadYarground(BackgroundResult result)
        {
            if (result.Stream == null)
            {
                YargLogger.LogWarning("Venue background is missing its bundle stream");
                return false;
            }

            if (!ContentPackageReader.TryOpenBundleFromStream(result.Stream, out var bundle, out var section,
                    out string error))
            {
                YargLogger.LogFormatWarning("Failed to load venue bundle: {0}", error);
                return false;
            }

            AssetBundle shaderBundle = null;

            // The background manager owns the bundles from the moment it is handed them, and unloads them
            // on its own destruction
            var bundleTransferred = false;

            try
            {
                // KEEP THIS PATH LOWERCASE
                // Breaks things for other platforms, because Unity
                var bg = (GameObject) await bundle.LoadAssetAsync<GameObject>(
                    BackgroundHelper.BACKGROUND_PREFAB_PATH.ToLowerInvariant());

                if (IsGameplaySceneGone || bg == null || bg.GetComponent<BundleBackgroundManager>() == null)
                {
                    if (!IsGameplaySceneGone)
                    {
                        YargLogger.LogFormatWarning("Venue bundle {0} is missing its background prefab", bundle.name);
                    }

                    bundle.Unload(true);
                    section?.Dispose();
                    return false;
                }

                // Load Metal shaders, if necessary
                shaderBundle = BackgroundHelper.LoadMetalShaders(bundle, bg, BackgroundHelper.ExportType.Background);

                // Load custom audio
                await LoadCustomAudioAssets(bg, bundle);

                var gender = GameManager.Song.VocalGender;
                var loaded = await LoadYargroundPrefab(bg, gender, manager =>
                {
                    bundleTransferred = true;
                    manager.Bundle = bundle;
                    manager.ShaderBundles.Add(shaderBundle);
                    manager.BundleSection = section;
                });

                if (loaded)
                {
                    return true;
                }
            }
            catch (Exception ex)
            {
                YargLogger.LogWarning($"Failed to load venue bundle: {ex.Message}");
            }

            // Once the prefab manager holds the bundles, unloading here would free assets it is still using
            if (!bundleTransferred)
            {
                if (shaderBundle != null)
                {
                    shaderBundle.Unload(true);
                }

                bundle.Unload(true);
                section?.Dispose();
            }

            return false;
        }

        private async UniTask<bool> LoadYargroundPrefab(GameObject bg, VocalGender gender,
            Action<BundleBackgroundManager> callback = null)
        {
            if (IsGameplaySceneGone)
            {
                return false;
            }

            ShowVenue();

            var renderers = bg.GetComponentsInChildren<Renderer>(true);

            var textureManager = GetComponent<TextureManager>();
            var songBackground = GameManager.Song.LoadBackground(SettingsManager.Settings.CensorMatureContent.Value);

            foreach (var renderer in renderers)
            {
                foreach (var material in renderer.sharedMaterials)
                {
                    textureManager.ProcessMaterial(material, songBackground?.Type);
                }
            }

            var bgInstance = Instantiate(bg);
            SceneManager.MoveGameObjectToScene(bgInstance, gameObject.scene);
            var bundleBackgroundManager = bgInstance.GetComponent<BundleBackgroundManager>();

            callback?.Invoke(bundleBackgroundManager);

            bundleBackgroundManager.SetupVenueCamera(bgInstance);
            bundleBackgroundManager.LimitVenueLights(bgInstance);

            _bundleBackgroundManager = bundleBackgroundManager;
            _customInstrumentResolver = new CustomInstrumentResolver(
                bundleBackgroundManager.InstrumentBundles,
                bundleBackgroundManager.ShaderBundles,
                _handles);

            // Position venue as close to origin as conveniently possible
            SetYargroundOrigin(bgInstance);

            // Destroy default camera (venue has its own)
            Destroy(_videoPlayer.targetCamera.gameObject);

            if (textureManager.VideoTexFound())
            {
                SetUpVideoTexture(songBackground);
            }

            var hint = GameManager.Song.VocalCharacterHint;
            var customSlots = await LoadCharacters(bgInstance, hint, gender);
            _charactersReady = true;

            // Initialize CharacterManager, if it exists (must happen after every slot has been swapped)
            var characterManager = bgInstance.GetComponentInChildren<CharacterManager>();
            if (characterManager != null)
            {
                characterManager.Initialize(customSlots);
            }

            return true;
        }

        // Loads all audio assets from the given locations
        private static async UniTask LoadCustomAudioAssetsAddressable(string baseKey)
        {
            if (!SettingsManager.Settings.UseVenueSfx.Value)
            {
                return;
            }

            var locations = Addressables.ResourceLocators;

            var sfxAssets = new Dictionary<string, byte[]>();
            foreach (var location in locations)
            {
                foreach (var key in location.Keys)
                {
                    if (key is not string k)
                    {
                        continue;
                    }

                    // Check if location.PrimaryKey ends with anything in BackgroundHelper.AUDIO_FILE_EXTENSIONS
                    if (k.StartsWith(baseKey)
                        && BackgroundHelper.AUDIO_FILE_EXTENSIONS
                            .Any(s => k.EndsWith(s + ".bytes", StringComparison.OrdinalIgnoreCase)))
                    {
                        var asset = await Addressables.LoadAssetAsync<TextAsset>(k);
                        var sampleName = Path.GetFileNameWithoutExtension(k);
                        sfxAssets.Add(sampleName, asset.bytes);
                        // This should be fine since we are holding on to the venue asset itself so we shouldn't
                        // be unloading and reloading the underlying AssetBundle repeatedly
                        Addressables.Release(asset);
                    }
                }
            }

            if (sfxAssets.Count > 0)
            {
                CustomSFX.AddClips(sfxAssets);
            }
        }

        private static async UniTask LoadCustomAudioAssets(GameObject bg, AssetBundle bundle)
        {
            if (!SettingsManager.Settings.UseVenueSfx.Value)
            {
                return;
            }

            var customSfx = bg.GetComponentInChildren<CustomSFX>();
            if (customSfx != null)
            {
                var assetPaths = bundle.GetAllAssetNames();
                var sfxAssets = new Dictionary<string, byte[]>();
                foreach (var assetPath in assetPaths)
                {
                    if (!assetPath.Contains(BackgroundHelper.AUDIO_PATH.ToLowerInvariant()))
                    {
                        continue;
                    }

                    if (BackgroundHelper.AUDIO_FILE_EXTENSIONS.Any(s => assetPath.EndsWith(s + ".bytes", StringComparison.OrdinalIgnoreCase)))
                    {
                        var sampleName = Path.GetFileNameWithoutExtension(assetPath);
                        if (!sfxAssets.ContainsKey(assetPath))
                        {
                            var audioAsset = (TextAsset) await bundle.LoadAssetAsync<TextAsset>(assetPath);
                            sfxAssets.Add(sampleName, audioAsset.bytes);
                        }
                    }
                }

                if (sfxAssets.Count > 0)
                {
                    CustomSFX.AddClips(sfxAssets);
                }
            }
        }

        private void SetUpVideoTexture(BackgroundResult songBackGround)
        {
            var textureManager = GetComponent<TextureManager>();
            textureManager.CreateVideoTexture();
            if (songBackGround == null || songBackGround.Type == BackgroundType.Yarground)
            {
                return;
            }
            switch (songBackGround.Type)
            {
                case BackgroundType.Video:
                    //set venue source to song to enable video seeking/pausing features
                    _source = VenueSource.Song;
                    //set up videoPlayer to render to venue texture
                    _videoPlayer.targetTexture = textureManager.GetVideoTexture(0, 0);

                    LoadVideoBackground(songBackGround);
                    break;
                case BackgroundType.Image:
                    var songTex = songBackGround.Image.LoadTexture(false);
                    //render image background flipped to match video
                    Graphics.Blit(songTex, textureManager.GetVideoTexture(0, 0), new Vector2(1, -1), new Vector2(0, 1));
                    //clean up unused texture
                    Destroy(songTex);
                    return;
            }
        }

        private void ShowVenue()
        {
            _venueOutput.gameObject.SetActive(true);
            FadeInVenue().Forget();
        }

        private async UniTaskVoid FadeInVenue()
        {
            // Wait for the venue to be rendered, otherwise we will see a gray screen
            var token = this.GetCancellationTokenOnDestroy();
            await UniTask
                .WaitUntil(
                    () => VenueCameraRenderer.IsRendered && _charactersReady,
                    cancellationToken: token
                )
                .SuppressCancellationThrow();
            _venueFadeOverlay.CrossFadeAlpha(0f, FADE_DURATION, true);
        }

        private void LoadVideoBackground(BackgroundResult bg)
        {
            var textureManager = GetComponent<TextureManager>();

            var videoTexture = textureManager.GetVideoTexture(Screen.width, Screen.height);
            textureManager.CreateVideoTexture();
            _videoPlayer.targetTexture = videoTexture;

            if (bg.Stream is FileStream fs)
            {
                _videoPlayer.url = fs.Name;
            }
            else
            {
                // The video players only accept a path, so any other stream must be copied out in full
                var extension = bg.Stream is SngFileStream sngStream ? Path.GetExtension(sngStream.Name) : null;
                if (!TryCopyVideoToTempFile(bg.Stream, extension, out var path))
                {
                    return;
                }

                _videoPlayer.url = path;
            }

            _videoPlayer.playerEnabled = true;
            _video = new BackgroundVideoController(GameManager, _videoPlayer,
                followsSong: _source == VenueSource.Song,
                curtain: _type == BackgroundType.Video ? _venueFadeOverlay : null);
            _videoPlayer.prepareCompleted += OnVideoPrepared;
            _videoPlayer.Prepare();
            enabled = true;
        }

        private bool TryCopyVideoToTempFile(Stream source, string extension, out string path)
        {
            DeleteTempVideo();
            SweepStaleTempVideos();

            if (string.IsNullOrEmpty(extension))
            {
                extension = DEFAULT_TEMP_VIDEO_EXTENSION;
            }

            path = Path.Combine(Application.temporaryCachePath, TEMP_VIDEO_PREFIX + Guid.NewGuid().ToString("N") + extension);
            _tempVideoPath = path;
            try
            {
                using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                source.CopyTo(file, TEMP_VIDEO_COPY_BUFFER_SIZE);
                return true;
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to copy video background to a temporary file");
                DeleteTempVideo();
                path = null;
                return false;
            }
        }

        private void DeleteTempVideo()
        {
            if (_tempVideoPath == null)
            {
                return;
            }

            try
            {
                File.Delete(_tempVideoPath);
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, $"Failed to delete temporary video {_tempVideoPath}");
            }

            _tempVideoPath = null;
        }

        // Files left behind by a crash. The age check keeps this from deleting a video that another running
        // instance is still playing, since temporaryCachePath is shared between instances.
        private static void SweepStaleTempVideos()
        {
            if (_sweptStaleTempVideos)
            {
                return;
            }

            _sweptStaleTempVideos = true;
            try
            {
                var cutoff = DateTime.UtcNow - STALE_TEMP_VIDEO_AGE;
                foreach (var file in Directory.EnumerateFiles(Application.temporaryCachePath, TEMP_VIDEO_PREFIX + "*"))
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff)
                    {
                        File.Delete(file);
                    }
                }
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, "Failed to clean up stale temporary videos");
            }
        }

        private void Update()
        {
            _video?.Update();
        }

        // Binds the video once it is prepared; BackgroundVideoController's own handler, subscribed
        // first, has already positioned and paused it.
        private void OnVideoPrepared(YargVideoPlayer player)
        {
            GetComponent<TextureManager>().SetVideoTexture(_videoPlayer.targetTexture);
            if (_type == BackgroundType.Video)
            {
                // Bound and live, but behind the curtain until the controller reveals it.
                _venueOutput.texture = _videoPlayer.targetTexture;
                _venueOutput.gameObject.SetActive(true);
            }
        }

        public void SetTime(double songTime, bool waitForSeek = true)
        {
            if (_type == BackgroundType.Video)
                _video?.SetTime(songTime, waitForSeek);
        }

        public void SetSpeed(float speed)
        {
            if (_type == BackgroundType.Video)
                _video?.SetSpeed(speed);
        }

        /// <inheritdoc cref="BackgroundVideoController.SetPaused"/>
        public void SetPaused(bool paused, double? parkAtPlaybackTime = null)
        {
            _video?.SetPaused(paused, parkAtPlaybackTime);

            // The venue is dealt with in the GameManager via Time.timeScale
        }

        /// <summary>
        /// Re-aligns the video on the first frame the song runs after a rewinding resume.
        /// </summary>
        public void ResyncVideoWhenSongResumes()
        {
            _video?.ResyncWhenSongResumes();
        }

        private async UniTask<GameObject> GetAddressableCharacter(string hint)
        {
            if (string.IsNullOrWhiteSpace(hint))
            {
                return null;
            }

            const string typeLabel = "character";

            var keys = new[] {typeLabel, hint};

            var validator = Addressables.LoadResourceLocationsAsync(keys, Addressables.MergeMode.Intersection);
            var characterKeys = await validator.Task;

            if (validator.Status == AsyncOperationStatus.Succeeded && characterKeys.Count > 0)
            {
                var filteredKeys = RemoveHiddenCharacters(characterKeys);

                if (filteredKeys.Count == 0)
                {
                    Addressables.Release(validator);
                    return null;
                }

                Addressables.Release(validator);

                var handle = Addressables.LoadAssetAsync<GameObject>(hint);
                _handles.Add(handle);
                return await handle.Task;
            }

            return null;
        }

        private async UniTask<(GameObject Prefab, CustomCharacterInfo? Info)> GetAddressableCharacter(
            VocalGender gender)
        {
            const string typeLabel = "character";
            var genderString = gender switch
            {
                VocalGender.Male => "male",
                VocalGender.Female => "female",
                VocalGender.Nonbinary => "nonbinary",
                VocalGender.Other => "other",
                _ => null
            };

            // Unspecified gender means we should fall back to defaults
            if (genderString == null)
            {
                return (null, null);
            }

            var labelGroup = new List<string>() { typeLabel };
            labelGroup.Add(genderString);

            var locationHandle = Addressables.LoadResourceLocationsAsync(labelGroup, Addressables.MergeMode.Intersection);
            var characterKeys = await locationHandle.Task;

            // Either no character of this gender exists or the user hid every one of them
            var filteredKeys = RemoveHiddenCharacters(characterKeys);
            if (filteredKeys.Count == 0)
            {
                if (characterKeys.Count > 0)
                {
                    YargLogger.LogDebug("No addressable characters with the specified gender exist!");
                }

                Addressables.Release(locationHandle);
                return (null, null);
            }

            var location = filteredKeys[Random.Range(0, filteredKeys.Count)];
            var key = location.PrimaryKey;
            Addressables.Release(locationHandle);

            var handle = Addressables.LoadAssetAsync<GameObject>(key);
            _handles.Add(handle);
            var character = await handle.Task;

            return (character, new CustomCharacterInfo
            {
                Source = CustomCharacterSource.Addressable,
                Identifier = key,
            });
        }

        private static List<IResourceLocation> RemoveHiddenCharacters(IList<IResourceLocation> locations)
        {
            var filteredLocations = locations.ToList();
            for (var i = 0; i < filteredLocations.Count; i++)
            {
                var characterInfo = new CustomCharacterInfo
                {
                    Identifier = filteredLocations[i].PrimaryKey,
                    Source = CustomCharacterSource.Addressable
                };

                if (SettingsManager.Settings.HiddenCharacters.Contains(characterInfo))
                {
                    filteredLocations.RemoveAt(i);
                    i--;
                }
            }

            return filteredLocations;
        }

        private GameObject GetCustomCharacterFromBundle(string characterPath,
            Dictionary<string, GameObject> bundlePrefabCache)
        {
            if (_bundleBackgroundManager == null)
            {
                return null;
            }

            var result = CharacterPrefabLoader.Load(characterPath,
                _bundleBackgroundManager.CharacterBundles, bundlePrefabCache);

            if (result.Error != null && !string.IsNullOrEmpty(characterPath))
            {
                YargLogger.LogWarning(result.Error);
            }

            return result.Prefab;
        }

        private CustomCharacterInfo? GetReplayCharacter(VenueCharacter.CharacterType slotType)
        {
            var player = ProfileCustomization.GetPlayerForSlot(GameManager.YargPlayers, slotType);

            // A replay pins the character that was actually used when it was recorded
            return player is { IsReplay: true }
                ? ProfileCustomization.GetUsedCharacter(player.Profile)
                : null;
        }

        private static CustomCharacterInfo? GetGlobalCharacter(VenueCharacter.CharacterType slotType)
        {
            return SettingsManager.Settings.CustomCharacters.TryGetValue(slotType, out var info) &&
                info.Source != CustomCharacterSource.None
                    ? info
                    : null;
        }

        private async UniTask<GameObject> GetCharacterPrefab(CustomCharacterInfo characterInfo,
            Dictionary<string, GameObject> bundlePrefabCache)
        {
            if (characterInfo.Source == CustomCharacterSource.File)
            {
                return GetCustomCharacterFromBundle(characterInfo.Identifier, bundlePrefabCache);
            }

            if (characterInfo.Source == CustomCharacterSource.Addressable)
            {
                return await GetAddressableCharacter(characterInfo.Identifier);
            }

            return null;
        }

        /// <summary>
        /// Replaces the venue's characters with custom characters where a slot resolves to one.
        /// </summary>
        /// <returns>The set of slots that were replaced.</returns>
        private async UniTask<HashSet<VenueCharacter.CharacterType>> LoadCharacters(GameObject venueRoot,
            string vocalHint, VocalGender vocalGender)
        {
            // Don't let a previous song's character or instrument leak into this song's replay
            ResetUsedCharacters();
            ResetUsedInstruments();

            var customSlots = new HashSet<VenueCharacter.CharacterType>();
            var bundlePrefabCache = new Dictionary<string, GameObject>();

            // Snapshot before we start mutating the hierarchy
            var slots = venueRoot.GetComponentsInChildren<VenueCharacter>(false).ToList();
            var handledTypes = new HashSet<VenueCharacter.CharacterType>();

            foreach (var slot in slots)
            {
                var slotType = slot.Type;

                if (!handledTypes.Add(slotType))
                {
                    continue;
                }

                var (characterPrefab, characterInfo) = await ResolveCharacter(slotType, vocalHint, vocalGender,
                    bundlePrefabCache);

                // Nothing to replace with
                if (characterPrefab == null)
                {
                    continue;
                }

                var prefabCharacter = CharacterAssembler.FindCharacter(characterPrefab);
                var (instrumentPrefab, instrumentInfo) = await ResolveInstrument(slotType, prefabCharacter);

                var newCharacter = LoadCharacterForSlot(venueRoot, slot, characterPrefab, instrumentPrefab);
                if (newCharacter == null)
                {
                    continue;
                }

                customSlots.Add(slotType);

                if (characterInfo != null)
                {
                    RecordUsedCharacter(slotType, characterInfo);
                }

                // Only a custom instrument that actually mounted belongs in the replay record
                if (instrumentInfo != null &&
                    newCharacter.GetComponentsInChildren<InstrumentAnchors>(true).Length > 0)
                {
                    RecordUsedInstrument(slotType, instrumentInfo.Value);
                }
            }

            return customSlots;
        }

        /// <summary>
        /// The instrument a slot should mount: the custom one that applies, else the remote default, else the shipped
        /// Resources prefab (null, which makes the assembler load it itself).
        /// </summary>
        private async UniTask<(GameObject Prefab, CustomInstrumentInfo? Info)> ResolveInstrument(
            VenueCharacter.CharacterType slotType, VenueCharacter characterPrefab)
        {
            if (slotType is not (VenueCharacter.CharacterType.Guitar or VenueCharacter.CharacterType.Bass
                or VenueCharacter.CharacterType.Vocals))
            {
                return (null, null);
            }

            // A custom-animated character keeps its own clips and never mounts an instrument
            if (characterPrefab is VRMCharacter { UseCustomAnimations: true } vrm && vrm.Type == slotType)
            {
                return (null, null);
            }

            if (_customInstrumentResolver != null &&
                await _customInstrumentResolver.ResolveAsync(slotType, characterPrefab) is { } resolution)
            {
                return (resolution.Prefab, resolution.Info);
            }

            return (await GetDefaultInstrumentPrefabAsync(slotType), null);
        }

        /// <summary>
        /// The instrument a slot falls back to when nothing custom applies: the remote default first, then the shipped
        /// Resources prefab.
        /// </summary>
        private async UniTask<GameObject> GetDefaultInstrumentPrefabAsync(VenueCharacter.CharacterType role)
        {
            var remote = await InstrumentRegistry.GetRemoteDefaultPrefabAsync(role, _handles);
            return remote != null ? remote : InstrumentRegistry.GetShippedDefaultPrefab(role);
        }

        private VenueCharacter LoadCharacterForSlot(GameObject venueRoot, VenueCharacter existingSlot,
            GameObject characterPrefab, GameObject instrumentPrefab)
        {
            var newCharacter = CharacterAssembler.Assemble(characterPrefab, existingSlot, instrumentPrefab);
            if (newCharacter == null)
            {
                return null;
            }

            ReplaceReferences(venueRoot, existingSlot.gameObject, newCharacter.gameObject);
            FixGuitarCloseupCameras(venueRoot, newCharacter);
            existingSlot.gameObject.SetActive(false);
            Destroy(existingSlot.gameObject);

            return newCharacter;
        }

        private async UniTask<(GameObject Prefab, CustomCharacterInfo? Info)> ResolveCharacter(
            VenueCharacter.CharacterType slotType, string vocalHint, VocalGender vocalGender,
            Dictionary<string, GameObject> bundlePrefabCache)
        {
            if (GetReplayCharacter(slotType) is { } replayCharacter)
            {
                var replayPrefab = await GetCharacterPrefab(replayCharacter, bundlePrefabCache);
                if (replayPrefab != null)
                {
                    return (replayPrefab, replayCharacter);
                }

                // An unresolvable pin falls back to the normal chain
                YargLogger.LogWarning($"Replay character {replayCharacter.Identifier} is unavailable; falling back");
            }

            if (slotType == VenueCharacter.CharacterType.Vocals)
            {
                var hintPrefab = await GetAddressableCharacter(vocalHint);
                if (hintPrefab != null)
                {
                    return (hintPrefab, new CustomCharacterInfo
                    {
                        Source = CustomCharacterSource.Addressable,
                        Identifier = vocalHint,
                    });
                }
            }

            if ((ProfileCustomization.GetCharacterForSlot(GameManager.YargPlayers, slotType)
                    ?? GetGlobalCharacter(slotType)) is { } characterInfo)
            {
                var characterPrefab = await GetCharacterPrefab(characterInfo, bundlePrefabCache);
                if (characterPrefab != null)
                {
                    return (characterPrefab, characterInfo);
                }
            }

            // Only a singer has a gender to fall back to
            return slotType == VenueCharacter.CharacterType.Vocals
                ? await GetAddressableCharacter(vocalGender)
                : (null, null);
        }

        private void ResetUsedInstruments()
        {
            foreach (var player in GameManager.YargPlayers)
            {
                if (player.IsReplay)
                {
                    continue;
                }

                ProfileCustomization.SetUsedInstrument(player.Profile, null);
            }
        }

        private void ResetUsedCharacters()
        {
            foreach (var player in GameManager.YargPlayers)
            {
                if (player.IsReplay)
                {
                    continue;
                }

                ProfileCustomization.SetUsedCharacter(player.Profile, null);
            }
        }

        private void RecordUsedCharacter(VenueCharacter.CharacterType slotType,
            CustomCharacterInfo? characterInfo)
        {
            foreach (var player in ProfileCustomization.GetAssignablePlayers(GameManager.YargPlayers))
            {
                if (player.IsReplay)
                {
                    continue;
                }

                if (ProfileCustomization.GetSlotForInstrument(player.Profile.CurrentInstrument) == slotType)
                {
                    ProfileCustomization.SetUsedCharacter(player.Profile, characterInfo);
                }
            }
        }

        private void RecordUsedInstrument(VenueCharacter.CharacterType slotType, CustomInstrumentInfo instrumentInfo)
        {
            foreach (var player in ProfileCustomization.GetAssignablePlayers(GameManager.YargPlayers))
            {
                if (player.IsReplay)
                {
                    continue;
                }

                if (ProfileCustomization.GetSlotForInstrument(player.Profile.CurrentInstrument) == slotType)
                {
                    ProfileCustomization.SetUsedInstrument(player.Profile, instrumentInfo);
                }
            }
        }

#pragma warning disable CS1998 // Async method lacks 'await' operators and will run synchronously

        // It would be better if we could replace all references, but I'm not sure how to do that, so I'm fixing up the ones I know how to do
        public void ReplaceReferences(GameObject venueRoot, GameObject oldObject, GameObject newObject)
        {
            Transform hips = null;
            Transform head = null;
            var humanoid = newObject.GetComponent<Humanoid>();
            if (humanoid != null)
            {
                hips = humanoid.Hips;
                head = humanoid.Head;
            }

            // Find references to oldObject.transform anywhere in venueRoot..for now we'll just deal with Cinemachine and Lights having lookat/follow properties
            var lookAts = venueRoot.GetComponentsInChildren<LookAtConstraint>(true);
            var sources = new List<ConstraintSource>();
            foreach (var lookat in lookAts)
            {
                sources.Clear();
                lookat.GetSources(sources);

                for (int i = 0; i < sources.Count; i++)
                {
                    var s = sources[i];
                    if (s.sourceTransform != null && s.sourceTransform.IsChildOf(oldObject.transform))
                    {
                        if (head != null && (s.sourceTransform.gameObject.name.Contains("Head") ||
                            s.sourceTransform.gameObject.name.Contains("Face")))
                        {
                            s.sourceTransform = head;
                        }
                        else if (hips != null && s.sourceTransform.gameObject.name.Contains("Hips"))
                        {
                            s.sourceTransform = hips;
                        }
                        else
                        {
                            s.sourceTransform = newObject.transform;
                        }

                        sources[i] = s;
                    }
                }

                lookat.SetSources(sources);
            }

            var cinemachines = venueRoot.GetComponentsInChildren<CinemachineVirtualCamera>(true);
            foreach (var cinemachine in cinemachines)
            {
                // If we can easily determine face/hips, we use the corresponding transform on the VRM character, otherwise we default to hips if set, otherwise newObject.transform
                // We also use a heuristic based on the camera name so as to make certain existing venues not look stupid on the Vocals Closeup cam
                var follow = cinemachine.Follow;
                if (follow != null && follow.IsChildOf(oldObject.transform))
                {
                    if (head != null &&
                        (follow.gameObject.name.Contains("Face") ||
                         follow.gameObject.name.Contains("Head") ||
                         cinemachine.gameObject.name == "Vocals Closeup" ||
                         cinemachine.gameObject.name.EndsWith("Closeup Head")))
                    {
                        cinemachine.Follow = head;
                    }
                    else if (hips != null)
                    {
                        cinemachine.Follow = hips;
                    }
                    else
                    {
                        cinemachine.Follow = newObject.transform;
                    }
                }

                var lookAt = cinemachine.LookAt;
                if (lookAt != null && lookAt.IsChildOf(oldObject.transform))
                {
                    if (head != null && (lookAt.gameObject.name.Contains("Face") ||
                        lookAt.gameObject.name.Contains("Head") ||
                        cinemachine.gameObject.name == "Vocals Closeup" ||
                        cinemachine.gameObject.name.EndsWith("Closeup Head")))
                    {
                        cinemachine.LookAt = head;
                    }
                    else if (hips != null)
                    {
                        cinemachine.LookAt = hips;
                    }
                    else
                    {
                        cinemachine.LookAt = newObject.transform;
                    }
                }
            }
        }

        private static void FixGuitarCloseupCameras(GameObject venueRoot, VenueCharacter newCharacter)
        {
            if (newCharacter.Type is not VenueCharacter.CharacterType.Guitar and not VenueCharacter.CharacterType.Bass)
            {
                return;
            }

            var cinemachines = venueRoot.GetComponentsInChildren<CinemachineVirtualCamera>(true);
            var anchors = newCharacter.GetComponentInChildren<InstrumentAnchors>(true);
            if (anchors is not GuitarInstrumentAnchors guitarAnchors)
            {
                return;
            }

            var targetName = newCharacter.Type == VenueCharacter.CharacterType.Guitar
                ? "Guitar Closeup"
                : "Bass Closeup";

            foreach (var cinemachine in cinemachines)
            {
                if (cinemachine.gameObject.name != targetName)
                {
                    continue;
                }

                var follow = cinemachine.Follow;
                if (follow == null || !follow.IsChildOf(newCharacter.transform))
                {
                    continue;
                }

                var composer = cinemachine.GetCinemachineComponent<CinemachineComposer>();
                if (composer == null)
                {
                    continue;
                }

                var transposer = cinemachine.GetCinemachineComponent<CinemachineTransposer>();
                if (transposer == null)
                {
                    continue;
                }

                var (lookAtTarget, followTarget) =
                    guitarAnchors.GetCloseupCamTargets(newCharacter.RigController.LeftHandTarget,
                        newCharacter.RigController.LeftHandCalibration, newCharacter.Type);

                cinemachine.LookAt = lookAtTarget;
                //composer.m_TrackedObjectOffset = new Vector3(0.2f, -0.05f, 0.05f);
                composer.m_TrackedObjectOffset = Vector3.zero;

                cinemachine.Follow = followTarget;
                // transposer.m_FollowOffset = new Vector3(0.1f, 0.4f, zChange * 2.7f);
                transposer.m_FollowOffset = Vector3.zero;

                // Stupid workaround for old venues like Festival and Outdoor concert that use a normal Camera rather than cinemachine vcams
                var camera = cinemachine.GetComponent<Camera>();
                if (camera != null)
                {
                    // Set the projection FOV to 20
                    camera.fieldOfView = 20f;
                    // Set the cinemachine Lens Vertical FOV to 5
                    cinemachine.m_Lens.FieldOfView = 5f;
                    // These values were chosen at a crisp 3:21am
                }

                var parentConstraint = cinemachine.GetComponent<ParentConstraint>();
                var parentTransform = guitarAnchors.gameObject.GetComponentInParent<Transform>();
                if (parentConstraint != null && parentTransform != null)
                {
                    parentConstraint.SetSource(0, new ConstraintSource
                    {
                        sourceTransform = parentTransform,
                        weight = 1f
                    });
                }

                return;
            }
        }

        private void SetYargroundOrigin(GameObject venueRoot)
        {
            // Calculate bounds for everything in venueRoot
            venueRoot.transform.localPosition = Vector3.zero;
            var bounds = new Bounds(Vector3.zero, Vector3.one);
            var children = venueRoot.GetComponentsInChildren<Renderer>(true);
            foreach (var child in children)
            {
                bounds.Encapsulate(child.bounds);
            }

            var sizeX = bounds.size.x;
            var sizeZ = bounds.size.z;

            var offsetX = (sizeX * 0.5f) + YARGROUND_OFFSET;
            var offsetZ = (sizeZ * 0.5f) + YARGROUND_OFFSET;

            // New origin places maxZ and maxX at -50
            venueRoot.transform.position = new Vector3(-offsetX, 0, -offsetZ);
        }

        public void Dispose()
        {
            DeleteTempVideo();

            // In case this somehow doesn't happen in GameplayDestroy
            if (loadedAddressable)
            {
                foreach (var handle in _handles)
                {
                    Addressables.Release(handle);
                }
                loadedAddressable = false;
                _handles.Clear();
            }

#if UNITY_EDITOR
            if (_usingEditorVenue)
            {
                SceneManager.UnloadSceneAsync(_editorVenueScene);
            }
#endif
        }

        protected override void GameplayDestroy()
        {
            if (loadedAddressable)
            {
                foreach (var handle in _handles)
                {
                    Addressables.Release(handle);
                }
                loadedAddressable = false;
                _handles.Clear();
            }
        }

        ~BackgroundManager()
        {
            Dispose();
        }
    }
}
