#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>
    /// macOS: a VLC 4 app bundle (the nightly .dmg's VLC.app) or a libVLC SDK, preloaded with dlopen.
    /// RTLD_GLOBAL lets the plugin's @rpath/libvlc.dylib and LibVLCSharp's bare-name imports bind to the image.
    /// </summary>
    internal sealed class VlcMacPlatform : VlcPreloadPlatform
    {
        private const string ALLOW_STEPS =
            "open it once and allow it under System Settings > Privacy & Security (Open Anyway)";

        private readonly string _dropInRoot;

        public VlcMacPlatform(string dropInRoot)
        {
            _dropInRoot = dropInRoot;
        }

        private static string Arch => RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x86_64";

        public override string NightlyUrl => $"https://artifacts.videolan.org/vlc/nightly-macos-{Arch}/";

        public override string InstallInstructions =>
            $"download a recent build's .dmg from {NightlyUrl} and copy its VLC.app (or a symlink or Finder " +
            $"alias to one) into {_dropInRoot}/ (create the folder if needed). A libVLC 4 SDK folder works there " +
            "too, as does the nightly VLC.app installed in /Applications.";

        public override IVlcArchiveFormat ArchiveFormat => null;

        protected override string LibVlcCoreFile => "libvlccore.dylib";
        protected override string LibVlcFile => "libvlc.dylib";

        public override IEnumerable<string> StandardRoots
        {
            get
            {
                yield return "/Applications/VLC.app";
                string home = Environment.GetEnvironmentVariable("HOME");
                if (!string.IsNullOrEmpty(home))
                {
                    yield return Path.Combine(home, "Applications", "VLC.app");
                }
            }
        }

        // The folder itself, a VLC 4 app bundle's Contents/Frameworks, or a libVLC SDK's lib/.
        public override IEnumerable<string> LibDirCandidates(string root) => new[]
        {
            root,
            Path.Combine(root, "Contents", "Frameworks"),
            Path.Combine(root, "lib"),
        };

        // A VLC.app keeps plugins beside the libraries (Contents/Frameworks/plugins); a libVLC SDK in lib/vlc/plugins.
        public override IEnumerable<string> PluginDirCandidates(string libDir) => new[]
        {
            Path.Combine(libDir, "plugins"),
            Path.Combine(libDir, "vlc", "plugins"),
        };

        // libVLC 3's library is libvlc.5.dylib; 4's is libvlc.12.dylib.
        protected override bool IsTooOld(string libDir) => File.Exists(Path.Combine(libDir, "libvlc.5.dylib"));

        // Follows symlinks and Finder aliases, then canonicalises: dyld resolves @loader_path from the
        // path a library was opened by. Null when the target doesn't exist.
        public override string ResolveEntry(string path)
        {
            if (File.Exists(path) && MacAlias.IsAlias(path))
            {
                path = MacAlias.Resolve(path);
            }
            if (!Directory.Exists(path) && !File.Exists(path))
            {
                return null;
            }
            return PosixNative.RealPath(path) ?? path;
        }

        protected override IntPtr LoadNative(string libDir, string library, out string error)
        {
            IntPtr handle = PosixNative.LoadGlobal(Path.Combine(libDir, library), out error);
            if (handle == IntPtr.Zero)
            {
                error = DescribeLoadFailure(libDir, error);
            }
            return handle;
        }

        protected override void UnloadNative(IntPtr handle) => PosixNative.Unload(handle);

        private string DescribeLoadFailure(string libDir, string dlerror)
        {
            string app = EnclosingApp(libDir);
            string bundle = app ?? libDir;
            string cause = $"couldn't load libVLC from {libDir}: {dlerror}";

            if (dlerror.Contains("incompatible architecture"))
            {
                return $"{cause}\nThis VLC isn't built for this Mac's {Arch}; use the nightly-macos-{Arch} build.";
            }
            if (bundle.Contains("/AppTranslocation/"))
            {
                return $"{cause}\nmacOS is running {bundle} from a temporary translocated copy because it was " +
                    $"downloaded and never moved. Move VLC.app with Finder, {ALLOW_STEPS}, then restart YARG.";
            }
            if (IsQuarantined(bundle) || IsQuarantined(Path.Combine(libDir, LibVlcCoreFile)) ||
                IsQuarantined(Path.Combine(libDir, LibVlcFile)))
            {
                return $"{cause}\nmacOS quarantined {bundle} when it was downloaded, and Gatekeeper is blocking " +
                    $"its libraries. To fix it, {ALLOW_STEPS}, or run\n" +
                    $"  xattr -dr com.apple.quarantine '{bundle}'\nthen restart YARG.";
            }
            if (dlerror.Contains("different Team IDs"))
            {
                return $"{cause}\nmacOS library validation refuses libraries signed by another developer in this " +
                    "build of YARG.";
            }
            if (dlerror.Contains("code signature") || dlerror.Contains("system policy"))
            {
                return $"{cause}\nmacOS refused {bundle}'s code signature. To fix it, {ALLOW_STEPS}, then restart YARG.";
            }
            return cause;
        }

        private static string EnclosingApp(string path)
        {
            for (string dir = path; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            {
                if (dir.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                {
                    return dir;
                }
            }
            return null;
        }

        private static bool IsQuarantined(string path) =>
            GetXattr(path, "com.apple.quarantine", IntPtr.Zero, UIntPtr.Zero, 0, 0) >= 0;

        [DllImport("libSystem.dylib", EntryPoint = "getxattr")]
        private static extern long GetXattr(string path, string name, IntPtr value, UIntPtr size, uint position, int options);
    }
}
#endif
