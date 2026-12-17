using System;

namespace MHelper.Hardware
{
    /// <summary>
    /// Where one family of MSI EC firmwares keeps each setting, as the Linux msi-ec driver documents it.
    /// -1 = msi-ec marks the register unknown or not present on these laptops. Data: EcLayouts.Data.cs (generated).
    /// </summary>
    public sealed class EcLayout
    {
        public readonly string Name;             // msi-ec config name without "CONF_", e.g. "G2_10"
        public readonly int ChargeLimit, ShiftMode, FanMode;
        public readonly byte[] ShiftModes;       // mode values this layout accepts at ShiftMode
        public readonly int CoolerBoost, CoolerBoostBit;
        public readonly int FnWin, FnWinBit;
        public readonly bool FnWinInvert;        // msi-ec's per-layout polarity of the Fn/Win bit
        public readonly int Webcam, WebcamBit;
        public readonly int CpuTemp, CpuFanDuty, GpuTemp, GpuFanDuty;
        public readonly int MicMuteLed, LedBit;
        // Single-colour keyboard backlight (msi-ec kbd_bl): brightness byte = KbdBacklightBase | level 0..KbdBacklightMax.
        public readonly int KbdBacklight, KbdBacklightBase, KbdBacklightMax;

        internal EcLayout(string name, int chargeLimit, int shiftMode, int fanMode, byte[] shiftModes,
            int coolerBoost, int coolerBoostBit, int fnWin, int fnWinBit, bool fnWinInvert, int webcam, int webcamBit,
            int cpuTemp, int cpuFanDuty, int gpuTemp, int gpuFanDuty, int micMuteLed, int ledBit,
            int kbdBacklight, int kbdBacklightBase, int kbdBacklightMax)
        {
            Name = name; ChargeLimit = chargeLimit; ShiftMode = shiftMode; FanMode = fanMode; ShiftModes = shiftModes;
            CoolerBoost = coolerBoost; CoolerBoostBit = coolerBoostBit; FnWin = fnWin; FnWinBit = fnWinBit; FnWinInvert = fnWinInvert;
            Webcam = webcam; WebcamBit = webcamBit; CpuTemp = cpuTemp; CpuFanDuty = cpuFanDuty; GpuTemp = gpuTemp; GpuFanDuty = gpuFanDuty;
            MicMuteLed = micMuteLed; LedBit = ledBit;
            KbdBacklight = kbdBacklight; KbdBacklightBase = kbdBacklightBase; KbdBacklightMax = kbdBacklightMax;
        }

        /// <summary>
        /// True when the settings M-Helper writes sit at the addresses and bits M-Helper uses (the Gen-2 map in MsiAcpi).
        /// Older layouts (msi-ec G1: mode at 0xF2, fan mode 0xF4, charge limit 0xEF) are not: writes stay locked there.
        /// </summary>
        public bool MatchesMHelperMap
        {
            get
            {
                return ChargeLimit == MsiAcpi.RegChargeLimit && ShiftMode == MsiAcpi.RegShiftMode && FanMode == MsiAcpi.RegFanMode
                    && CoolerBoost == MsiAcpi.RegCoolerBoost && CoolerBoostBit == 7
                    && FnWin == MsiAcpi.RegFnWinSwap && FnWinBit == 4
                    && Webcam == MsiAcpi.RegWebcam && WebcamBit == 1;
            }
        }
    }

    public static partial class EcLayouts
    {
        private sealed class Entry
        {
            public readonly string Prefix;
            public readonly EcLayout Layout;
            public readonly string Models;
            public Entry(string prefix, EcLayout layout, string models) { Prefix = prefix; Layout = layout; Models = models; }
        }

        /// <summary>The msi-ec layout for this EC firmware string (e.g. "182LIMS1.111..."), or null when msi-ec doesn't list it.</summary>
        public static EcLayout Find(string ecFirmware, out string models)
        {
            models = null;
            if (string.IsNullOrEmpty(ecFirmware)) return null;
            Entry best = null;
            foreach (Entry e in Firmware)
            {
                // Longest matching prefix wins, in case msi-ec ever lists a short and a long one.
                if (ecFirmware.StartsWith(e.Prefix, StringComparison.Ordinal) && (best == null || e.Prefix.Length > best.Prefix.Length))
                    best = e;
            }
            if (best == null) return null;
            models = best.Models;
            return best.Layout;
        }
    }
}
