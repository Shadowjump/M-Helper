# M-Helper — Hardware Register Map & Audit History

Target reference machine: **MSI Vector A18 HX A9WHG** (`MS-182L` / SKU `182L.1`), BIOS `E182LAMS.11B`, EC `182LIMS1.111` (`CONF_G2_10` in upstream `MControlSuite/msi-ec`), MSI ACPI-WMI `v2.8`, CPU `AMD Ryzen 9 9955HX` (`Family 26 Model 68` / `0x1A44`, Fire Range / Socket AM5 V1), GPU `NVIDIA GeForce RTX 5070 Ti Laptop GPU` (`10DE:2F18`).

---

## 1. MSI ACPI-WMI & EC Register Map (`MsiAcpi.cs`)

- **ACPI-WMI Provider GUID:** `{ABBC0F6E-8EA1-11d1-00A0-C90629100000}` (`MHelper_MsiAcpi` + 32-byte `MHelper_MsiPackage32` `{ABBC0F63-8EA1-11d1-00A0-C90629100000}`)
- **Write Gate (`ValidateWriteSafety`):** Requires `WmiMajor == 2`, valid MSI EC firmware string matching `^[0-9A-Z]{4}[A-Z0-9]{4}\.[0-9A-Z]{3}`, valid `0xD7` charge limit (`10..100%`), and valid `0xD2` shift mode (`0xC0/0xC1/0xC2/0xC4`).
- **Synchronization:** Process-local `ProcessGate` + Administrators/SYSTEM-only `Global\M-Helper.EcCall` mutex.

| EC Address | Function | Encoding / Bitmask | Source Verification |
| :--- | :--- | :--- | :--- |
| `0x2E` | Webcam Hardware Power | Bit 1 (`0x02`): `1` = ON, `0` = OFF | `msi-ec` `CONF_G2_10` |
| `0x2F` | Capabilities | Bit 6 (`0x40`): GPU MUX supported | MSI WMI v2 |
| `0x68` | CPU Realtime Temp | Unsigned °C | `msi-ec` `CONF_G2_10` |
| `0x6A–0x6F` | CPU Fan Temp Thresholds | 6 bytes (°C) | MSI EC fan table |
| `0x72–0x78` | CPU Fan Curve Speeds | 7 bytes (`0–150%`) | MSI EC fan table |
| `0x80` | GPU Realtime Temp | Unsigned °C (read from EC, zero dGPU wake) | `msi-ec` `CONF_G2_10` |
| `0x82–0x87` | GPU Fan Temp Thresholds | 6 bytes (°C) | MSI EC fan table |
| `0x8A–0x90` | GPU Fan Curve Speeds | 7 bytes (`0–150%`) | MSI EC fan table |
| `0x98` | Cooler Boost | Bit 7 (`0x80`): `1` = Max Fans | `msi-ec` `CONF_G2_10` |
| `0xBE` | BIOS MUX Commit Status | Bits `0..1` = `0x02` (read-modify-write) | MSI MUX handshake |
| `0xC8–0xC9` | Fan 1 Tachometer | 16-bit big-endian (`RPM = 478000 / raw`) | Verified live EC |
| `0xCA–0xCB` | Fan 2 Tachometer | 16-bit big-endian (`RPM = 478000 / raw`) | Verified live EC |
| `0xD1` | GPU MUX Switch Request | Bit 0 (`0x01`) request, poll Bit 1 (`0x02`) ack | MSI MUX handshake |
| `0xD2` | Performance / Shift Mode | `0xC2` Eco, `0xC1` Balanced, `0xC4` Extreme | `msi-ec` `CONF_G2_10` |
| `0xD4` | Fan Mode | `0x0D` Auto, `0x1D` Silent, `0x8D` Advanced | `msi-ec` `CONF_G2_10` |
| `0xD7` | Battery Charge Limit | `0x80 + percentage` (`50–100%`) | `msi-ec` `CONF_G2_10` |
| `0xE8` | Swap Fn ↔ Windows Key | Bit 4 (`0x10`): `0` = Default, `1` = Swapped | `msi-ec` `CONF_G2_10` |

