using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;
using YARG.Core.IO;
using YARG.Core.Logging;

namespace YARG.Helpers
{
    /// <summary>
    /// One tagged payload stored in a <see cref="ContentPackage"/> entry table.
    /// </summary>
    public readonly struct ContentPackageEntry
    {
        public readonly string Tag;
        public readonly uint Offset;
        public readonly uint Length;
        public readonly uint Crc32;

        public ContentPackageEntry(string tag, uint offset, uint length, uint crc32)
        {
            Tag = tag;
            Offset = offset;
            Length = length;
            Crc32 = crc32;
        }
    }

    /// <summary>
    /// A versioned table of tagged byte ranges inside a single file.
    /// </summary>
    public sealed class ContentPackage : IDisposable
    {
        private readonly FileStream _stream;
        private readonly ContentPackageEntry[] _entries;

        public ushort ContainerVersion { get; }
        public string Path { get; }
        public IReadOnlyList<ContentPackageEntry> Entries => _entries;

        internal ContentPackage(string path, ushort containerVersion, ContentPackageEntry[] entries, FileStream stream)
        {
            Path = path;
            ContainerVersion = containerVersion;
            _entries = entries;
            _stream = stream;
        }

        /// <summary>
        /// Looks up an entry by tag. Tags are exact, case-sensitive, printable ASCII strings.
        /// </summary>
        public bool TryGetEntry(string tag, out ContentPackageEntry entry)
        {
            return ContentPackageReader.TryFindEntry(_entries, tag, out entry);
        }

        /// <summary>
        /// Reads an entry into memory and verifies its checksum. Returns null when the entry is absent or
        /// when the stored bytes do not match the checksum in the table.
        /// </summary>
        public byte[] ReadEntry(string tag)
        {
            if (!TryGetEntry(tag, out var entry))
            {
                return null;
            }

            var data = new byte[entry.Length];
            _stream.Position = entry.Offset;

            int total = 0;
            while (total < data.Length)
            {
                int read = _stream.Read(data, total, data.Length - total);
                if (read <= 0)
                {
                    // The file shrank after it was opened, so the table no longer describes it.
                    return null;
                }

                total += read;
            }

            return ContentPackageReader.ComputeCrc32(data, 0, data.Length) == entry.Crc32 ? data : null;
        }

        /// <summary>
        /// Reads an entry into an unmanaged buffer, for payloads that hand their bytes straight to a native decoder.
        /// Returns null when the entry is absent.
        /// </summary>
        public FixedArray<byte> ReadEntryBuffer(string tag)
        {
            if (!TryGetEntry(tag, out var entry))
            {
                return null;
            }

            _stream.Position = entry.Offset;
            return FixedArray.Read(_stream, entry.Length);
        }

        /// <summary>
        /// Verifies an entry's checksum without keeping its bytes, for payloads too large to verify on open.
        /// </summary>
        public bool VerifyEntry(string tag)
        {
            return TryGetEntry(tag, out var entry)
                && ContentPackageReader.TryComputeEntryCrc(_stream, entry, out uint crc)
                && crc == entry.Crc32;
        }

        public void Dispose()
        {
            _stream?.Dispose();
        }
    }

    /// <summary>
    /// Where a package's bundle section lives inside the package file.
    /// </summary>
    public readonly struct ContentPackageLocation
    {
        public readonly string FilePath;
        public readonly ulong BundleOffset;
        public readonly int BundleLength;
        public readonly bool BundleIsLast;

        public ContentPackageLocation(string filePath, ulong bundleOffset, int bundleLength, bool bundleIsLast)
        {
            FilePath = filePath;
            BundleOffset = bundleOffset;
            BundleLength = bundleLength;
            BundleIsLast = bundleIsLast;
        }
    }

    public class ContentMetadataJson
    {
        public int    Format      { get; set; }
        public string Name        { get; set; }
        public string Author      { get; set; }
        public string Description { get; set; }
    }

    public readonly struct ContentMetadataCore
    {
        public readonly string Name;
        public readonly string Author;
        public readonly string Description;

        public ContentMetadataCore(string name, string author, string description)
        {
            Name = name;
            Author = author;
            Description = description;
        }
    }

    public static class ContentMetadataReader
    {
        public const int SUPPORTED_FORMAT = 1;

