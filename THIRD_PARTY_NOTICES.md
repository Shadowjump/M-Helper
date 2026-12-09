# Third-Party Notices & Credits

**M-Helper** is original C# source code licensed under the **GNU General Public License v3.0 (`GPL-3.0`)**. It builds upon hardware documentation, driver interfaces, and open-source work from the following projects and authors.

---

## 1. Bundled Binary Modules — `RyzenSMU.bin` & `IntelMSR.bin` (PawnIO)

- **Author:** [namazso](https://github.com/namazso)
- **Project:** [PawnIO.Modules (`RyzenSMU` & `IntelMSR`)](https://github.com/namazso/PawnIO.Modules) & [PawnIO](https://pawnio.eu/)
- **License:** **GNU Lesser General Public License v2.1 or later (`LGPL-2.1-or-later`)**
- **Bundled File (AMD):** `RyzenSMU.bin` (`50,764` bytes)
  - **Verified SHA-256:** `301D9CA397108E09F31BFBD5AC4C9BB4F352A5DE68532C32DB3BA7DDCDE93450`
- **Bundled File (Intel):** `IntelMSR.bin` (`5,452` bytes, PawnIO.Modules `v0.2.12`)
  - **Verified SHA-256:** `30A5A302283DE1E080DFEE99E686ECA91D7E53E911095CB91A320FB961F1CE12`
- **Bundled File (Intel, read-only):** `IntelMCHBAR.bin` (`13,332` bytes, PawnIO.Modules `v0.2.12`, author Gen Li)
  - **Verified SHA-256:** `3F82B832D99B4AAC37D2A20FDB7C9BAA2A3BC0488612C9019C9484EB0E8A6EAE`
- **Corresponding Source:** The upstream PawnIO module sources (`RyzenSMU.p`, `IntelMSR.p`, `IntelMCHBAR.p`) are published at <https://github.com/namazso/PawnIO.Modules>. All `.bin` files are distributed unmodified so their official PawnIO cryptographic module signatures remain intact for HVCI / VBS kernel verification.

### PawnIO Driver Setup (Downloaded On-Demand Only)
M-Helper does **not** bundle the PawnIO kernel driver installer in the repository. When the user clicks **Install PawnIO**, M-Helper downloads the pinned official release (`v2.2.0`) directly from:
- **Repository:** <https://github.com/namazso/PawnIO.Setup>
- **Pinned URL:** `https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe`
- **Pinned SHA-256:** `1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032`
- **Pinned Authenticode Signer:** `CN=namazso.eu` (`Thumbprint: F380DCC9F706E2756A5047B832FFE719E1BC35F5`)

---

## 2. Design Inspiration & Hardware Register References

No source files were copied from the projects below, but M-Helper's design and hardware register maps would not exist without their research and open-source contributions:

1. **[G-Helper](https://github.com/seerge/g-helper)** by **[Sergei (`seerge`)](https://github.com/seerge)** (`GPL-3.0`)
   - Inspiration for the lightweight, single-tray-popup, zero-background-bloat laptop control UX.
2. **[msi-ec](https://github.com/BeardOverflow/msi-ec)** by **BeardOverflow**, **ParkerReed**, **[MControlSuite](https://github.com/MControlSuite/msi-ec)**, and contributors (`GPL-2.0-or-later`)
   - Linux kernel documentation of MSI Embedded Controller register layouts (specifically `CONF_G2_10` / `182LIMS1.1` EC addresses for shift modes, fan modes, battery charge threshold, Cooler Boost, webcam power, and Fn/Win swap).
3. **[Universal x86 Tuning Utility (UXTU)](https://github.com/JamesCJ60/Universal-x86-Tuning-Utility)** by **[JamesCJ60](https://github.com/JamesCJ60)** (`GPL-3.0`) & **[SMUDebugTool / RyzenSMU](https://github.com/irusanov/SMUDebugTool)** by **[irusanov](https://github.com/irusanov)**
   - Reference documentation for AMD Socket AM5 (`Fire Range` / `Dragon Range` / `Granite Ridge` / `Raphael`) MP1 & RSMU mailbox addresses and SMU command opcodes (`STAPM`, `PPT Fast/Slow`, `Tctl/cHTC`, and `Curve Optimizer`).
4. **[LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)** (`MPL-2.0`)
   - Reference for user-mode PawnIO `DeviceIoControl` (`IoctlLoadBinary` / `IoctlExecuteFn`) calling conventions and `Global\Access_PCI` mutex synchronization.
5. **[OpenRGB](https://gitlab.com/CalcProgrammer1/OpenRGB)** (`MSIKeyboard1565Controller`, `GPL-2.0-or-later`), **[LightShow](https://github.com/nixfred/lightshow)** by **[nixfred](https://github.com/nixfred)** (`GPL-3.0`), and **[mystickeys](https://github.com/blue0x1/mystickeys)** by **[blue0x1](https://github.com/blue0x1)**
   - Protocol documentation for MSI Mystic Light USB HID laptop keyboards (`0DB0:1605` / `MS-1565` / `MS-1603` / `MS-1801`), including 64-byte Feature Report `0x02` zone-select (`0x01`), effect keyframes (`0x02`), flash commit (`0xA0`), and flash reload (`0xB0`).
6. **Linux kernel patch "HID: steelseries: Add MSI Raider A18 HX A9WJG RGB support"** (v7, linux-input / LKML, `GPL-2.0`) and **[msi-perkeyrgb](https://github.com/Askannz/msi-perkeyrgb)** by **[Askannz](https://github.com/Askannz)** (`MIT`)
   - Protocol documentation for the SteelSeries per-key controller in MSI laptops (`1038:1122`): one 524-byte Feature Report (`0C 00 66 00`, then `{key, R, G, B}` per key). No code copied.

## 3. Bundled Fonts — Orbitron & Tomorrow (overlay)

Embedded in `M-Helper.exe` for the in-game overlay, unmodified, under the **SIL Open Font License 1.1**
(full texts in [`fonts/OFL-orbitron.txt`](fonts/OFL-orbitron.txt) and [`fonts/OFL-tomorrow.txt`](fonts/OFL-tomorrow.txt)):

- **Orbitron** (Black): Copyright 2018 The Orbitron Project Authors (https://github.com/theleagueof/orbitron), Reserved Font Name "Orbitron".
- **Tomorrow** (Bold): Copyright 2019 The Tomorrow Project Authors (https://github.com/MonicaRizzolli/Tomorrow).
