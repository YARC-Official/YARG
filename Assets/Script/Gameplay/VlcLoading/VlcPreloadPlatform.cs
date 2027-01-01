#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.Collections.Generic;
using System.IO;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>
    /// macOS and Windows: activation preloads the libraries by absolute path, so a folder that fails to load
    /// can be skipped for the next.
    /// </summary>
    internal abstract class VlcPreloadPlatform : IVlcPlatform
    {
        public abstract string NightlyUrl { get; }
        public abstract string InstallInstructions { get; }
        public abstract IVlcArchiveFormat ArchiveFormat { get; }
        public abstract IEnumerable<string> StandardRoots { get; }
        public IEnumerable<string> ExtraLibVlcArgs => Array.Empty<string>();
        public bool CanRetryActivation => true;

        protected abstract string LibVlcCoreFile { get; }
        protected abstract string LibVlcFile { get; }

        public abstract IEnumerable<string> LibDirCandidates(string root);
        public abstract IEnumerable<string> PluginDirCandidates(string libDir);
        public abstract string ResolveEntry(string path);

        protected abstract bool IsTooOld(string libDir);
        protected abstract IntPtr LoadNative(string libDir, string library, out string error);
        protected abstract void UnloadNative(IntPtr handle);

        public LibVlcVersion ProbeLibDir(string dir)
        {
            if (!File.Exists(Path.Combine(dir, LibVlcFile)) || !File.Exists(Path.Combine(dir, LibVlcCoreFile)))
            {
                return LibVlcVersion.None;
            }
            return IsTooOld(dir) ? LibVlcVersion.TooOld : LibVlcVersion.Usable;
        }

        public string ActiveLibDir(out string error)
        {
            error = null;
            return null;
        }

        public string LoadedLibDir() => null;

        // libvlc depends on libvlccore, so load that first. vlc-unity's plugin and LibVLCSharp's bare-name
        // imports bind to these already-loaded images. So on failure, unload what did load, or the next
        // candidate's libvlc would bind to it.
        public bool Activate(string libDir, out string error)
        {
            var loaded = new Stack<IntPtr>();
            foreach (string library in new[] { LibVlcCoreFile, LibVlcFile })
            {
                IntPtr handle = LoadNative(libDir, library, out error);
                if (handle == IntPtr.Zero)
                {
                    foreach (IntPtr dependency in loaded)
                    {
                        UnloadNative(dependency);
                    }
                    return false;
                }
                loaded.Push(handle);
            }
            error = null;
            return true;
        }
    }
}
#endif
