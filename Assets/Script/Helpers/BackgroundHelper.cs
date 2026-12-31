using UnityEngine;
using YARG.Venue;
using YARG.Venue.Characters;
using YARG.Venue.Instruments;

#if UNITY_EDITOR || UNITY_STANDALONE_OSX
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using YARG.Core.Logging;
using System.Collections.Generic;
#endif

#if UNITY_EDITOR
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using System.Security.Cryptography;
using System.Text;
using UnityEditor.Animations;
using YARG.Core.Song;
#endif

namespace YARG.Helpers
{
    public static class BackgroundHelper
    {
        // DO NOT CHANGE THIS! It will break existing venues
        public const string BACKGROUND_PREFAB_PATH = "Assets/_Background.prefab";
        public const string GENERIC_PREFAB_PATH = "Assets/_Bundled.prefab";
        public const string CHARACTER_PREFAB_PATH = "Assets/_Character.prefab";
        public const string INSTRUMENT_PREFAB_PATH = "Assets/_Instrument.prefab";
        public const string BACKGROUND_SHADER_BUNDLE_NAME = "_metal_shaders.bytes";
        public const string CHARACTER_SHADER_BUNDLE_NAME = "_character_metal_shaders.bytes";
        public const string BACKGOUND_OSX_MATERIAL_PREFIX = "_metal_";
        public const string BUNDLE_OSX_SUFFIX = "_metal.bytes";
        public const string AUDIO_PATH = "__YARG_AudioBundle";
        private const string METAL_BUNDLE_NAME_PREFIX = "_yarg_metal_";
        public static readonly string[] AUDIO_FILE_EXTENSIONS =
        {
            ".ogg", ".mogg", ".wav", ".mp3", ".aiff", ".opus",
        };

        public static AssetBundle LoadMetalShaders(AssetBundle bundle, GameObject bg, ExportType type)
        {
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
            AssetBundle shaderBundle = null;
            var renderers = bg.GetComponentsInChildren<Renderer>(true);
            var metalShaders = new Dictionary<string, Shader>();

            var shaderBundleName = type switch
            {
                ExportType.Character  => "Assets/" + BackgroundHelper.CHARACTER_SHADER_BUNDLE_NAME,
                ExportType.Background => "Assets/" + BackgroundHelper.BACKGROUND_SHADER_BUNDLE_NAME,
                ExportType.Generic    => bundle.name + BackgroundHelper.BUNDLE_OSX_SUFFIX,
                ExportType.Instrument => bundle.name + BackgroundHelper.BUNDLE_OSX_SUFFIX,
                _                     => throw new ArgumentOutOfRangeException(nameof(type), type, null)
            };

            var shaderBundleData = (TextAsset) bundle.LoadAsset<TextAsset>(
                shaderBundleName
            );

            if (shaderBundleData == null)
            {
                shaderBundleData = (TextAsset) bundle.LoadAsset<TextAsset>(
                    bundle.name + BackgroundHelper.BUNDLE_OSX_SUFFIX
                );
            }

            try
            {
                if (shaderBundleData != null && shaderBundleData.bytes.Length > 0)
                {
                    YargLogger.LogInfo("Loading Metal shader bundle");
                    shaderBundle = AssetBundle.LoadFromMemory(shaderBundleData.bytes);
                    if (shaderBundle != null)
                    {
                        var allAssets = shaderBundle.LoadAllAssets<Shader>();
                        foreach (var shader in allAssets)
                        {
                            if (!metalShaders.TryAdd(shader.name, shader))
                            {
                                YargLogger.LogFormatWarning("Duplicate metal shader: {0}", shader.name);
                            }
                        }
                    }
                    else
                    {
                        YargLogger.LogWarning("Failed to load Metal shader bundle");
                    }
                }
                else
                {
                    YargLogger.LogInfo("Did not find Metal shader bundle");
                }

                // Yarground comes with shaders for dx11/dx12/glcore/vulkan
                // Metal shaders used on OSX come in this separate bundle
                // Update our renderers to use them

                foreach (var renderer in renderers)
                {
                    foreach (var material in renderer.sharedMaterials)
                    {
                        if (material == null || material.shader == null)
                        {
                            continue;
                        }

                        var shaderName = material.shader.name;
                        if (metalShaders.TryGetValue(shaderName, out var shader))
                        {
                            YargLogger.LogFormatDebug("Found bundled shader {0}", shaderName);
                            // We found shader from Yarground
                            material.shader = shader;
                        }
                        else
                        {
                            YargLogger.LogFormatWarning("Did not find bundled shader {0}", shaderName);
                            // Fallback to try to find among builtin shaders
                            material.shader = Shader.Find(shaderName);
                        }
                    }
                }
            }
            finally
            {
                // Unload the container while keeping loaded Shader instances alive so shared cached Metal bundles
                // never collide in Unity's loaded-bundle registry or get unloaded from under another consumer.
                if (shaderBundle != null)
                {
                    shaderBundle.Unload(false);
                }
            }

            return null;
#else
            // Fallback if we're not running on OSX
            return null;
#endif
        }

