#if (UNITY_STANDALONE_OSX || UNITY_STANDALONE_WIN) && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;
using Debug = UnityEngine.Debug;
#if UNITY_STANDALONE_WIN
using System.Diagnostics;
using System.IO.Compression;
#endif

/// <summary>
/// Lets a macOS or Windows build use a libVLC 4 nightly. YARG ships no libVLC. Searched in order:
/// <list type="bullet">
/// <item>the drop-in folder, <c>&lt;persistentDataPath&gt;/vlc/</c>
/// (<c>~/Library/Application Support/YARC/YARG/vlc/</c>, <c>%USERPROFILE%\AppData\LocalLow\YARC\YARG\vlc\</c>):
/// a <c>VLC.app</c> from the nightly <c>.dmg</c> on macOS, the nightly <c>.zip</c> (extracted once) or
/// an extracted folder on Windows;</item>
/// <item>a normally installed VLC 4 (<c>/Applications/VLC.app</c>, <c>~/Applications/VLC.app</c>;
/// <c>%ProgramFiles%\VideoLAN\VLC</c>). VLC 3 is skipped.</item>
/// </list>
/// <para>
/// It preloads libvlccore and libvlc by absolute path, before vlc-unity's <c>OnLoad</c> first calls the
/// plugin at <c>BeforeSceneLoad</c>. A <c>[DllImport]</c> whose library fails to load keeps failing for
/// the rest of the process, and the plugin needs libvlc. Once libvlc is loaded, the plugin's own
/// dependency and LibVLCSharp's bare-name <c>libvlc</c> imports bind to it. No relaunch is needed:
/// unlike Linux's Vulkan renderer, nothing needs the plugin before graphics init here.
/// </para>
/// <para>
/// <c>VLC_PLUGIN_PATH</c> needs no handling: libVLC 4 always browses its default plugin folder
/// (relative to libvlccore), and treats <c>VLC_PLUGIN_PATH</c>, which LibVLCSharp's
/// <c>Core.Initialize</c> overwrites with paths inside the game, as extra folders.
/// </para>
/// </summary>
public static partial class VlcNightlyLauncher
{
    // AfterAssembliesLoaded runs before BeforeSceneLoad, where vlc-unity's OnLoad first calls the plugin.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
    private static void PreloadNightly()
    {
        try
        {
            string root = Path.Combine(Application.persistentDataPath, "vlc");
            string libDir = FindLibDir(root);
            if (libDir == null)
            {
                Debug.Log($"[VlcNightly] No libVLC 4 found in {root} or a VLC install; using Unity's video player.");
                return;
            }

            if (!LoadLibraries(libDir, out string error))
            {
                Debug.LogWarning($"[VlcNightly] Couldn't load libVLC from {libDir}; using Unity's video player. " +
                    $"{error}{LoadFailureHint}");
                return;
            }

            Debug.Log($"[VlcNightly] Using libVLC from {libDir}");
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[VlcNightly] Couldn't set up libVLC, using Unity's video player: {ex}");
        }
    }

    private static string FindLibDir(string root)
    {
        var roots = new List<string>();
        if (Directory.Exists(root))
        {
            roots.AddRange(Directory.EnumerateDirectories(root)
                .Where(d => !Path.GetFileName(d).StartsWith(".", StringComparison.Ordinal))
                .OrderBy(d => d, StringComparer.Ordinal));
#if UNITY_STANDALONE_WIN
            string extracted = ExtractNewestZip(root);
            if (extracted != null)
            {
                roots.Add(extracted);
            }
#endif
        }
        roots.AddRange(StandardRoots());

        foreach (string candidate in roots.SelectMany(LibDirCandidates))
        {
            if (!HasLibVlc(candidate))
            {
                continue;
            }
            if (IsVlc3(candidate))
            {
                Debug.Log($"[VlcNightly] Skipping VLC 3 in {candidate}; YARG needs libVLC 4.");
                continue;
            }
            return candidate;
        }
        return null;
    }

#if UNITY_STANDALONE_OSX
    private const string LoadFailureHint =
        " If VLC.app came from a download and was never opened, macOS may be blocking its libraries: " +
        "open it once (right-click > Open), then restart YARG.";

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

    private static bool HasLibVlc(string dir) =>
        File.Exists(Path.Combine(dir, "libvlc.dylib")) && File.Exists(Path.Combine(dir, "libvlccore.dylib"));

    // libVLC 3's library is libvlc.5.dylib; 4's is libvlc.12.dylib.
    private static bool IsVlc3(string dir) => File.Exists(Path.Combine(dir, "libvlc.5.dylib"));

    // libvlc depends on libvlccore, so load that first. RTLD_GLOBAL lets the plugin's @rpath/libvlc.dylib
    // and LibVLCSharp's bare-name imports bind to these images.
    private static bool LoadLibraries(string dir, out string error) =>
        Dlopen(Path.Combine(dir, "libvlccore.dylib"), out error) &&
        Dlopen(Path.Combine(dir, "libvlc.dylib"), out error);

