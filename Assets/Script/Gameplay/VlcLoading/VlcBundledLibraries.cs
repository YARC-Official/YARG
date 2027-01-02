#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>
    /// Supplies the third-party libraries a VLC snap bundles in &lt;libDir&gt;/&lt;triplet&gt;, which
    /// libvlccore (libidn) and plugins (FFmpeg) need. Putting that folder on the library path would shadow
    /// the system's copies of the same SONAMEs, including Unity's own GL, Vulkan and X11, so this links only
    /// the SONAMEs the system lacks into a folder of YARG's, and returns that folder, or null when nothing
    /// needed linking.
    /// </summary>
    internal static class VlcBundledLibraries
    {
        public static string LinkMissingFromSystem(string libDir, string gapDir, out int linked)
        {
            linked = 0;
            string triplet = MultiarchTriplet();
            if (triplet == null)
            {
                return null;
            }

            string bundleDir = Path.Combine(libDir, triplet);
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

        [DllImport("libc.so.6", EntryPoint = "symlink")]
        private static extern int Symlink(string target, string linkPath);

        [DllImport("libc.so.6", EntryPoint = "unlink")]
        private static extern int Unlink(string path);
    }
}
#endif
