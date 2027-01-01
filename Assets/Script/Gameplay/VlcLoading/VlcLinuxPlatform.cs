#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>
    /// Linux: VideoLAN's nightly .snap, or a folder extracted from one. Unity loads vlc-unity's plugin
    /// before graphics init (its Vulkan renderer needs that), and the plugin needs libvlc.so.12, which
    /// only the library search path can supply. glibc fixes that path at exec, so the player re-executes
    /// itself with the nightly on LD_LIBRARY_PATH: same PID and arguments. The Editor can't, so it logs
    /// the command to start the Editor with instead.
    /// </summary>
    internal sealed class VlcLinuxPlatform : IVlcPlatform
    {
        // Set across the relaunch: the original LD_LIBRARY_PATH ("" if unset), which also stops a second one.
        private const string RELAUNCH_ENV = "YARG_VLC_RELAUNCH";

        private const string PLUGIN_FILE = "libVLCUnityPlugin.so";
        // libVLC 4's SONAME (3's is libvlc.so.5).
        private const string LIBVLC_SONAME = "libvlc.so.12";

        private const int NVIDIA_VENDOR_ID = 0x10DE;
        private const string NVIDIA_VENDOR_NAME = "NVIDIA";

        private readonly string _dropInRoot;

        public VlcLinuxPlatform(string dropInRoot)
        {
            _dropInRoot = dropInRoot;
        }

        public string NightlyUrl => "https://artifacts.videolan.org/vlc/nightly-snap/";

        public string InstallInstructions =>
            $"download a recent build's vlc_4.0.0-dev-*_amd64.snap from {NightlyUrl} and put it (or a folder " +
            $"extracted from it, or a symlink to either) into {_dropInRoot}/ (create the folder if needed). " +
            "Extracting it needs unsquashfs (the squashfs-tools package)." +
#if UNITY_EDITOR
            " The Editor then logs the command to restart it with so it can load the snap.";
#else
            "";
#endif

        public IVlcArchiveFormat ArchiveFormat => new VlcSnapArchive(_dropInRoot);

        // No standard install locations: a system libVLC 4 is already on the library search path, so
        // LoadedLibDir finds it mapped.
        public IEnumerable<string> StandardRoots => Array.Empty<string>();

        public bool CanRetryActivation => false;

        private static bool IsNvidia =>
            SystemInfo.graphicsDeviceVendorID == NVIDIA_VENDOR_ID ||
            SystemInfo.graphicsDeviceVendor.IndexOf(NVIDIA_VENDOR_NAME, StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>
        /// Whether videos must play through <c>VlcCpuMediaPlayer</c>, whose remarks say why.
        /// </summary>
        public static bool NeedsCpuOutput =>
            IsNvidia && SystemInfo.graphicsDeviceType == GraphicsDeviceType.Vulkan;

        // VLC only supports the nvdec GL interop on its own GLX output, not on the external context
        // vlc-unity renders into, so the video would freeze on its first frame. Not --codec=avcodec: it
        // also rules out dav1d, and AV1 then delivers no pictures. Matches VLCMediaPlayer.CreateLibVLC.
        public IEnumerable<string> ExtraLibVlcArgs => IsNvidia ? new[] { "--no-hw-dec" } : Array.Empty<string>();

        public IEnumerable<string> LibDirCandidates(string root) => new[]
        {
            root,
            Path.Combine(root, "lib"),
            Path.Combine(root, "usr", "lib"),
        };

        public IEnumerable<string> PluginDirCandidates(string libDir) => new[]
        {
            Path.Combine(libDir, "vlc", "plugins"),
        };

        public LibVlcVersion ProbeLibDir(string dir)
        {
            if (File.Exists(Path.Combine(dir, LIBVLC_SONAME)))
            {
                return LibVlcVersion.Usable;
            }
            return File.Exists(Path.Combine(dir, "libvlc.so.5")) ? LibVlcVersion.TooOld : LibVlcVersion.None;
        }

        public string ResolveEntry(string path) => PosixNative.RealPath(path);

        public string ActiveLibDir(out string error)
        {
            error = null;
#if !UNITY_EDITOR
            string original = Environment.GetEnvironmentVariable(RELAUNCH_ENV);
            if (original != null)
            {
                // Activate puts the library folder first.
                string libDir = Environment.GetEnvironmentVariable("LD_LIBRARY_PATH")!.Split(':')[0];
                // Put LD_LIBRARY_PATH back so programs YARG starts don't inherit the nightly; this process's
                // own search list keeps it.
                Environment.SetEnvironmentVariable("LD_LIBRARY_PATH", original.Length > 0 ? original : null);
                Environment.SetEnvironmentVariable(RELAUNCH_ENV, null);
                if (MappedFile(PLUGIN_FILE) != null)
                {
                    return libDir;
                }
                error = DescribeRelaunchFailure(libDir);
            }
#endif
            return null;
        }

        // Loaded some other way: the user's own LD_LIBRARY_PATH, or a system libVLC 4.
        public string LoadedLibDir()
        {
            string mapped = MappedFile(LIBVLC_SONAME);
            if (mapped != null)
            {
                return Path.GetDirectoryName(mapped);
            }
#if UNITY_EDITOR
            // The Editor loads the plugin on first use, so libvlc can be reachable without being mapped yet.
            return (Environment.GetEnvironmentVariable("LD_LIBRARY_PATH") ?? string.Empty).Split(':')
                .FirstOrDefault(dir => dir.Length > 0 && ProbeLibDir(dir) == LibVlcVersion.Usable);
#else
            return null;
#endif
        }

        private bool IsLoadedLibDir(string libDir)
        {
            string loaded = LoadedLibDir();
            return loaded != null &&
                ResolveEntry(Path.Combine(loaded, LIBVLC_SONAME)) == ResolveEntry(Path.Combine(libDir, LIBVLC_SONAME));
        }

        public bool Activate(string libDir, out string error)
        {
            if (IsLoadedLibDir(libDir))
            {
                error = null;
                return true;
            }

            var dirs = new List<string> { libDir };
            // libVLC's plugin helpers (libvlc_xcb_events, libvlc_pulse, libvlc_vdpau). Plugins look for
            // them through a RUNPATH of /usr/lib/vlc, which is wrong once the snap is extracted.
            string helperDir = Path.Combine(libDir, "vlc");
            if (Directory.Exists(helperDir))
            {
                dirs.Add(helperDir);
            }

            int linked = 0;
            try
            {
                string gapDir = VlcBundledLibraries.LinkMissingFromSystem(
                    libDir, Path.Combine(_dropInRoot, VlcArchiveCache.CACHE_FOLDER, "bundle-libs"), out linked);
                if (gapDir != null)
                {
                    dirs.Add(gapDir);
                }
            }
            catch (Exception ex)
            {
                VlcLog.Warning($"Couldn't link the nightly's bundled libraries: {ex}");
            }

            string ldPath = Environment.GetEnvironmentVariable("LD_LIBRARY_PATH") ?? string.Empty;
            if (ldPath.Length > 0)
            {
                dirs.Add(ldPath);
            }
            string searchPath = string.Join(":", dirs);

#if UNITY_EDITOR
            error = DescribeEditorRestart(libDir, searchPath);
#else
            error = Relaunch(libDir, searchPath, ldPath, linked);
#endif
            return false;
        }

#if UNITY_EDITOR
        private string DescribeEditorRestart(string libDir, string searchPath)
        {
            string editor = ResolveEntry("/proc/self/exe");
            string project = Path.GetDirectoryName(Application.dataPath);
            string error = $"found libVLC 4 in {libDir}, but the Editor can't put it on the library search path itself. " +
                $"Start the Editor with it:\n  LD_LIBRARY_PATH=\"{searchPath}\" \"{editor}\" -projectPath \"{project}\"";
            if (File.Exists("/.flatpak-info"))
            {
                error += "\nThis Editor runs in Flatpak, whose runtime can't load the snap's libraries; use a " +
                    "non-Flatpak Editor.";
            }
            return error;
        }
#else
        private static string Relaunch(string libDir, string searchPath, string originalPath, int linked)
        {
            var env = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>()
                .Where(e => (string) e.Key != "LD_LIBRARY_PATH")
                .Select(e => $"{e.Key}={e.Value}")
                .Append($"LD_LIBRARY_PATH={searchPath}")
                .Append($"{RELAUNCH_ENV}={originalPath}");

            VlcLog.Info($"Relaunching with libVLC from {libDir} (and {linked} bundled libraries the system lacks) " +
                "on LD_LIBRARY_PATH.");
            // Arrays end in null: execve takes NULL-terminated char* arrays. Returns only on failure.
            Execve("/proc/self/exe", Environment.GetCommandLineArgs().Append(null).ToArray(), env.Append(null).ToArray());
            return $"relaunching with libVLC from {libDir} failed (errno {Marshal.GetLastWin32Error()}).";
        }

        [DllImport("libc.so.6", EntryPoint = "execve", SetLastError = true)]
        private static extern int Execve(string path, string[] argv, string[] envp);
#endif

        // Loading libvlc ourselves reports why the plugin couldn't.
        private static string DescribeRelaunchFailure(string libDir)
        {
            string cause = $"relaunched with libVLC from {libDir}, but {PLUGIN_FILE} still didn't load";
            if (PosixNative.LoadGlobal(Path.Combine(libDir, LIBVLC_SONAME), out string dlerror) != IntPtr.Zero)
            {
                return $"{cause}; libvlc itself loads, so see the 'Plugins: Couldn't open' line near the top of this log.";
            }

            if (dlerror.Contains("GLIBC_"))
            {
                return $"{cause}: {dlerror}\nThis libVLC needs a newer glibc than this system has; the nightly " +
                    "snap targets Ubuntu 24.04 (glibc 2.39).";
            }
            if (dlerror.Contains("wrong ELF class"))
            {
                return $"{cause}: {dlerror}\nThis libVLC is built for another CPU architecture.";
            }
            return $"{cause}: {dlerror}";
        }

        // The first mapped file whose name starts with fileNamePrefix.
        private static string MappedFile(string fileNamePrefix) =>
            File.ReadLines("/proc/self/maps")
                .Select(line => line.IndexOf('/') is var i && i >= 0 ? line.Substring(i) : null)
                .FirstOrDefault(path => path != null && Path.GetFileName(path).StartsWith(fileNamePrefix, StringComparison.Ordinal));
    }
}
#endif
