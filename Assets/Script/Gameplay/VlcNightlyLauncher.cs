#if UNITY_STANDALONE_LINUX && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// Lets a Linux build use a libVLC 4 nightly the user dropped into
/// <c>~/.config/unity3d/YARC/YARG/vlc/</c>: VideoLAN's nightly <c>.snap</c> file, or a folder
/// extracted from one. YARG ships no libVLC.
/// <para>
/// Unity loads vlc-unity's plugin before graphics init (its Vulkan renderer needs that), and the
/// plugin needs <c>libvlc.so.12</c>, which only the library search path can supply. glibc fixes that
/// path at exec, so when the plugin didn't load, this extracts the snap (once), then re-executes the
/// player with the nightly on <c>LD_LIBRARY_PATH</c>: same PID and arguments.
/// </para>
/// <para>macOS and Windows: see VlcNightlyLauncher.MacWindows.cs.</para>
/// </summary>
public static partial class VlcNightlyLauncher
{
    // Set across the relaunch: the original LD_LIBRARY_PATH ("" if unset), which also stops a second one.
    private const string RELAUNCH_ENV = "YARG_VLC_RELAUNCH";
    // Set across the relaunch, for the log line.
    private const string LIB_DIR_ENV = "YARG_VLC_LIB_DIR";
    // Set across the relaunch, applied once vlc-unity's OnLoad has set its own value.
    private const string PLUGIN_PATH_ENV = "YARG_VLC_PLUGIN_PATH";

    private const string PLUGIN_FILE = "libVLCUnityPlugin.so";

