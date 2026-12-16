using System;
using System.IO;
using System.Threading;
using MHelper.Hardware;

namespace MHelper
{
    // GPU tuning, overlay and BIOS / driver update windows.
    public sealed partial class MainForm
    {
        internal const string KeyCatGpu = "Cat.GpuTuning";
        internal const string KeyCatOverlay = "Cat.Overlay";

        private static bool? _nvapiPresent;

        // File check only: loading NVAPI here could wake a sleeping NVIDIA GPU.
        private static bool NvapiPresent
        {
            get
            {
                if (!_nvapiPresent.HasValue)
                {
                    try { _nvapiPresent = File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nvapi64.dll")); }
                    catch { _nvapiPresent = false; }
                }
                return _nvapiPresent.Value;
            }
        }

        private bool _sawGpuTemp;
        private static bool? _mayHaveDgpu;

        // Registry only, so a sleeping GPU is not woken. Enum\PCI also keeps devices that are switched off right now
        // (Integrated mode). An AMD GPU counts too: an AMD dGPU and iGPU look the same here. Unsure = true.
        private static bool MayHaveDgpu
        {
            get
            {
                if (!_mayHaveDgpu.HasValue)
                {
                    bool found = true;
                    try
                    {
                        using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\PCI"))
                        {
                            if (k != null)
                            {
                                found = false;
                                foreach (string id in k.GetSubKeyNames())
                                    if (id.StartsWith("VEN_10DE", StringComparison.OrdinalIgnoreCase)
                                        || id.StartsWith("VEN_1002", StringComparison.OrdinalIgnoreCase)) { found = true; break; }
                            }
                        }
                    }
                    catch { found = true; }
                    _mayHaveDgpu = found;
                }
                return _mayHaveDgpu.Value;
            }
        }

        private bool ShowGpuButton { get { return NvapiPresent && _settings.GetExtraBool(KeyCatGpu, true); } }
        private bool ShowOverlayButton { get { return _settings.GetExtraBool(KeyCatOverlay, true); } }

        private OverlayService _overlay;

        private void InitOverlay()
        {
            _overlay = new OverlayService(_settings,
                () =>
                {
                    if (_acpi == null) return null;
                    byte? t = _acpi.ReadEc(MsiAcpi.RegCpuTemp);
                    return t.HasValue && t.Value > 0 && t.Value < 120 ? (int?)t.Value : null;
                },
                () =>
                {
                    double w; uint reasons;
                    if (_intel != null && _intel.IsCpuSupported && _intel.TryReadLivePower(out w, out reasons) && w > 0) return w;
                    return null;   // otherwise the overlay uses Windows' energy meter counter
                });
            _overlay.OpenDeskSettings = delegate
            {
                if (_modalOpen) { FocusActiveModal(); return; }
                ShowPopup();
                OpenOverlayWindow(true);
            };
            _overlay.ApplySettings();
        }

        /// <summary>Overlay category off = overlay off (stopped, hotkey released); its saved settings are kept.</summary>
        private void UpdateOverlay()
        {
            if (!ShowOverlayButton) DisposeOverlay();
            else if (_overlay == null) InitOverlay();
        }

        private void DisposeOverlay()
        {
            if (_overlay != null) { try { _overlay.Dispose(); } catch { } _overlay = null; }
        }

        private void OpenOverlayWindow() { OpenOverlayWindow(false); }

        /// <summary>desk: open on the desktop overlay tab.</summary>
        private void OpenOverlayWindow(bool desk)
        {
            if (!ShowOverlayButton || _overlay == null) return;
            OpenSubWindow(() => new OverlayForm(_settings, _overlay, desk));
        }

        private void OpenGpuWindow()
        {
            if (!ShowGpuButton) return;
            OpenSubWindow(() => new GpuTuningForm(_settings, null));
        }

        /// <summary>Re-applies saved GPU clock offsets (quietly skipped while the GPU sleeps).</summary>
        private void ApplyGpuTuningAsync(int delayMs)
        {
            if (!NvapiPresent || !_settings.GetExtraBool("Gpu.Enabled", false) || !_settings.GetExtraBool(KeyCatGpu, true)) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    if (delayMs > 0) Thread.Sleep(delayMs);
                    if (!IsDisposed) GpuTuning.ApplySaved(_settings);
                }
                catch { }
            });
        }
    }
}
