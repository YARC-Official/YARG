#if UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Debug = UnityEngine.Debug;

// Windows: a VLC 4 install or nightly .zip, preloaded with LoadLibraryEx. Untested.
public static partial class VlcLibraryLoader
{
    private static string NightlyUrl => "https://artifacts.videolan.org/vlc/nightly-win64/";

    private static string InstallInstructions(string dropIn) =>
        $"download a recent build's vlc-4.0.0-dev-win64-*.zip from {NightlyUrl} and put the .zip (or a " +
        $"folder extracted from it, or a shortcut to either) into {dropIn}\\ (create the folder if " +
        "needed), or install that build with its .exe or .msi installer.";

    private static string ArchiveExtension => ".zip";

    private static bool CanRetryActivation => true;

    private static ExtractionResult ExtractArchive(string archive, string dest, out string error)
    {
        try
        {
            ZipFile.ExtractToDirectory(archive, dest);
            error = null;
            return ExtractionResult.Extracted;
        }
        catch (InvalidDataException ex)
        {
            error = ex.Message;
            return ExtractionResult.BadArchive;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return ExtractionResult.CouldNotExtract;
        }
    }

    private static void RemoveTree(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }
        foreach (string libDir in LibDirCandidates(path))
        {
            File.Delete(Path.Combine(libDir, "libvlc.dll"));
        }
        File.Delete(Path.Combine(path, COMPLETE_MARKER));
        Directory.Delete(path, true);
    }

    private static IEnumerable<string> ExtraLibVlcArgs() => Array.Empty<string>();

    private static bool AlreadyActive(out string libDir, out string error)
    {
        libDir = null;
        error = null;
        return false;
    }

    private static string LoadedLibDir() => null;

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

    // A VLC install or nightly .zip keeps plugins\ beside libvlc.dll.
    private static IEnumerable<string> PluginDirCandidates(string libDir) => new[]
    {
        Path.Combine(libDir, "plugins"),
    };

    // Windows libraries carry no version in their name; read it from libvlc.dll's version resource.
    // ProductVersion is VLC's (3.0.21, 4.0.0); FileVersion is the ABI's (3.0.21, but 12.0.0 for 4).
    private static bool IsLibVlc4Dir(string dir, out string skip)
    {
        skip = null;
        string libvlc = Path.Combine(dir, "libvlc.dll");
        if (!File.Exists(libvlc) || !File.Exists(Path.Combine(dir, "libvlccore.dll")))
        {
            return false;
        }
        try
        {
            if (FileVersionInfo.GetVersionInfo(libvlc).ProductMajorPart < 4)
            {
                skip = $"skipped VLC 3 in {dir}; YARG needs libVLC 4.";
                return false;
            }
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"{LOG_PREFIX}Couldn't read libvlc.dll's version in '{dir}', assuming 4.x: {ex.Message}");
        }
        return true;
    }

    // libvlc depends on libvlccore, so load that first. Windows binds the plugin's libvlc.dll import
    // and LibVLCSharp's bare-name imports to an already-loaded module with the same base name.
    // So on failure, free what did load, or the next candidate's libvlc would bind to it.
    private static bool Activate(string libDir, out string error)
    {
        var loaded = new Stack<IntPtr>();
        foreach (string library in new[] { "libvlccore.dll", "libvlc.dll" })
        {
            string path = Path.Combine(libDir, library);
            IntPtr module = LoadLibraryEx(path, IntPtr.Zero, LOAD_WITH_ALTERED_SEARCH_PATH);
            if (module == IntPtr.Zero)
            {
                error = DescribeLoadFailure(libDir, path, Marshal.GetLastWin32Error());
                foreach (IntPtr dependency in loaded)
                {
                    FreeLibrary(dependency);
                }
                return false;
            }
            loaded.Push(module);
        }
        error = null;
        return true;
    }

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

    // Follows shortcuts (.lnk) to their target. Junctions and symlinks need nothing: the file APIs and
    // LoadLibraryEx follow them. Null when the target doesn't exist.
    private static string ResolveEntry(string path)
    {
        if (File.Exists(path) && Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            path = ReadShortcutTarget(path);
        }
        return path != null && (Directory.Exists(path) || File.Exists(path)) ? Path.GetFullPath(path) : null;
    }

    // A shell link's local target path, from its LinkInfo (MS-SHLLINK 2.3). Null for network targets
    // or a malformed file.
    private static string ReadShortcutTarget(string lnk)
    {
        try
        {
            byte[] b = File.ReadAllBytes(lnk);
            const int headerSize = 0x4C;
            if (BitConverter.ToUInt32(b, 0) != headerSize)
            {
                return null;
            }

            uint linkFlags = BitConverter.ToUInt32(b, 0x14);
            int pos = headerSize;
            if ((linkFlags & 0x1) != 0) // HasLinkTargetIDList
            {
                pos += 2 + BitConverter.ToUInt16(b, pos);
            }
            if ((linkFlags & 0x2) == 0) // HasLinkInfo
            {
                return null;
            }

            uint infoHeaderSize = BitConverter.ToUInt32(b, pos + 4);
            uint infoFlags = BitConverter.ToUInt32(b, pos + 8);
            if ((infoFlags & 0x1) == 0) // VolumeIDAndLocalBasePath
            {
                return null;
            }

            // The Unicode offsets exist only in the larger LinkInfo header.
            return infoHeaderSize >= 0x24
                ? ReadString(b, pos + (int) BitConverter.ToUInt32(b, pos + 0x1C), Encoding.Unicode) +
                  ReadString(b, pos + (int) BitConverter.ToUInt32(b, pos + 0x20), Encoding.Unicode)
                : ReadString(b, pos + (int) BitConverter.ToUInt32(b, pos + 0x10), Encoding.Default) +
                  ReadString(b, pos + (int) BitConverter.ToUInt32(b, pos + 0x18), Encoding.Default);
        }
        catch (Exception ex) when (ex is ArgumentException or IndexOutOfRangeException or IOException)
        {
            return null;
        }
    }

    // A NUL-terminated string at offset, in one- or two-byte units.
    private static string ReadString(byte[] bytes, int offset, Encoding encoding)
    {
        int unit = encoding == Encoding.Unicode ? 2 : 1;
        int end = offset;
        while (end + unit <= bytes.Length && (bytes[end] != 0 || (unit == 2 && bytes[end + 1] != 0)))
        {
            end += unit;
        }
        return encoding.GetString(bytes, offset, end - offset);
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
#endif
