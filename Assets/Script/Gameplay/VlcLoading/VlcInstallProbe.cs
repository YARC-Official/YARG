#if UNITY_EDITOR || UNITY_STANDALONE
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>Tells which folders of an install hold a libVLC 4 with plugins.</summary>
    internal sealed class VlcInstallProbe
    {
        private readonly IVlcPlatform _platform;

        public VlcInstallProbe(IVlcPlatform platform)
        {
            _platform = platform;
        }

        public string PluginDir(string libDir) =>
            _platform.PluginDirCandidates(libDir).FirstOrDefault(Directory.Exists);

        public IEnumerable<string> UsableLibDirs(string root, VlcSearchReport report)
        {
            foreach (string candidate in report.ListEntries(root, _platform.LibDirCandidates))
            {
                var version = _platform.ProbeLibDir(candidate);
                if (version == LibVlcVersion.TooOld)
                {
                    report.AddProblem($"skipped VLC 3 in {candidate}; YARG needs libVLC 4.");
                }
                if (version != LibVlcVersion.Usable)
                {
                    continue;
                }
                if (PluginDir(candidate) == null)
                {
                    report.AddProblem($"libVLC 4 in {candidate} has no plugins folder beside it.");
                    continue;
                }
                yield return candidate;
            }
        }
    }
}
#endif