    // NativeLibrary isn't available at this project's API compatibility level, hence raw dlopen.
    [DllImport("libSystem.dylib", EntryPoint = "dlopen")]
    private static extern IntPtr DlopenNative(string path, int mode);

    [DllImport("libSystem.dylib", EntryPoint = "dlerror")]
    private static extern IntPtr Dlerror();

    private const int RTLD_NOW_GLOBAL = 0x2 | 0x8;

    private static bool Dlopen(string path, out string error)
    {
        // Binds the import (its first-call resolution runs dlopen/dlsym, clearing the error) and
        // clears any stale error, so the one read below is this dlopen's.
        Dlerror();
        if (DlopenNative(path, RTLD_NOW_GLOBAL) != IntPtr.Zero)
        {
            error = null;
            return true;
        }
        error = Marshal.PtrToStringAnsi(Dlerror()) ?? $"dlopen failed for '{path}'";
        return false;
    }
#endif

#if UNITY_STANDALONE_WIN
    private const string LoadFailureHint = "";

    // Both the nightly .exe and .msi installers use this folder.
    private static IEnumerable<string> StandardRoots() => new[]
    {
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VideoLAN", "VLC"),
    };

    // The folder itself, or the one folder a nightly .zip holds (vlc-4.0.0-dev\).
    private static IEnumerable<string> LibDirCandidates(string root)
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

    private static bool HasLibVlc(string dir) =>
        File.Exists(Path.Combine(dir, "libvlc.dll")) && File.Exists(Path.Combine(dir, "libvlccore.dll"));

    // Windows libraries carry no version in their name; read it from libvlc.dll's version resource.
    // ProductVersion is VLC's (3.0.21, 4.0.0); FileVersion is the ABI's (3.0.21, but 12.0.0 for 4).
    private static bool IsVlc3(string dir)
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(Path.Combine(dir, "libvlc.dll")).ProductMajorPart < 4;
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[VlcNightly] Couldn't read libvlc.dll's version in '{dir}', assuming 4.x: {ex.Message}");
            return false;
        }
    }

    // Extracts the newest nightly .zip once, into root\.cache\zip\<zip name>\. Returns that folder.
    private static string ExtractNewestZip(string root)
    {
        string zip = Directory.EnumerateFiles(root, "*.zip")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        if (zip == null)
        {
            return null;
        }

        string cacheRoot = Path.Combine(root, ".cache", "zip");
        string cache = Path.Combine(cacheRoot, Path.GetFileNameWithoutExtension(zip));
        string marker = Path.Combine(cache, ".complete");
        if (File.Exists(marker))
        {
            return cache;
        }

        // Only one nightly is kept: also clears an interrupted extraction (<name>.tmp).
        Directory.CreateDirectory(cacheRoot);
        foreach (string old in Directory.EnumerateDirectories(cacheRoot))
        {
            Directory.Delete(old, true);
        }

        string tmp = cache + ".tmp";
        Debug.Log($"[VlcNightly] Extracting {zip}; this happens once per nightly.");
        var timer = Stopwatch.StartNew();
        try
        {
            ZipFile.ExtractToDirectory(zip, tmp);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[VlcNightly] Extracting {zip} failed: {ex.Message}");
            if (Directory.Exists(tmp))
            {
                Directory.Delete(tmp, true);
            }
            return null;
        }

        Directory.Move(tmp, cache);
        File.WriteAllText(marker, zip);
        Debug.Log($"[VlcNightly] Extracted {zip} in {timer.Elapsed.TotalSeconds:F1}s.");
        return cache;
    }

    // libvlc depends on libvlccore, so load that first. Windows binds the plugin's libvlc.dll import
    // and LibVLCSharp's bare-name imports to an already-loaded module with the same base name.
    private static bool LoadLibraries(string dir, out string error) =>
        LoadLibrary(Path.Combine(dir, "libvlccore.dll"), out error) &&
        LoadLibrary(Path.Combine(dir, "libvlc.dll"), out error);

    // Resolves the library's own dependencies from its folder rather than the game's.
    private const uint LOAD_WITH_ALTERED_SEARCH_PATH = 0x8;

    [DllImport("kernel32.dll", EntryPoint = "LoadLibraryExW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);

    private static bool LoadLibrary(string path, out string error)
    {
        if (LoadLibraryEx(path, IntPtr.Zero, LOAD_WITH_ALTERED_SEARCH_PATH) != IntPtr.Zero)
        {
            error = null;
            return true;
        }
        error = $"LoadLibraryEx failed for '{path}' (Win32 error {Marshal.GetLastWin32Error()})";
        return false;
    }
#endif
}
#endif
