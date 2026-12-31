using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DeepCoolLite
{
    public sealed class DeepCoolUsb : IDisposable
    {
        public const int ScreenWidth = 320;
        public const int ScreenHeight = 240;

        static readonly Guid DeepCoolInterfaceGuid = new Guid("13EB360B-BC1E-46CB-AC8B-EF3DA47B4062");

        // Verified 13-byte frame header for DeepCool LM-Series (320x240 RGB565 LE)
        static readonly byte[] FrameHeader = new byte[]
        {
            0xaa, 0x08, 0x00, 0x00, 0x01, 0x00, 0x58, 0x02, 0x00, 0x2c, 0x01, 0xbc, 0x11
        };

        IntPtr _fileHandle = INVALID_HANDLE_VALUE;
        IntPtr _winUsbHandle = IntPtr.Zero;
        byte _bulkOutPipe;
        byte _bulkInPipe;

        readonly byte[] _rgb565Buf = new byte[ScreenWidth * ScreenHeight * 2];
        readonly byte[] _rawBgraBuf = new byte[ScreenWidth * ScreenHeight * 4];
        readonly byte[] _ackBuf = new byte[512];

        public bool IsConnected { get { return _winUsbHandle != IntPtr.Zero; } }
        public string LastError { get; private set; }

        public bool EnsureConnected()
        {
            if (IsConnected) return true;

            string path = FindDevicePath();
            if (path == null)
            {
                LastError = "未找到 LM-Series 水冷屏 (VID_3633&PID_0026)";
                return false;
            }

            _fileHandle = CreateFile(
                path,
                GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero,
                OPEN_EXISTING,
                FILE_ATTRIBUTE_NORMAL | FILE_FLAG_OVERLAPPED,
                IntPtr.Zero);

            if (_fileHandle == INVALID_HANDLE_VALUE)
            {
                int err = Marshal.GetLastWin32Error();
                LastError = err == 5
                    ? "设备被占用 (请先退出官方 DeepCool 软件)"
                    : "打开设备失败 (Win32 " + err + ")";
                return false;
            }

            if (!WinUsb_Initialize(_fileHandle, out _winUsbHandle))
            {
                int err = Marshal.GetLastWin32Error();
                Close();
                LastError = "WinUSB 初始化失败 (" + err + ")";
                return false;
            }

            USB_INTERFACE_DESCRIPTOR ifaceDesc;
            if (!WinUsb_QueryInterfaceSettings(_winUsbHandle, 0, out ifaceDesc))
            {
                Close();
                LastError = "查询 USB 接口失败";
                return false;
            }

            _bulkOutPipe = 0;
            _bulkInPipe = 0;
            for (byte i = 0; i < ifaceDesc.bNumEndpoints; i++)
            {
                WINUSB_PIPE_INFORMATION pipeInfo;
                if (WinUsb_QueryPipe(_winUsbHandle, 0, i, out pipeInfo) && pipeInfo.PipeType == USBD_PIPE_TYPE_BULK)
                {
                    bool isOut = (pipeInfo.PipeId & 0x80) == 0;
                    if (isOut && (_bulkOutPipe == 0 || pipeInfo.PipeId == 0x01)) _bulkOutPipe = pipeInfo.PipeId;
                    if (!isOut && (_bulkInPipe == 0 || pipeInfo.PipeId == 0x81)) _bulkInPipe = pipeInfo.PipeId;
                }
            }

            if (_bulkOutPipe == 0)
            {
                Close();
                LastError = "未找到 Bulk OUT 端点";
                return false;
            }

            WinUsb_ResetPipe(_winUsbHandle, _bulkOutPipe);
            if (_bulkInPipe != 0) WinUsb_ResetPipe(_winUsbHandle, _bulkInPipe);

            uint outTimeout = 1500;
            WinUsb_SetPipePolicy(_winUsbHandle, _bulkOutPipe, PIPE_TRANSFER_TIMEOUT, 4, ref outTimeout);
            if (_bulkInPipe != 0)
            {
                uint inTimeout = 500;
                WinUsb_SetPipePolicy(_winUsbHandle, _bulkInPipe, PIPE_TRANSFER_TIMEOUT, 4, ref inTimeout);
            }

            LastError = null;
            return true;
        }

        public bool SendBitmap(Bitmap bmp)
        {
            if (!EnsureConnected()) return false;

            EncodeRgb565LE(bmp);

            try
            {
                uint written;
                // 1. Send 13-byte start header
                if (!WinUsb_WritePipe(_winUsbHandle, _bulkOutPipe, FrameHeader, (uint)FrameHeader.Length, out written, IntPtr.Zero))
                    throw new Exception("Header 写入失败 (" + Marshal.GetLastWin32Error() + ")");

                // 2. Read 7-byte hardware ACK (55-02-00-00-00-00-00) from Pipe 0x81
                if (_bulkInPipe != 0)
                {
                    uint readBytes;
                    WinUsb_ReadPipe(_winUsbHandle, _bulkInPipe, _ackBuf, (uint)_ackBuf.Length, out readBytes, IntPtr.Zero);
                }

                // 3. Send 153,600-byte RGB565 LE framebuffer
                if (!WinUsb_WritePipe(_winUsbHandle, _bulkOutPipe, _rgb565Buf, (uint)_rgb565Buf.Length, out written, IntPtr.Zero))
                    throw new Exception("图像帧写入失败 (" + Marshal.GetLastWin32Error() + ")");

                LastError = null;
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Close();
                return false;
            }
        }

        void EncodeRgb565LE(Bitmap bmp)
        {
            BitmapData bd = bmp.LockBits(
                new Rectangle(0, 0, ScreenWidth, ScreenHeight),
                ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb);
            try
            {
                int stride = bd.Stride;
                if (stride == ScreenWidth * 4)
                {
                    Marshal.Copy(bd.Scan0, _rawBgraBuf, 0, _rawBgraBuf.Length);
                }
                else
                {
                    for (int y = 0; y < ScreenHeight; y++)
                        Marshal.Copy(IntPtr.Add(bd.Scan0, y * stride), _rawBgraBuf, y * ScreenWidth * 4, ScreenWidth * 4);
                }

                int outIdx = 0;
                for (int i = 0; i < _rawBgraBuf.Length; i += 4)
                {
                    byte b = _rawBgraBuf[i];
                    byte g = _rawBgraBuf[i + 1];
                    byte r = _rawBgraBuf[i + 2];
                    ushort v = (ushort)(((r & 0xF8) << 8) | ((g & 0xFC) << 3) | (b >> 3));
                    _rgb565Buf[outIdx++] = (byte)(v & 0xFF);
                    _rgb565Buf[outIdx++] = (byte)(v >> 8);
                }
            }
            finally
            {
                bmp.UnlockBits(bd);
            }
        }

        public void Close()
        {
            if (_winUsbHandle != IntPtr.Zero)
            {
                try { WinUsb_Free(_winUsbHandle); } catch { }
                _winUsbHandle = IntPtr.Zero;
            }
            if (_fileHandle != INVALID_HANDLE_VALUE)
            {
                try { CloseHandle(_fileHandle); } catch { }
                _fileHandle = INVALID_HANDLE_VALUE;
            }
        }

        public void Dispose() { Close(); }

        static string FindDevicePath()
        {
            Guid guid = DeepCoolInterfaceGuid;
            IntPtr devInfo = SetupDiGetClassDevs(ref guid, null, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (devInfo == INVALID_HANDLE_VALUE) return null;

            try
            {
                for (uint index = 0; ; index++)
                {
                    var ifaceData = new SP_DEVICE_INTERFACE_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA)) };
                    if (!SetupDiEnumDeviceInterfaces(devInfo, IntPtr.Zero, ref guid, index, ref ifaceData))
                        break;

                    uint req = 0;
                    SetupDiGetDeviceInterfaceDetail(devInfo, ref ifaceData, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    if (req == 0) continue;

                    IntPtr buf = Marshal.AllocHGlobal((int)req);
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (SetupDiGetDeviceInterfaceDetail(devInfo, ref ifaceData, buf, req, out req, IntPtr.Zero))
                        {
                            string path = Marshal.PtrToStringUni(IntPtr.Add(buf, 4));
                            if (path != null &&
                                path.IndexOf("vid_3633", StringComparison.OrdinalIgnoreCase) >= 0 &&
                                path.IndexOf("pid_0026", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                return path;
                            }
                        }
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(devInfo); }
            return null;
        }

        #region Win32 & WinUSB P/Invoke

        static readonly IntPtr INVALID_HANDLE_VALUE = new IntPtr(-1);
        const int DIGCF_PRESENT = 0x02;
        const int DIGCF_DEVICEINTERFACE = 0x10;
        const uint GENERIC_READ = 0x80000000;
        const uint GENERIC_WRITE = 0x40000000;
        const uint FILE_SHARE_READ = 0x00000001;
        const uint FILE_SHARE_WRITE = 0x00000002;
        const uint OPEN_EXISTING = 3;
        const uint FILE_ATTRIBUTE_NORMAL = 0x80;
        const uint FILE_FLAG_OVERLAPPED = 0x40000000;
        const uint PIPE_TRANSFER_TIMEOUT = 0x03;
        const int USBD_PIPE_TYPE_BULK = 2;

        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        struct USB_INTERFACE_DESCRIPTOR
        {
            public byte bLength, bDescriptorType, bInterfaceNumber, bAlternateSetting, bNumEndpoints;
            public byte bInterfaceClass, bInterfaceSubClass, bInterfaceProtocol, iInterface;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct WINUSB_PIPE_INFORMATION { public int PipeType; public byte PipeId; public ushort MaximumPacketSize; public byte Interval; }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr SetupDiGetClassDevs(ref Guid ClassGuid, string Enumerator, IntPtr hwndParent, int Flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiEnumDeviceInterfaces(IntPtr DeviceInfoSet, IntPtr DeviceInfoData, ref Guid InterfaceClassGuid, uint MemberIndex, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr DeviceInfoSet, ref SP_DEVICE_INTERFACE_DATA DeviceInterfaceData, IntPtr DeviceInterfaceDetailData, uint DeviceInterfaceDetailDataSize, out uint RequiredSize, IntPtr DeviceInfoData);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr DeviceInfoSet);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFile(string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr hObject);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_Initialize(IntPtr DeviceHandle, out IntPtr InterfaceHandle);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_Free(IntPtr InterfaceHandle);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_QueryInterfaceSettings(IntPtr InterfaceHandle, byte AlternateInterfaceNumber, out USB_INTERFACE_DESCRIPTOR UsbAltInterfaceDescriptor);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_QueryPipe(IntPtr InterfaceHandle, byte AlternateInterfaceNumber, byte PipeIndex, out WINUSB_PIPE_INFORMATION PipeInformation);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_SetPipePolicy(IntPtr InterfaceHandle, byte PipeID, uint PolicyType, uint ValueLength, ref uint Value);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_WritePipe(IntPtr InterfaceHandle, byte PipeID, byte[] Buffer, uint BufferLength, out uint LengthTransferred, IntPtr Overlapped);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_ReadPipe(IntPtr InterfaceHandle, byte PipeID, byte[] Buffer, uint BufferLength, out uint LengthTransferred, IntPtr Overlapped);

        [DllImport("winusb.dll", SetLastError = true)]
        static extern bool WinUsb_ResetPipe(IntPtr InterfaceHandle, byte PipeID);

        #endregion
    }
}