        public enum ExportType
        {
            Character,
            Instrument,
            Background,
            Generic
        }



#if UNITY_EDITOR
        // Code to export a background from the editor.

        private const string METAL_CACHE_DIR = "Library/YargMetalShaderCache";
        private const string MAIN_CACHE_DIR = "Library/YargMainBundleCache";

        private sealed class ContentExportContext
        {
            public byte[] MetadataJson;
            public byte[] PreviewBytes;

            /// <summary>
            /// Set only when the packaged root was promoted out of a wrapper, which loses its ancestor scale.
            /// </summary>
            public Vector3? RootLocalScale;
        }

        /// <summary>
        /// Builds the internal AssetBundle name for a content package. Unity keys its loaded-bundle registry on the
        /// baked name, so two exports that share a destination filename would collide; a fresh GUID keeps them apart
        /// while the sanitized stem stays readable in logs.
        /// </summary>
        private static string MakeBundleName(string stem)
        {
            var builder = new StringBuilder(stem?.Length ?? 0);

            foreach (char c in stem ?? string.Empty)
            {
                char lower = char.ToLowerInvariant(c);
                builder.Append(lower is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' ? lower : '_');
            }

            return builder.Append('_').Append(Guid.NewGuid().ToString("N").Substring(0, 8)).ToString();
        }

        /// <summary>
        /// Computes a deterministic MD5 key from all referenced shaders (name + asset dependency hash) and all unique
        /// (shader name, sorted keyword set) pairs across materials so unchanged shader variants can reuse the cached
        /// macOS Metal bundle.
        /// </summary>
        private static string ComputeShaderCacheKey(IEnumerable<Shader> shaders, IEnumerable<Material> materials)
        {
            var sb = new StringBuilder();
            sb.Append("U|").Append(Application.unityVersion).Append('\n');

            var uniqueShaders = shaders
                .Concat(materials.Where(m => m != null).Select(m => m.shader))
                .Where(s => s != null)
                .Distinct()
                .Select(s =>
                {
                    string shaderPath = AssetDatabase.GetAssetPath(s) ?? string.Empty;
                    Hash128 depHash = string.IsNullOrEmpty(shaderPath)
                        ? default
                        : AssetDatabase.GetAssetDependencyHash(shaderPath);
                    return (Name: s.name, Path: shaderPath, DepHash: depHash.ToString());
                })
                .OrderBy(entry => entry.Name, StringComparer.Ordinal)
                .ThenBy(entry => entry.Path, StringComparer.Ordinal);

            foreach (var entry in uniqueShaders)
            {
                sb.Append("S|")
                    .Append(entry.Name)
                    .Append('|')
                    .Append(entry.Path)
                    .Append('|')
                    .Append(entry.DepHash)
                    .Append('\n');
            }

            var keywordSets = materials
                .Where(m => m != null && m.shader != null)
                .Select(m =>
                {
                    var sortedKeywords = m.shaderKeywords
                        .Where(k => !string.IsNullOrEmpty(k))
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(k => k, StringComparer.Ordinal);
                    return $"{m.shader.name}|{m.enableInstancing}|{(int) m.globalIlluminationFlags}|{string.Join(",", sortedKeywords)}";
                })
                .Distinct(StringComparer.Ordinal)
                .OrderBy(entry => entry, StringComparer.Ordinal);

            foreach (var set in keywordSets)
            {
                sb.Append("K|").Append(set).Append('\n');
            }

            using var md5 = MD5.Create();
            byte[] hashBytes = md5.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()));
            return BitConverter.ToString(hashBytes).Replace("-", string.Empty).ToLowerInvariant();
        }

