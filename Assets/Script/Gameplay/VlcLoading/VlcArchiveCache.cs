#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>
    /// Extracts the drop-in folder's archives, each once, into
    /// <c>.cache/&lt;extension&gt;/&lt;archive name&gt;-&lt;stamp&gt;/</c> beside them. An archive is extracted
    /// into a <c>.tmp</c> folder and moved into place with a <c>.complete</c> marker, so an interrupted one is
    /// never used. One that can't be used leaves a <c>.failed</c> file holding the reason and is skipped from
    /// then on.
    /// </summary>
    internal sealed class VlcArchiveCache
    {
        public const string CACHE_FOLDER = ".cache";
        public const string COMPLETE_MARKER = ".complete";

        private const string FAILED_SUFFIX = ".failed";
        private const string TEMP_SUFFIX = ".tmp";

        private readonly IVlcArchiveFormat _format;
        private readonly VlcInstallProbe _probe;
        private readonly string _cacheRoot;

        public VlcArchiveCache(IVlcArchiveFormat format, VlcInstallProbe probe, string dropInRoot)
        {
            _format = format;
            _probe = probe;
            _cacheRoot = Path.Combine(dropInRoot, CACHE_FOLDER, format.Extension.TrimStart('.'));
        }

        // Newest first, each extracted only as the caller asks for it. Extractions whose archive is gone
        // come last, and only while there's an archive: removing them all stops their use.
        public IEnumerable<string> ExtractedFolders(IEnumerable<string> entries, VlcSearchReport report)
        {
            var tried = new HashSet<string>();
            foreach (string archive in entries.Where(IsArchive).OrderByDescending(File.GetLastWriteTimeUtc))
            {
                string cache = Path.Combine(_cacheRoot, CacheName(archive));
                tried.Add(cache);
                if (IsComplete(cache) || TryExtract(archive, cache, tried, report))
                {
                    yield return cache;
                }
            }

            if (tried.Count == 0 || !Directory.Exists(_cacheRoot))
            {
                yield break;
            }
            foreach (string cache in report.ListEntries(_cacheRoot, Directory.EnumerateDirectories)
                .Where(dir => !tried.Contains(dir) && !dir.EndsWith(TEMP_SUFFIX, StringComparison.Ordinal) && IsComplete(dir))
                .OrderByDescending(dir => File.GetLastWriteTimeUtc(Path.Combine(dir, COMPLETE_MARKER))))
            {
                yield return cache;
            }
        }

        private bool IsArchive(string path) =>
            File.Exists(path) &&
            Path.GetExtension(path).Equals(_format.Extension, StringComparison.OrdinalIgnoreCase);

        private static bool IsComplete(string cache) => File.Exists(Path.Combine(cache, COMPLETE_MARKER));

        private static string CacheName(string archive)
        {
            var info = new FileInfo(archive);
            int stamp = (info.Length ^ info.LastWriteTimeUtc.Ticks).GetHashCode();
            return $"{Path.GetFileNameWithoutExtension(archive)}-{stamp:x8}";
        }

        private bool TryExtract(string archive, string cache, ICollection<string> tried, VlcSearchReport report)
        {
            string failedMarker = cache + FAILED_SUFFIX;
            try
            {
                if (File.Exists(failedMarker))
                {
                    report.AddProblem($"skipped {archive}, which failed before: {File.ReadAllText(failedMarker)} " +
                        $"Replace it, or delete {failedMarker} to try it again.");
                    return false;
                }

                string error = Extract(archive, cache, failedMarker);
                if (error != null)
                {
                    report.AddProblem($"extracting {archive} failed: {error}");
                    return false;
                }
                RemoveOldExtractions(tried);
                return true;
            }
            catch (Exception ex)
            {
                report.AddProblem($"extracting {archive} failed: {ex.Message}");
                return false;
            }
        }

        private string Extract(string archive, string cache, string failedMarker)
        {
            string tmp = cache + TEMP_SUFFIX;
            _format.RemoveTree(tmp);
            Directory.CreateDirectory(_cacheRoot);

            VlcLog.Info($"Extracting {archive}; this happens once per archive and can take a minute.");
            var timer = Stopwatch.StartNew();
            var result = _format.Extract(archive, tmp, out string error);
            if (result == ExtractionResult.Extracted && !_probe.UsableLibDirs(tmp, new VlcSearchReport()).Any())
            {
                result = ExtractionResult.BadArchive;
                error = "it holds no libVLC 4 with plugins.";
            }
            if (result == ExtractionResult.BadArchive)
            {
                File.WriteAllText(failedMarker, error);
            }
            if (result != ExtractionResult.Extracted)
            {
                _format.RemoveTree(tmp);
                return error;
            }

            _format.RemoveTree(cache);
            File.WriteAllText(Path.Combine(tmp, COMPLETE_MARKER), archive);
            Directory.Move(tmp, cache);
            VlcLog.Info($"Extracted {archive} in {timer.Elapsed.TotalSeconds:F1}s.");
            return null;
        }

        // Older extractions are removed once the new one has extracted, so a broken new archive leaves
        // the working old one in place. Those already tried are newer, and stay, as does one another YARG
        // has loaded on Windows: its libvlc.dll can't be deleted, so RemoveTree tries that before anything else.
        private void RemoveOldExtractions(ICollection<string> keep)
        {
            foreach (string old in Directory.GetDirectories(_cacheRoot).Where(dir => !keep.Contains(dir)))
            {
                try
                {
                    _format.RemoveTree(old);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    VlcLog.Info($"Couldn't remove the old extraction {old}, which may be in use: {ex.Message}");
                }
            }
        }
    }
}
#endif
