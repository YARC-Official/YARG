#if UNITY_EDITOR || UNITY_STANDALONE
using System;
using System.IO;
using System.Text;

namespace YARG.Gameplay.VlcLoading
{
    /// <summary>Reads shortcuts (.lnk), which file APIs don't follow.</summary>
    internal static class WindowsShortcut
    {
        public static bool IsShortcut(string path) =>
            File.Exists(path) && Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase);

        // A shell link's local target path, from its LinkInfo (MS-SHLLINK 2.3). Null for network targets
        // or a malformed file.
        public static string Resolve(string lnk)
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
    }
}
#endif
