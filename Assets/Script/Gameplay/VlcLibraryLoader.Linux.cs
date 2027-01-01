#if UNITY_EDITOR_LINUX || (UNITY_STANDALONE_LINUX && !UNITY_EDITOR)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using UnityEngine;
using Debug = UnityEngine.Debug;

// Linux: VideoLAN's nightly .snap, or a folder extracted from one. Unity loads vlc-unity's plugin
// before graphics init (its Vulkan renderer needs that), and the plugin needs libvlc.so.12, which
// only the library search path can supply. glibc fixes that path at exec, so the player re-executes
// itself with the nightly on LD_LIBRARY_PATH: same PID and arguments. The Editor can't, so it logs
// the command to start the Editor with instead.
public static partial class VlcLibraryLoader
{
    private static string NightlyUrl => "https://artifacts.videolan.org/vlc/nightly-snap/";

    private static string InstallInstructions =>
        $"download a recent build's vlc_4.0.0-dev-*_amd64.snap from {NightlyUrl} and put it (or a folder " +
        $"extracted from it, or a symlink to either) into {DropInRoot}/ (create the folder if needed). " +
        "Extracting it needs unsquashfs (the squashfs-tools package)." +
#if UNITY_EDITOR
        " The Editor then logs the command to restart it with so it can load the snap.";
#else
        "";
#endif

    // Set across the relaunch: the original LD_LIBRARY_PATH ("" if unset), which also stops a second one.
    private const string RELAUNCH_ENV = "YARG_VLC_RELAUNCH";

    private const string PLUGIN_FILE = "libVLCUnityPlugin.so";
    // libVLC 4's SONAME (3's is libvlc.so.5).
    private const string LIBVLC_SONAME = "libvlc.so.12";

    private static string ArchiveExtension => ".snap";

    private static bool CanRetryActivation => false;

    // No standard install locations: a system libVLC 4 is already on the library search path, so
    // LoadedLibDir finds it mapped.
    private static IEnumerable<string> StandardRoots() => Array.Empty<string>();

    private static IEnumerable<string> LibDirCandidates(string root) => new[]
    {
        root,
        Path.Combine(root, "lib"),
        Path.Combine(root, "usr", "lib"),
    };

    private static IEnumerable<string> PluginDirCandidates(string libDir) => new[]
    {
        Path.Combine(libDir, "vlc", "plugins"),
    };

    private static LibVlcVersion ProbeLibDir(string dir)
    {
        if (File.Exists(Path.Combine(dir, LIBVLC_SONAME)))
        {
            return LibVlcVersion.Usable;
        }
        return File.Exists(Path.Combine(dir, "libvlc.so.5")) ? LibVlcVersion.TooOld : LibVlcVersion.None;
    }

    private const int NVIDIA_VENDOR_ID = 0x10DE;

    /// <summary>
    /// Whether videos must play through <see cref="VlcCpuMediaPlayer"/>. vlc-unity's Vulkan renderer
    /// imports linear DMA-BUFs as GL_TEXTURE_2D, which NVIDIA's driver refuses. It then leaves the
    /// player without an output, and libVLC opens a window of its own.
    /// </summary>
    public static bool NeedsCpuOutput =>
        SystemInfo.graphicsDeviceVendorID == NVIDIA_VENDOR_ID &&
        SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Vulkan;

    // VLC only supports the nvdec GL interop on its own GLX output, not on the external context
    // vlc-unity renders into, so the video would freeze on its first frame. Not --codec=avcodec: it
    // also rules out dav1d, and AV1 then delivers no pictures. Matches VLCMediaPlayer.CreateLibVLC.
    private static IEnumerable<string> ExtraLibVlcArgs()
    {
        if (SystemInfo.graphicsDeviceVendorID == NVIDIA_VENDOR_ID)
        {
            yield return "--no-hw-dec";
        }
    }

    private static string ActiveLibDir(out string error)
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
    private static string LoadedLibDir()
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

    private static bool IsLoadedLibDir(string libDir)
    {
        string loaded = LoadedLibDir();
        return loaded != null &&
            ResolveEntry(Path.Combine(loaded, LIBVLC_SONAME)) == ResolveEntry(Path.Combine(libDir, LIBVLC_SONAME));
    }