> **Note on Keyboard RGB (`EC 0xD3` / `0x2C` vs USB HID `0DB0:1605`):** Generic EC keyboard backlight writes (`0xD3`/`0x2C`) are intentionally omitted because `msi-ec` marks them unsupported on `182LIMS1.1`. Instead, M-Helper natively drives the Vector A18 HX's USB HID **MysticLight MS-1605** controller (`KeyboardRgb.cs`).

---

## 2. USB HID Keyboard RGB (`KeyboardRgb.cs`)

- **Device Match:** `HID\VID_0DB0&PID_1605` (`UsagePage = 0x00FF`, `Usage = 0x0001`, `FeatureReportByteLength = 64`), serialized under `Global\M-Helper.RgbHid`. Desktop motherboard PIDs (`0x7B00–0x7FFF`) are explicitly excluded.
- **64-Byte Feature Report `0x02` Commands:**
  - `0x01`: Wide 4-byte zone select (`0xFF 0xFF 0xFF 0xFF`, 24-zone compatibility)
  - `0x02`: Effect packet (`0` = Off, `1` = Static, `2` = Breathing, `3` = Cycle, `4` = Wave) + 16-bit LE cycle duration + OEM constants (`0x0F`, `0x01`, `dir=1`) + up to 10 `(time_frame 0..100, R, G, B)` keyframes
  - `0xA0`: Save active lighting profile to keyboard flash
  - `0xB0`: Reload saved lighting profile from flash

---

## 3. UEFI GPU MUX Variable (`FirmwareGpuSwitch.cs`)

- **UEFI Variable:** `MsiDCVarData`, Vendor GUID `{DD96BAAF-145E-4F56-B1CF-193256298E99}`, expected length `20` bytes (`21` on the Katana 15 HX B14WFK: same first 20, the last byte is written back as read), attributes `0x00000007`.
- **Byte 5 Layout:**
  - Bits `0..1`: Requested GPU mode (`0` = MSHybrid, `1` = Discrete, `2` = Integrated)
  - Bits `2..3`: Currently active GPU mode
  - Bit `4` (`0x10`): MUX switch supported
  - Bit `5` (`0x20`): Integrated-only mode supported
  - Bit `6` (`0x40`): Discrete mode disabled (`0` = Discrete supported)

---

## 4. AMD Ryzen 9 9955HX Fire Range SMU Map (`RyzenSmu.cs`)

- **Driver Layer:** WHQL-signed **PawnIO v2.2.0** (`\\?\GLOBALROOT\Device\PawnIO`) + signed `RyzenSMU.bin` (`SHA-256: 301D9CA397108E09F31BFBD5AC4C9BB4F352A5DE68532C32DB3BA7DDCDE93450`).
- **PCI Lock:** `Global\Access_PCI` mutex required before any SMU command (`0xFF` abort if unavailable).
- **Mailboxes (Socket AM5 V1 / Fire Range):**
  - `MP1`: `MSG = 0x3B10530`, `RSP = 0x3B1057C`, `ARG0 = 0x3B109C4`
    - `0x4F` STAPM Limit (`mW`)
    - `0x3E` Fast / PPT Limit (`mW`)
    - `0x5F` Slow Limit (`mW`)
    - `0x3F` Tctl Temp Limit (`°C`)
    - `0x36` Set All-Core CO *(gated strictly to desktop Granite Ridge / Raphael; never sent on Fire Range / Dragon Range HX)*
  - `RSMU`: `MSG = 0x03B10524`, `RSP = 0x03B10570`, `ARG0 = 0x03B10A40`
    - `0x07` Set All-Core Curve Optimizer (`0x100000 + negativeOffset`, range `-30..0`)
    - `0x56` PPT Limit (`mW`)
    - `0x59` cHTC Temp Limit (`°C`)