        /// <summary>
        /// Reads and parses a package's <c>JSON</c> section into <paramref name="core"/> plus the format's own fields.
        /// </summary>
        public static bool TryRead<TJson>(ContentPackage package, string path, string kind, out TJson parsed,
            out ContentMetadataCore core, out string error)
            where TJson : ContentMetadataJson
        {
            parsed = null;
            core = default;

            var json = package.ReadEntry(ContentPackageReader.TagJson);
            if (json == null)
            {
                error = $"{kind} '{path}' is missing a readable JSON section.";
                return false;
            }

            try
            {
                parsed = JsonConvert.DeserializeObject<TJson>(Encoding.UTF8.GetString(json));
            }
            catch (JsonException ex)
            {
                error = $"{kind} '{path}' has invalid metadata JSON: {ex.Message}";
                return false;
            }

            if (parsed == null)
            {
                error = $"{kind} '{path}' has no metadata.";
                return false;
            }

            if (parsed.Format > SUPPORTED_FORMAT)
            {
                error = $"{kind} '{path}' needs a newer version of YARG (metadata format {parsed.Format}).";
                return false;
            }

            var name = string.IsNullOrWhiteSpace(parsed.Name)
                ? Path.GetFileNameWithoutExtension(path)
                : parsed.Name.Trim();
            var author = parsed.Author == null ? string.Empty : parsed.Author.Trim();
            var description = parsed.Description == null ? string.Empty : parsed.Description.Trim();

            core = new ContentMetadataCore(name, author, description);
            error = null;
            return true;
        }

        /// <summary>
        /// Parses an enum discriminator from its plain name. <see cref="Enum.TryParse{TEnum}(string, bool, out TEnum)"/>
        /// also accepts numeric and comma separated forms, which would let a reordered enum retarget an already
        /// exported package.
        /// </summary>
        public static bool TryParseEnumName<TEnum>(string value, out TEnum result)
            where TEnum : struct, Enum
        {
            result = default;

            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            value = value.Trim();
            foreach (char character in value)
            {
                if (!char.IsLetter(character))
                {
                    return false;
                }
            }

            return Enum.TryParse(value, true, out result);
        }
    }

    public static class ContentPackageReader
    {
        /// <summary>UTF-8 metadata payload. The consuming format defines its schema.</summary>
        public const string TagJson = "JSON";

        /// <summary>AssetBundle payload.</summary>
        public const string TagBundle = "BUND";

        /// <summary>Raw preview-image bytes; the consuming format decides the encoding. Optional.</summary>
        public const string TagPreview = "PREV";

        /// <summary>
        /// Entries at or below this size are checksum-verified while the package opens, so corrupt or
        /// tampered definitions are refused before the consumer does any work. Larger payloads are verified
        /// on demand through <see cref="ContentPackage.VerifyEntry"/> instead.
        /// </summary>
        public const uint DefinitionVerifyLimit = 4 * 1024 * 1024;

        internal const int    HEADER_BYTE_LENGTH = 16;
        internal const int    ENTRY_BYTE_LENGTH  = 16;
        internal const int    TAG_BYTE_LENGTH    = 4;
        internal const ushort CONTAINER_VERSION  = 1;

        private const int  ENTRY_CRC_CHUNK_SIZE = 64 * 1024;
        private const uint CRC32_POLYNOMIAL     = 0xEDB88320;
        private const uint CRC32_INITIAL        = 0xFFFFFFFF;

        internal static readonly byte[] MAGIC =
        {
            (byte) 'Y', (byte) 'A', (byte) 'R', (byte) 'G', (byte) 'P', (byte) 'K', (byte) 'G', 0x00,
        };

        private static readonly uint[] CRC32_TABLE = CreateCrc32Table();

        /// <summary>
        /// Opens a package and parses its entry table, verifying every entry within
        /// <see cref="DefinitionVerifyLimit"/>. The stream stays open for later reads until the package is
        /// disposed.
        /// </summary>
        public static bool TryOpen(string path, out ContentPackage package, out string error)
        {
            return TryOpen(path, true, out package, out error);
        }