    // BeforeSceneLoad: the earliest managed code runs. Nothing has used VLC yet.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void RelaunchWithNightly()
    {
        try
        {
            string original = Environment.GetEnvironmentVariable(RELAUNCH_ENV);
            if (original != null)
            {
                // Relaunched. Put LD_LIBRARY_PATH back so programs YARG starts don't inherit the
                // nightly; this process's own search list keeps it.
                Environment.SetEnvironmentVariable("LD_LIBRARY_PATH", original.Length > 0 ? original : null);
                Environment.SetEnvironmentVariable(RELAUNCH_ENV, null);
                string usedDir = Environment.GetEnvironmentVariable(LIB_DIR_ENV);
                Environment.SetEnvironmentVariable(LIB_DIR_ENV, null);
                if (MappedFile(PLUGIN_FILE) != null)
                {
                    Debug.Log($"[VlcNightly] Using libVLC from {usedDir}");
                }
                else
                {
                    Debug.LogWarning($"[VlcNightly] Relaunched with libVLC from {usedDir}, but {PLUGIN_FILE} still " +
                        "didn't load; see the 'Plugins: Couldn't open' line near the top of this log.");
                }
                return;
            }

            // Found some other way (vlc/run-linux-nightly.sh, the user's own LD_LIBRARY_PATH).
            if (MappedFile(PLUGIN_FILE) != null)
            {
                return;
            }

            string root = Path.Combine(Application.persistentDataPath, "vlc");
            if (!Directory.Exists(root))
            {
                return;
            }

            string libDir = ResolveLibDir(root);
            if (libDir == null)
            {
                return;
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
                string gapDir = LinkBundledLibrariesMissingFromSystem(root, libDir, out linked);
                if (gapDir != null)
                {
                    dirs.Add(gapDir);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[VlcNightly] Couldn't link the nightly's bundled libraries: {ex}");
            }

            string ldPath = Environment.GetEnvironmentVariable("LD_LIBRARY_PATH") ?? string.Empty;
            if (ldPath.Length > 0)
            {
                dirs.Add(ldPath);
            }

            var env = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
                .Where(e => (string) e.Key != "LD_LIBRARY_PATH")
                .Select(e => $"{e.Key}={e.Value}")
                .Append($"LD_LIBRARY_PATH={string.Join(":", dirs)}")
                .Append($"{RELAUNCH_ENV}={ldPath}")
                .Append($"{LIB_DIR_ENV}={libDir}")
                .Append($"{PLUGIN_PATH_ENV}={Path.Combine(libDir, "vlc", "plugins")}");

            Debug.Log($"[VlcNightly] Relaunching with libVLC from {libDir} (and {linked} bundled libraries " +
                "the system lacks) on LD_LIBRARY_PATH.");
            // Arrays end in null: execve takes NULL-terminated char* arrays. Returns only on failure.
            Execve("/proc/self/exe", Environment.GetCommandLineArgs().Append(null).ToArray(), env.Append(null).ToArray());
            Debug.LogWarning($"[VlcNightly] Relaunch failed (errno {Marshal.GetLastWin32Error()}); using Unity's video player.");
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[VlcNightly] Couldn't set up the libVLC nightly, using Unity's video player: {ex}");
        }
    }

    // vlc-unity's OnLoad sets VLC_PLUGIN_PATH to <Data>/Plugins/vlc/plugins at BeforeSceneLoad, every
    // launch. LibVLC reads it when the gameplay scene creates it, so point it at the nightly's after that.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void PointVlcAtNightlyPlugins()
    {
        string pluginPath = Environment.GetEnvironmentVariable(PLUGIN_PATH_ENV);
        if (string.IsNullOrEmpty(pluginPath))
        {
            return;
        }

        Environment.SetEnvironmentVariable(PLUGIN_PATH_ENV, null);
        Environment.SetEnvironmentVariable("VLC_PLUGIN_PATH", pluginPath);
        Debug.Log($"[VlcNightly] Set VLC_PLUGIN_PATH to {pluginPath}");
    }

    // An extracted folder (root/<name>, its lib/ or usr/lib/) wins over a .snap, so a user can override.
    private static string ResolveLibDir(string root)
    {
        foreach (string dir in Directory.EnumerateDirectories(root)
            .Where(d => !Path.GetFileName(d).StartsWith(".", StringComparison.Ordinal))
            .OrderBy(d => d, StringComparer.Ordinal))
        {
            foreach (string candidate in new[] { dir, Path.Combine(dir, "lib"), Path.Combine(dir, "usr", "lib") })
            {
                if (IsLibVlc4Dir(candidate))
                {
                    return candidate;
                }
            }
        }

        string snap = Directory.EnumerateFiles(root, "*.snap")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
        if (snap == null)
        {
            Debug.Log($"[VlcNightly] {root} holds no libVLC 4 nightly (a .snap file or a folder extracted " +
                "from one); using Unity's video player.");
            return null;
        }

        return ExtractSnap(root, snap);
    }

    // libvlc.so.12 is libVLC 4's SONAME (3's is libvlc.so.5).
    private static bool IsLibVlc4Dir(string dir) =>
        File.Exists(Path.Combine(dir, "libvlc.so.12")) && Directory.Exists(Path.Combine(dir, "vlc", "plugins"));

    // Extracts the snap's usr/lib (about 630 MB) once, into root/.cache/snap/<snap name>/.
    private static string ExtractSnap(string root, string snap)
    {
        string cacheRoot = Path.Combine(root, ".cache", "snap");
        string cache = Path.Combine(cacheRoot, Path.GetFileNameWithoutExtension(snap));
        string libDir = Path.Combine(cache, "usr", "lib");
        string marker = Path.Combine(cache, ".complete");
        if (File.Exists(marker) && IsLibVlc4Dir(libDir))
        {
            return libDir;
        }

        string unsquashfs = FindTool("unsquashfs");
        if (unsquashfs == null)
        {
            Debug.LogWarning($"[VlcNightly] Found {snap}, but extracting it needs unsquashfs (the squashfs-tools " +
                "package), which isn't installed. Install it, or extract the snap yourself with " +
                $"`unsquashfs -d \"{Path.Combine(root, Path.GetFileNameWithoutExtension(snap))}\" \"{snap}\" usr/lib`. " +
                "Using Unity's video player.");
            return null;
        }

        // Only one nightly is kept: also clears an interrupted extraction (<name>.tmp).
        Directory.CreateDirectory(cacheRoot);
        foreach (string old in Directory.EnumerateDirectories(cacheRoot))
        {
            RemoveTree(old);
        }

        string tmp = cache + ".tmp";
        Debug.Log($"[VlcNightly] Extracting {snap}; this happens once per nightly and can take a minute.");
        var timer = Stopwatch.StartNew();
        if (!Run(unsquashfs, $"-q -f -d \"{tmp}\" \"{snap}\" usr/lib", out string output))
        {
            Debug.LogWarning($"[VlcNightly] Extracting {snap} failed; using Unity's video player.\n{output}");
            RemoveTree(tmp);
            return null;
        }

        if (!IsLibVlc4Dir(Path.Combine(tmp, "usr", "lib")))
        {
            Debug.LogWarning($"[VlcNightly] {snap} has no libvlc.so.12 and vlc/plugins under usr/lib; it isn't a " +
                "libVLC 4 snap. Using Unity's video player.");
            RemoveTree(tmp);
            return null;
        }

        Directory.Move(tmp, cache);
        File.WriteAllText(marker, snap);
        Debug.Log($"[VlcNightly] Extracted {snap} in {timer.Elapsed.TotalSeconds:F1}s.");
        return libDir;
    }

    // A snap bundles its third-party libraries in <libDir>/<triplet>, which libvlccore (libidn) and
    // plugins (FFmpeg) need. Putting that folder on the library path would shadow the system's copies
    // of the same SONAMEs, including Unity's own GL, Vulkan and X11, so link only the SONAMEs the
    // system lacks into a folder of YARG's. Returns that folder, or null when nothing needed linking.
    private static string LinkBundledLibrariesMissingFromSystem(string root, string libDir, out int linked)
    {
        linked = 0;
        string triplet = MultiarchTriplet();
        if (triplet == null)
        {
            return null;
        }

        string bundleDir = Path.Combine(libDir, triplet);
        string gapDir = Path.Combine(root, ".cache", "bundle-libs");
        if (Directory.Exists(gapDir))
        {
            // Unlinks symlinks without following them.
            foreach (string entry in Directory.EnumerateFileSystemEntries(gapDir))
            {
                Unlink(entry);
            }
        }
        if (!Directory.Exists(bundleDir))
        {
            return null;
        }
        Directory.CreateDirectory(gapDir);

        string[] systemDirs = { "/usr/lib64", "/usr/lib", "/lib64", $"/usr/lib/{triplet}", "/usr/local/lib" };
        foreach (string library in Directory.EnumerateFiles(bundleDir, "*.so.*"))
        {
            string name = Path.GetFileName(library);
            if (!SonameFileName.IsMatch(name) || GraphicsStackPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal)))
            {
                continue;
            }
            if (systemDirs.Any(dir => File.Exists(Path.Combine(dir, name))))
            {
                continue;
            }
            if (Symlink(library, Path.Combine(gapDir, name)) == 0)
            {
                linked++;
            }
        }