---

## 5. Summary of All 10 Hardening & Audit Passes

- **Passes 1–3 (Initial Architecture & Driver Hardening):**
  - Fixed PawnIO `ioctl_write_smu_register` `nOutBufferSize == 0` kernel requirement (`DEFINE_IOCTL_SIZED(..., 2, 0)`).
  - Fixed cold-boot `RSMU_ADDR_RSP == 0` pre-drain handling before first SMU write.
  - Fixed `WinVerifyTrust` chain/state cleanup (`WTD_STATEACTION_CLOSE`), WMI COM object disposal, `BatteryStatus` signed-32-bit overflow, and Task Scheduler AC/DC + `PT0S` execution limits.
- **External Read-Only Audit Remediation (`H1–H4`, `M1–M8`, `LOW`):**
  - **H1:** Ordered `NotifyIcon` teardown (`Visible = false` before `Icon.Dispose()`) preventing `ObjectDisposedException` on Quit / Windows shutdown.
  - **H2:** Polled EC `0xD1` bit 1 ack (`2.5 s` timeout), checked `0xBE` read-modify-write, and rolled back UEFI + EC on failure; added Fast Startup detection.
  - **H3:** Blocked `HighestAvailable` Scheduled Task registration in user-writable folders (1-click install to Admin-protected `C:\Program Files\M-Helper`); staged `PawnIO_setup.exe` in an Admin-only folder under an active `FileShare.Read` lock (zero TOCTOU).
  - **H4:** Added 60-second SMU crash-loop guard (`RyzenApplyPending=True` flushed to disk before SMU writes).
  - **M1–M8 & LOW:** Pinned PawnIO v2.2.0 SHA-256 (`1F519A22…FBA3032`) + signer thumbprint (`F380DCC9…1BC35F5`), verified `RyzenSMU.bin` SHA-256 in memory, enforced per-step fan floor `[0, 0, 20, 30, 40, 50, 60]%`, atomic cross-process fan curve rollback, modal re-entrancy guards, on-demand UEFI reads, System DPI awareness, Admin-only EC/PCI mutex ACLs, and strict CLI exit codes.
- **Pass 4 (Config Protection, Hidden MSI Processes & 120-DPI Visual Polish):**
  - Moved `m-helper.ini` to a single Admin/SYSTEM-only path (`C:\Program Files\M-Helper\m-helper.ini`, eliminating portable vs `Program Files` split-brain and unprivileged config tampering).
  - Added path-verified termination of `NVChecker.exe`, `DCv2.exe`, and `OmApSvcBroker.exe` when stopping MSI Center services.
  - Replaced legacy white Win32 `TrackBar`s with `ModernSlider`, added frameless dark headers across all windows, and fixed `&` mnemonic handling.
- **Pass 5 (Per-Category `⚙ Settings` Modal & 1,035-Permutation Verification):**
  - Added `SettingsForm.cs` with 10 toggleable categories, dynamic zero-gap UI reflow, category-gated EC/WMI/UEFI polling, and automatic SMU auto-apply disable when *Ryzen CPU Tuning* is unchecked.
  - Exhaustively verified **0 layout/clipping/overlap issues across all 1,035 UI permutations** (`1,024` `MainForm` + `7` `FansPowerForm` + `3` `ExtraForm` + `SettingsForm` at `120 DPI`) and **0 USER handle leaks** across 75 modal open/close cycles.
