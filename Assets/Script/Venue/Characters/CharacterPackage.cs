using System;
using System.IO;
using YARG.Core.Song;
using YARG.Helpers;

namespace YARG.Venue.Characters
{
    /// <summary>
    /// Metadata decoded from a character package's <c>JSON</c> section.
    /// </summary>
    public readonly struct CharacterPackageMetadata
    {
        public readonly string        Name;
        public readonly string        Author;
        public readonly string        Description;
        public readonly VocalGender   Gender;
        public readonly VenueCharacter.CharacterType? Type;
        public readonly bool IsLegacy;

        public CharacterPackageMetadata(ContentMetadataCore core, VenueCharacter.CharacterType? type,
            VocalGender gender, bool isLegacy = false)
        {
            Name = core.Name;
            Author = core.Author;
            Description = core.Description;
            Type = type;
            Gender = gender;
            IsLegacy = isLegacy;
        }
    }

    public static class CharacterPackage
    {
        private const string KIND = "Character package";

        private static readonly string[] TYPE_NAMES = Enum.GetNames(typeof(VenueCharacter.CharacterType));
        private static readonly string[] GENDER_NAMES = Enum.GetNames(typeof(VocalGender));

        /// <summary>
        /// Reads only the metadata section. Cheap enough for discovery: no bundle is opened.
        /// </summary>
        public static bool TryReadMetadata(string path, out CharacterPackageMetadata metadata, out string error)
        {
            metadata = default;

            if (!TryOpenContainer(path, out var package, out metadata, out error))
            {
                return false;
            }

            package?.Dispose();
            return true;
        }

        public static bool TryOpen(string path, out ContentPackageLocation location,
            out CharacterPackageMetadata metadata, out string error)
        {
            location = default;
            metadata = default;

            if (!TryOpenContainer(path, out var package, out metadata, out error))
            {
                return false;
            }

            if (package == null)
            {
                // Try to load as an old style bare AssetBundle
                if (!ContentPackageReader.TryGetWholeFileLocation(path, out location, out error))
                {
                    metadata = default;
                    return false;
                }

                return true;
            }

            using (package)
            {
                if (!ContentPackageReader.TryGetBundleLocation(package, KIND, out location, out error))
                {
                    metadata = default;
                    return false;
                }

                // The writer always puts the bundle last, so no character package needs the streamed copy path
                if (!location.BundleIsLast)
                {
                    error = $"{KIND} '{path}' has entries after its bundle section, which is not supported.";
                    metadata = default;
                    return false;
                }

                return true;
            }
        }

        /// <param name="package">
        /// Null for a bare AssetBundle
        /// </param>
        private static bool TryOpenContainer(string path, out ContentPackage package,
            out CharacterPackageMetadata metadata, out string error)
        {
            package = null;
            metadata = default;

            if (string.IsNullOrEmpty(path))
            {
                error = "Character package path is empty.";
                return false;
            }

            if (!File.Exists(path))
            {
                error = $"{KIND} '{path}' was not found.";
                return false;
            }

            if (!ContentPackageReader.HasMagic(path))
            {
                metadata = LegacyMetadata(path);
                error = null;
                return true;
            }

            if (!ContentPackageReader.TryOpen(path, out package, out error))
            {
                return false;
            }

            if (!TryReadMetadata(package, path, out metadata, out error))
            {
                package.Dispose();
                package = null;
                return false;
            }

            return true;
        }

        private static bool TryReadMetadata(ContentPackage package, string path,
            out CharacterPackageMetadata metadata, out string error)
        {
            metadata = default;

            if (!ContentMetadataReader.TryRead(package, path, KIND, out CharacterJson parsed, out var core, out error))
            {
                return false;
            }

            VenueCharacter.CharacterType? type = null;
            if (!string.IsNullOrWhiteSpace(parsed.Type))
            {
                if (!ContentMetadataReader.TryParseEnumName(parsed.Type, out VenueCharacter.CharacterType parsedType))
                {
                    error = $"{KIND} '{path}' has an invalid type '{parsed.Type}'. " +
                        $"Expected one of: {string.Join(", ", TYPE_NAMES)}.";
                    return false;
                }

                type = parsedType;
            }

            var gender = VocalGender.Unspecified;
            if (!string.IsNullOrWhiteSpace(parsed.Gender) &&
                !ContentMetadataReader.TryParseEnumName(parsed.Gender, out gender))
            {
                error = $"{KIND} '{path}' has an invalid gender '{parsed.Gender}'. " +
                    $"Expected one of: {string.Join(", ", GENDER_NAMES)}.";
                return false;
            }

            metadata = new CharacterPackageMetadata(core, type, gender);
            return true;
        }

        private static CharacterPackageMetadata LegacyMetadata(string path)
        {
            var core = new ContentMetadataCore(Path.GetFileNameWithoutExtension(path), string.Empty, string.Empty);
            return new CharacterPackageMetadata(core, null, VocalGender.Unspecified, isLegacy: true);
        }

        private sealed class CharacterJson : ContentMetadataJson
        {
            public string Type   { get; set; }
            public string Gender { get; set; }
        }
    }
}
