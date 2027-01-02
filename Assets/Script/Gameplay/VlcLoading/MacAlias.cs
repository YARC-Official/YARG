#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>Reads Finder aliases, which file APIs don't follow.</summary>
    internal static class MacAlias
    {
        // Finder aliases are bookmark files: "book", 4 bytes, "mark".
        public static bool IsAlias(string path)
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

        public static string Resolve(string path)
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
}
#endif
