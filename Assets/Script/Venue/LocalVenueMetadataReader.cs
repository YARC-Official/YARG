using System;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json;
using UnityEngine;
using YARG.Core.IO;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Helpers.Extensions;

namespace YARG.Venue
{
#nullable enable
    public readonly struct LocalVenueMetadataResult
    {
        public string? DisplayName        { get; }
        public string? Author             { get; }
        public string? Description        { get; }
        public string? PreviewImagePath   { get; }
        public bool    HasEmbeddedPreview { get; }
        public bool    HasMetadata        { get; }

        public LocalVenueMetadataResult(string? displayName, string? author, string? description,
            string? previewImagePath, bool hasEmbeddedPreview, bool hasMetadata)
        {
            DisplayName = displayName;
            Author = author;
            Description = description;
            PreviewImagePath = previewImagePath;
            HasEmbeddedPreview = hasEmbeddedPreview;
            HasMetadata = hasMetadata;
        }
    }
#nullable disable

    public static class LocalVenueMetadataReader
    {
        private static readonly string[] PREVIEW_EXTENSIONS =
        {
            ".png", ".jpg", ".jpeg",
        };

        public static LocalVenueMetadataResult ReadMetadata(string yargroundPath)
        {
            if (ContentPackageReader.HasMagic(yargroundPath))
            {
                return ReadPackageMetadata(yargroundPath);
            }

            return ReadExternalMetadata(yargroundPath);
        }

        private static LocalVenueMetadataResult ReadPackageMetadata(string yargroundPath)
        {
            try
            {
                // Listing venues must not read the preview bytes, so only the entry table is parsed here
                if (!ContentPackageReader.TryOpen(yargroundPath, verifyEntries: false,
                    out var package, out string error))
                {
                    YargLogger.LogWarning($"Failed to read venue package {yargroundPath}: {error}");
                    return CreateFallbackResult(yargroundPath);
                }

                using (package)
                {
                    if (ContentMetadataReader.TryRead<ContentMetadataJson>(package, yargroundPath, "Venue",
                        out _, out var core, out error))
                    {
                        return new LocalVenueMetadataResult(core.Name, NullIfBlank(core.Author),
                            NullIfBlank(core.Description), null,
                            package.TryGetEntry(ContentPackageReader.TagPreview, out _), true);
                    }

                    YargLogger.LogWarning($"Failed to read venue package {yargroundPath}: {error}");
                    return CreateFallbackResult(yargroundPath);
                }
            }
            catch (Exception ex)
            {
                // A broken container must never make the venue unusable; its bundle may still load
                YargLogger.LogWarning($"Failed to read venue package {yargroundPath}: {ex.Message}");
                return CreateFallbackResult(yargroundPath);
            }
        }