        /// <summary>
        /// Opens a package, with <paramref name="verifyEntries"/> controlling the up-front checksum pass. A caller that
        /// only inspects the entry table, or reads a single section, can skip it; those reads verify their own entry.
        /// </summary>
        public static bool TryOpen(string path, bool verifyEntries, out ContentPackage package, out string error)
        {
            package = null;
            error = null;

            if (string.IsNullOrEmpty(path))
            {
                error = "Package path is empty.";
                return false;
            }

            FileStream stream;
            try
            {
                stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            catch (Exception ex)
            {
                error = $"Could not open package '{path}': {ex.Message}";
                return false;
            }

            try
            {
                if (!TryReadTable(stream, path, verifyEntries, out ushort containerVersion, out var entries, out error))
                {
                    stream.Dispose();
                    return false;
                }

                package = new ContentPackage(path, containerVersion, entries, stream);
                return true;
            }
            catch (Exception ex)
            {
                stream.Dispose();
                error = $"Package '{path}' is corrupt ({ex.GetType().Name}).";
                return false;
            }
        }

        /// <summary>
        /// Whether <paramref name="path"/> starts with the package magic. A file without it is not a container, which
        /// lets a caller tell a bare payload from a corrupt container.
        /// </summary>
        public static bool HasMagic(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                var magic = new byte[MAGIC.Length];
                int read = stream.Read(magic, 0, magic.Length);
                return read == magic.Length && MatchesMagic(magic);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Loads the bundle section described by <paramref name="location"/>. <paramref name="section"/> holds the
        /// memory copy the bundle reads from for its whole lifetime when the section does not end the file; the caller
        /// owns it.
        /// </summary>
        public static AssetBundle OpenBundle(ContentPackageLocation location, out FixedArray<byte> section)
        {
            section = null;

            if (location.BundleIsLast)
            {
                return AssetBundle.LoadFromFile(location.FilePath, 0, location.BundleOffset);
            }

            // The writer always puts the bundle last, but the format allows trailing entries
            FileStream stream = null;
            try
            {
                stream = new FileStream(location.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                return LoadSection(stream, location.BundleOffset, location.BundleLength, out section);
            }
            catch (Exception ex)
            {
                YargLogger.LogWarning($"Failed to read the bundle section of '{location.FilePath}': {ex.Message}");
                return null;
            }
            finally
            {
                stream?.Dispose();
            }
        }

        /// <summary>
        /// Loads a bundle from a seekable stream that is either a package or a bare AssetBundle, so gameplay can read
        /// container files and <c>.sng</c>-embedded venues the same way. A bundle in a file loads from the file's path
        /// (at an offset, for a package); otherwise the caller gets the memory copy the bundle reads from for its whole
        /// lifetime. The bundle never reads from <paramref name="stream"/>, so the caller may dispose it on return.
        /// </summary>
        public static bool TryOpenBundleFromStream(Stream stream, out AssetBundle bundle, out FixedArray<byte> section,
            out string error)
        {
            bundle = null;
            section = null;
            error = null;

            if (stream == null)
            {
                error = "Bundle stream is null.";
                return false;
            }

            if (!stream.CanRead || !stream.CanSeek)
            {
                error = "Bundle stream must be readable and seekable.";
                return false;
            }

            string label = stream is FileStream fileStream ? fileStream.Name : "bundle stream";

            try
            {
                var magic = new byte[MAGIC.Length];
                stream.Position = 0;
                int read = stream.Read(magic, 0, magic.Length);

                if (read != magic.Length || !MatchesMagic(magic))
                {
                    // A bare .yarground. AssetBundle.LoadFromStream keeps reading its stream for the bundle's
                    // lifetime, but callers dispose the stream as soon as this returns, so never hand it the stream.
                    if (stream is FileStream bareFile)
                    {
                        bundle = AssetBundle.LoadFromFile(bareFile.Name);
                    }
                    else
                    {
                        bundle = LoadSection(stream, 0, checked((int) stream.Length), out section);
                    }

                    if (bundle == null)
                    {
                        error = $"'{label}' is not a loadable AssetBundle.";
                        return false;
                    }

                    return true;
                }

                // TryReadTable re-reads the magic, so rewind past the sniff first
                stream.Position = 0;
                if (!TryReadTable(stream, label, verifyEntries: false, out _, out var entries, out error))
                {
                    return false;
                }

                if (!TryFindEntry(entries, TagBundle, out var bundleEntry))
                {
                    error = $"'{label}' is missing its bundle section.";
                    return false;
                }

                if (stream is FileStream file &&
                    (ulong) bundleEntry.Offset + bundleEntry.Length == (ulong) stream.Length)
                {
                    bundle = AssetBundle.LoadFromFile(file.Name, 0, bundleEntry.Offset);
                }
                else
                {
                    bundle = LoadSection(stream, bundleEntry.Offset, (int) bundleEntry.Length, out section);
                }

                if (bundle == null)
                {
                    section?.Dispose();
                    section = null;
                    error = $"Could not load the bundle section of '{label}'.";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                section?.Dispose();
                section = null;
                bundle = null;
                error = $"Could not open '{label}': {ex.Message}";
                return false;
            }
        }

        private static AssetBundle LoadSection(Stream stream, ulong offset, int length, out FixedArray<byte> section)
        {
            section = null;

            stream.Position = (long) offset;

            var buffer = FixedArray.Read(stream, length);
            var bundle = AssetBundle.LoadFromStream(buffer.ToReferenceStream());

            if (bundle == null)
            {
                buffer.Dispose();
                return null;
            }

            section = buffer;
            return bundle;
        }

        internal static bool TryFindEntry(ContentPackageEntry[] entries, string tag, out ContentPackageEntry entry)
        {
            for (int i = 0; i < entries.Length; i++)
            {
                if (string.Equals(entries[i].Tag, tag, StringComparison.Ordinal))
                {
                    entry = entries[i];
                    return true;
                }
            }

            entry = default;
            return false;
        }

        /// <summary>
        /// Builds the bundle location for an already-open package.
        /// </summary>
        public static bool TryGetBundleLocation(ContentPackage package, string kind,
            out ContentPackageLocation location, out string error)
        {
            location = default;

            if (!package.TryGetEntry(TagBundle, out var bundle))
            {
                error = $"{kind} '{package.Path}' is missing its bundle section.";
                return false;
            }

            if (!TryGetFileLength(package.Path, out long fileLength, out error))
            {
                return false;
            }

            var bundleIsLast = (ulong) bundle.Offset + bundle.Length == (ulong) fileLength;
            location = new ContentPackageLocation(package.Path, bundle.Offset, (int) bundle.Length, bundleIsLast);
            return true;
        }

        /// <summary>
        /// Treats a whole file as one bundle section. A bare AssetBundle is its own payload, and the offset load path
        /// handles offset zero exactly like a plain load.
        /// </summary>
        public static bool TryGetWholeFileLocation(string path, out ContentPackageLocation location, out string error)
        {
            location = default;

            if (!TryGetFileLength(path, out long fileLength, out error))
            {
                return false;
            }

            location = new ContentPackageLocation(path, 0, (int) fileLength, true);
            return true;
        }

        private static bool TryGetFileLength(string path, out long fileLength, out string error)
        {
            try
            {
                fileLength = new FileInfo(path).Length;
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                fileLength = 0;
                error = $"Could not read the size of '{path}': {ex.Message}";
                return false;
            }
        }

        /// <summary>
        /// CRC-32 (IEEE 802.3, reflected polynomial 0xEDB88320) over an entry's stored bytes.
        /// </summary>
        public static uint ComputeCrc32(byte[] data, int offset, int count)
        {
            if (data == null)
            {
                throw new ArgumentNullException(nameof(data));
            }

            if (offset < 0 || count < 0 || offset + count > data.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(count));
            }

            return FinishCrc32(UpdateCrc32(CRC32_INITIAL, data, offset, count));
        }

        internal static bool TryComputeEntryCrc(Stream stream, ContentPackageEntry entry, out uint crc)
        {
            crc = 0;

            long remaining = entry.Length;
            var buffer = new byte[(int) Math.Min((uint) ENTRY_CRC_CHUNK_SIZE, entry.Length)];

            uint running = CRC32_INITIAL;
            try
            {
                stream.Position = entry.Offset;
                while (remaining > 0)
                {
                    int read = stream.Read(buffer, 0, (int) Math.Min(buffer.Length, remaining));
                    if (read <= 0)
                    {
                        return false;
                    }

                    running = UpdateCrc32(running, buffer, 0, read);
                    remaining -= read;
                }
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException)
            {
                return false;
            }

            crc = FinishCrc32(running);
            return true;
        }

        private static bool TryReadTable(Stream stream, string label, bool verifyEntries, out ushort containerVersion,
            out ContentPackageEntry[] entries, out string error)
        {
            containerVersion = 0;
            entries = null;
            error = null;

            var reader = new BinaryReader(stream, Encoding.ASCII, true);
            var fileLength = (ulong) stream.Length;

            if (fileLength < HEADER_BYTE_LENGTH || !MatchesMagic(reader.ReadBytes(MAGIC.Length)))
            {
                error = $"'{label}' is not a YARG package.";
                return false;
            }

            containerVersion = reader.ReadUInt16();
            if (containerVersion > CONTAINER_VERSION)
            {
                error = $"Package '{label}' needs a newer version of YARG (container version {containerVersion}).";
                return false;
            }

            if (containerVersion != CONTAINER_VERSION)
            {
                error = $"Package '{label}' uses unsupported container version {containerVersion}.";
                return false;
            }

            ushort flags = reader.ReadUInt16();
            if (flags != 0)
            {
                error = $"Package '{label}' is corrupt (unsupported header flags 0x{flags:X4}).";
                return false;
            }

            uint tableByteLength = reader.ReadUInt32();
            if (tableByteLength < sizeof(uint) ||
                (ulong) HEADER_BYTE_LENGTH + tableByteLength > fileLength)
            {
                error = $"Package '{label}' is corrupt (entry table does not fit in the file).";
                return false;
            }

            uint entryCount = reader.ReadUInt32();
            if ((ulong) tableByteLength != sizeof(uint) + (ulong) entryCount * ENTRY_BYTE_LENGTH)
            {
                error = $"Package '{label}' is corrupt (entry table length does not match its entry count).";
                return false;
            }

            var parsed = new ContentPackageEntry[(int) entryCount];
            var tags = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < parsed.Length; i++)
            {
                string tag = DecodeTag(reader.ReadBytes(TAG_BYTE_LENGTH));
                if (tag == null)
                {
                    error = $"Package '{label}' is corrupt (entry {i} has an invalid tag).";
                    return false;
                }

                uint offset = reader.ReadUInt32();
                uint length = reader.ReadUInt32();
                uint crc = reader.ReadUInt32();

                if (length > int.MaxValue)
                {
                    error = $"Package '{label}' is corrupt (entry '{tag}' is larger than this reader supports).";
                    return false;
                }

                if ((ulong) offset + length > fileLength)
                {
                    error = $"Package '{label}' is corrupt (entry '{tag}' extends past the end of the file).";
                    return false;
                }

                if (offset < HEADER_BYTE_LENGTH + tableByteLength)
                {
                    error = $"Package '{label}' is corrupt (entry '{tag}' has invalid offset).";
                    return false;
                }

                if (!tags.Add(tag))
                {
                    error = $"Package '{label}' is corrupt (duplicate entry tag '{tag}').";
                    return false;
                }

                parsed[i] = new ContentPackageEntry(tag, offset, length, crc);
            }

            if (TryFindOverlap(parsed, out string overlapError))
            {
                error = $"Package '{label}' is corrupt ({overlapError}).";
                return false;
            }

            if (verifyEntries && !VerifyEntries(stream, label, parsed, out error))
            {
                return false;
            }

            entries = parsed;
            return true;
        }

        private static bool VerifyEntries(Stream stream, string label, ContentPackageEntry[] entries, out string error)
        {
            for (int i = 0; i < entries.Length; i++)
            {
                if (entries[i].Length > DefinitionVerifyLimit)
                {
                    continue;
                }

                if (!TryComputeEntryCrc(stream, entries[i], out uint crc) || crc != entries[i].Crc32)
                {
                    error = $"Package '{label}' is corrupt (checksum mismatch in the '{entries[i].Tag}' section).";
                    return false;
                }
            }

            error = null;
            return true;
        }

        private static bool TryFindOverlap(ContentPackageEntry[] entries, out string error)
        {
            var sorted = (ContentPackageEntry[]) entries.Clone();
            Array.Sort(sorted, (left, right) => left.Offset.CompareTo(right.Offset));

            for (int i = 1; i < sorted.Length; i++)
            {
                var previous = sorted[i - 1];
                var current = sorted[i];
                if ((ulong) previous.Offset + previous.Length > current.Offset)
                {
                    error = $"entries '{previous.Tag}' and '{current.Tag}' overlap";
                    return true;
                }
            }

            error = null;
            return false;
        }

        private static bool MatchesMagic(byte[] magic)
        {
            if (magic == null || magic.Length != MAGIC.Length)
            {
                return false;
            }

            for (int i = 0; i < MAGIC.Length; i++)
            {
                if (magic[i] != MAGIC[i])
                {
                    return false;
                }
            }

            return true;
        }

        // Tags are 4 printable ASCII bytes and at least one of them must be visible.
        private static string DecodeTag(byte[] bytes)
        {
            if (bytes == null || bytes.Length != TAG_BYTE_LENGTH)
            {
                return null;
            }

            var chars = new char[TAG_BYTE_LENGTH];
            bool blank = true;
            for (int i = 0; i < TAG_BYTE_LENGTH; i++)
            {
                byte value = bytes[i];
                if (value < 0x20 || value > 0x7E)
                {
                    return null;
                }

                if (value != (byte) ' ')
                {
                    blank = false;
                }

                chars[i] = (char) value;
            }

            return blank ? null : new string(chars);
        }

        private static uint UpdateCrc32(uint crc, byte[] data, int offset, int count)
        {
            for (int i = 0; i < count; i++)
            {
                crc = (crc >> 8) ^ CRC32_TABLE[(int) ((crc ^ data[offset + i]) & 0xFF)];
            }

            return crc;
        }

        private static uint FinishCrc32(uint crc) => crc ^ 0xFFFFFFFF;

        private static uint[] CreateCrc32Table()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint crc = i;
                for (int bit = 0; bit < 8; bit++)
                {
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ CRC32_POLYNOMIAL : crc >> 1;
                }

                table[i] = crc;
            }

            return table;
        }
    }

#if UNITY_EDITOR
    public static class ContentPackageWriter
    {
        /// <summary>
        /// Writes <paramref name="entries"/> in the order supplied, computing offsets and checksums itself.
        /// You should pass the AssetBundle last, but it is not required.
        /// </summary>
        public static bool TryWrite(string path, IReadOnlyList<KeyValuePair<string, byte[]>> entries, out string error)
        {
            error = null;

            if (string.IsNullOrEmpty(path))
            {
                error = "Package path is empty.";
                return false;
            }

            if (entries == null || entries.Count == 0)
            {
                error = "A package needs at least one entry.";
                return false;
            }

            ulong totalLength = (ulong) ContentPackageReader.HEADER_BYTE_LENGTH + sizeof(uint) +
                (ulong) entries.Count * ContentPackageReader.ENTRY_BYTE_LENGTH;
            var tags = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < entries.Count; i++)
            {
                string tag = entries[i].Key;
                if (!IsValidTag(tag))
                {
                    error = $"Entry {i} has an invalid tag; tags are exactly {ContentPackageReader.TAG_BYTE_LENGTH} " +
                        "printable ASCII characters.";
                    return false;
                }

                if (!tags.Add(tag))
                {
                    error = $"Duplicate package entry tag '{tag}'.";
                    return false;
                }

                if (entries[i].Value == null)
                {
                    error = $"Package entry '{tag}' has no payload.";
                    return false;
                }

                totalLength += (ulong) entries[i].Value.Length;
            }