        private static void CleanupManifest(string cacheDir, string lowerBundleName)
        {
            string manifestPath = Path.Combine(cacheDir, lowerBundleName + ".manifest");
            if (File.Exists(manifestPath))
            {
                File.Delete(manifestPath);
            }
        }

        /// <summary>
        /// Resolves the object a character export packages. A candidate whose root carries a
        /// <see cref="VenueCharacter"/> is used as-is; otherwise its single <see cref="VenueCharacter"/> child is
        /// promoted. The result is always part of a saved prefab asset.
        /// </summary>
        public static bool TryResolveCharacterRoot(GameObject candidate, out GameObject characterRoot, out string error)
        {
            return TryResolveContentRoot<VenueCharacter>(candidate, "character", out characterRoot, out error);
        }

        /// <summary>
        /// Resolves and validates the object an instrument export packages. A candidate whose root carries
        /// <see cref="InstrumentAnchors"/> is used as-is; otherwise its single <see cref="InstrumentAnchors"/> child is
        /// promoted. The result is always part of a saved prefab asset, and its anchors are validated with the same
        /// rules the runtime applies.
        /// </summary>
        public static bool TryResolveInstrumentRoot(GameObject candidate, out GameObject instrumentRoot,
            out string error)
        {
            if (!TryResolveContentRoot<InstrumentAnchors>(candidate, "instrument", out instrumentRoot, out error))
            {
                return false;
            }

            var anchors = instrumentRoot.GetComponent<InstrumentAnchors>();
            if (!InstrumentAnchorValidation.TryValidate(instrumentRoot, anchors.Role, out error))
            {
                error = "'" + instrumentRoot.name + "' cannot be exported: " + error;
                return false;
            }

            return true;
        }

        /// <summary>
        /// Resolves the object a background export packages. A venue root is usually a scene object, so unlike a
        /// character this does not require a prefab asset.
        /// </summary>
        public static bool TryResolveBackgroundRoot(GameObject candidate, out GameObject venueRoot, out string error)
        {
            venueRoot = null;
            error = null;

            if (candidate == null)
            {
                error = "No venue object was supplied.";
                return false;
            }

            if (candidate.GetComponent<BundleBackgroundManager>() != null)
            {
                venueRoot = candidate;
                return true;
            }

            var onChildren = candidate.GetComponentsInChildren<BundleBackgroundManager>(true);
            if (onChildren.Length == 0)
            {
                error = "'" + candidate.name + "' has no " + nameof(BundleBackgroundManager) + " component.";
                return false;
            }

            if (onChildren.Length > 1)
            {
                error = "'" + candidate.name + "' contains more than one " + nameof(BundleBackgroundManager) +
                    "; export one venue at a time.";
                return false;
            }

            venueRoot = onChildren[0].gameObject;
            return true;
        }

