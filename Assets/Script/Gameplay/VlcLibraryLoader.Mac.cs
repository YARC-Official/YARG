#if UNITY_EDITOR_OSX || (UNITY_STANDALONE_OSX && !UNITY_EDITOR)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

// macOS: a VLC 4 app bundle (the nightly .dmg's VLC.app) or a libVLC SDK, preloaded with dlopen.
public static partial class VlcLibraryLoader
{
    private static string NightlyUrl =>
        "https://artifacts.videolan.org/vlc/nightly-macos-" +
        (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x86_64") + "/";

    private static string InstallInstructions =>
        $"download a recent build's .dmg from {NightlyUrl} and copy its VLC.app (or a symlink or Finder " +
        $"alias to one) into {DropInRoot}/ (create the folder if needed). A libVLC 4 SDK folder works there " +
        "too, as does the nightly VLC.app installed in /Applications.";

    private static string ArchiveExtension => null;

    private static ExtractionResult ExtractArchive(string archive, string dest, out string error) =>
        throw new NotSupportedException();

    private static void RemoveTree(string path) => throw new NotSupportedException();

    private static IEnumerable<string> StandardRoots()
    {
        yield return "/Applications/VLC.app";
        string home = Environment.GetEnvironmentVariable("HOME");
        if (!string.IsNullOrEmpty(home))
        {
            yield return Path.Combine(home, "Applications", "VLC.app");
        }
    }

    // The folder itself, a VLC 4 app bundle's Contents/Frameworks, or a libVLC SDK's lib/.
    private static IEnumerable<string> LibDirCandidates(string root) => new[]
    {
        root,
        Path.Combine(root, "Contents", "Frameworks"),
        Path.Combine(root, "lib"),
    };

    // A VLC.app keeps plugins beside the libraries (Contents/Frameworks/plugins); a libVLC SDK in lib/vlc/plugins.
    private static IEnumerable<string> PluginDirCandidates(string libDir) => new[]
    {
        Path.Combine(libDir, "plugins"),
        Path.Combine(libDir, "vlc", "plugins"),
    };

    // libVLC 3's library is libvlc.5.dylib; 4's is libvlc.12.dylib.
    private static LibVlcVersion ProbeLibDir(string dir)
    {
        if (!File.Exists(Path.Combine(dir, LIBVLC_FILE)) || !File.Exists(Path.Combine(dir, LIBVLCCORE_FILE)))
        {
            return LibVlcVersion.None;
        }
        return File.Exists(Path.Combine(dir, "libvlc.5.dylib")) ? LibVlcVersion.TooOld : LibVlcVersion.Usable;
    }

    private const string LIBVLCCORE_FILE = "libvlccore.dylib";
    private const string LIBVLC_FILE = "libvlc.dylib";

    private static string DescribeLoadFailure(string libDir, string dlerror)
    {
        string app = EnclosingApp(libDir);
        string bundle = app ?? libDir;
        string cause = $"couldn't load libVLC from {libDir}: {dlerror}";

        if (dlerror.Contains("incompatible architecture"))
        {
            string arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x86_64";
            return $"{cause}\nThis VLC isn't built for this Mac's {arch}; use the nightly-macos-{arch} build.";
        }
        if (bundle.Contains("/AppTranslocation/"))
        {
            return $"{cause}\nmacOS is running {bundle} from a temporary translocated copy because it was " +
                "downloaded and never moved. Move VLC.app with Finder, open it once and allow it under " +
                "System Settings > Privacy & Security (Open Anyway), then restart YARG.";
        }
        if (IsQuarantined(bundle) || IsQuarantined(Path.Combine(libDir, LIBVLCCORE_FILE)) ||
            IsQuarantined(Path.Combine(libDir, LIBVLC_FILE)))
        {
            return $"{cause}\nmacOS quarantined {bundle} when it was downloaded, and Gatekeeper is blocking " +
                "its libraries. Open it once and allow it under System Settings > Privacy & Security " +
                "(Open Anyway), or run\n" +
                $"  xattr -dr com.apple.quarantine '{bundle}'\nthen restart YARG.";
        }
        if (dlerror.Contains("different Team IDs"))
        {
            return $"{cause}\nmacOS library validation refuses libraries signed by another developer in this " +
                "build of YARG.";
        }
        if (dlerror.Contains("code signature") || dlerror.Contains("system policy"))
        {
            return $"{cause}\nmacOS refused its code signature. Open {bundle} once and allow it under System " +
                "Settings > Privacy & Security (Open Anyway), " +
                "then restart YARG.";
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

    // Follows symlinks and Finder aliases, then canonicalises: dyld resolves @loader_path from the
    // path a library was opened by. Null when the target doesn't exist.
    private static string ResolveEntry(string path)
    {
        if (File.Exists(path) && IsAlias(path))
        {
            path = ResolveAlias(path);
            if (path == null)
            {
                return null;
            }
        }
        if (!Directory.Exists(path) && !File.Exists(path))
        {
            return null;
        }

        IntPtr resolved = RealPath(path, IntPtr.Zero);
        if (resolved == IntPtr.Zero)
        {
            return path;
        }
        try
        {
            return Marshal.PtrToStringAnsi(resolved);
        }
        finally
        {
            Free(resolved);
        }
    }

    // Finder aliases are bookmark files: "book", 4 bytes, "mark".
    private static bool IsAlias(string path)
    {
        var header = new byte[12];
        using (var stream = File.OpenRead(path))
        {
            if (stream.Read(header, 0, header.Length) != header.Length)
            {
                return false;
            }
        }
        return Encoding.ASCII.GetString(header, 0, 4) == "book" && Encoding.ASCII.GetString(header, 8, 4) == "mark";
    }

    private static string ResolveAlias(string path)
    {
        byte[] utf8 = Encoding.UTF8.GetBytes(path);
        IntPtr url = CFURLCreateFromFileSystemRepresentation(IntPtr.Zero, utf8, utf8.Length, 0);
        IntPtr bookmark = IntPtr.Zero;
        IntPtr target = IntPtr.Zero;
        try
        {
            if (url == IntPtr.Zero ||
                (bookmark = CFURLCreateBookmarkDataFromFile(IntPtr.Zero, url, IntPtr.Zero)) == IntPtr.Zero ||
                (target = CFURLCreateByResolvingBookmarkData(IntPtr.Zero, bookmark,
                    BOOKMARK_RESOLUTION_WITHOUT_UI | BOOKMARK_RESOLUTION_WITHOUT_MOUNTING,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero)) == IntPtr.Zero)
            {
                return null;
            }

            var buffer = new byte[4096];
            if (CFURLGetFileSystemRepresentation(target, 1, buffer, buffer.Length) == 0)
            {
                return null;
            }
            return Encoding.UTF8.GetString(buffer, 0, Array.IndexOf(buffer, (byte) 0));
        }
        finally
        {
            foreach (IntPtr cf in new[] { target, bookmark, url }.Where(p => p != IntPtr.Zero))
            {
                CFRelease(cf);
            }
        }
    }

    // NativeLibrary isn't available at this project's API compatibility level, hence raw dlopen.
    [DllImport("libSystem.dylib", EntryPoint = "dlopen")]
    private static extern IntPtr Dlopen(string path, int mode);

    [DllImport("libSystem.dylib", EntryPoint = "dlerror")]
    private static extern IntPtr Dlerror();

    [DllImport("libSystem.dylib", EntryPoint = "dlclose")]
    private static extern int Dlclose(IntPtr handle);

    private const int RTLD_NOW_GLOBAL = 0x2 | 0x8;

    // RTLD_GLOBAL lets the plugin's @rpath/libvlc.dylib and LibVLCSharp's bare-name imports bind to the image.
    private static IntPtr LoadNative(string libDir, string library, out string error)
    {
        string path = Path.Combine(libDir, library);
        // Binds the import (its first-call resolution runs dlopen/dlsym, clearing the error) and
        // clears any stale error, so the one read below is this dlopen's.
        Dlerror();
        IntPtr handle = Dlopen(path, RTLD_NOW_GLOBAL);
        error = handle == IntPtr.Zero
            ? DescribeLoadFailure(libDir, Marshal.PtrToStringAnsi(Dlerror()) ?? $"dlopen failed for '{path}'")
            : null;
        return handle;
    }

    private static void UnloadNative(IntPtr handle) => Dlclose(handle);

    [DllImport("libSystem.dylib", EntryPoint = "getxattr")]
    private static extern long GetXattr(string path, string name, IntPtr value, UIntPtr size, uint position, int options);

    [DllImport("libSystem.dylib", EntryPoint = "realpath")]
    private static extern IntPtr RealPath(string path, IntPtr resolved);

    [DllImport("libSystem.dylib", EntryPoint = "free")]
    private static extern void Free(IntPtr pointer);

    private const string CORE_FOUNDATION = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const ulong BOOKMARK_RESOLUTION_WITHOUT_UI = 1 << 8;
    private const ulong BOOKMARK_RESOLUTION_WITHOUT_MOUNTING = 1 << 9;

    [DllImport(CORE_FOUNDATION)]
    private static extern IntPtr CFURLCreateFromFileSystemRepresentation(IntPtr allocator, byte[] buffer, long length, byte isDirectory);

    [DllImport(CORE_FOUNDATION)]
    private static extern IntPtr CFURLCreateBookmarkDataFromFile(IntPtr allocator, IntPtr fileUrl, IntPtr error);

    [DllImport(CORE_FOUNDATION)]
    private static extern IntPtr CFURLCreateByResolvingBookmarkData(IntPtr allocator, IntPtr bookmark, ulong options,
        IntPtr relativeTo, IntPtr properties, IntPtr isStale, IntPtr error);

    [DllImport(CORE_FOUNDATION)]
    private static extern byte CFURLGetFileSystemRepresentation(IntPtr url, byte resolveAgainstBase, byte[] buffer, long length);

    [DllImport(CORE_FOUNDATION)]
    private static extern void CFRelease(IntPtr cf);
}
#endif
