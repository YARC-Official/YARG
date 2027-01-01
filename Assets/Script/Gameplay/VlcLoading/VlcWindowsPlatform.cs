#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>
    /// Windows: a VLC 4 install or nightly .zip, preloaded with LoadLibraryEx. Untested. Windows libraries
    /// carry no version in their name, so it's read from libvlc.dll's version resource. ProductVersion is
    /// VLC's (3.0.21, 4.0.0); FileVersion is the ABI's (3.0.21, but 12.0.0 for 4).
    /// </summary>
    internal sealed class VlcWindowsPlatform : VlcPreloadPlatform
    {
        private readonly string _dropInRoot;

        public VlcWindowsPlatform(string dropInRoot)
        {
            _dropInRoot = dropInRoot;
        }

        public override string NightlyUrl => "https://artifacts.videolan.org/vlc/nightly-win64/";

        public override string InstallInstructions =>
            $"download a recent build's vlc-4.0.0-dev-win64-*.zip from {NightlyUrl} and put the .zip (or a " +
            $"folder extracted from it, or a shortcut to either) into {_dropInRoot}\\ (create the folder if " +
            "needed), or install that build with its .exe or .msi installer.";

        public override IVlcArchiveFormat ArchiveFormat =>
            new VlcZipArchive(root => LibDirCandidates(root).Select(dir => Path.Combine(dir, LibVlcFile)));

        protected override string LibVlcCoreFile => "libvlccore.dll";
        protected override string LibVlcFile => "libvlc.dll";

        // Both the nightly .exe and .msi installers use this folder.
        public override IEnumerable<string> StandardRoots => new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VideoLAN", "VLC"),
        };

        // The folder itself, or the one folder a nightly .zip holds (vlc-4.0.0-dev\).
        public override IEnumerable<string> LibDirCandidates(string root)
        {
            yield return root;
            if (Directory.Exists(root))
            {
                foreach (string sub in Directory.EnumerateDirectories(root).OrderBy(d => d, StringComparer.Ordinal))
                {
                    yield return sub;
                }
            }
        }

        // A VLC install or nightly .zip keeps plugins\ beside libvlc.dll.
        public override IEnumerable<string> PluginDirCandidates(string libDir) => new[]
        {
            Path.Combine(libDir, "plugins"),
        };

        protected override bool IsTooOld(string libDir)
        {
            try
            {
                return FileVersionInfo.GetVersionInfo(Path.Combine(libDir, LibVlcFile)).ProductMajorPart < 4;
            }
            catch (Exception ex)
            {
                VlcLog.Warning($"Couldn't read libvlc.dll's version in '{libDir}', assuming 4.x: {ex.Message}");
                return false;
            }
        }

        // Follows shortcuts to their target. Junctions and symlinks need nothing: the file APIs and
        // LoadLibraryEx follow them. Null when the target doesn't exist.
        public override string ResolveEntry(string path)
        {
            if (WindowsShortcut.IsShortcut(path))
            {
                path = WindowsShortcut.Resolve(path);
            }
            return Directory.Exists(path) || File.Exists(path) ? Path.GetFullPath(path) : null;
        }

        protected override IntPtr LoadNative(string libDir, string library, out string error)
        {
            string path = Path.Combine(libDir, library);
            IntPtr module = LoadLibraryEx(path, IntPtr.Zero, LOAD_WITH_ALTERED_SEARCH_PATH);
            error = module == IntPtr.Zero ? DescribeLoadFailure(libDir, path, Marshal.GetLastWin32Error()) : null;
            return module;
        }

        protected override void UnloadNative(IntPtr module) => FreeLibrary(module);

        private static string DescribeLoadFailure(string libDir, string path, int code)
        {
            string cause = $"couldn't load {path} (Win32 error {code})";
            return code switch
            {
                ERROR_MOD_NOT_FOUND => $"{cause}: a DLL it needs is missing from {libDir}. The VLC folder or its " +
                    "extraction is incomplete; extract the nightly .zip again.",
                ERROR_PROC_NOT_FOUND => $"{cause}: its DLLs come from different VLC builds. Use one complete nightly.",
                ERROR_BAD_EXE_FORMAT => $"{cause}: it isn't a 64-bit Windows DLL (a 32-bit VLC?). YARG needs the win64 nightly.",
                ERROR_ACCESS_DENIED => $"{cause}: access was denied (permissions, or antivirus blocking it).",
                _ => cause,
            };
        }

        private const int ERROR_ACCESS_DENIED = 5;
        private const int ERROR_MOD_NOT_FOUND = 126;
        private const int ERROR_PROC_NOT_FOUND = 127;
        private const int ERROR_BAD_EXE_FORMAT = 193;

        // Resolves the library's own dependencies from its folder rather than the game's.
        private const uint LOAD_WITH_ALTERED_SEARCH_PATH = 0x8;

        [DllImport("kernel32.dll", EntryPoint = "LoadLibraryExW", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);

        [DllImport("kernel32.dll", EntryPoint = "FreeLibrary")]
        private static extern int FreeLibrary(IntPtr module);
    }
}
#endif
