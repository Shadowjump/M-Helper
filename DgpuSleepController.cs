using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace MHelper.Hardware
{
    public sealed class DgpuStatus
    {
        public bool Found;
        public bool IsSleeping;
        public string DeviceName;
        public string InstanceId;
        public string Error;
    }

    /// <summary>
    /// Puts the discrete GPU (e.g. NVIDIA RTX) to sleep by disabling its Windows PnP device
    /// via SetupAPI (DIF_PROPERTYCHANGE -> DICS_DISABLE / DICS_ENABLE), leaving only the iGPU active.
    /// Status queries use CM_Get_DevNode_Status so polling never wakes the dGPU.
    /// </summary>
    public static class DgpuSleepController
    {
        private static readonly Guid GuidDevClassDisplay = new Guid("4d36e968-e325-11ce-bfc1-08002be10318");
        private static readonly IntPtr InvalidHandleValue = new IntPtr(-1);
        private static readonly object Gate = new object();

        private const int DIGCF_PRESENT = 0x00000002;
        private const int DIF_PROPERTYCHANGE = 0x00000012;
        private const int DICS_ENABLE = 0x00000001;
        private const int DICS_DISABLE = 0x00000002;
        private const int DICS_FLAG_GLOBAL = 0x00000001;
        private const int SPDRP_DEVICEDESC = 0x00000000;
        private const int SPDRP_FRIENDLYNAME = 0x0000000C;

        private const uint DN_HAS_PROBLEM = 0x00000400;
        private const uint CM_PROB_DISABLED = 22;
        private const uint DI_NEEDRESTART = 0x00000080;
        private const uint DI_NEEDREBOOT = 0x00000100;

        private const int ERROR_ACCESS_DENIED = 5;
        private const int ERROR_NOT_DISABLEABLE = unchecked((int)0xE000020B);

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_DEVINFO_DATA
        {
            public int cbSize;
            public Guid ClassGuid;
            public uint DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_CLASSINSTALL_HEADER
        {
            public int cbSize;
            public int InstallFunction;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SP_PROPCHANGE_PARAMS
        {
            public SP_CLASSINSTALL_HEADER ClassInstallHeader;
            public int StateChange;
            public int Scope;
            public int HwProfile;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct SP_DEVINSTALL_PARAMS
        {
            public int cbSize;
            public int Flags;
            public int FlagsEx;
            public IntPtr hwndParent;
            public IntPtr InstallMsgHandler;
            public IntPtr InstallMsgHandlerContext;
            public IntPtr FileQueue;
            public IntPtr ClassInstallReserved;
            public uint Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string DriverPath;
        }

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr SetupDiGetClassDevs(ref Guid classGuid, string enumerator, IntPtr hwndParent, int flags);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiDestroyDeviceInfoList(IntPtr deviceInfoSet);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiEnumDeviceInfo(IntPtr deviceInfoSet, int memberIndex, ref SP_DEVINFO_DATA deviceInfoData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInstanceId(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, StringBuilder deviceInstanceId, int deviceInstanceIdSize, out int requiredSize);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceRegistryProperty(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, int property, out int propertyRegDataType, byte[] propertyBuffer, int propertyBufferSize, out int requiredSize);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiSetClassInstallParams(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, ref SP_PROPCHANGE_PARAMS classInstallParams, int classInstallParamsSize);

        [DllImport("setupapi.dll", SetLastError = true)]
        private static extern bool SetupDiCallClassInstaller(int installFunction, IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SetupDiGetDeviceInstallParams(IntPtr deviceInfoSet, ref SP_DEVINFO_DATA deviceInfoData, ref SP_DEVINSTALL_PARAMS deviceInstallParams);

        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Get_DevNode_Status(out uint status, out uint problemNumber, uint devInst, int ulFlags);

        public static DgpuStatus GetStatus()
        {
            var result = new DgpuStatus();
            Guid cls = GuidDevClassDisplay;
            IntPtr hDevInfo = SetupDiGetClassDevs(ref cls, null, IntPtr.Zero, DIGCF_PRESENT);
            if (hDevInfo == InvalidHandleValue || hDevInfo == IntPtr.Zero)
            {
                result.Error = "Unable to enumerate display adapters.";
                return result;
            }

            try
            {
                SP_DEVINFO_DATA targetData;
                string targetId;
                string targetName;
                if (!FindDiscreteGpu(hDevInfo, out targetData, out targetId, out targetName))
                {
                    result.Found = false;
                    result.Error = "No discrete GPU found.";
                    return result;
                }

                result.Found = true;
                result.InstanceId = targetId;
                result.DeviceName = targetName;

                uint status, problem;
                int cr = CM_Get_DevNode_Status(out status, out problem, targetData.DevInst, 0);
                if (cr == 0)
                {
                    result.IsSleeping = (status & DN_HAS_PROBLEM) != 0 && problem == CM_PROB_DISABLED;
                }
                else
                {
                    result.Error = "Unable to read dGPU PnP state (CM error " + cr + ").";
                }
            }
            finally
            {
                SetupDiDestroyDeviceInfoList(hDevInfo);
            }

            return result;
        }

        public static bool SetSleep(bool sleep, out string error)
        {
            error = null;
            lock (Gate)
            {
                Guid cls = GuidDevClassDisplay;
                IntPtr hDevInfo = SetupDiGetClassDevs(ref cls, null, IntPtr.Zero, DIGCF_PRESENT);
                if (hDevInfo == InvalidHandleValue || hDevInfo == IntPtr.Zero)
                {
                    error = "Unable to enumerate display adapters.";
                    return false;
                }

                try
                {
                    SP_DEVINFO_DATA targetData;
                    string targetId;
                    string targetName;
                    if (!FindDiscreteGpu(hDevInfo, out targetData, out targetId, out targetName))
                    {
                        error = "No discrete GPU found.";
                        return false;
                    }

                    uint status, problem;
                    if (CM_Get_DevNode_Status(out status, out problem, targetData.DevInst, 0) == 0)
                    {
                        bool currentlySleeping = (status & DN_HAS_PROBLEM) != 0 && problem == CM_PROB_DISABLED;
                        if (currentlySleeping == sleep)
                            return true;
                    }

                    var propParams = new SP_PROPCHANGE_PARAMS
                    {
                        ClassInstallHeader = new SP_CLASSINSTALL_HEADER
                        {
                            cbSize = Marshal.SizeOf(typeof(SP_CLASSINSTALL_HEADER)),
                            InstallFunction = DIF_PROPERTYCHANGE
                        },
                        StateChange = sleep ? DICS_DISABLE : DICS_ENABLE,
                        Scope = DICS_FLAG_GLOBAL,
                        HwProfile = 0
                    };

                    if (!SetupDiSetClassInstallParams(hDevInfo, ref targetData, ref propParams, Marshal.SizeOf(typeof(SP_PROPCHANGE_PARAMS))))
                    {
                        error = FormatWin32Error(Marshal.GetLastWin32Error(), sleep);
                        return false;
                    }

                    if (!SetupDiCallClassInstaller(DIF_PROPERTYCHANGE, hDevInfo, ref targetData))
                    {
                        error = FormatWin32Error(Marshal.GetLastWin32Error(), sleep);
                        return false;
                    }

                    var devInstall = new SP_DEVINSTALL_PARAMS { cbSize = Marshal.SizeOf(typeof(SP_DEVINSTALL_PARAMS)) };
                    if (SetupDiGetDeviceInstallParams(hDevInfo, ref targetData, ref devInstall))
                    {
                        if ((devInstall.Flags & (int)(DI_NEEDREBOOT | DI_NEEDRESTART)) != 0)
                        {
                            error = sleep
                                ? "dGPU is in use (restart required or close GPU apps first)."
                                : "dGPU wake requires a restart.";
                            return false;
                        }
                    }
                }
                finally
                {
                    SetupDiDestroyDeviceInfoList(hDevInfo);
                }

                Thread.Sleep(150);
                DgpuStatus verify = GetStatus();
                if (verify.Found && verify.IsSleeping != sleep)
                {
                    error = sleep
                        ? "dGPU could not enter sleep (an app or display may be using it)."
                        : "dGPU failed to wake up.";
                    return false;
                }
                return true;
            }
        }

        private static bool FindDiscreteGpu(IntPtr hDevInfo, out SP_DEVINFO_DATA foundData, out string foundId, out string foundName)
        {
            foundData = new SP_DEVINFO_DATA();
            foundId = null;
            foundName = null;

            bool hasIntelIgpu = false;
            bool hasAmd = false;
            SP_DEVINFO_DATA amdData = new SP_DEVINFO_DATA();
            string amdId = null;
            string amdName = null;

            var devData = new SP_DEVINFO_DATA { cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA)) };
            var idBuf = new StringBuilder(512);

            for (int idx = 0; SetupDiEnumDeviceInfo(hDevInfo, idx, ref devData); idx++)
            {
                idBuf.Length = 0;
                int req;
                if (!SetupDiGetDeviceInstanceId(hDevInfo, ref devData, idBuf, idBuf.Capacity, out req))
                    continue;

                string id = idBuf.ToString();
                if (id.StartsWith("PCI\\VEN_10DE", StringComparison.OrdinalIgnoreCase))
                {
                    foundData = devData;
                    foundId = id;
                    foundName = ReadDeviceName(hDevInfo, ref devData) ?? "NVIDIA Discrete GPU";
                    return true;
                }
                if (id.StartsWith("PCI\\VEN_8086", StringComparison.OrdinalIgnoreCase))
                {
                    hasIntelIgpu = true;
                }
                else if (id.StartsWith("PCI\\VEN_1002", StringComparison.OrdinalIgnoreCase) && !hasAmd)
                {
                    hasAmd = true;
                    amdData = devData;
                    amdId = id;
                    amdName = ReadDeviceName(hDevInfo, ref devData) ?? "AMD Discrete GPU";
                }
            }

            if (hasIntelIgpu && hasAmd)
            {
                foundData = amdData;
                foundId = amdId;
                foundName = amdName;
                return true;
            }

            return false;
        }

        private static string ReadDeviceName(IntPtr hDevInfo, ref SP_DEVINFO_DATA devData)
        {
            string friendly = ReadStringProp(hDevInfo, ref devData, SPDRP_FRIENDLYNAME);
            if (!string.IsNullOrEmpty(friendly)) return friendly;
            return ReadStringProp(hDevInfo, ref devData, SPDRP_DEVICEDESC);
        }

        private static string ReadStringProp(IntPtr hDevInfo, ref SP_DEVINFO_DATA devData, int prop)
        {
            int regType, reqSize;
            byte[] buf = new byte[512];
            if (!SetupDiGetDeviceRegistryProperty(hDevInfo, ref devData, prop, out regType, buf, buf.Length, out reqSize))
                return null;
            if (reqSize <= 2) return null;
            int len = Math.Min(buf.Length, reqSize);
            return Encoding.Unicode.GetString(buf, 0, len).TrimEnd('\0').Trim();
        }

        private static string FormatWin32Error(int err, bool sleep)
        {
            if (err == ERROR_ACCESS_DENIED)
                return "Run M-Helper as Administrator to " + (sleep ? "sleep" : "wake") + " dGPU.";
            if (err == ERROR_NOT_DISABLEABLE)
                return "dGPU cannot sleep right now (external display or active GPU app).";
            return new Win32Exception(err).Message;
        }
    }
}
