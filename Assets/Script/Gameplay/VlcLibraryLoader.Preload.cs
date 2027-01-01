#if UNITY_EDITOR_OSX || UNITY_EDITOR_WIN || (!UNITY_EDITOR && (UNITY_STANDALONE_OSX || UNITY_STANDALONE_WIN))
using System;
using System.Collections.Generic;
using System.IO;

// macOS and Windows: activation preloads the libraries by absolute path. The per-OS files supply the
// library names and the native load and unload calls.
public static partial class VlcLibraryLoader
{
    /// <summary>Only Linux + NVIDIA + Vulkan needs <c>VlcCpuMediaPlayer</c>.</summary>
    public static bool NeedsCpuOutput => false;

    private static bool CanRetryActivation => true;

    private static IEnumerable<string> ExtraLibVlcArgs() => Array.Empty<string>();

    private static string LoadedLibDir() => null;

    private static string ActiveLibDir(out string error)
    {
        error = null;
        return null;
    }

    // libvlc depends on libvlccore, so load that first. vlc-unity's plugin and LibVLCSharp's bare-name
    // imports bind to these already-loaded images. So on failure, unload what did load, or the next
    // candidate's libvlc would bind to it.
    private static bool Activate(string libDir, out string error)
    {
        var loaded = new Stack<IntPtr>();
        foreach (string library in new[] { LIBVLCCORE_FILE, LIBVLC_FILE })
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
#endif