        private static LocalVenueMetadataResult ReadExternalMetadata(string yargroundPath)
        {
            var displayName = Path.GetFileNameWithoutExtension(yargroundPath);
            string author = null;
            string description = null;
            var hasMetadata = false;

            var jsonPath = Path.ChangeExtension(yargroundPath, ".json");
            try
            {
                if (File.Exists(jsonPath))
                {
                    var json = JsonConvert.DeserializeObject<MetadataJson>(File.ReadAllText(jsonPath));
                    if (json != null)
                    {
                        if (!string.IsNullOrWhiteSpace(json.Name))
                        {
                            displayName = json.Name.Trim();
                            hasMetadata = true;
                        }

                        if (!string.IsNullOrWhiteSpace(json.Author))
                        {
                            author = json.Author.Trim();
                            hasMetadata = true;
                        }

                        if (!string.IsNullOrWhiteSpace(json.Description))
                        {
                            description = json.Description.Trim();
                            hasMetadata = true;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                // A broken sidecar must never make the venue itself unloadable
                YargLogger.LogWarning($"Failed to read venue metadata {jsonPath}: {ex.Message}");
                displayName = Path.GetFileNameWithoutExtension(yargroundPath);
                author = null;
                description = null;
                hasMetadata = false;
            }

            return new LocalVenueMetadataResult(displayName, author, description,
                FindPreviewImagePath(yargroundPath), false, hasMetadata);
        }

        private static string FindPreviewImagePath(string yargroundPath)
        {
            var directory = Path.GetDirectoryName(yargroundPath);
            if (string.IsNullOrEmpty(directory))
            {
                directory = string.Empty;
            }

            var stem = Path.GetFileNameWithoutExtension(yargroundPath);
            foreach (var extension in PREVIEW_EXTENSIONS)
            {
                var candidate = Path.Combine(directory, stem + extension);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            return null;
        }

#nullable enable
        public static async UniTask<Texture2D?> LoadPreviewTextureAsync(string imagePath,
            CancellationToken cancellationToken)
#nullable disable
        {
            if (string.IsNullOrEmpty(imagePath))
            {
                return null;
            }

            byte[] bytes;
            try
            {
                var (cancelled, loaded) = await UniTask.RunOnThreadPool(
                    () => File.ReadAllBytes(imagePath),
                    cancellationToken: cancellationToken).SuppressCancellationThrow();

                if (cancelled)
                {
                    return null;
                }

                bytes = loaded;
            }
            catch (Exception ex)
            {
                YargLogger.LogWarning($"Failed to read venue preview image {imagePath}: {ex.Message}");
                return null;
            }

            if (bytes == null || bytes.Length == 0)
            {
                return null;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            // Texture creation must happen on the main thread, which we are back on after the thread pool read
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, bytes, true))
            {
                UnityEngine.Object.Destroy(texture);
                return null;
            }

            return texture;
        }

#nullable enable
        public static async UniTask<Texture2D?> LoadEmbeddedPreviewTextureAsync(string packagePath,
            CancellationToken cancellationToken)
#nullable disable
        {
            if (string.IsNullOrEmpty(packagePath))
            {
                return null;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            YARGImage image;
            try
            {
                image = await UniTask.RunOnThreadPool(() => LoadEmbeddedImage(packagePath, cancellationToken));
            }
            catch (Exception ex)
            {
                YargLogger.LogWarning($"Failed to read venue preview from {packagePath}: {ex.Message}");
                return null;
            }

            if (image == null)
            {
                return null;
            }

            if (cancellationToken.IsCancellationRequested)
            {
                image.Dispose();
                return null;
            }

            try
            {
                return image.LoadTexture(false);
            }
            catch (Exception ex)
            {
                YargLogger.LogWarning($"Failed to decode venue preview from {packagePath}: {ex.Message}");
                return null;
            }
            finally
            {
                image.Dispose();
            }
        }

#nullable enable
        private static YARGImage? LoadEmbeddedImage(string packagePath, CancellationToken cancellationToken)
#nullable disable
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            using var bytes = ReadPreviewEntry(packagePath);

            if (bytes == null || cancellationToken.IsCancellationRequested)
            {
                return null;
            }

            return YARGImage.Load(bytes);
        }

        private static FixedArray<byte> ReadPreviewEntry(string packagePath)
        {
            if (!ContentPackageReader.TryOpen(packagePath, verifyEntries: false, out var package, out string error))
            {
                YargLogger.LogWarning($"Failed to open venue package {packagePath}: {error}");
                return null;
            }

            using (package)
            {
                return package.ReadEntryBuffer(ContentPackageReader.TagPreview);
            }
        }

        private static LocalVenueMetadataResult CreateFallbackResult(string yargroundPath)
        {
            return new LocalVenueMetadataResult(Path.GetFileNameWithoutExtension(yargroundPath), null, null, null,
                false, false);
        }

        private static string NullIfBlank(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value;
        }

        private sealed class MetadataJson
        {
            public string Name;
            public string Author;
            public string Description;
        }
    }
}