            if (totalLength > uint.MaxValue)
            {
                error = $"Package '{path}' would exceed the 4 GiB container limit.";
                return false;
            }

            try
            {
                WritePackage(path, entries);
            }
            catch (Exception ex)
            {
                error = $"Could not write package '{path}': {ex.Message}";
                return false;
            }

            // Verify the write was good
            if (!ContentPackageReader.TryOpen(path, out var package, out string readError))
            {
                error = $"Package '{path}' failed verification after writing: {readError}";
                return false;
            }

            package.Dispose();
            return true;
        }

        private static void WritePackage(string path, IReadOnlyList<KeyValuePair<string, byte[]>> entries)
        {
            using var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
            using var writer = new BinaryWriter(stream, Encoding.ASCII, true);

            uint tableByteLength = (uint) (sizeof(uint) + entries.Count * ContentPackageReader.ENTRY_BYTE_LENGTH);
            uint offset = (uint) ContentPackageReader.HEADER_BYTE_LENGTH + tableByteLength;

            writer.Write(ContentPackageReader.MAGIC);
            writer.Write(ContentPackageReader.CONTAINER_VERSION);
            writer.Write((ushort) 0);
            writer.Write(tableByteLength);
            writer.Write((uint) entries.Count);

            for (int i = 0; i < entries.Count; i++)
            {
                var payload = entries[i].Value;
                writer.Write(Encoding.ASCII.GetBytes(entries[i].Key));
                writer.Write(offset);
                writer.Write((uint) payload.Length);
                writer.Write(ContentPackageReader.ComputeCrc32(payload, 0, payload.Length));

                offset += (uint) payload.Length;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                writer.Write(entries[i].Value);
            }

            writer.Flush();
        }

        private static bool IsValidTag(string tag)
        {
            if (tag == null || tag.Length != ContentPackageReader.TAG_BYTE_LENGTH)
            {
                return false;
            }

            bool blank = true;
            for (int i = 0; i < tag.Length; i++)
            {
                if (tag[i] < 0x20 || tag[i] > 0x7E)
                {
                    return false;
                }

                if (tag[i] != ' ')
                {
                    blank = false;
                }
            }

            return !blank;
        }
    }
#endif
}