    private static bool Activate(string libDir, out string error)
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
            string gapDir = LinkBundledLibrariesMissingFromSystem(libDir, out linked);
            if (gapDir != null)
            {
                dirs.Add(gapDir);
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"{LOG_PREFIX}Couldn't link the nightly's bundled libraries: {ex}");
        }

        string ldPath = Environment.GetEnvironmentVariable("LD_LIBRARY_PATH") ?? string.Empty;
        if (ldPath.Length > 0)
        {
            dirs.Add(ldPath);
        }
        string searchPath = string.Join(":", dirs);

#if UNITY_EDITOR
        string editor = ResolveEntry("/proc/self/exe");
        string project = Path.GetDirectoryName(Application.dataPath);
        error = $"found libVLC 4 in {libDir}, but the Editor can't put it on the library search path itself. " +
            $"Start the Editor with it:\n  LD_LIBRARY_PATH=\"{searchPath}\" \"{editor}\" -projectPath \"{project}\"";
        if (File.Exists("/.flatpak-info"))
        {
            error += "\nThis Editor runs in Flatpak, whose runtime can't load the snap's libraries; use a " +
                "non-Flatpak Editor.";
        }
        return false;
#else
        var env = Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
            .Where(e => (string) e.Key != "LD_LIBRARY_PATH")
            .Select(e => $"{e.Key}={e.Value}")
            .Append($"LD_LIBRARY_PATH={searchPath}")
            .Append($"{RELAUNCH_ENV}={ldPath}");

        Log($"Relaunching with libVLC from {libDir} (and {linked} bundled libraries the system lacks) " +
            "on LD_LIBRARY_PATH.");
        // Arrays end in null: execve takes NULL-terminated char* arrays. Returns only on failure.
        Execve("/proc/self/exe", Environment.GetCommandLineArgs().Append(null).ToArray(), env.Append(null).ToArray());
        error = $"relaunching with libVLC from {libDir} failed (errno {Marshal.GetLastWin32Error()}).";
        return false;