        private static bool TryResolveContentRoot<T>(GameObject candidate, string what, out GameObject root,
            out string error)
            where T : Component
        {
            root = null;
            error = null;

            if (candidate == null)
            {
                error = "No " + what + " prefab was supplied.";
                return false;
            }

            if (!TryResolvePrefabAsset(candidate, out var prefab, out error))
            {
                return false;
            }

            if (prefab.GetComponent<T>() != null)
            {
                root = prefab;
            }
            else
            {
                var onChildren = prefab.GetComponentsInChildren<T>(true);
                if (onChildren.Length == 0)
                {
                    error = "'" + prefab.name + "' has no " + typeof(T).Name + " component.";
                    return false;
                }

                if (onChildren.Length > 1)
                {
                    error = "'" + prefab.name + "' contains more than one " + what + "; export one at a time.";
                    return false;
                }

                root = onChildren[0].gameObject;
            }

            Vector3 lossyScale = root.transform.lossyScale;
            if (!Mathf.Approximately(lossyScale.x, lossyScale.y) ||
                !Mathf.Approximately(lossyScale.x, lossyScale.z))
            {
                error = "'" + root.name + "' has a non-uniform lossy scale (" +
                    lossyScale.x.ToString("0.###") + ", " + lossyScale.y.ToString("0.###") + ", " +
                    lossyScale.z.ToString("0.###") + "); fix the parent scale before exporting.";
                return false;
            }

            return true;
        }

        private static bool TryResolvePrefabAsset(GameObject candidate, out GameObject prefab, out string error)
        {
            prefab = null;
            error = null;

            if (AssetDatabase.Contains(candidate))
            {
                prefab = candidate;
            }
            else
            {
                string prefabPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(candidate);
                if (string.IsNullOrEmpty(prefabPath))
                {
                    prefabPath = AssetDatabase.GetAssetPath(candidate);
                }

                if (string.IsNullOrEmpty(prefabPath))
                {
                    error = "'" + candidate.name + "' is not part of a prefab asset; save it as a prefab first.";
                    return false;
                }

                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null)
                {
                    error = "Could not load the prefab asset at '" + prefabPath + "'.";
                    return false;
                }
            }

            string assetPath = AssetDatabase.GetAssetPath(prefab);
            if (string.IsNullOrEmpty(assetPath) ||
                !assetPath.EndsWith(".prefab", StringComparison.OrdinalIgnoreCase))
            {
                error = "'" + prefab.name + "' is not a prefab asset.";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Validates a character prefab and exports it as a .yargchar container. <paramref name="legacyRawBundle"/> writes
        /// the bare AssetBundle an older YARG exported instead, which drops the metadata.
        /// </summary>
        public static void ExportCharacter(GameObject root, string path, string name, string author, string description,
            bool legacyRawBundle, bool currentPlatformOnly = false)
        {
            if (!TryResolveCharacterRoot(root, out var characterRoot, out var error))
            {
                EditorUtility.DisplayDialog("Export Unsuccessful", error, "OK");
                return;
            }

            if (legacyRawBundle)
            {
                Export(characterRoot, ExportType.Character, Array.Empty<string>(), path, null, currentPlatformOnly);
                return;
            }

            var character = characterRoot.GetComponent<VenueCharacter>();

            // Only a custom-animated character is tied to a slot, so only it declares a type. A gender of Unspecified
            // means "no preference" and is left out rather than written as a value.
            string json = JsonConvert.SerializeObject(new
            {
                format = 1,
                name = name ?? string.Empty,
                author = author ?? string.Empty,
                description = description ?? string.Empty,
                type = character is VRMCharacter { UseCustomAnimations: true } ? character.Type.ToString() : null,
                gender = character.CharacterGender != VocalGender.Unspecified
                    ? character.CharacterGender.ToString()
                    : null
            }, new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore
            });

            var contentContext = new ContentExportContext
            {
                MetadataJson = new UTF8Encoding(false).GetBytes(json)
            };

            Export(characterRoot, ExportType.Character, Array.Empty<string>(), path, contentContext, currentPlatformOnly);
        }

