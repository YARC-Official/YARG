#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>
    /// Searches for usable libVLC 4 folders, best first and only as far as the caller asks: the drop-in
    /// folder, then one that is already loaded, then the standard installs. The drop-in folder's extracted
    /// folders win over its archives, so a user can override one, and an archive is only extracted when no
    /// folder before it was usable.
    /// </summary>
    internal sealed class VlcInstallFinder
    {
        private readonly IVlcPlatform _platform;
        private readonly VlcInstallProbe _probe;
        private readonly string _dropInRoot;

        public VlcInstallFinder(IVlcPlatform platform, VlcInstallProbe probe, string dropInRoot)
        {
            _platform = platform;
            _probe = probe;
            _dropInRoot = dropInRoot;
        }

        public IEnumerable<string> UsableLibDirs(VlcSearchReport report)
        {
            report.AddSearched(_dropInRoot);
            foreach (string libDir in DropInRoots(report).SelectMany(root => _probe.UsableLibDirs(root, report)))
            {
                yield return libDir;
            }

            string loaded = _platform.LoadedLibDir();
            if (loaded != null)
            {
                yield return loaded;
            }

            foreach (string libDir in StandardRoots(report).SelectMany(root => _probe.UsableLibDirs(root, report)))
            {
                yield return libDir;
            }
        }

        private IEnumerable<string> DropInRoots(VlcSearchReport report)
        {
            if (!report.TryRead(_dropInRoot, _platform.ResolveEntry, out string root) || !Directory.Exists(root))
            {
                return Array.Empty<string>();
            }

            var entries = DropInEntries(root, report).ToList();
            var folders = entries.Where(Directory.Exists);
            var format = _platform.ArchiveFormat;
            return format == null
                ? folders
                : folders.Concat(new VlcArchiveCache(format, _probe, root).ExtractedFolders(entries, report));
        }

        private IEnumerable<string> DropInEntries(string root, VlcSearchReport report)
        {
            foreach (string entry in report.ListEntries(root, Directory.EnumerateFileSystemEntries)
                .Where(path => !Path.GetFileName(path).StartsWith(".", StringComparison.Ordinal))
                .OrderBy(path => path, StringComparer.Ordinal))
            {
                if (!report.TryRead(entry, _platform.ResolveEntry, out string resolved))
                {
                    continue;
                }
                if (resolved == null)
                {
                    report.AddProblem($"{entry} is a link or alias whose target doesn't exist.");
                    continue;
                }
                yield return resolved;
            }
        }

        private IEnumerable<string> StandardRoots(VlcSearchReport report)
        {
            foreach (string path in _platform.StandardRoots)
            {
                report.AddSearched(path);
                if (report.TryRead(path, _platform.ResolveEntry, out string root) && root != null)
                {
                    yield return root;
                }
            }
        }
    }
}
#endif
