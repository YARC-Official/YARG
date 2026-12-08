#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace YARG.Input
{
    /// <summary>
    /// The Win32 calls for <see cref="WindowsDeviceIdentifier"/>.
    /// </summary>
    internal static class WindowsNative
    {
        private static readonly Regex _vidPidRegex = new(@"^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})\\",
            RegexOptions.IgnoreCase);

        /// <summary>
        /// A present USB device (not one of its interfaces), from its instance ID, e.g.
        /// <c>USB\VID_045E&amp;PID_028E\1EB6572</c>.
        /// </summary>
        public sealed class UsbDevice
        {
            public readonly string InstanceId;
            public readonly ushort VendorId;
            public readonly ushort ProductId;

            // The product string from the USB descriptor
            public readonly string? Product;
            public readonly string? Serial;

            // Of the device interface it was found by, for CreateFile
            public readonly string InterfacePath;

            public UsbDevice(string instanceId, ushort vendorId, ushort productId, string? product, string? serial,
                string interfacePath)
            {
                InstanceId = instanceId;
                VendorId = vendorId;
                ProductId = productId;
                Product = product;
                Serial = serial;
                InterfacePath = interfacePath;
            }
        }

        /// <summary>
        /// The present USB devices with the given device interface class.
        /// </summary>
        public static List<UsbDevice> GetUsbDevices(Guid interfaceClass)
        {
            var devices = new List<UsbDevice>();
            var set = SetupDiGetClassDevs(ref interfaceClass, null, IntPtr.Zero,
                DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (set == INVALID_HANDLE_VALUE)
            {
                return devices;
            }

            try
            {
                var interfaceData = new SP_DEVICE_INTERFACE_DATA
                {
                    cbSize = (uint) Marshal.SizeOf<SP_DEVICE_INTERFACE_DATA>()
                };
                for (uint i = 0; SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref interfaceClass, i,
                    ref interfaceData); i++)
                {
                    var info = new SP_DEVINFO_DATA { cbSize = (uint) Marshal.SizeOf<SP_DEVINFO_DATA>() };
                    string? path = GetInterfacePath(set, ref interfaceData, ref info);
                    string? instanceId = GetInstanceId(set, ref info);
                    if (path is null || instanceId is null)
                    {
                        continue;
                    }

                    var match = _vidPidRegex.Match(instanceId);
                    if (!match.Success)
                    {
                        continue;
                    }

                    string? product = GetStringProperty(set, ref info, DEVPKEY_Device_BusReportedDeviceDesc)?.Trim();

                    // Windows makes up the last part (with '&'s in it) when the device has no serial number
                    string last = instanceId[(instanceId.LastIndexOf('\\') + 1)..];
                    devices.Add(new UsbDevice(
                        instanceId,
                        Convert.ToUInt16(match.Groups[1].Value, 16),
                        Convert.ToUInt16(match.Groups[2].Value, 16),
                        string.IsNullOrEmpty(product) ? null : product,
                        last.Contains('&') ? null : last,
                        path));
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(set);
            }

            return devices;
        }

        private static string? GetInterfacePath(IntPtr set, ref SP_DEVICE_INTERFACE_DATA interfaceData,
            ref SP_DEVINFO_DATA info)
        {
            SetupDiGetDeviceInterfaceDetail(set, ref interfaceData, IntPtr.Zero, 0, out uint size, IntPtr.Zero);
            if (size == 0)
            {
                return null;
            }

            var detail = Marshal.AllocHGlobal((int) size);
            try
            {
                // SP_DEVICE_INTERFACE_DETAIL_DATA_W: a DWORD then the path; its size counts one WCHAR, padded
                Marshal.WriteInt32(detail, IntPtr.Size == 8 ? 8 : 6);
                return SetupDiGetDeviceInterfaceDetail(set, ref interfaceData, detail, size, out _, ref info)
                    ? Marshal.PtrToStringUni(detail + 4)
                    : null;
            }
            finally
            {
                Marshal.FreeHGlobal(detail);
            }
        }

        private static string? GetInstanceId(IntPtr set, ref SP_DEVINFO_DATA info)
        {
            var instanceId = new StringBuilder(512);
            return SetupDiGetDeviceInstanceId(set, ref info, instanceId, instanceId.Capacity, out _)
                ? instanceId.ToString()
                : null;
        }

        private static string? GetStringProperty(IntPtr set, ref SP_DEVINFO_DATA info, DEVPROPKEY key)
        {
            var buffer = new byte[1024];
            return SetupDiGetDeviceProperty(set, ref info, ref key, out uint type, buffer, (uint) buffer.Length,
                out uint size, 0) && type == DEVPROP_TYPE_STRING
                ? Encoding.Unicode.GetString(buffer, 0, (int) size).TrimEnd('\0')
                : null;
        }

        #region Declarations

        public const int ERROR_SUCCESS = 0;
        private const uint DIGCF_PRESENT = 0x2;
        private const uint DIGCF_DEVICEINTERFACE = 0x10;
        private const uint DEVPROP_TYPE_STRING = 0x12;
        public const uint GENERIC_READ = 0x80000000;
        public const uint GENERIC_WRITE = 0x40000000;
        public const uint FILE_SHARE_READ = 0x1;
        public const uint FILE_SHARE_WRITE = 0x2;
        public const uint OPEN_EXISTING = 3;
        public static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

        private static readonly DEVPROPKEY DEVPKEY_Device_BusReportedDeviceDesc = new()
        {
            fmtid = new Guid("540B947E-8B40-45BC-A8A2-6A0B894CBDA2"),
            pid = 4,
        };

        // XINPUT_CAPABILITIES followed by the IDs, as SDL declares it
        [StructLayout(LayoutKind.Sequential)]
        public struct XINPUT_CAPABILITIES_EX
        {
            public byte Type;
            public byte SubType;
            public ushort Flags;
            public ushort Buttons;
            public byte LeftTrigger;
            public byte RightTrigger;
            public short ThumbLX;
            public short ThumbLY;
            public short ThumbRX;
            public short ThumbRY;
            public ushort LeftMotorSpeed;
            public ushort RightMotorSpeed;
            public ushort VendorId;
            public ushort ProductId;
            public ushort ProductVersion;
            public ushort Unknown1;
            public uint Unknown2;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVINFO_DATA
        {
            public uint cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVICE_INTERFACE_DATA
        {
            public uint cbSize;
            public Guid InterfaceClassGuid;
            public uint Flags;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DEVPROPKEY
        {
            public Guid fmtid;
            public uint pid;
        }

        // Undocumented export, ordinal 108 of xinput1_4.dll (Windows 8 and later)
        public const int XINPUT_GET_CAPABILITIES_EX_ORDINAL = 108;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        public delegate int XInputGetCapabilitiesExFunc(uint unknown, uint userIndex, uint flags,
            out XINPUT_CAPABILITIES_EX capabilities);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "LoadLibraryW")]
        public static extern IntPtr LoadLibrary(string fileName);

        // With an ordinal in place of the name (MAKEINTRESOURCE)
        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GetProcAddress(IntPtr module, IntPtr ordinal);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
        public static extern IntPtr CreateFile(string fileName, uint access, uint share, IntPtr security,
            uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeviceIoControl(IntPtr device, uint ioControlCode, byte[]? inBuffer,
            uint inBufferSize, byte[] outBuffer, uint outBufferSize, out uint bytesReturned, IntPtr overlapped);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr handle);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true,
            EntryPoint = "SetupDiGetClassDevsW")]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string? enumerator, IntPtr parent,
            uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiEnumDeviceInterfaces(IntPtr set, IntPtr info, ref Guid interfaceClass,
            uint index, ref SP_DEVICE_INTERFACE_DATA interfaceData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true,
            EntryPoint = "SetupDiGetDeviceInterfaceDetailW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set,
            ref SP_DEVICE_INTERFACE_DATA interfaceData, IntPtr detail, uint detailSize, out uint requiredSize,
            IntPtr info);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true,
            EntryPoint = "SetupDiGetDeviceInterfaceDetailW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr set,
            ref SP_DEVICE_INTERFACE_DATA interfaceData, IntPtr detail, uint detailSize, out uint requiredSize,
            ref SP_DEVINFO_DATA info);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true,
            EntryPoint = "SetupDiGetDeviceInstanceIdW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiGetDeviceInstanceId(IntPtr set, ref SP_DEVINFO_DATA info,
            StringBuilder instanceId, int size, out int requiredSize);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true,
            EntryPoint = "SetupDiGetDevicePropertyW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiGetDeviceProperty(IntPtr set, ref SP_DEVINFO_DATA info,
            ref DEVPROPKEY key, out uint type, byte[] buffer, uint bufferSize, out uint requiredSize, uint flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        #endregion
    }
}
#endif