        /// <summary>
        /// Validates an instrument prefab and exports it as a .yarginst container.
        /// </summary>
        public static void ExportInstrument(GameObject root, string path, string name, string author,
            string description, bool currentPlatformOnly = false)
        {
            if (!TryResolveInstrumentRoot(root, out var instrumentRoot, out var error))
            {
                EditorUtility.DisplayDialog("Export Unsuccessful", error, "OK");
                return;
            }

            var anchors = instrumentRoot.GetComponent<InstrumentAnchors>();

            // The container's JSON entry is read without loading the bundle, so the metadata lives here rather than in
            // the prefab. Keys are the documented lowercase wire format.
            string json = JsonConvert.SerializeObject(new
            {
                format = 1,
                name = name ?? string.Empty,
                author = author ?? string.Empty,
                description = description ?? string.Empty,
                role = anchors.Role.ToString()
            });

            var contentContext = new ContentExportContext
            {
                MetadataJson = new UTF8Encoding(false).GetBytes(json),
                RootLocalScale = instrumentRoot.transform.lossyScale
            };

            Export(instrumentRoot, ExportType.Instrument, Array.Empty<string>(), path, contentContext, currentPlatformOnly);
        }

        public static void ExportBackground(GameObject root, string path, string name, string author,
            string description, byte[] previewBytes, bool legacyRawBundle, bool currentPlatformOnly = false)
        {
            if (!TryResolveBackgroundRoot(root, out var venueRoot, out var error))
            {
                EditorUtility.DisplayDialog("Export Unsuccessful", error, "OK");
                return;
            }

            if (legacyRawBundle)
            {
                Export(venueRoot, ExportType.Background, Array.Empty<string>(), path, null, currentPlatformOnly);
                return;
            }

            string json = JsonConvert.SerializeObject(new
            {
                format = 1,
                name = name ?? string.Empty,
                author = author ?? string.Empty,
                description = description ?? string.Empty
            }, new JsonSerializerSettings
            {
                NullValueHandling = NullValueHandling.Ignore
            });

            var contentContext = new ContentExportContext
            {
                MetadataJson = new UTF8Encoding(false).GetBytes(json),
                PreviewBytes = previewBytes is { Length: > 0 } ? previewBytes : null
            };

            Export(venueRoot, ExportType.Background, Array.Empty<string>(), path, contentContext, currentPlatformOnly);
        }

        public static void Export(GameObject root, BackgroundHelper.ExportType type, string[] additionalAssets)
        {
            string defaultName = type switch
            {
                BackgroundHelper.ExportType.Character  => "character",
                BackgroundHelper.ExportType.Instrument => "instrument",
                _                                      => "bg"
            };
            string extension = type switch
            {
                BackgroundHelper.ExportType.Character  => "yargchar",
                BackgroundHelper.ExportType.Instrument => "yarginst",
                _                                      => "yarground"
            };
            string title = type switch
            {
                BackgroundHelper.ExportType.Character  => "Export Character",
                BackgroundHelper.ExportType.Instrument => "Export Instrument",
                _                                      => "Export Background"
            };
            string path = EditorUtility.SaveFilePanel(title, string.Empty, defaultName, extension);
            Export(root, type, additionalAssets, path);
        }

        public static void Export(GameObject root, BackgroundHelper.ExportType type, string[] additionalAssets, string path)
        {
            Export(root, type, additionalAssets, path, null);
        }

        public static void Export(GameObject root, BackgroundHelper.ExportType type, string[] additionalAssets,
            string path, bool currentPlatformOnly)
        {
            Export(root, type, additionalAssets, path, null, currentPlatformOnly);
        }

