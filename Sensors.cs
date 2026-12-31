using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace DeepCoolLite
{
    public struct SensorSnapshot
    {
        public int CpuTempC;
        public int CpuPowerW;
        public int CpuUsagePct;
        public int GpuPowerW;
        public int GpuTempC;
        public int GpuUsagePct;
        public int RamUsagePct;
        public bool PawnIoOk;
        public bool NvmlOk;
        public string PawnIoStatus;
    }

    public sealed class HardwareSensors : IDisposable
    {
        const ulong MSR_IA32_TEMPERATURE_TARGET   = 0x1A2;
        const ulong MSR_IA32_PACKAGE_THERM_STATUS = 0x1B1;
        const ulong MSR_RAPL_POWER_UNIT           = 0x606;
        const ulong MSR_PKG_ENERGY_STATUS         = 0x611;

        IntPtr _pawnHandle = IntPtr.Zero;
        bool _pawnOk;
        string _pawnStatus = "未初始化";
        int _tjMax = 100;
        double _energyUnit = 1.0 / 16384.0;
        uint _lastEnergy;
        long _lastEnergyTicks;
        bool _hasLastEnergy;
        int _lastCpuPowerW;

        bool _nvmlOk;
        IntPtr _nvmlDevice = IntPtr.Zero;

        ulong _lastIdle, _lastKernel, _lastUser;
        bool _hasLastCpuTimes;

        public HardwareSensors(string intelMsrModulePath)
        {
            InitPawnIo(intelMsrModulePath);
            InitNvml();
            SampleCpuUsage(); // prime baseline
        }

        void InitPawnIo(string modulePath)
        {
            try
            {
                if (!File.Exists(modulePath))
                {
                    _pawnStatus = "缺少 IntelMSR.bin";
                    return;
                }
                SetDllDirectory(@"C:\Program Files\PawnIO");
                uint ver;
                int hr = pawnio_version(out ver);
                if (hr < 0)
                {
                    _pawnStatus = "未检测到 PawnIO";
                    return;
                }
                hr = pawnio_open(out _pawnHandle);
                if (hr < 0)
                {
                    _pawnStatus = hr == unchecked((int)0x80070005) ? "需要管理员权限" : string.Format("PawnIO 打开失败 0x{0:X8}", hr);
                    _pawnHandle = IntPtr.Zero;
                    return;
                }
                byte[] blob = File.ReadAllBytes(modulePath);
                hr = pawnio_load(_pawnHandle, blob, (UIntPtr)blob.Length);
                if (hr < 0)
                {
                    _pawnStatus = string.Format("IntelMSR 加载失败 0x{0:X8}", hr);
                    pawnio_close(_pawnHandle);
                    _pawnHandle = IntPtr.Zero;
                    return;
                }

                ulong targetVal;
                if (ReadMsr(MSR_IA32_TEMPERATURE_TARGET, out targetVal))
                {
                    int tj = (int)((targetVal >> 16) & 0xFF);
                    if (tj >= 70 && tj <= 115) _tjMax = tj;
                }

                ulong unitVal;
                if (ReadMsr(MSR_RAPL_POWER_UNIT, out unitVal))
                {
                    int esu = (int)((unitVal >> 8) & 0x1F);
                    if (esu > 0 && esu < 31) _energyUnit = 1.0 / (1 << esu);
                }

                ulong e0;
                if (ReadMsr(MSR_PKG_ENERGY_STATUS, out e0))
                {
                    _lastEnergy = (uint)(e0 & 0xFFFFFFFF);
                    _lastEnergyTicks = Stopwatch.GetTimestamp();
                    _hasLastEnergy = true;
                }

                _pawnOk = true;
                _pawnStatus = "PawnIO 正常 (TjMax " + _tjMax + "℃)";
            }
            catch (Exception ex)
            {
                _pawnStatus = "PawnIO 异常: " + ex.Message;
            }
        }

        void InitNvml()
        {
            try
            {
                if (nvmlInit_v2() == 0 && nvmlDeviceGetHandleByIndex_v2(0, out _nvmlDevice) == 0)
                {
                    _nvmlOk = true;
                }
            }
            catch
            {
                _nvmlOk = false;
            }
        }

        bool ReadMsr(ulong msr, out ulong value)
        {
            value = 0;
            if (_pawnHandle == IntPtr.Zero) return false;
            ulong[] input = new ulong[] { msr };
            ulong[] output = new ulong[1];
            UIntPtr ret;
            int hr = pawnio_execute(_pawnHandle, "ioctl_read_msr", input, (UIntPtr)1, output, (UIntPtr)1, out ret);
            if (hr < 0) return false;
            value = output[0];
            return true;
        }

        public SensorSnapshot Read()
        {
            var s = new SensorSnapshot
            {
                PawnIoOk = _pawnOk,
                NvmlOk = _nvmlOk,
                PawnIoStatus = _pawnStatus
            };

            if (_pawnOk)
            {
                ulong therm;
                if (ReadMsr(MSR_IA32_PACKAGE_THERM_STATUS, out therm))
                {
                    int readout = (int)((therm >> 16) & 0x7F);
                    s.CpuTempC = Math.Max(0, Math.Min(120, _tjMax - readout));
                }

                ulong energyVal;
                if (ReadMsr(MSR_PKG_ENERGY_STATUS, out energyVal))
                {
                    uint nowE = (uint)(energyVal & 0xFFFFFFFF);
                    long nowT = Stopwatch.GetTimestamp();
                    if (_hasLastEnergy)
                    {
                        double dt = (double)(nowT - _lastEnergyTicks) / Stopwatch.Frequency;
                        if (dt >= 0.15)
                        {
                            uint delta = unchecked(nowE - _lastEnergy);
                            double watts = (delta * _energyUnit) / dt;
                            if (watts >= 0 && watts < 600)
                                _lastCpuPowerW = (int)Math.Round(watts);
                            _lastEnergy = nowE;
                            _lastEnergyTicks = nowT;
                        }
                    }
                    else
                    {
                        _lastEnergy = nowE;
                        _lastEnergyTicks = nowT;
                        _hasLastEnergy = true;
                    }
                    s.CpuPowerW = _lastCpuPowerW;
                }
            }

            if (_nvmlOk && _nvmlDevice != IntPtr.Zero)
            {
                uint mw;
                if (nvmlDeviceGetPowerUsage(_nvmlDevice, out mw) == 0)
                    s.GpuPowerW = (int)Math.Round(mw / 1000.0);

                uint temp;
                if (nvmlDeviceGetTemperature(_nvmlDevice, 0, out temp) == 0)
                    s.GpuTempC = (int)temp;

                NvmlUtilization util;
                if (nvmlDeviceGetUtilizationRates(_nvmlDevice, out util) == 0)
                    s.GpuUsagePct = (int)util.gpu;
            }

            s.CpuUsagePct = SampleCpuUsage();
            s.RamUsagePct = SampleRamUsage();
            return s;
        }

        int SampleCpuUsage()
        {
            ulong idle, kernel, user;
            if (!GetSystemTimes(out idle, out kernel, out user)) return 0;
            if (!_hasLastCpuTimes)
            {
                _lastIdle = idle; _lastKernel = kernel; _lastUser = user;
                _hasLastCpuTimes = true;
                return 0;
            }
            ulong dIdle = idle - _lastIdle;
            ulong dKernel = kernel - _lastKernel;
            ulong dUser = user - _lastUser;
            _lastIdle = idle; _lastKernel = kernel; _lastUser = user;

            ulong total = dKernel + dUser;
            if (total == 0) return 0;
            double pct = (double)(total - dIdle) * 100.0 / total;
            return Math.Max(0, Math.Min(100, (int)Math.Round(pct)));
        }

        int SampleRamUsage()
        {
            var ms = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX)) };
            if (GlobalMemoryStatusEx(ref ms)) return (int)ms.dwMemoryLoad;
            return 0;
        }

        public void Dispose()
        {
            if (_pawnHandle != IntPtr.Zero)
            {
                try { pawnio_close(_pawnHandle); } catch { }
                _pawnHandle = IntPtr.Zero;
            }
            if (_nvmlOk)
            {
                try { nvmlShutdown(); } catch { }
                _nvmlOk = false;
            }
        }

        #region P/Invoke

        [StructLayout(LayoutKind.Sequential)]
        struct NvmlUtilization { public uint gpu; public uint memory; }

        [StructLayout(LayoutKind.Sequential)]
        struct MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetDllDirectory(string lpPathName);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetSystemTimes(out ulong idleTime, out ulong kernelTime, out ulong userTime);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

        [DllImport("PawnIOLib.dll", CallingConvention = CallingConvention.StdCall)]
        static extern int pawnio_version(out uint version);

        [DllImport("PawnIOLib.dll", CallingConvention = CallingConvention.StdCall)]
        static extern int pawnio_open(out IntPtr handle);

        [DllImport("PawnIOLib.dll", CallingConvention = CallingConvention.StdCall)]
        static extern int pawnio_load(IntPtr handle, byte[] blob, UIntPtr size);

        [DllImport("PawnIOLib.dll", CallingConvention = CallingConvention.StdCall, CharSet = CharSet.Ansi)]
        static extern int pawnio_execute(IntPtr handle, string name, ulong[] input, UIntPtr inSize, [Out] ulong[] output, UIntPtr outSize, out UIntPtr returnSize);

        [DllImport("PawnIOLib.dll", CallingConvention = CallingConvention.StdCall)]
        static extern int pawnio_close(IntPtr handle);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlInit_v2();

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlShutdown();

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint powerMw);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensorType, out uint temp);

        [DllImport("nvml.dll", CallingConvention = CallingConvention.Cdecl)]
        static extern int nvmlDeviceGetUtilizationRates(IntPtr device, out NvmlUtilization utilization);

        #endregion
    }
}