        // The snap's FFmpeg links Ubuntu's libbz2.so.1.0; Fedora and others name the same ABI libbz2.so.1.
        string bz2Alias = Path.Combine(gapDir, "libbz2.so.1.0");
        if (!File.Exists(bz2Alias) && !systemDirs.Any(dir => File.Exists(Path.Combine(dir, "libbz2.so.1.0"))))
        {
            string systemBz2 = systemDirs.Select(dir => Path.Combine(dir, "libbz2.so.1")).FirstOrDefault(File.Exists);
            if (systemBz2 != null && Symlink(systemBz2, bz2Alias) == 0)
            {
                linked++;
            }
        }

        return linked > 0 ? gapDir : null;
    }

    // SONAME-style names (libfoo.so.12, libbz2.so.1.0), not the fully versioned files they point at.
    private static readonly Regex SonameFileName = new(@"\.so\.\d+(\.\d+)?$");

    // Shared with Unity's renderer, so never taken from the snap even if the system lacks one.
    private static readonly string[] GraphicsStackPrefixes =
        { "libGL", "libEGL", "libgbm", "libvulkan", "libdrm", "libX", "libxcb", "libwayland" };

    // The bundle's folder must match the running process's CPU: other architectures' libraries don't load.
    private static string MultiarchTriplet() => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.X64 => "x86_64-linux-gnu",
        Architecture.Arm64 => "aarch64-linux-gnu",
        _ => null,
    };

    // The first mapped file whose name starts with fileNamePrefix.
    private static string MappedFile(string fileNamePrefix) =>
        File.ReadLines("/proc/self/maps")
            .Select(line => line.IndexOf('/') is var i && i >= 0 ? line.Substring(i) : null)
            .FirstOrDefault(path => path != null && Path.GetFileName(path).StartsWith(fileNamePrefix, StringComparison.Ordinal));

    private static string FindTool(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(':')
            .Concat(new[] { "/usr/bin", "/usr/sbin", "/sbin", "/bin" })
            .Where(dir => dir.Length > 0)
            .Select(dir => Path.Combine(dir, name))
            .FirstOrDefault(File.Exists);

    private static bool Run(string program, string arguments, out string output)
    {
        var startInfo = new ProcessStartInfo(program, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        using var process = Process.Start(startInfo);
        // Read both streams to the end, or a full pipe blocks the child.
        var stderr = process.StandardError.ReadToEndAsync();
        string stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        output = (stdout + stderr.Result).Trim();
        return process.ExitCode == 0;
    }

    // rm never follows symlinks; the snap's tree is full of them.
    private static void RemoveTree(string path)
    {
        if (Directory.Exists(path) || File.Exists(path))
        {
            Run("/bin/rm", $"-rf -- \"{path}\"", out _);
        }
    }

    [DllImport("libc.so.6", EntryPoint = "symlink")]
    private static extern int Symlink(string target, string linkPath);

    [DllImport("libc.so.6", EntryPoint = "unlink")]
    private static extern int Unlink(string path);

    [DllImport("libc.so.6", EntryPoint = "execve", SetLastError = true)]
    private static extern int Execve(string path, string[] argv, string[] envp);
}
#endif