        private static void Export(GameObject root, BackgroundHelper.ExportType type, string[] additionalAssets,
            string path, ContentExportContext contentContext, bool currentPlatformOnly = false)
        {
            GameObject clonedObject = null;
            List<string> materialClones = null;
            string metalBundleAssetPath = null;

            AssetDatabase.DisallowAutoRefresh();

            try
            {
                if (string.IsNullOrEmpty(path))
                {
                    return;
                }
                string fileName = Path.GetFileName(path);

                // First we'll collect all shaders and build (or reuse a cached) separate bundle out of them
                // for Mac as no other build target will include Metal shaders
                // And we want our background to work everywhere

                var dependencies = EditorUtility.CollectDependencies(new[] { root });
                var materials = dependencies.OfType<Material>().ToArray();
                var shaders = dependencies.OfType<Shader>().ToArray();

                // Characters and instruments must not collide in Unity's loaded-bundle registry when two exports
                // share a destination filename; backgrounds and generic bundles keep the filename for compatibility.
                bool uniqueBundleName = type is ExportType.Character or ExportType.Instrument;
                var bundleName = uniqueBundleName ? MakeBundleName(Path.GetFileNameWithoutExtension(path)) : fileName;
                var metalAssetBundleName = bundleName + BUNDLE_OSX_SUFFIX;
                bool buildMetalBundle = !currentPlatformOnly ||
                    EditorUserBuildSettings.activeBuildTarget == BuildTarget.StandaloneOSX;

                if (buildMetalBundle)
                {
                    metalBundleAssetPath = "Assets/" + metalAssetBundleName;
                    Directory.CreateDirectory(METAL_CACHE_DIR);
                    string shaderCacheKey = ComputeShaderCacheKey(shaders, materials);
                    string cachedMetalBundlePath = Path.Combine(METAL_CACHE_DIR, shaderCacheKey + ".bytes");

                    if (!File.Exists(cachedMetalBundlePath))
                    {
                        // We use materials as "anchors" to make sure all required
                        // shader variants are included
                        materialClones = new List<string>(materials.Length);
                        for (int i = 0; i < materials.Length; i++)
                        {
                            var mat = materials[i];
                            // Create a clone
                            var matClone = new Material(mat);
                            // Avoid name collision
                            matClone.name = BACKGOUND_OSX_MATERIAL_PREFIX + i.ToString() + mat.name;
                            // Drop all textures to not double resulting yarground in size
                            if (matClone.mainTexture != null)
                            {
                                matClone.mainTexture = Texture2D.whiteTexture;
                            }
                            foreach (var id in matClone.GetTexturePropertyNameIDs())
                            {
                                if (matClone.GetTexture(id) != null)
                                {
                                    matClone.SetTexture(id, Texture2D.whiteTexture);
                                }
                            }
                            var assetPath = Path.Combine("Assets", matClone.name + ".mat");
                            AssetDatabase.CreateAsset(matClone, assetPath);
                            materialClones.Add(assetPath);
                        }

                        var shaderAssets = shaders
                            .Select(AssetDatabase.GetAssetPath)
                            .Where(p => !string.IsNullOrEmpty(p))
                            .Distinct();

                        string metalBuildDir = Path.Combine(METAL_CACHE_DIR, "BuildTemp");
                        Directory.CreateDirectory(metalBuildDir);
                        string cachedMetalBuildName = METAL_BUNDLE_NAME_PREFIX + shaderCacheKey;

                        var metalAssetBundleBuild = default(AssetBundleBuild);
                        metalAssetBundleBuild.assetBundleName = cachedMetalBuildName;
                        metalAssetBundleBuild.assetNames = materialClones.Concat(shaderAssets).ToArray();

                        BuildPipeline.BuildAssetBundles(metalBuildDir,
                            new[]
                            {
                                metalAssetBundleBuild
                            }, BuildAssetBundleOptions.ChunkBasedCompression,
                            BuildTarget.StandaloneOSX);

                        // Delete temporary material clones immediately after building
                        foreach (var assetPath in materialClones)
                        {
                            AssetDatabase.DeleteAsset(assetPath);
                        }
                        materialClones = null;

                        var builtMetalFile = Path.Combine(metalBuildDir, cachedMetalBuildName);
                        if (!File.Exists(builtMetalFile))
                        {
                            EditorUtility.DisplayDialog("Export Unsuccessful", "Failed to build MacOS Shader bundle. See console for more info.", "OK");
                            throw new FileNotFoundException("MacOS Shader bundle failed to build. <a href=\"https://wiki.yarg.in/wiki/Venue_Creation\">Please ensure you have the \"MacOS Build Support (Mono)\" module installed.</a>");
                        }

                        File.Move(builtMetalFile, cachedMetalBundlePath);
                        CleanupManifest(metalBuildDir, cachedMetalBuildName);
                    }

                    var targetAssetDiskPath = Path.Combine(Application.dataPath, metalAssetBundleName);
                    File.Copy(cachedMetalBundlePath, targetAssetDiskPath, true);
                    AssetDatabase.ImportAsset(metalBundleAssetPath);
                }

                clonedObject = UnityEngine.Object.Instantiate(root.gameObject);

                if (contentContext?.RootLocalScale is { } promotedScale)
                {
                    // A promoted child loses its ancestors, so bake its world scale into the packaged root. The mount
                    // pivots on MountPoint, so position and rotation need no adjustment.
                    clonedObject.transform.localScale = promotedScale;
                }

                var objectPath = type switch
                {
                    BackgroundHelper.ExportType.Character => CHARACTER_PREFAB_PATH,
                    BackgroundHelper.ExportType.Instrument => INSTRUMENT_PREFAB_PATH,
                    BackgroundHelper.ExportType.Background => BACKGROUND_PREFAB_PATH,
                    _ => GENERIC_PREFAB_PATH
                };

                var bundledAudioAssets = Array.Empty<string>();

                if (type == BackgroundHelper.ExportType.Background)
                {
                    bundledAudioAssets = BundleAudioAssets(root);
                }

                var assetPaths = new List<string>();

                if (buildMetalBundle)
                {
                    assetPaths.Add(metalBundleAssetPath);
                }
                assetPaths.Add(objectPath);
                assetPaths.AddRange(additionalAssets);
                assetPaths.AddRange(bundledAudioAssets);

                AssetBundleBuild assetBundleBuild = default;
                assetBundleBuild.assetBundleName = bundleName;
                assetBundleBuild.assetNames = assetPaths.ToArray();

                // We must examine anything that has the VenueCharacter component so we can deal with animations
                // properly. First we find them, then check for an AnimatorController and extract the layers and
                // animation states contained within. Then we assign them to a SerializedField on the VenueCharacter,
                // which will hopefully end up on the character when the AssetBundle is built.

                var characterComponents = clonedObject.GetComponentsInChildren<VenueCharacter>();

                foreach (var character in characterComponents)
                {
                    var animator = character.GetComponent<Animator>();
                    if (animator == null)
                    {
                        continue;
                    }

                    // This should work since we're in the editor
                    var controller = animator.runtimeAnimatorController as AnimatorController;
                    if (controller == null)
                    {
                        continue;
                    }

                    var layerStates = new AnimationDictionary();
                    foreach (var layer in controller.layers)
                    {
                        var layerName = layer.name;
                        foreach (var state in layer.stateMachine.states)
                        {
                            layerStates.Add(layerName, state.state.name);
                        }
                    }

                    character.LayerStates = layerStates;
                }

                PrefabUtility.SaveAsPrefabAsset(clonedObject.gameObject, objectPath);

                Directory.CreateDirectory(MAIN_CACHE_DIR);
                var mainBuildTarget = currentPlatformOnly
                    ? EditorUserBuildSettings.activeBuildTarget
                    : BuildTarget.StandaloneWindows;

                BuildPipeline.BuildAssetBundles(MAIN_CACHE_DIR,
                    new[]
                    {
                        assetBundleBuild
                    }, BuildAssetBundleOptions.ChunkBasedCompression,
                    mainBuildTarget);

                foreach (var asset in assetPaths)
                {
                    AssetDatabase.DeleteAsset(asset);
                }

                // Ownership is released to the finally block, which deletes these on every exit path
                materialClones = null;
                metalBundleAssetPath = null;

                // Unity seems to save the file in lower case, which is a problem on Linux, as file systems are case sensitive there
                var lowerBundleName = bundleName.ToLowerInvariant();
                var builtBundlePath = Path.Combine(MAIN_CACHE_DIR, lowerBundleName);

                if (contentContext != null)
                {
                    byte[] bundleBytes = File.ReadAllBytes(builtBundlePath);
                    File.Delete(builtBundlePath);
                    CleanupManifest(MAIN_CACHE_DIR, lowerBundleName);

                    var entries = new List<KeyValuePair<string, byte[]>>(3)
                    {
                        new(ContentPackageReader.TagJson, contentContext.MetadataJson),
                    };

                    if (contentContext.PreviewBytes != null)
                    {
                        // The venue format's preview entry, written literally to stay independent of its reader
                        entries.Add(new("PREV", contentContext.PreviewBytes));
                    }

                    // Last, so the loader can open the bundle by file offset instead of copying it
                    entries.Add(new(ContentPackageReader.TagBundle, bundleBytes));

                    if (!ContentPackageWriter.TryWrite(path, entries, out var error))
                    {
                        EditorUtility.DisplayDialog("Export Unsuccessful", error, "OK");
                        throw new InvalidOperationException(error);
                    }
                }
                else
                {
                    // If the file exists, delete it (to replace it)
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }

                    File.Move(builtBundlePath, path);
                    CleanupManifest(MAIN_CACHE_DIR, lowerBundleName);
                }

                EditorUtility.DisplayDialog("Export Successful!", "Export Successful!", "OK");
            }
            catch (Exception e)
            {
                Debug.LogException(e);
            }
            finally
            {
                AssetDatabase.AllowAutoRefresh();

                if (AssetDatabase.IsValidFolder("Assets/__YARG_AudioBundle"))
                {
                    AssetDatabase.DeleteAsset("Assets/__YARG_AudioBundle");
                }

                // The export's temp assets must not survive a failed run
                if (materialClones != null)
                {
                    foreach (var assetPath in materialClones)
                    {
                        AssetDatabase.DeleteAsset(assetPath);
                    }
                }

                if (metalBundleAssetPath != null)
                {
                    AssetDatabase.DeleteAsset(metalBundleAssetPath);
                }

                if (clonedObject != null)
                {
                    UnityEngine.Object.DestroyImmediate(clonedObject);
                }
            }
        }

        private static string GetRootAssetDirectory(GameObject root)
        {
            string assetPath = string.Empty;

            if (root.scene.IsValid())
            {
                assetPath = root.scene.path;
            }

            if (string.IsNullOrEmpty(assetPath))
            {
                assetPath = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root);
            }

            if (string.IsNullOrEmpty(assetPath))
            {
                assetPath = AssetDatabase.GetAssetPath(root);
            }

            return string.IsNullOrEmpty(assetPath) ? null : Path.GetDirectoryName(assetPath);
        }

        private static string[] BundleAudioAssets(GameObject root)
        {
            var directory = GetRootAssetDirectory(root);
            if (string.IsNullOrEmpty(directory) || !AssetDatabase.IsValidFolder(directory))
            {
                return Array.Empty<string>();
            }

            var tempDirectory = Path.Combine("Assets", "__YARG_AudioBundle");
            if (AssetDatabase.IsValidFolder(tempDirectory))
            {
                AssetDatabase.DeleteAsset(tempDirectory);
            }

            AssetDatabase.CreateFolder("Assets", "__YARG_AudioBundle");

            var fullRoot = Path.GetFullPath(directory);
            var fullTemp = Path.GetFullPath(tempDirectory);

            var audioFiles = Directory
                .EnumerateFiles(directory, "*", SearchOption.AllDirectories)
                .Where(file => AUDIO_FILE_EXTENSIONS.Contains(Path.GetExtension(file).ToLowerInvariant()))
                .ToArray();

            var audioAssets = new List<string>();
            foreach (var audioFile in audioFiles)
            {
                var fullAudioPath = Path.GetFullPath(audioFile);

                // Skip files that are in the temp directory
                if (fullAudioPath.StartsWith(fullTemp, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var relativePath = Path.GetRelativePath(fullRoot, fullAudioPath);
                var tempAssetPath = Path.Combine(tempDirectory, relativePath + ".bytes");
                var tempAssetDirectory = Path.GetDirectoryName(tempAssetPath);

                if (!AssetDatabase.IsValidFolder(tempAssetDirectory))
                {
                    Directory.CreateDirectory(tempAssetDirectory);
                }

                File.Copy(audioFile, tempAssetPath, true);
                AssetDatabase.ImportAsset(tempAssetPath);
                audioAssets.Add(tempAssetPath);
            }

            return audioAssets.ToArray();
        }

#endif

    }
}
