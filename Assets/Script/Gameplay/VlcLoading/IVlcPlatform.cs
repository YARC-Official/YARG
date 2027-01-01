#if UNITY_EDITOR || UNITY_STANDALONE
using System.Collections.Generic;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>
    /// What finding and loading a libVLC 4 needs to know about one OS.
    /// <list type="bullet">
    /// <item><see cref="ArchiveFormat"/>: the archives the drop-in folder takes, or null for none.</item>
    /// <item><see cref="LibDirCandidates"/>: where an install root may keep its libraries;
    /// <see cref="PluginDirCandidates"/>: where a library folder may keep its plugins.</item>
    /// <item><see cref="ResolveEntry"/>: follows links, aliases and shortcuts. Null when the target doesn't
    /// exist.</item>
    /// <item><see cref="ActiveLibDir"/>: the folder this process was already started with, or null. An error
    /// means that start failed, and nothing else should be tried.</item>
    /// <item><see cref="LoadedLibDir"/>: a libVLC 4 loaded some other way, or null.</item>
    /// <item><see cref="CanRetryActivation"/>: whether another folder can be tried after
    /// <see cref="Activate"/> fails.</item>
    /// </list>
    /// </summary>
    internal interface IVlcPlatform
    {
        string NightlyUrl { get; }
        string InstallInstructions { get; }
        IVlcArchiveFormat ArchiveFormat { get; }
        IEnumerable<string> StandardRoots { get; }
        IEnumerable<string> ExtraLibVlcArgs { get; }
        bool CanRetryActivation { get; }

        IEnumerable<string> LibDirCandidates(string root);
        IEnumerable<string> PluginDirCandidates(string libDir);
        LibVlcVersion ProbeLibDir(string dir);
        string ResolveEntry(string path);

        string ActiveLibDir(out string error);
        string LoadedLibDir();
        bool Activate(string libDir, out string error);
    }

    internal enum LibVlcVersion
    {
        None,
        TooOld,
        Usable,
    }
}
#endif
