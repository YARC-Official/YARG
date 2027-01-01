#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.Runtime.InteropServices;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>
    /// The libc and dynamic loader calls macOS and Linux share. NativeLibrary isn't available at this
    /// project's API compatibility level, hence raw dlopen. On Linux that comes from libdl.so.2, not
    /// libc.so.6: every glibc has dlopen there, libc only from 2.34.
    /// </summary>
    internal static class PosixNative
    {
#if UNITY_EDITOR_OSX || (UNITY_STANDALONE_OSX && !UNITY_EDITOR)
        private const string LIBC = "libSystem.dylib";
        private const string LIBDL = "libSystem.dylib";
        private const int RTLD_NOW_GLOBAL = 0x2 | 0x8;
#else
        private const string LIBC = "libc.so.6";
        private const string LIBDL = "libdl.so.2";
        private const int RTLD_NOW_GLOBAL = 0x2 | 0x100;
#endif

        public static string RealPath(string path)
        {
            IntPtr resolved = NativeRealPath(path, IntPtr.Zero);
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

        public static IntPtr LoadGlobal(string path, out string error)
        {
            // Binds the import (its first-call resolution runs dlopen/dlsym, clearing the error) and
            // clears any stale error, so the one read below is this dlopen's.
            Dlerror();
            IntPtr handle = Dlopen(path, RTLD_NOW_GLOBAL);
            error = handle == IntPtr.Zero
                ? Marshal.PtrToStringAnsi(Dlerror()) ?? $"dlopen failed for '{path}'"
                : null;
            return handle;
        }

        public static void Unload(IntPtr handle) => Dlclose(handle);

        [DllImport(LIBC, EntryPoint = "realpath")]
        private static extern IntPtr NativeRealPath(string path, IntPtr resolved);

        [DllImport(LIBC, EntryPoint = "free")]
        private static extern void Free(IntPtr pointer);

        [DllImport(LIBDL, EntryPoint = "dlopen")]
        private static extern IntPtr Dlopen(string path, int mode);

        [DllImport(LIBDL, EntryPoint = "dlerror")]
        private static extern IntPtr Dlerror();

        [DllImport(LIBDL, EntryPoint = "dlclose")]
        private static extern int Dlclose(IntPtr handle);
    }
}
#endif
