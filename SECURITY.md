# Security Architecture & Policy

**M-Helper** interacts with hardware firmware interfaces (ACPI-WMI Embedded Controller, UEFI variables, AMD Ryzen SMU registers, and Intel power/temperature MSRs), so it requires Administrator privileges (`requireAdministrator`) and enforces strict defense-in-depth safeguards.

## Built-In Security & Hardware Guardrails

1. **HVCI / VBS Safe — Zero WinRing0 / RwDrv:**
   - M-Helper never loads vulnerable generic physical-memory/MSR drivers.
   - Ryzen SMU access uses the WHQL-signed **[PawnIO](https://pawnio.eu/)** driver (`v2.2.0`) with a cryptographically signed `RyzenSMU.bin` module verified in memory against its pinned SHA-256 (`301D9CA397108E09F31BFBD5AC4C9BB4F352A5DE68532C32DB3BA7DDCDE93450`) prior to `IoctlLoadBinary`.
   - Intel tuning uses the same PawnIO driver with the signed `IntelMSR.bin` module (PawnIO.Modules `v0.2.12`), verified in memory against its pinned SHA-256 (`30A5A302283DE1E080DFEE99E686ECA91D7E53E911095CB91A320FB961F1CE12`) before loading. Only the power limit (`0x610`) and temperature target (`0x1A2`) MSRs are written, and only after their BIOS lock bits are checked. The signed `IntelMCHBAR.bin` module (SHA-256 `3F82B832D99B4AAC37D2A20FDB7C9BAA2A3BC0488612C9019C9484EB0E8A6EAE`) is read-only: it only shows the firmware's own PL1 / PL2 copy at MCHBAR `0x59A0`.
2. **Zero-TOCTOU Driver Setup Verification:**
   - The optional 1-click PawnIO installer stages `PawnIO_setup.exe` inside an Administrators + `SYSTEM`-only folder under `%ProgramFiles%\M-Helper` and holds an exclusive `FileShare.Read` handle across SHA-256 verification (`1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032`), `WinVerifyTrust` Authenticode verification (`hFile`), signer certificate thumbprint pinning (`F380DCC9F706E2756A5047B832FFE719E1BC35F5`, `CN=namazso.eu`), and `CreateProcess`.
3. **Privilege-Escalation Prevention on Startup Tasks & Config:**
   - M-Helper refuses to register an elevated (`HighestAvailable`) logon Scheduled Task pointing to any user-writable directory or NTFS reparse point / junction. Enabling *Run on Startup* installs a protected copy into `C:\Program Files\M-Helper` (strict Administrators + `SYSTEM` write ACL).
   - Persistent settings (`m-helper.ini`) live exclusively inside `C:\Program Files\M-Helper\m-helper.ini` (capped at 64 KB, never auto-migrated from untrusted user-writable folders) with reparse-point checks and strict parameter clamping so non-admin processes cannot inject SMU parameters, service names, or bypass the crash guard.
4. **Cross-Process Lock & DLL Load Hardening:**
   - Named synchronization primitives (`Global\M-Helper.SingleInstance`, `Global\M-Helper.Activate`, `Global\M-Helper.EcCall`, and `Global\Access_PCI`) are created in the `Global\` kernel namespace (`SeCreateGlobalPrivilege`) with Administrators + `SYSTEM` DACLs.
   - `DefaultDllImportSearchPaths(DllImportSearchPath.System32)` and `SetDefaultDllDirectories(LOAD_LIBRARY_SEARCH_SYSTEM32)` lock native P/Invoke and indirect Win32/COM DLL resolution strictly to `%SystemRoot%\System32`.
   - Protected install/config files and folders under `%ProgramFiles%\M-Helper` verify both DACLs and explicit `BUILTIN\Administrators` / `SYSTEM` / `TrustedInstaller` NTFS ownership.
   - **Fn hotkeys:** a low-level keyboard hook (`WH_KEYBOARD_LL`, runs only while the Hotkeys feature is on) reacts only to keys Windows itself leaves unmapped (virtual-key `0xFF`, the MSI Fn keys), ignores injected input, always passes every key on, and never logs or stores keystrokes. It does nothing while MSI Center's own hotkey services run. The mic-key LED write (`EC 0x2C` bit 1) is on by default only on the verified EC firmware.
   - **Self-update (only when you click it):** the only network access M-Helper makes. The latest tag is read from the `github.com/Shadowjump/M-Helper/releases/latest` redirect (strict `vX.Y.Z` check) and the zip URL is built locally. The zip is downloaded into memory (16 MB cap), never staged in a user-writable temp folder; only known flat file names are extracted, the new exe's version must equal the tag, files in a protected folder get the admin-only ACL before being swapped in, and a failed swap is rolled back. The PawnIO modules are still SHA-256 pinned by the new exe.
5. **Hardware Safety Gates & 60-Second CPU Tuning Crash Guard:**
   - EC writes lock automatically unless MSI ACPI-WMI `v2.x`, a valid MSI EC firmware string, and sane register values (`0xD7`, `0xD2`) are verified.
   - SMU commands lock automatically unless a supported AMD Socket AM5 processor (`Family 26 Model 64–79` or `Family 25 Model 96–111`) is detected. Intel MSR writes lock automatically unless an Intel CPU is detected.
   - Startup/wake SMU / Intel auto-apply writes a durable `RyzenApplyPending=True` / `IntelApplyPending=True` marker to disk (`FileStream.Flush(true)`) before touching SMU registers and clears it only after `60 s` of stable uptime or on a clean Windows shutdown / restart (`WM_QUERYENDSESSION`, which crashes and power loss never send), preventing boot loops from aggressive undervolts.

## Reporting a Security Issue

Please open a GitHub Security Advisory (or contact the repository owner privately before public disclosure) if you discover any privilege-escalation, driver-interface, or firmware-safety bug.
