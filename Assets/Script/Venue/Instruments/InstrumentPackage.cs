using System;
using UnityEngine;
using YARG.Core.IO;
using YARG.Helpers;
using YARG.Venue.Characters;

namespace YARG.Venue.Instruments
{
    /// <summary>
    /// Metadata decoded from an instrument package's <c>JSON</c> section.
    /// </summary>
    public readonly struct InstrumentPackageMetadata
    {
        public readonly string                       Name;
        public readonly string                       Author;
        public readonly string                       Description;
        public readonly VenueCharacter.CharacterType Role;

        public InstrumentPackageMetadata(ContentMetadataCore core, VenueCharacter.CharacterType role)
        {
            Name = core.Name;
            Author = core.Author;
            Description = core.Description;
            Role = role;
        }
    }

    /// <summary>
    /// Reads <c>.yarginst</c> packages: the shared <see cref="ContentPackage"/> container plus the
    /// instrument layer's rules for its <c>JSON</c> and <c>BUND</c> sections.
    /// </summary>
    public static class InstrumentPackage
    {
        private const string KIND = "Instrument package";

        private static readonly string[] ROLE_NAMES = Enum.GetNames(typeof(VenueCharacter.CharacterType));

        /// <summary>
        /// Reads only the metadata section. Cheap enough for discovery: no bundle is opened.
        /// </summary>
        public static bool TryReadMetadata(string path, out InstrumentPackageMetadata metadata, out string error)
        {
            metadata = default;

            if (!ContentPackageReader.TryOpen(path, out var package, out error))
            {
                return false;
            }

            using (package)
            {
                return TryReadMetadata(package, path, out metadata, out error);
            }
        }

        public static bool TryOpen(string path, out ContentPackageLocation location,
            out InstrumentPackageMetadata metadata, out string error)
        {
            location = default;
            metadata = default;

            if (!ContentPackageReader.TryOpen(path, out var package, out error))
            {
                return false;
            }

            using (package)
            {
                if (!TryReadMetadata(package, path, out metadata, out error) ||
                    !ContentPackageReader.TryGetBundleLocation(package, KIND, out location, out error))
                {
                    metadata = default;
                    return false;
                }

                return true;
            }
        }

        private static bool TryReadMetadata(ContentPackage package, string path,
            out InstrumentPackageMetadata metadata, out string error)
        {
            metadata = default;

            if (!ContentMetadataReader.TryRead(package, path, KIND, out InstrumentJson parsed, out var core,
                    out error))
            {
                return false;
            }

            // The role is what stops a guitar package from mounting on the vocals slot, so an unreadable one is refused
            if (!ContentMetadataReader.TryParseEnumName(parsed.Role, out VenueCharacter.CharacterType role))
            {
                error = $"{KIND} '{path}' has a missing or invalid role '{parsed.Role}'. " +
                    $"Expected one of: {string.Join(", ", ROLE_NAMES)}.";
                return false;
            }

            metadata = new InstrumentPackageMetadata(core, role);
            return true;
        }

        private sealed class InstrumentJson : ContentMetadataJson
        {
            public string Role { get; set; }
        }
    }

    /// <summary>
    /// Owns a loaded instrument bundle so the bundle outlives the prefab lookup and is torn down in one place.
    /// </summary>
    public sealed class InstrumentBundle : IDisposable
    {
        public AssetBundle Bundle { get; }

        private readonly FixedArray<byte> _buffer;

        /// <param name="buffer">
        /// Section copy backing a bundle that was loaded from a stream; null when the bundle was loaded
        /// straight from the package file.
        /// </param>
        public InstrumentBundle(AssetBundle bundle, FixedArray<byte> buffer = null)
        {
            Bundle = bundle;
            _buffer = buffer;
        }

        public void Dispose()
        {
            Bundle?.Unload(true);
            _buffer?.Dispose();
        }
    }
}
