#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>
    /// VideoLAN's Windows nightly .zip. <see cref="RemoveTree"/> deletes the given files first: Windows
    /// refuses to delete a library in use, which leaves the rest of its folder intact.
    /// </summary>
    internal sealed class VlcZipArchive : IVlcArchiveFormat
    {
        private readonly Func<string, IEnumerable<string>> _filesToDeleteFirst;

        public VlcZipArchive(Func<string, IEnumerable<string>> filesToDeleteFirst)
        {
            _filesToDeleteFirst = filesToDeleteFirst;
        }

        public string Extension => ".zip";

        public ExtractionResult Extract(string archive, string dest, out string error)
        {
            try
            {
                ZipFile.ExtractToDirectory(archive, dest);
                error = null;
                return ExtractionResult.Extracted;
            }
            catch (InvalidDataException ex)
            {
                error = ex.Message;
                return ExtractionResult.BadArchive;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return ExtractionResult.CouldNotExtract;
            }
        }

        public void RemoveTree(string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }
            foreach (string file in _filesToDeleteFirst(path))
            {
                File.Delete(file);
            }
            File.Delete(Path.Combine(path, VlcArchiveCache.COMPLETE_MARKER));
            Directory.Delete(path, true);
        }
    }
}
#endif
