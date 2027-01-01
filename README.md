# M-Helper

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![Release](https://img.shields.io/badge/Release-v1.0.60-E11D48)](https://github.com/Shadowjump/M-Helper/releases/latest)
[![Platform](https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D4)](https://github.com/Shadowjump/M-Helper)
[![HVCI Compatible](https://img.shields.io/badge/HVCI%20%2F%20Core%20Isolation-Compatible-10B981)](SECURITY.md)

**M-Helper** is a small (**~2 MB** EXE, 14 languages built in), zero-bloat system tray replacement for **MSI Center** and **Universal x86 Tuning Utility (UXTU)** on MSI WMI v2 laptops with AMD Ryzen or Intel CPUs.

Inspired by **[G-Helper](https://github.com/seerge/g-helper)** (for ASUS laptops), M-Helper puts performance modes, fan control & custom EC fan curves, GPU MUX switching, battery charge limits, native USB HID keyboard RGB lighting, MSI Fn hotkeys (mic mute, mode key…) without MSI Center, Ryzen Curve Optimizer / TDP tuning or Intel PL1 / PL2 power, temp limits & undervolt, a RivaTuner-style in-game overlay, a Game mode, an MSI Center service killer, and a one-click way into **[GPU Curve Lab](https://github.com/Shadowjump/GpuCurveLab)** (automatic NVIDIA undervolting, included in the zip) into one fast, native dark popup — **without ever waking your discrete NVIDIA GPU in the background**.

---

## Languages

<p>
<img src="https://flagcdn.com/20x15/gb.png" width="20" height="15" alt="">&nbsp;English &nbsp;·&nbsp;
<img src="https://flagcdn.com/20x15/es.png" width="20" height="15" alt="">&nbsp;Español &nbsp;·&nbsp;
<img src="https://flagcdn.com/20x15/fr.png" width="20" height="15" alt="">&nbsp;Français &nbsp;·&nbsp;
<img src="https://flagcdn.com/20x15/de.png" width="20" height="15" alt="">&nbsp;Deutsch &nbsp;·&nbsp;
<img src="https://flagcdn.com/20x15/it.png" width="20" height="15" alt="">&nbsp;Italiano &nbsp;·&nbsp;
<img src="https://flagcdn.com/20x15/br.png" width="20" height="15" alt="">&nbsp;Português&nbsp;(Brasil) &nbsp;·&nbsp;
<img src="https://flagcdn.com/20x15/pl.png" width="20" height="15" alt="">&nbsp;Polski &nbsp;·&nbsp;
<img src="https://flagcdn.com/20x15/tr.png" width="20" height="15" alt="">&nbsp;Türkçe &nbsp;·&nbsp;
<img src="https://flagcdn.com/20x15/ru.png" width="20" height="15" alt="">&nbsp;Русский &nbsp;·&nbsp;
<img src="https://flagcdn.com/20x15/gr.png" width="20" height="15" alt="">&nbsp;Ελληνικά &nbsp;·&nbsp;
<img src="https://flagcdn.com/20x15/jp.png" width="20" height="15" alt="">&nbsp;日本語 &nbsp;·&nbsp;
<img src="https://flagcdn.com/20x15/kr.png" width="20" height="15" alt="">&nbsp;한국어 &nbsp;·&nbsp;
<img src="https://flagcdn.com/20x15/cn.png" width="20" height="15" alt="">&nbsp;简体中文 &nbsp;·&nbsp;
<img src="https://flagcdn.com/20x15/tw.png" width="20" height="15" alt="">&nbsp;繁體中文
</p>

M-Helper follows your Windows display language. To pick another one, open `⚙ Settings` → **Language**.

---

## Why M-Helper? (Measured on MSI Vector A18 HX A9WHG)

| Metric | MSI Center (+ UXTU) | M-Helper (`--tray` Idle) |
| :--- | :--- | :--- |
| **Disk Footprint** | ~1.5 GB+ | **~2 MB** (`M-Helper.exe` + PawnIO modules; the optional GPU Curve Lab adds 0.3 MB) |
| **Background Processes** | **9 processes** (`DCv2`, `NVChecker`, `MSI.CentralServer`, 4 services…) | **1 process** (0 extra background services) |
| **RAM (working set)** | **~500 MB** | **~26 MB** (~19× lighter; ~16 MB in Task Manager after a day in the tray) |
| **Idle CPU Usage** | Continuous polling | **0.0% CPU** (live readings stop when the tray popup closes) |
| **Discrete NVIDIA GPU Wakeups** | Spawns `NVChecker.exe` in background | **Zero** (pure GDI+ UI + EC register reads; NVAPI / NVML only when the GPU is already awake, or in GPU Tuning) |
| **Windows 11 HVCI / Memory Integrity** | Mixed | **Runs with it on** (WHQL-signed PawnIO — zero WinRing0). Intel undervolt may need VBS off |

---

## Screenshots

| Main Tray Popup | Minimal Custom View | Per-Category `⚙ Settings` |
| :---: | :---: | :---: |
| ![Main Popup](screenshots/mhelper_main.png) | ![Minimal View](screenshots/mhelper_main_minimal.png) | ![Settings](screenshots/mhelper_settings.png) |

| Fans + Power (Ryzen SMU / Intel limits + Manual Fans & Curves) | Keyboard RGB (USB Mystic Light) | Extra Settings (EC Switches + MSI Services) |
| :---: | :---: | :---: |
| ![Fans + Power](screenshots/mhelper_fanspower.png) | ![Keyboard RGB](screenshots/mhelper_rgb.png) | ![Extra Settings](screenshots/mhelper_extra.png) |

| In-Game Overlay (fonts + live preview) | Game Mode: detected games |
| :---: | :---: |
| ![Overlay](screenshots/mhelper_overlay.png) | ![Games](screenshots/mhelper_games.png) |

---

## Features

- **In-Game + Desktop Overlay (RivaTuner-style)**
  - Outlined text inside the game window: CPU temp / watts / usage, GPU temp / watts / VRAM, FPS + graphics API (DX12 / DX11 / DX9 / Vulkan / OpenGL).
  - Show / hide with a hotkey you pick (click the hotkey button, press your combo).
  - Three fonts (Default, Orbitron, Tomorrow) with a live preview; crisp letters with a smooth black outline.
  - FPS from Windows' own DXGI kernel events (ETW), with no injection into games. CPU watts from Windows' built-in RAPL energy meter. The NVIDIA GPU is only read while it has been awake for a few seconds, so a sleeping GPU stays asleep.
  - Optional: CPU clock (fastest core), GPU usage, GPU clock and GPU voltage (NVIDIA), average FPS since the game started, RAM row (used GB, load %). Drag the items of a row into the order you want.
  - **Desktop overlay:** a small floating panel for outside games: drag it anywhere, pin it on top, its own hotkey and items.
- **GPU Tuning (NVIDIA):** core and memory clock offsets plus a max-clock limit, with its own button.
  - **[GPU Curve Lab](https://github.com/Shadowjump/GpuCurveLab)** (automatic GPU undervolting, a separate app by the same author) comes in the release zip, in a `GpuCurveLab` folder. The GPU tuning window has a **GPU Curve Lab** card that opens it (or downloads the latest release if it isn't there, checked against its SHA-256) and shows the curve it applied. M-Helper never writes the lab's curve itself; the lab updates itself.
  - **Using GPU Curve Lab for an undervolt?** M-Helper detects it: while a lab curve or memory clock is applied or a lab scan runs, the GPU tuning window shows an amber *GPU Curve Lab is controlling this GPU* notice and pauses M-Helper's offsets, clock limit and *Apply on startup*, because M-Helper's offset write would wipe the lab's settings. Your saved values are kept. To use M-Helper's GPU tuning again, press **Reset to stock** in the lab. Fan curves, modes and everything else in M-Helper work as usual next to the lab.
- **Automation:** separate fan curve and CPU limits per performance mode, plus automatic mode and refresh-rate switching on battery / plugged in, also when the charger changed during sleep (both optional).
- **Game mode:** switches to your game settings (mode, fans, CPU limits, undervolt) while a game runs and back when it closes. Detects fullscreen and library games, or add your own; a program you pick (e.g. Steam) can turn it on as soon as it starts, and detecting other fullscreen programs can be switched off (optional).
- **BIOS & Driver Update Check:** queries MSI's support site for your exact model.
- **`⚙ Settings` — Modular Per-Category UI**
  - Toggle any of the **12 categories** on or off (`Enable All` / `Disable All` / `Save & Apply`).
  - Disabled categories collapse with **zero empty gaps** and disable their corresponding EC / WMI / UEFI reads.
  - Unchecking *CPU Tuning* automatically turns off background startup/wake CPU tuning auto-apply.
- **14 UI Languages**
  - English, Español, Français, Deutsch, Italiano, Português (Brasil), Polski, Türkçe, Русский, Ελληνικά, 日本語, 한국어, 简体中文, 繁體中文.
  - Follows your Windows display language by default; change it in `⚙ Settings` → **Language** (the app restarts to switch).
  - Hardware reports and the CLI stay in English, so they can be shared and compared.
- **Main Tray Popup & Modern Dark Tray Menu**
  - **Live Header Telemetry:** CPU & GPU temperatures, Fan 1 / Fan 2 RPMs, Battery %, AC/DC status, live charge/discharge Wattage, and Battery Health %.
  - **Performance Modes (`EC 0xD2`):** `Eco` / `Balanced` / `Extreme`. The last one you picked comes back when M-Helper starts.
  - **Fans & Cooling (`EC 0xD4` + `0x98`):** `Auto` / `Silent` / `Cooler Boost`.
  - **GPU Mode — MUX Switch:** `MSHybrid` / `Discrete` / `Integrated` via UEFI `MsiDCVarData` + verified EC `0xD1`/`0xBE` handshake with automatic timeout/mismatch rollback and Windows Fast Startup detection.
  - **Battery Charge Limit (`EC 0xD7`):** `60%` / `80%` / `100%` presets + `50%–100%` slider (stored in EC across reboots).
  - **Keyboard RGB Sub-Window (`USB HID 0DB0:1605`):** Opens on demand via the **Keyboard RGB** button — driver-free Mystic Light control (`Off` / `Static` / `Breath` / `Cycle` / `Wave`), 8 color swatches + custom RGB picker, your own colours for `Wave` / `Cycle` (rainbow or up to 6 colours), brightness slider, a `0–100%` speed slider, and lighting that follows the PC: the effect, its speed, the brightness and the colour can each follow CPU / GPU load or temperature, with your own end values, 2–6 colours and temperature range (while M-Helper runs; never written to the keyboard's flash). On laptops with a **SteelSeries per-key keyboard** (`1038:1122`, e.g. Stealth A16 AI+, Raider 18 HX, Titan 18 HX; `1038:113A`, Raider GE68HX): `Off` / `Static`, brightness, white balance and a clickable key picture to colour single keys, re-sent at startup and after sleep (the keyboard stores nothing). Close SteelSeries GG first: it overrides the colours. On the **Alpha 15 / Delta 15** keyboard (`1462:1562` / `1563` / `1564`, one zone): `Off` / `Static` / `Breath` / `Cycle` with your colours and speed (no `Wave`).
  - **Keyboard light (single-colour backlight, `EC 0xD3`):** on laptops whose keyboard has one colour and a few brightness steps (no RGB), the button becomes **Keyboard light** with `Off` / `Low` / `Medium` / `High`. Shown only where msi-ec lists the register for that EC firmware and it reads `0x80`–`0x83`; only those four values are written, each read back. Confirmed on the Katana GF66 12UG. The brightness can follow the CPU temperature (your own range, Off or Low while cool), and `--kbdlight` sets it from the command line.
  - **`aA` Text Size Toggle (`100%` / `150%`):** Instant header toggle enlarges all fonts and UI cards to `150%` readability mode (persisted in settings) alongside a centered dark Windows 11 tray menu.
  - **Hotkeys Sub-Window:** handles the MSI Fn keys that stop working once MSI Center is gone. Defaults (measured on a Vector A18 HX): mic key = mute / unmute all microphones with a popup (and the key's LED where supported; an option to try it on other models), MSI Center key = switch performance mode (Eco → Balanced → Extreme), Bluetooth key = Bluetooth settings, `Fn + ↑` = popup showing the fan mode the laptop just switched to. Every key can be re-assigned (open M-Helper, Cooler Boost, webcam, display off, …), and **Add a key** learns keys from other models. Only keys Windows doesn't already handle are seen; everything is passed on unchanged and nothing is logged. Steps aside automatically while MSI Center is running.
  - **Run on Startup (No UAC):** Copies a protected build to `C:\Program Files\M-Helper` (Admin-only write ACLs) and registers a logon Scheduled Task.
  - **Portable mode (`⚙ Settings`):** keeps `m-helper.ini` next to `M-Helper.exe` (another drive, a USB stick), so settings survive a Windows reinstall. Run on Startup is off while portable: the no-UAC task only starts the protected copy in Program Files.
  - **Version at a glance:** shown next to the M-Helper name at the top of the window and in the tray icon's tooltip.
  - **Check for updates:** one click checks GitHub; a second click downloads the new release, swaps the files and restarts M-Helper (settings kept; no network access unless you click it).
- **Fans + Power Sub-Window**
  - **AMD Ryzen SMU Tuning** via WHQL-signed **[PawnIO](https://pawnio.eu/)** + signed `RyzenSMU.bin`:
    - **All-Core Curve Optimizer (Undervolt):** `0` to `-30` (Stealth A16 AI+: to `-40`)
    - **TDP Watt Limiter (`STAPM` / `Fast` / `Slow` / `PPT`):** `15 W` to `115 W` (`75 W` on the Stealth A16 AI+), in 1 W steps. If the laptop puts its own limit back (seen on Dragon Range HX and the Stealth A16 AI+), M-Helper sends yours again for as long as it runs
    - **CPU Temperature Limit (`Tctl` / `cHTC`):** `65 °C` to `95 °C`
    - **1-Click PawnIO Auto-Installer** (pinned `v2.2.0` SHA-256 + `WinVerifyTrust` + signer certificate pinning)
    - **Kept after reboot & sleep:** auto-apply is on by default (needs **Run on Startup**), protected by a **60-second boot crash-loop guard** (a normal restart or shutdown never trips it; only a real crash or power loss does)
  - **Intel CPU Tuning** (shown automatically on Intel laptops) via the same PawnIO driver + signed `IntelMSR.bin`:
    - **Sustained Watt Limit (`PL1`):** `15 W` to `175 W`, in 1 W steps
    - **Turbo Burst Limit (`PL2`):** `15 W` to `200 W`, in 1 W steps
    - **CPU Temp Limit (`PROCHOT` / `TCC`):** `65 °C` up to the CPU's TjMax (usually `100–105 °C`)
    - **CPU Undervolt (experimental):** `0` to `-125 mV`, with separate **Core** and **Cache** sliders (linked by default) (`MSR 0x150`); only works when the BIOS has Intel Undervolt Protection off. The panel shows the offset active in the CPU right now
    - Presets (`Quiet` / `Cool` / `Perf` / `Max`), live readout of the limits that actually apply (including the laptop power mode's own MMIO copy, read-only via signed `IntelMCHBAR.bin`), a warning when another app or the firmware resets them, BIOS lock detection with a plain-English unlock hint, read-back verification, and the same reboot/sleep auto-apply with 60-second crash guard
    - **Live CPU power:** shows the watts the CPU is really using (measured from the CPU's energy counter) and what is holding it back right now (`power limit` / `temp limit` / `laptop limit`), so you can see your limits working
  - **Windows Power Mode & CPU Turbo Boost:** `Disabled` / `Efficient` / `Aggressive`.
  - **Max CPU clock:** highest boost clock in MHz, separately for plugged in and battery (Windows power setting `PROCFREQMAX`, stored in the active power plan; AMD and Intel, no driver).
  - **Manual Fan Slider (0%–150%) & Custom 7-Point EC Fan Curves:** Uses MSI's full `0–150%` EC scale (`0–100%` normal range, `101–150%` boost), displays live CPU & GPU RPMs, applies instantly on release, persists in `m-helper.ini` and auto-restores on startup/wake, and includes 7-step per-fan curve tuning with atomic write, verification, rollback, and overheat protection (`[0, 0, 20, 30, 40, 50, 60]%`). **Saved curves:** keep up to 8 named curves and switch between them from the curve tab.
  - **Separate or Linked Fans (auto-detected):** An optional 15 s check (asked first) finds out whether the firmware lets the CPU and GPU fans run at different speeds. Separate fans get **two sliders** with a **lock** (e.g. 70% for both), **Same curve for both fans**, and **Both fans follow the hotter chip**. Linked fans (shared heatpipes, e.g. Vector A18 HX) and laptops where only one fan reports a speed (e.g. Cyborg 15) keep one slider.
- **Extra Settings Sub-Window**
  - **Hardware Switches:** Webcam Hardware Power (`EC 0x2E` bit 1) & Swap `Fn` ↔ `Windows` Key (`EC 0xE8` bit 4; your choice is re-applied at startup and after sleep), plus **Disable Windows Key** for gaming, with a hotkey you choose (done by M-Helper, no EC write).
  - **1-Click MSI Center Stopper:** Stops & disables MSI Center's 4 services (saving original `Start` types for clean restoration) and terminates companion background processes (`DCv2`, `NVChecker`, `OmApSvcBroker`, `MSI.CentralServer`, `MSI.TerminalServer`).
  - **OLED Care: Pixel Shift** (shown only on OLED screens: MSI's own OLED panel list, or a panel whose EDID says OLED): after 1–60 minutes without input, every window moves 1 pixel every 3 s (left, up, right, down, back) and returns when you're back, like MSI Center S. Optional experimental mode moves the whole screen, taskbar too (±2 px via the Windows magnifier). Holds off while a fullscreen app runs; **Test now** shows it for 20 s at 10–20 px.
  - **Works Even After Uninstalling MSI Center:** Self-registers its own `MHelper_MsiAcpi` WMI MOF schema directly against Windows' built-in `wmiacpi.sys`.

---

## Tested Hardware & Compatibility

✅ works · 🧪 not fully tested yet · ❌ not supported yet · – nothing reported or not available

| Laptop | CPU / GPU | Modes & fans | CPU tuning | Keyboard light | Tested by |
| :--- | :--- | :---: | :---: | :---: | :--- |
| **Vector A18 HX A9WHG** | Ryzen 9 9955HX<br>RTX 5070 Ti | ✅ | ✅ | ✅ | Owner |
| **GF63 Thin 11SC** | i5-11400H<br>GTX 1650 Max-Q | ✅ | ✅ | ✅ | Owner |
| **Crosshair A16 HX D8WGKG** | Ryzen 9 8940HX<br>RTX 5070 | ✅ | ✅ | ✅ | [#2](https://github.com/Shadowjump/M-Helper/issues/2) |
| **Vector A16 HX A8WHG** | Ryzen 9 8940HX | – | 🧪 | – | [#23](https://github.com/Shadowjump/M-Helper/issues/23) |
| **Vector 16 HX AI A2XWHG** | Ultra 9 275HX /<br>Ultra 7 255HX<br>RTX 5070 Ti | ✅ | ✅ | ✅ | [#1](https://github.com/Shadowjump/M-Helper/issues/1) |
| **Crosshair 17 HX AI D2XWGKG** | Ultra 9 275HX<br>RTX 5070 | ✅ | ✅ | ✅ | [#3](https://github.com/Shadowjump/M-Helper/issues/3) |
| **Stealth A16 AI+ A3XWIG** | Ryzen AI 9 HX 370<br>RTX 5080 | ✅ | ✅ | ✅ | [#4](https://github.com/Shadowjump/M-Helper/issues/4) |
| **Raider 18 HX A14VIG** | i9-14900HX<br>RTX 4090 | 🧪 | 🧪 | ✅ | [#6](https://github.com/Shadowjump/M-Helper/issues/6) |
| **Titan 18 HX Dragon Edition Draco Epic A2WJ** | Ultra 9 290HX Plus<br>RTX 5090 | 🧪 | 🧪 | ✅ | [#4](https://github.com/Shadowjump/M-Helper/issues/4) |
| **Titan 18 HX AI A2XWJG** | Ultra 9 285HX<br>RTX 5090 | 🧪 | 🧪 | 🧪 | Reddit |
| **Stealth 16 AI A2HWFG** | Ultra 9 285H<br>RTX 5060 | 🧪 | 🧪 | 🧪 | Reddit |
| **Vector 16 HX AI A2XWIG** | Ultra 9 275HX<br>RTX 5080 | ✅ | 🧪 | ✅ | Reddit |
| **Thin 15 B13VF** | i5-13420H<br>RTX 4060 | ✅ | ✅ | – | Reddit |
| **Katana GF66 12UG** | i7-12700H<br>RTX 3070 | ✅ | – | ✅ | [#16](https://github.com/Shadowjump/M-Helper/issues/16), [#17](https://github.com/Shadowjump/M-Helper/issues/17) |
| **Katana 15 HX B14WFK** | i7-14650HX<br>RTX 5060 | ✅ | 🧪 | 🧪 | [#22](https://github.com/Shadowjump/M-Helper/issues/22) |
| **Cyborg 15 B13WGKG** | i7-13620H<br>RTX 5070 | ✅ | ✅ | 🧪 | [#28](https://github.com/Shadowjump/M-Helper/issues/28) |
| **Sword 16 HX B13VFKG** | i7-13700HX<br>RTX 4060 | 🧪 | 🧪 | 🧪 | [#27](https://github.com/Shadowjump/M-Helper/issues/27) |
| **Prestige 16 AI+ C3MTG** (OLED) | Ultra X7 358H<br>Intel Arc | 🧪 | – | – | Reddit |
| **Raider 16 Max HX B2WI** (OLED) | Ultra 9 290HX Plus<br>RTX 5080 | 🧪 | 🧪 | ❌ | Reddit |
| **Raider GE68HX 13VF** | i9-13950HX<br>RTX 4060 | ✅ | ✅ | ✅ | [#9](https://github.com/Shadowjump/M-Helper/issues/9), [#12](https://github.com/Shadowjump/M-Helper/pull/12) |
| **Alpha 17 C7VG** | Ryzen 9 7945HX /<br>Ryzen 7 7840HX<br>RTX 4070 | 🧪 | 🧪 | 🧪 | [#8](https://github.com/Shadowjump/M-Helper/issues/8) |
| **GF65 Thin 9SEXR** | i7-9750H<br>RTX 2060 | ❌ | 🧪 | – | Reddit |
| **Alpha 15 B5EEK** | Ryzen 7 5800H<br>RX 6600M | ✅ | ❌ | ✅ | Reddit |

<details>
<summary><b>Details per laptop</b> (board, firmware, what was tested)</summary>

- **Vector A18 HX A9WHG**<br>`MS-182L` / `182LIMS1.111`, WMI `v2.8`<br>EC / fans / MUX: ✅<br>CPU tuning: ✅ Fire Range<br>Keyboard: ✅ `0DB0:1605`<br>Primary test machine
- **GF63 Thin 11SC**<br>`MS-16R6` / `16R6EMS1.107`, WMI `v2.8`<br>EC / fans / MUX: ✅ modes, fans (one fan reports a speed), curves, Cooler Boost, charge limit, Fn/Win swap, webcam, G key (`Fn + F7`), settings back after sleep; no GPU switching (not supported by the laptop)<br>CPU tuning: ✅ Intel PL1/PL2; temperature limit locked by the BIOS, undervolt blocked<br>Keyboard: ✅ single-colour backlight (`EC 0xD3`, 4 levels)<br>Second test machine
- **Crosshair A16 HX D8WGKG**<br>`MS-15PL` / `15PLIMS1.106`, WMI `v2.8`<br>EC / fans / MUX: ✅ EC dump verified<br>CPU tuning: ✅ `MobileHxAm5` (TDP held by the limit watch, v1.0.30)<br>Keyboard: ✅ `1462:1603`<br>Community testing ([#2](https://github.com/Shadowjump/M-Helper/issues/2))
- **Vector A16 HX A8WHG**<br>board not reported<br>CPU tuning: 🧪 max CPU clock limit works; Ryzen tuning not reported<br>Community testing ([#23](https://github.com/Shadowjump/M-Helper/issues/23))
- **Vector 16 HX AI A2XWHG**<br>`MS-15M3` / `15M3EMS1.113`, WMI `v2.8`<br>EC / fans / MUX: ✅<br>CPU tuning: ✅ Intel PL1/PL2, Temp & undervolt (may need VBS off)<br>Keyboard: ✅ `1462:1603`<br>Community verified ([#1](https://github.com/Shadowjump/M-Helper/issues/1))
- **Crosshair 17 HX AI D2XWGKG**<br>`MS-17T4` / `17T4EMS1.107`, WMI `v2.8`<br>EC / fans / MUX: ✅<br>CPU tuning: ✅ Intel PL1/PL2<br>Keyboard: ✅ `1462:1603`<br>Community verified ([#3](https://github.com/Shadowjump/M-Helper/issues/3))
- **Stealth A16 AI+ A3XWIG**<br>`MS-15FL` / `15FLIMS1.107`, WMI `v2`<br>EC / fans / MUX: ✅<br>CPU tuning: ✅ `StrixPoint` (TDP held by the limit watch, v1.0.46)<br>Keyboard: ✅ `1038:1122` (SteelSeries)<br>Community verified ([#4](https://github.com/Shadowjump/M-Helper/issues/4))
- **Raider 18 HX A14VIG**<br>`MS-1822` / `1822EMS1.312`, WMI `v2`<br>EC / fans / MUX: 🧪 EC, fans and MUX read, not confirmed in use<br>CPU tuning: 🧪 Intel PL1/PL2<br>Keyboard: ✅ `1038:1122` (SteelSeries)<br>Community verified ([#6](https://github.com/Shadowjump/M-Helper/issues/6))
- **Titan 18 HX Dragon Edition Draco Epic A2WJ**<br>`MS-1824` / `1824EMS1.509`, WMI `v2.8`<br>EC / fans / MUX: 🧪 EC, fans and MUX read, not confirmed in use<br>CPU tuning: 🧪 Intel limits read, not tried<br>Keyboard: ✅ `1038:1122` (SteelSeries, `Static` only) + touchpad light `1038:1169`<br>Community verified: keyboard and touchpad light ([#4](https://github.com/Shadowjump/M-Helper/issues/4))
- **Titan 18 HX AI A2XWJG**<br>`MS-1824` / `1824EMS1.108`, WMI `v2`<br>EC / fans / MUX: 🧪 EC and MUX read, nothing tried yet<br>CPU tuning: 🧪 not tried<br>Keyboard: 🧪 SteelSeries `1038:1122` (`Static` since v1.0.29, not tried on this model yet)<br>Hardware report only (Reddit)
- **Stealth 16 AI A2HWFG**<br>`MS-15F5` / `15F5EMS1.103`, WMI `v2`<br>EC / fans / MUX: 🧪 EC and MUX read, nothing tried yet<br>CPU tuning: 🧪 not tried<br>Keyboard: 🧪 SteelSeries `1038:1122` (`Static` since v1.0.29, not tried on this model yet)<br>Hardware report only (Reddit)
- **Vector 16 HX AI A2XWIG**<br>`MS-15M3` / `15M3EMS1.113`, WMI `v2.8`<br>EC / fans / MUX: ✅<br>CPU tuning: 🧪 Intel controls unlocked (undervolt not landing yet)<br>Keyboard: ✅ `1462:1603`<br>Community tested (Reddit)
- **Thin 15 B13VF**<br>`MS-16R8` / `16R8IMS2.117`, WMI `v2.8`<br>EC / fans / MUX: ✅ fans, Fn keys, mic key<br>CPU tuning: ✅ Intel PL1/PL2<br>Community verified (Reddit)
- **Katana GF66 12UG**<br>`MS-1583` / `1583EMS1.111`, WMI `v2.8`<br>EC / fans / MUX: ✅ fan curves (up to 150%); no GPU switching (not supported by the laptop)<br>Keyboard: ✅ single-colour backlight (`EC 0xD3`, 4 levels)<br>Community verified: keyboard light, portable mode, fan curves ([#16](https://github.com/Shadowjump/M-Helper/issues/16), [#17](https://github.com/Shadowjump/M-Helper/issues/17), [#18](https://github.com/Shadowjump/M-Helper/issues/18), [#19](https://github.com/Shadowjump/M-Helper/issues/19))
- **Katana 15 HX B14WFK**<br>`MS-1587` / `1587EMS1.106`, WMI `v2.8`<br>EC / fans / MUX: ✅ fans, modes, charge limit, MUX (since v1.0.43)<br>CPU tuning: 🧪 Intel limits read, not tried<br>Keyboard: 🧪 `1462:1601` detected, not confirmed<br>Community verified ([#22](https://github.com/Shadowjump/M-Helper/issues/22))
- **Cyborg 15 B13WGKG**<br>`MS-15Q3` / `15Q3EMS1.108`, WMI `v2.8`<br>EC / fans / MUX: ✅ manual fan control, Cooler Boost, Check fans (one fan reports a speed, since v1.0.58); no GPU switching (not supported by the laptop)<br>CPU tuning: ✅ Intel PL1/PL2 (above 45 W only with Intel Dynamic Tuning off in the BIOS)<br>Keyboard: 🧪 `0DB0:1606` detected, not confirmed<br>Community verified ([#28](https://github.com/Shadowjump/M-Helper/issues/28))
- **Sword 16 HX B13VFKG**<br>`MS-15P2` / `15P2EMS1.110`, WMI `v2.8`<br>EC / fans / MUX: 🧪 EC, fans and MUX read, no single feature confirmed yet<br>CPU tuning: 🧪 Intel limits read, not tried<br>Keyboard: 🧪 `1462:1603` detected, not confirmed<br>Community testing: "worked out of the box" ([#27](https://github.com/Shadowjump/M-Helper/issues/27))
- **Prestige 16 AI+ C3MTG** (OLED)<br>`MS-2622` / `2622EMS1.112`, WMI `v2`<br>EC / fans / MUX: 🧪 detection, Fn/Win swap, OLED pixel shift<br>Community tested (Reddit)
- **Raider 16 Max HX B2WI** (OLED)<br>`MS-2651` / `2651EMS1.111`, WMI `v2`<br>EC / fans / MUX: 🧪 Fn/Win swap works; EC, fans and MUX read<br>CPU tuning: 🧪 Intel limits read, not tried<br>Keyboard: ❌ SteelSeries `1038:2062` not supported yet ([#13](https://github.com/Shadowjump/M-Helper/issues/13))<br>Community testing (Reddit)
- **Raider GE68HX 13VF**<br>`MS-15M2` / `15M2IMS1.114`, WMI `v2.8`<br>EC / fans / MUX: ✅ EC dump & mic LED verified<br>CPU tuning: ✅ Intel PL1/PL2<br>Keyboard: ✅ `1038:113A` (SteelSeries) + front lightbar `1038:114B`<br>Community verified ([#9](https://github.com/Shadowjump/M-Helper/issues/9), [#12](https://github.com/Shadowjump/M-Helper/pull/12))
- **Alpha 17 C7VG**<br>`MS-17KK` / `17KKIMS1.115`, WMI `v2`<br>EC / fans / MUX: 🧪 EC and fans read; GPU mode shown, MUX switching not unlocked yet<br>CPU tuning: 🧪 Ryzen 9 7945HX detected, not tried<br>Keyboard: 🧪 SteelSeries `1038:113A` (supported since v1.0.37, not tried on this model yet)<br>Community testing ([#8](https://github.com/Shadowjump/M-Helper/issues/8))
- **GF65 Thin 9SEXR**<br>`MS-16W1`, no WMI `v2`<br>EC / fans / MUX: ❌ not supported yet: this older generation needs its own code<br>CPU tuning: 🧪 not tried<br>Hardware report only (Reddit)
- **Alpha 15 B5EEK**<br>`MS-158L` / `158LEMS1.103`, WMI `v1` data blocks<br>EC / fans / MUX: ✅ modes, fans, curves, Cooler Boost, charge limit, Fn/Win swap, mic LED<br>Keyboard: ✅ `1462:1562` (one zone)<br>Community verified (Reddit), since v1.0.25 (all EC features since v1.0.36)

</details>

> [!NOTE]
> Built-in safety gates automatically lock EC writes, Ryzen SMU writes, and USB HID RGB controls if your hardware signatures don't match, so feel free to test M-Helper on other MSI WMI v2 laptops, open an issue, or submit a Pull Request!
>
> **Help add your laptop:** run `M-Helper.exe`, right-click the tray icon → **Save Hardware Report...** and save the `.txt` (it is also copied to your clipboard). Then either:
> - **Easiest (no account):** paste it on **[pastebin.com](https://pastebin.com/)**, click **Create New Paste**, and send the link to **u/Shadowjump** on Reddit (comment or chat), or
> - drag the `.txt` into a **[new Hardware Support issue](https://github.com/Shadowjump/M-Helper/issues/new?template=hardware_support.md)** on GitHub.
>
> The report is read-only (it changes nothing) and contains no serial numbers, computer name or user name.

- **Other MSI Models & CPUs (Expected / Unverified):**
  - **EC Controls:** Designed for modern MSI laptops exposing MSI ACPI-WMI `v2.x` (`{ABBC0F6E-8EA1-11d1-00A0-C90629100000}`) with standard Gen-2 EC layout (`msi-ec` `CONF_G2_*`). On unrecognized WMI versions or unexpected register values, M-Helper **automatically locks EC writes** (`Write Safety: LOCKED`) to protect hardware. M-Helper also looks up the EC firmware in msi-ec's tables (182 firmwares): one that msi-ec lists with an older register map keeps writes locked, and the hardware report names the layout (`EC Layout`). **Older MSI BIOS without MSI ACPI-WMI v2** (no `MSI_ACPI`) is supported only where its WMI data blocks have been decoded from that laptop's DSDT: so far the **Alpha 15 B5EE / B5EEK** (`158LEMS1`), where M-Helper reaches performance modes, fan mode and fan curves through MSI's own WMI data blocks (`MSI_System` / `MSI_CPU` / `MSI_VGA`, registered by M-Helper as `MHelper_MsiV1*`). Charge limit, Cooler Boost and the Fn/Win swap are not in those blocks there: since v1.0.36 M-Helper reads and writes those three bytes straight in EC RAM through PawnIO's official `LpcACPIEC` module (only after the EC firmware name read from EC RAM matches the one MSI's blocks give, unhurried reads that leave Windows' own EC traffic alone, three agreeing reads before a bit is changed, every write read back). Without PawnIO they stay greyed out. The mic-key LED (and M-Helper's webcam switch, not yet confirmed there) go through MSI's `MSI_Device` block. The report shows the path in its `EC Channel` line.
  - **Keyboard RGB (`KeyboardRgb.cs`):** Built against the MSI Mystic Light 64-byte USB HID protocol (`0DB0:1605`, `MS-1565`, `MS-1603`, `MS-1801`). Desktop board PIDs (`0x7B00–0x7FFF`) are explicitly excluded. SteelSeries per-key keyboards (`1038:1122`, e.g. Stealth A16 AI+; `1038:113A`, Raider GE68HX): `Off` / `Static` with brightness, per-key colours and white balance, re-applied at startup and after sleep. On the Stealth A16 AI+ (BIOS `E15FL...`) also `Breath` / `Cycle` / `Wave` through the keyboard's own effect engine. SteelSeries front lightbar (`1038:114B`, 53-LED Matrix Lightbar on the Raider GE68HX): `Off` / `Static` / `Gradient` / `Rainbow` / `Match Keyboard` with brightness and startup/sleep re-apply. SteelSeries touchpad light (`1038:1169`, Titan 18 HX Dragon Edition): `Off` / `Static` / `Match Keyboard`.
  - **CPU Tuning (AMD Ryzen SMU & Intel MSR via PawnIO):**
    - **AMD Ryzen:** Supports **AMD Socket AM5** mobile HX & desktop processors (`Family 26 Model 64–79` Fire Range / Granite Ridge such as `Ryzen 9 9955HX`, and `Family 25 Model 96–111` Dragon Range / Raphael such as `Ryzen 9 7945HX`) for Curve Optimizer, TDP, and Temp limits. **Ryzen AI 300** (`Ryzen AI 9 HX 370`) only on the Stealth A16 AI+ (`MS-15FL`), the one laptop it was tested on.
    - **Intel:** Supports **PL1 / PL2 Watt Limits (`MSR 0x610`)** and **CPU Temp Limit / PROCHOT (`MSR 0x1A2`)** and experimental **core/cache undervolt (`MSR 0x150`)** via signed `IntelMSR.bin` (HVCI-safe), with automatic BIOS lock detection and read-back verification.

---

## Quick Start

> 📖 **New to M-Helper?** Read the plain-English **[User Manual (USER_GUIDE.md)](USER_GUIDE.md)** for clear explanations of every toggle, fan mode (`0–150%` vs Cooler Boost), GPU MUX switching, Ryzen & Intel CPU tuning, and FAQ.

1. Download the latest `M-Helper-win-x64.zip` from **[Releases](https://github.com/Shadowjump/M-Helper/releases/latest)** (or build from source below) and extract all files (`M-Helper.exe`, `RyzenSMU.bin`, `IntelMSR.bin`, `IntelMCHBAR.bin`) into the same folder. The `GpuCurveLab` folder holds GPU Curve Lab (optional, NVIDIA only).
2. Run **`M-Helper.exe`** (accept the Administrator prompt).

   > **Antivirus or SmartScreen warning?** It's a false positive. M-Helper isn't code-signed yet, it runs as Administrator and talks to the laptop's controller, and some antivirus apps flag that combination. All the code is in this repo, and every normal release is built from it by GitHub Actions. You can check the zip on [VirusTotal](https://www.virustotal.com), then allow M-Helper in your antivirus. For SmartScreen click **More info → Run anyway**.
3. *(Optional)* Open **Extra (Switches / MSI)** → click **Stop & Disable MSI** to stop MSI Center's background services and `NVChecker.exe` (you can uninstall MSI Center completely once happy).
4. *(Optional)* Open **Fans + Power** → click **Install PawnIO** if you want CPU tuning (Ryzen undervolt & TDP, or Intel PL1 / PL2, temp limits & undervolt).
5. *(Optional)* Click **`⚙ Settings`** to hide any categories you don't use, or check **Run on Startup (no UAC)** to install to `C:\Program Files\M-Helper` and launch automatically in the tray at login.

---

## CLI Usage

M-Helper also includes a scriptable command-line interface:

```powershell
.\M-Helper.exe --status
.\M-Helper.exe --report            # Save dialog; or: --report C:\path\report.txt
.\M-Helper.exe --battery 60
.\M-Helper.exe --mode balanced
.\M-Helper.exe --coolerboost off
.\M-Helper.exe --fancurve "Quiet"   # a curve saved under Fans + Power -> Saved curves; --fancurve alone lists them
.\M-Helper.exe --rgb static --color=#E11D48 --brightness=80
.\M-Helper.exe --kbdlight low         # one-colour keyboards: off, low, medium, high; --kbdlight alone shows the level
.\M-Helper.exe --ryzen --co=-25 --tdp=35 --temp=75
.\M-Helper.exe --maxclock 4500          # highest CPU clock in MHz, or off; --maxclock alone shows it
.\M-Helper.exe --intel --pl1=45 --pl2=65 --temp=85 --uv=-50   # add --uv-cache=-30 for a different cache offset
```

---

## Build from Source

Zero external NuGet packages, SDK downloads, or Visual Studio installations required. Compiles directly using the `.NET Framework 4.8` x64 C# compiler (`csc.exe`) built into every copy of Windows 10/11:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

For a plain-English walkthrough of every feature see [USER_GUIDE.md](USER_GUIDE.md). For full EC/UEFI/SMU/HID register tables and the 10-pass security audit log, see [AUDIT_AND_HARDWARE_REFERENCE.md](AUDIT_AND_HARDWARE_REFERENCE.md) and [SECURITY.md](SECURITY.md).

---

## Credits & Acknowledgments

M-Helper stands on the shoulders of awesome open-source projects and hardware researchers:

- **[Sergei (`seerge`) — G-Helper](https://github.com/seerge/g-helper)**: Inspiration for the clean, lightweight, single-popup tray UX philosophy.
- **[namazso — PawnIO](https://pawnio.eu/) ([PawnIO.Setup](https://github.com/namazso/PawnIO.Setup) & [PawnIO.Modules](https://github.com/namazso/PawnIO.Modules))**: Author of the WHQL-signed, HVCI-safe PawnIO driver and the bundled `RyzenSMU.bin`, `IntelMSR.bin`, `IntelMCHBAR.bin` and embedded `LpcACPIEC.bin` (`LGPL-2.1-or-later`) modules (`IntelMCHBAR` by Gen Li).
- **Orbitron** ([The League of Moveable Type](https://github.com/theleagueof/orbitron)) and **Tomorrow** (Tony de Marco & Monica Rizzolli): overlay fonts, bundled under the SIL Open Font License 1.1 (`fonts/OFL-*.txt`).
- **[BeardOverflow, ParkerReed & MControlSuite — msi-ec](https://github.com/BeardOverflow/msi-ec) ([MControlSuite/msi-ec](https://github.com/MControlSuite/msi-ec))**: Linux kernel MSI Embedded Controller register documentation (`CONF_G2_10` / `182LIMS1.1`).
- **[JamesCJ60 — Universal x86 Tuning Utility (UXTU)](https://github.com/JamesCJ60/Universal-x86-Tuning-Utility)** & **[irusanov — SMUDebugTool](https://github.com/irusanov/SMUDebugTool)**: Reference documentation for AMD Socket AM5 / Fire Range SMU mailbox addresses and command opcodes.
- **[LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)**: Reference for user-mode PawnIO `DeviceIoControl` and `Global\Access_PCI` synchronization conventions.
- **[OpenRGB](https://gitlab.com/CalcProgrammer1/OpenRGB)** (`MSIKeyboard1565Controller`), **[LightShow](https://github.com/nixfred/lightshow)** (`nixfred`), & **[mystickeys](https://github.com/blue0x1/mystickeys)** (`blue0x1`): Documentation of MSI's 64-byte USB HID Mystic Light keyboard protocol (`0DB0:1605` / `MS-1565` / `MS-1603` / `MS-1801`).
- **[msi-perkeyrgb](https://github.com/Askannz/msi-perkeyrgb)** (`Askannz`) and the Linux kernel patch "HID: steelseries: Add MSI Raider A18 HX A9WJG RGB support": documentation of the SteelSeries per-key keyboard protocol (`1038:1122`). **meestic** (Koromix): byte map of the one-packet MS-1562 / 1563 / 1564 keyboard protocol (Alpha 15, Delta 15). No code copied.

See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for full license attributions and checksums.

### Testers

Thank you to everyone who tries M-Helper on their own laptop and reports back:

- **[tomek98543](https://github.com/tomek98543)** (Vector 16 HX AI): Intel power limits, undervolting and separate fan control ([#1](https://github.com/Shadowjump/M-Helper/issues/1))
- **[cesarcamps](https://github.com/cesarcamps)** (Crosshair A16 HX): hardware report and Ryzen power limit tests ([#2](https://github.com/Shadowjump/M-Helper/issues/2), [#7](https://github.com/Shadowjump/M-Helper/issues/7))
- **[juniorventer1200-byte](https://github.com/juniorventer1200-byte)** (Crosshair 17 HX AI): keyboard colours and hotkeys ([#3](https://github.com/Shadowjump/M-Helper/issues/3))
- **[raizt88](https://github.com/raizt88)** (Stealth A16 AI+): SteelSeries keyboard, key layout, per-key colours and the SteelSeries GG capture that decoded the keyboard effects ([#4](https://github.com/Shadowjump/M-Helper/issues/4))
- **[FoKss-LTS](https://github.com/FoKss-LTS)** (Raider 18 HX): SteelSeries keyboard ([#6](https://github.com/Shadowjump/M-Helper/issues/6))
- **[GrinchZab](https://github.com/GrinchZab)** (Titan 18 HX Dragon Edition): SteelSeries keyboard report, the capture that decoded the touchpad light, and its test ([#4](https://github.com/Shadowjump/M-Helper/issues/4))
- **[airmax34](https://github.com/airmax34)** (Alpha 17): GPU mode display and MUX research ([#8](https://github.com/Shadowjump/M-Helper/issues/8))
- **[Dinesh-Saripalli](https://github.com/Dinesh-Saripalli)** (Raider GE68HX): code for the GE68HX mic LED ([#10](https://github.com/Shadowjump/M-Helper/pull/10)), SteelSeries `113A` keyboard ([#11](https://github.com/Shadowjump/M-Helper/pull/11)) and the front lightbar ([#12](https://github.com/Shadowjump/M-Helper/pull/12)), plus their hardware report ([#9](https://github.com/Shadowjump/M-Helper/issues/9))
- **[nirvanhaa](https://github.com/nirvanhaa)** (Katana 15 HX): GPU switch report and test ([#22](https://github.com/Shadowjump/M-Helper/issues/22)), text size crash and info tip reports, idea for the app icon ([#24](https://github.com/Shadowjump/M-Helper/issues/24))
- **[BlackZon77](https://github.com/BlackZon77)** (Cyborg 15): fan check on a laptop with one fan ([#28](https://github.com/Shadowjump/M-Helper/issues/28))
- **[porkmanager](https://github.com/porkmanager)** (Katana GF66): single-colour keyboard backlight, portable mode, the fan curve command, in-game overlay fixes and ideas for Game mode and the keyboard light ([#16](https://github.com/Shadowjump/M-Helper/issues/16), [#17](https://github.com/Shadowjump/M-Helper/issues/17), [#18](https://github.com/Shadowjump/M-Helper/issues/18), [#20](https://github.com/Shadowjump/M-Helper/issues/20), [#25](https://github.com/Shadowjump/M-Helper/issues/25), [#26](https://github.com/Shadowjump/M-Helper/issues/26))
- **[sakakibara](https://github.com/sakakibara)** and **[WolfzillaNZ](https://github.com/WolfzillaNZ)** (Vector 16): code, idea and test for keyboard lighting that follows the PC ([#21](https://github.com/Shadowjump/M-Helper/pull/21))
- **[henriquezero](https://github.com/henriquezero)** (Vector A16 HX): idea for the max CPU clock limit ([#23](https://github.com/Shadowjump/M-Helper/issues/23))
- **[pixelhackZ](https://github.com/pixelhackZ)** (u/hydroiam, Vector 16 HX AI): GPU mode switching, undervolt, performance mode after a restart and GPU Curve Lab feedback
- **[u/TechUnsupport](https://www.reddit.com/user/TechUnsupport/)** (Prestige 16 AI+): Fn/Win key swap, large text, touchpad scrolling and OLED pixel shift
- **[u/Adorable_Forever5037](https://www.reddit.com/user/Adorable_Forever5037/)** (Vector 16 HX AI): fan control feedback
- **[u/apav](https://www.reddit.com/user/apav/)** (Prestige 16 AI+): asked for OLED pixel shift
- **[u/Batracho](https://www.reddit.com/user/Batracho/)** (Raider 16 Max HX): first Raider 16 Max report, Fn/Win key swap, keyboard IDs, refresh rate after sleep
- **[u/ColdAd6815](https://www.reddit.com/user/ColdAd6815/)** (Vector 16 HX AI): Intel controls and undervolt tests
- **[u/Competitive-Tutor919](https://www.reddit.com/user/Competitive-Tutor919/)** (Thin 15): first Thin: power limits, fan limits, Fn and mic keys
- **[u/DimensionPlastic2271](https://www.reddit.com/user/DimensionPlastic2271/)** (Stealth A16 AI+): Strix Point power limit and Curve Optimizer tests, idea for the clocks in the overlay and a Curve Optimizer past -30
- **[u/Hot-Pie-800](https://www.reddit.com/user/Hot-Pie-800/)** (Vector 16 HX AI): undervolt tests
- **[u/itsallennn](https://www.reddit.com/user/itsallennn/)** (GF65 Thin): hardware report
- **[u/Linkyop_Official](https://www.reddit.com/user/Linkyop_Official/)** (Alpha 17): GPU mode display and MUX research
- **[u/maulik12v](https://www.reddit.com/user/maulik12v/)** (Alpha 15): Alpha 15 support: fans, Cooler Boost, charge limit, keyboard lighting, through many test builds
- **[u/Niko70370](https://www.reddit.com/user/Niko70370/)**: idea for the clocks, average FPS and GPU usage in the overlay
- **[u/ImNotAPersonAnymore](https://www.reddit.com/user/ImNotAPersonAnymore/)**: found the fan sliders that showed a wrong speed
- **[u/Screwedrum](https://www.reddit.com/user/Screwedrum/)** (Stealth 14): power limit report
- **[u/Tibe_db](https://www.reddit.com/user/Tibe_db/)** (Vector 16 HX AI): power and temperature limits, fan curve, Cooler Boost
- **[u/Windgazer01](https://www.reddit.com/user/Windgazer01/)** (Titan 18 HX AI, Stealth 16 AI): hardware reports

Missed someone, or listed and want to be removed? Message **u/Shadowjump** on Reddit or open an issue.

---

## Contributing & Community

M-Helper is open source and contributions are very welcome:

- **Report Bugs / Hardware Compatibility:** Right-click the tray icon → **Save Hardware Report...**, then paste it on **[pastebin.com](https://pastebin.com/)** and send the link to **u/Shadowjump** on Reddit, or drag the `.txt` into an **[Issue](https://github.com/Shadowjump/M-Helper/issues/new?template=hardware_support.md)** with your laptop model.
- **Submit Pull Requests:** Feel free to fork the repository, add support for other MSI EC layouts, USB keyboard PIDs, or UI/feature improvements, and open a PR!
- **Customize Freely:** Licensed under `GPL-3.0`, so anyone can adapt, share, and improve it.

---

## Disclaimer & License

> **Disclaimer:** M-Helper is an independent, unofficial open-source project and is **not** affiliated with or endorsed by MSI (Micro-Star International), AMD or Intel. Modifying Embedded Controller registers, UEFI MUX variables, fan curves, or CPU Curve Optimizer / power limits carries inherent hardware stability risks. Use at your own risk.
>
> This is a personal hobby project that I'm sharing in case it helps others. It is provided **"as is", without warranty of any kind**, and its test machines are one MSI Vector A18 HX A9WHG and one MSI GF63 Thin 11SC; other laptops are tested by their owners, only as far as the table above says. **I am not responsible or liable for any damage, data loss, instability, crashes, bricked firmware, hardware failure, or voided warranty** that results from using, installing, or modifying this software. By using it, you accept full responsibility for your own device.

Licensed under the **[GNU General Public License v3.0 (GPL-3.0)](LICENSE)**.