- **Pass 6 (Junction / Pre-Squatting Hardening, Subprocess Deadlock Prevention & Control Edge Cases):**
  - Moved `m-helper.ini` into `C:\Program Files\M-Helper\m-helper.ini` (where non-admins have zero create/junction/owner-squat rights), added `FileAttributes.ReparsePoint` rejection across all config/startup/staging paths, and refused `RyzenAutoApplyOnStartup=True` when migrating untrusted local INI files.
  - Moved `SingleInstance` and `Activate` synchronization primitives to `Global\` (`SeCreateGlobalPrivilege`, Admin/SYSTEM only) to block unprivileged `Local\` pre-squatting DoS.
  - Hardened `RunSc` and `RunSchtasks` against pipe deadlocks and timeout `InvalidOperationException`s; added `PawnIO_setup.exe` timeout process termination and stale stage sweeping.
  - Fixed `ModernSlider` capture-loss (`OnMouseCaptureChanged`) hover-drag edge case, added `SetShiftMode` / `SetFanMode` EC read-back verification, and added outdated `Program Files` startup copy detection.
- **Pass 7 (Supply-Chain CI, Untrusted Config/Module Pre-Read & Task XML Hardening):**
  - Locked `.github/workflows/build.yml` to least-privilege `contents: read`, verified `RyzenSMU.bin` exact size (`50,764` bytes) + SHA-256 in CI, isolated `contents: write` to tag-only releases, and replaced mutable third-party release actions with built-in `gh release create`.
  - Removed legacy `ProgramData` / portable `m-helper.ini` auto-migration completely (`AppSettings` reads/writes strictly from Admin-protected `C:\Program Files\M-Helper\m-helper.ini` `<= 64 KB`), clamped loaded SMU sliders to `[Min..Max]`, and whitelisted `MsiServiceNames`.
  - Enforced `!IsReparsePointOrSymlink` and exact `50,764`-byte size verification *before* reading `RyzenSMU.bin` (and copied only verified in-memory bytes to `Program Files`), added `15 s` timeout + `16 MB` HTTPS stream bounds to `InstallPawnIo`, unified `Program Files\M-Helper` ACL creation, replaced unbounded `WaitForExit()` in `RunSchtasks` with a `1 s` `ManualResetEvent` EOF wait, validated `<Enabled>`, `<Arguments>--tray</Arguments>`, `<RunLevel>`, and `<UserId>` in `StartupTask.IsEnabled()`, and serialized `WmiSchema.EnsureRegistered()` under `Global\M-Helper.EcCall`.
- **Pass 8 (Write-Gate Completeness, GPU Handshake Concurrency, Lifecycle & File ACLs):**
  - Enforced `CanWrite` inside `MsiAcpi.WriteEcLocked` and `MsiAcpi.SetChargeLimit` (so zero locked EC write paths can bypass safety checks), and eliminated redundant mutex re-open inside `TryReconnectLocked` via `EnsureRegisteredUnlocked`.
  - Guarded GPU MUX buttons against 2 s timer re-enablement during an active `0xD1`/`0xBE` handshake (`_gpuSwitchInProgress`), checked `SetCoolerBoost(false)` before setting fan modes in `ApplyFanMode`, and decoupled startup binary staleness notices from Ryzen auto-apply.
  - Guarded `ExitApp()` against aborting active GPU handshakes, modal dialogs, PawnIO installs, or MSI service edits (`ExtraForm.OnFormClosing` blocks `UserClosing` while `_busyServices`), and made `MainForm.OnFormClosing` teardown idempotent.
  - Applied explicit Admin/SYSTEM-only `FileSecurity` DACLs (`BuiltinUsers: ReadAndExecute`) onto copied `M-Helper.exe` and `RyzenSMU.bin` in `StartupTask.InstallCopyToProgramFiles`, validated executable file ACLs/reparse points before `StartupTask.SetEnabled`, anchored `IsVerifiedMsiProcessPath` to trusted `%ProgramFiles%` / `WindowsApps` roots, released `X509Certificate` handles in `VerifySignedBinary`, disposed `shutdown.exe` `Process` wrappers, and rejected trailing flags on `--tray` launches.
- **Pass 9 (DLL Search-Order Hijacking, NTFS Owner Verification, Already-Staged GPU MUX & Atomic Bounded Streams):**
  - Locked all `[DllImport]` lookups strictly to `%SystemRoot%\System32` via `[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]` and called `SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32)` at `Program.Main` entry to harden indirect Win32/COM/Authenticode DLL loads (`dwmapi.dll`, `powrprof.dll`, `wintrust.dll`).
  - Closed the NTFS Owner implicit `WRITE_DAC` gap by rejecting non-Admin/SYSTEM/TrustedInstaller owners in `StartupTask.HasOnlyAdminWriteAces` and explicitly setting `BUILTIN\Administrators` as owner on created `Program Files\M-Helper` folders/files and PawnIO staging directories.
  - Prevented duplicate `0xD1`/`0xBE` EC handshakes when requesting an already-staged GPU MUX mode in `FirmwareGpuSwitch.RequestMode` and `MainForm.RequestGpuSwitch`.
  - Replaced separate `FileInfo.Length` + `File.ReadAllBytes` sequences with single-handle bounded `FileStream` verification across `ReadVerifiedModuleBytes`, `AppSettings.LoadFrom`, and `TryHashBoundedFile`; rejected truncated `DeviceIoControl` outputs in `RyzenSmu.Execute`; guarded stale-stage directory cleanup against reparse points; and set `WorkingDirectory = System32` on `sc.exe` and `schtasks.exe`.
- **Pass 10 (Native USB HID Keyboard RGB + Windows 11 Dark Tray Menu):**
  - Added driver-free `KeyboardRgbController` (`KeyboardRgb.cs`) talking directly to MSI Mystic Light (`0DB0:1605` / `MS-1565` / `MS-1603` / `MS-1801`) via System32-locked `hid.dll` & `setupapi.dll`, excluding desktop board PIDs (`0x7B00–0x7FFF`), serialized under Admin/SYSTEM-only `Global\M-Helper.RgbHid`, behind a dedicated `Keyboard RGB` modal window (`KeyboardRgbForm.cs`) off the compact 3-button action row (5 modes `Off`/`Static`/`Breathing`/`Cycle`/`Wave`, 8 swatches + custom color picker, brightness slider, speed control, flash persistence, CLI `--rgb`, and `⚙ Settings` toggle).
  - Upgraded the tray context menu (`ModernDarkMenuStrip` + `ModernDarkMenuRenderer`) to centered dark Windows 11 styling (`#181A1F` surface, rounded pill hover highlights, subtle border & separators, rounded DWM corners, and `Keyboard RGB: Off` quick action) and added a header `aA` (`100%` / `150%`) UI text-scale toggle (`FontSizeToggleButton` + cached dual-scale `UiFonts`).
  - Verified live non-destructive HID `0x02` feature reports + `0xB0` flash restore on `0DB0:1605`, zero control overlap/clipping at `120 DPI`, zero PII strings, and clean `/warn:4 /warnaserror+` compilation.
- **Pass 11 (v1.0.12: i18n merge, post-pass-10 modules):**
  - `FanFollowHotter`: stop waits for a running tick and the tick re-checks `_timer` / `FanLink.CheckRunning` right before the EC write (raised tables could be re-applied after the plain curves were restored).
  - `GameWatcher`: a refused `OpenProcess(SYNCHRONIZE)` falls back to a pid-alive check instead of ending the session (end/start loop on protected games); pid→exe cache expires after 30 s.
  - `Updater`: the redirected download must end on `https`; font licence texts added to the allow-list.
  - Status labels use `AutoEllipsis`; the Updates hint sizes itself to its text (translated messages were cut off).
  - Scans without findings (grep-level, hits opened): displayed text is not compared, parsed or stored except `AllHiddenStatusText` (compared with its own translated value); no culture-sensitive parsing of ini values; hardware report forced English; `Process.Start` targets are System32 tools, the app's own exe, or `https://` links.
  - Scope: not a line-by-line pass. `MsiAcpi`, `RyzenSmu`, `SystemTuning`, `KeyboardRgb`, `FirmwareGpuSwitch` were only checked for what the i18n merge changed in them.