#endif
    }

    // Loading libvlc ourselves reports why the plugin couldn't.
    private static string DescribeRelaunchFailure(string libDir)
    {
        string cause = $"relaunched with libVLC from {libDir}, but {PLUGIN_FILE} still didn't load";
        Dlerror();
        if (Dlopen(Path.Combine(libDir, LIBVLC_SONAME), RTLD_NOW_GLOBAL) != IntPtr.Zero)
        {
            return $"{cause}; libvlc itself loads, so see the 'Plugins: Couldn't open' line near the top of this log.";
        }

        string dlerror = Marshal.PtrToStringAnsi(Dlerror()) ?? "dlopen failed";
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

    // Extracts only the snap's usr/lib (about 630 MB).
    private static ExtractionResult ExtractArchive(string archive, string dest, out string error)
    {
        string unsquashfs = FindTool("unsquashfs");
        if (unsquashfs == null)
        {
            error = "extracting it needs unsquashfs (the squashfs-tools package), which isn't installed. " +
                "Install it, or extract the snap yourself with " +
                $"`unsquashfs -d \"{Path.Combine(DropInRoot, Path.GetFileNameWithoutExtension(archive))}\" \"{archive}\" usr/lib`.";
            return ExtractionResult.CouldNotExtract;
        }
        if (Run(unsquashfs, $"-q -f -d \"{dest}\" \"{archive}\" usr/lib", out error))
        {
            return ExtractionResult.Extracted;
        }
        return DESTINATION_ERRORS.Any(error.Contains) ? ExtractionResult.CouldNotExtract : ExtractionResult.BadArchive;
    }

    private static readonly string[] DESTINATION_ERRORS =
        { "No space left on device", "Disk quota exceeded", "Permission denied", "Read-only file system" };

    // rm never follows symlinks; the snap's tree is full of them.
    private static void RemoveTree(string path)
    {
        if (Directory.Exists(path) || File.Exists(path))
        {
            Run("/bin/rm", $"-rf -- \"{path}\"", out _);
        }
    }

    // Follows symlinks and canonicalises. Null when the target doesn't exist.
    private static string ResolveEntry(string path)
    {
        IntPtr resolved = RealPath(path, IntPtr.Zero);
        if (resolved == IntPtr.Zero)
        {
            return null;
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

    // A snap bundles its third-party libraries in <libDir>/<triplet>, which libvlccore (libidn) and
    // plugins (FFmpeg) need. Putting that folder on the library path would shadow the system's copies
    // of the same SONAMEs, including Unity's own GL, Vulkan and X11, so link only the SONAMEs the
    // system lacks into a folder of YARG's. Returns that folder, or null when nothing needed linking.
    private static string LinkBundledLibrariesMissingFromSystem(string libDir, out int linked)
    {
        linked = 0;
        string triplet = MultiarchTriplet();
        if (triplet == null)
        {
            return null;
        }

        string bundleDir = Path.Combine(libDir, triplet);
        string gapDir = Path.Combine(DropInRoot, ".cache", "bundle-libs");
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
        bool SystemHas(string name) => systemDirs.Any(dir => IsLoadableElf(Path.Combine(dir, name)));
        foreach (string library in Directory.EnumerateFiles(bundleDir, "*.so.*"))
        {
            string name = Path.GetFileName(library);
            if (!SonameFileName.IsMatch(name) || GraphicsStackPrefixes.Any(p => name.StartsWith(p, StringComparison.Ordinal)) ||
                SystemHas(name))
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
        if (!File.Exists(bz2Alias) && !SystemHas("libbz2.so.1.0"))
        {
            string systemBz2 = systemDirs.Select(dir => Path.Combine(dir, "libbz2.so.1")).FirstOrDefault(IsLoadableElf);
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

    private const int ELF_HEADER_LENGTH = 20;
    private const int ELF_CLASS_OFFSET = 4;
    private const int ELF_MACHINE_OFFSET = 18;
    private const byte ELF_CLASS_64 = 2;
    private const ushort ELF_MACHINE_X64 = 62;
    private const ushort ELF_MACHINE_ARM64 = 183;

    private static readonly byte[] ELF_MAGIC = { 0x7F, (byte) 'E', (byte) 'L', (byte) 'F' };

    private static bool IsLoadableElf(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }
        try
        {
            using var reader = new BinaryReader(File.OpenRead(path));
            byte[] header = reader.ReadBytes(ELF_HEADER_LENGTH);
            return header.Length == ELF_HEADER_LENGTH &&
                header.Take(ELF_MAGIC.Length).SequenceEqual(ELF_MAGIC) &&
                header[ELF_CLASS_OFFSET] == ELF_CLASS_64 &&
                BitConverter.ToUInt16(header, ELF_MACHINE_OFFSET) == ElfMachine();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static ushort? ElfMachine() => RuntimeInformation.ProcessArchitecture switch
    {
        Architecture.X64 => ELF_MACHINE_X64,
        Architecture.Arm64 => ELF_MACHINE_ARM64,
        _ => null,
    };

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
        startInfo.EnvironmentVariables["LC_ALL"] = "C";
        using var process = Process.Start(startInfo);
        // Read both streams to the end, or a full pipe blocks the child.
        var stderr = process.StandardError.ReadToEndAsync();
        string stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        output = (stdout + stderr.Result).Trim();
        return process.ExitCode == 0;
    }

    [DllImport("libc.so.6", EntryPoint = "symlink")]
    private static extern int Symlink(string target, string linkPath);

    [DllImport("libc.so.6", EntryPoint = "unlink")]
    private static extern int Unlink(string path);

    [DllImport("libc.so.6", EntryPoint = "realpath")]
    private static extern IntPtr RealPath(string path, IntPtr resolved);

    [DllImport("libc.so.6", EntryPoint = "free")]
    private static extern void Free(IntPtr pointer);

    // libdl.so.2, not libc.so.6: every glibc has dlopen there, libc only from 2.34.
    [DllImport("libdl.so.2", EntryPoint = "dlopen")]
    private static extern IntPtr Dlopen(string path, int mode);

    [DllImport("libdl.so.2", EntryPoint = "dlerror")]
    private static extern IntPtr Dlerror();

    private const int RTLD_NOW_GLOBAL = 0x2 | 0x100;

#if !UNITY_EDITOR
    [DllImport("libc.so.6", EntryPoint = "execve", SetLastError = true)]
    private static extern int Execve(string path, string[] argv, string[] envp);
#endif
}
#endif
