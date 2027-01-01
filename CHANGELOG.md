## 2027-01-01 (Release v1.0.60: overlay fan RPM, saved key layouts, audit fixes)
- **Overlay:** optional CPU fan / GPU fan RPM items, read from the EC (#32). **SteelSeries:** up to 8 saved per-key layouts (#33), 16-inch key picture on the Raider GE68HX (#30), Gradient and Rainbow for the `1038:114B` lightbar (#31). **Command line:** `--maxclock`; `--rgb` / `--lightbar` update the running app (#34). All by Dinesh-Saripalli.
- **Translations:** the last English-only texts are translated (13 languages), not checked by native speakers.
- **Fixes:** the game's performance mode is put back after sleep; everyday Ryzen limits sent again when quitting during a game; an unticked Ryzen CO / temperature limit that never reached the CPU is tried again; saved Ryzen values outside the CPU's range no longer block the rest; failed speaker mute light writes are tried again; a matched lightbar follows `--rgb`; `--ryzen` works without MSI_ACPI.
- Tested: the first five fixes with a simulated EC and CPU on the old and new code, the changed windows at 125 %, the app running on the A18 (9955HX). NOT tested: a real sleep or quit during a game, `--rgb` with a lightbar, `--ryzen` without MSI_ACPI, #30 to #34 on real hardware by us.

## 2026-12-26 (Release v1.0.59: Check fans with stopped fans, GF63 Thin 11SC tested)
- **Check fans** when the CPU fan is stopped: both fans now spin up at 20 % first, then the check measures. Before, a stopped CPU fan starting up looked like it followed the GPU fan, so laptops with separate fans could get "linked" and only one slider. Takes up to 35 s in that case. A wrong result saved earlier stays until **Check again**.
- The Check fans result in Fans + Power has room for two lines; the longer ones were cut off.
- **GF63 Thin 11SC** (board MS-16R6) in the tested laptops. Its G key (`Fn + F7`, code `E00A`) switches performance mode by default; only on this board.
- **Hotkeys:** "Add a key" ignores Fn by itself (`075`), which the GF63 sends before every Fn combination.
- Tested on a GF63 Thin 11SC: Check fans with the fan spinning and stopped, the G key, performance modes, fans, charge limit, Intel PL1/PL2, sleep (S3). Separate fans: simulated only. NOT tested: "Add a key" with this change, a restart and the in-game overlay on the GF63.

## 2026-12-26 (Release v1.0.58: Check fans works on laptops with one fan)
- **Check fans** (#28): when the GPU fan stays at 0 RPM for the whole check while the CPU fan runs, the result is now "Only one fan reports a speed, so one slider controls it", saved like the other results. Fans + Power then hides the "GPU Fan: 0 RPM" text. Before, the check asked to try again every time.
- Tested with a simulated laptop (one fan, linked, separate, a fan that doesn't start, one bad reading). NOT tested: a real laptop with one fan.

## 2026-12-26 (Release v1.0.57: M-Helper.exe has its own icon)
- **Icon** (idea from #24): `M-Helper.ico`, the red circle with the M from the tray, 16 to 256 px, embedded with `/win32icon`. Explorer, shortcuts and docks showed a blank icon before. Nothing else changed.
- Tested: the icon read back from the built exe at 16, 24, 32, 48 and 256 px. NOT tested: third-party dock apps.

## 2026-12-24 (Release v1.0.56: the (i) tips show the right text and stay on the screen)
- **(i) tips** (main window and Fans + Power, #24): M-Helper draws them itself now instead of the Windows tooltip. One tip at a time, only while the mouse is on its (i); a click opens it at once. Before, a clicked tip stayed for 12 seconds, so the next (i) could show the old text, and it stayed on the desktop when M-Helper hid to the tray.
- The tip is measured in the font it is drawn with, so no line runs over the right edge of the screen. Its text now grows with the aA button.
- Tested: real windows with simulated mouse moves, 14 languages, 125 % and 150 % scaling (simulated), both text sizes. NOT tested: on a laptop whose Windows really runs at 150 %.

## 2026-12-24 (Release v1.0.55: GPU usage in the overlay, Curve Optimizer -40 on the Stealth A16 AI+, active undervolt on Intel)
- **Overlay:** new **GPU usage** item (NVIDIA, `nvmlDeviceGetUtilizationRates`), in the GPU row after GPU power. Off until ticked, in-game and desktop.
- **Curve Optimizer:** range -40..0 on the Stealth A16 AI+ (Ryzen AI 9 HX 370) only, in the window and with `--ryzen --co=`; other CPUs stay at -30. Nothing below -30 has been tested.
- **Intel:** Fans + Power shows the voltage offset active in the CPU (`MSR 0x150`, read when the window opens and every 6 s), so a BIOS undervolt is visible while the sliders read 0 mV.
- **Overlay settings:** the graphics API name box no longer runs under its colour button in Greek, French and Portuguese (Brazil) (shorter label).
- Tested: build with warnings as errors, the changed windows rendered at 125 % with made-up readings, GPU usage matched `nvidia-smi` on a desktop RTX 5080 at idle, the Intel line read 0 mV on an Intel laptop. NOT tested: -40 on a Stealth A16, a non-zero Intel offset, GPU usage next to a running game.

## 2026-12-24 (Release v1.0.54: fan sliders show the right speed, Disable Windows Key, speaker mute light)
- **Fan sliders:** they could stay at 150 % after Cooler Boost, and showed the first point of a custom curve as a manual speed. Now a fixed speed shows the speed you set, and a custom curve shows `Custom Curve (x%)` and follows the fans. "Lock both fans to the same speed" no longer replaces a running curve. The % is the speed asked for, not the measured RPM.
- **Disable Windows Key** (Extra window): blocks both Windows keys while M-Helper runs, by keyboard hook, no EC write. Optional hotkey you can record yourself (default Ctrl + Shift + Alt + W, off), and a "Windows key on / off" action for MSI Fn keys.
- **Speaker mute key light** (F1 on the Vector A18 HX): EC `0x2D` bit 1 follows the mute state of the default speakers. Only on firmware where msi-ec lists the light; shares its tick box with the mic key light.
- Tested on the A18 (9955HX): mute light on / off, hotkey, slider states (simulated). NOT tested: laptops with two separate fans, the Windows key block in a game, the mute light after sleep.
- The v1.0.54 download was replaced the same day; the hotkey and the speaker mute light are only in the second one.

## 2026-12-16 to 2026-12-24 (Releases v1.0.31 - v1.0.53, short list)
Full notes: `.github/release-notes/` or the [releases page](https://github.com/Shadowjump/M-Helper/releases).
- **v1.0.53** (12-24): refresh rate follows the charger during sleep; overlay CPU / GPU clock and average FPS; Game mode from a program's start (#25); one-colour keyboard light by CPU temperature and `--kbdlight` (#26); crash after the aA button fixed (#24).
- **v1.0.52** (12-23): the "Open GPU Curve Lab" button no longer stays grey.
- **v1.0.51** (12-23): settings come back after Modern Standby; unticked Intel limits go back to the laptop's own values.
- **v1.0.50** (12-20): max CPU clock limit (#23); Breath, Cycle and Wave on the Stealth A16 AI+ keyboard (#4).
- **v1.0.49** (12-20): version shown in the header and tray tooltip.
- **v1.0.48** (12-20): GPU voltage in the overlay; drag overlay items into your own order.
- **v1.0.47** (12-20): the last performance mode you picked comes back at startup.
- **v1.0.46** (12-20): power limit, temperature limit and Curve Optimizer on the Stealth A16 AI+.
- **v1.0.45** (12-20): keyboard lighting can follow CPU / GPU load or temperature; speed slider.
- **v1.0.44** (12-19): DX9 games no longer shown as DX12 in the overlay.
- **v1.0.43** (12-19): GPU switch on the Katana 15 HX B14WFK; SteelSeries touchpad light `1038:1169`.
- **v1.0.42** (12-19): steps aside for a memory overclock set in GPU Curve Lab.
- **v1.0.41** (12-19): SteelSeries front lightbar `1038:114B`; readable greyed-out buttons.
- **v1.0.40** (12-18): overlay FPS from frame times, right graphics API, CPU usage fix.
- **v1.0.39** (12-18): Cooler Boost stays on after a mode switch; fan check and `--fancurve` guards.
- **v1.0.38** (12-17): crash log `M-Helper-crash.log`.
- **v1.0.37** (12-17): one-colour keyboard light; portable mode; `--fancurve`.
- **v1.0.36** (12-17): Alpha 15: Cooler Boost, charge limit, Fn/Win swap, mic light and keyboard lighting.
- **v1.0.35** (12-17): driver search tries again after an HTTP 403.
- **v1.0.34** (12-17): overlay CPU usage shows how busy the CPU is; GPU values stay when you alt-tab.
- **v1.0.33** (12-16): round of fixes for fans, Ryzen limit watch and overlay.
- **v1.0.32** (12-16): desktop overlay; saved fan curves.
- **v1.0.31** (12-16): GPU Curve Lab card in the GPU window.

## 2026-12-15 (Release v1.0.30: Ryzen power limit watch)
- After a Ryzen Apply with a TDP, `RyzenSmu` reads the PM table every 250 ms and re-sends the TDP (STAPM / fast / slow / PPT) when the firmware puts a higher limit back; stops on a new Apply, untick, M-Helper mode switch, another limit set, 3 refused re-sends or 30 s unreadable table. Starts only if 0x000 / 0x008 / 0x010 show the asked W right after Apply. Report: `[AMD CPU power table + limit watch]` (30 s Apply trace + watch stats).
- Confirmed: Crosshair A16 HX (8940HX, #7) on test 1.0.28.2: 95 % of reads at 35 W over 24 min, Cinebench 36 W vs 51 W stock. A18 (9955HX) report: same table layout; the watch itself not run there. Not tested: desktop AM5, Extreme / games.

## 2026-12-15 (Release v1.0.29: SteelSeries per-key keyboards)
- SteelSeries KLC keyboards (`1038:1122`) in Keyboard RGB: Off / Static, brightness, white balance (scales every colour), per-key colours from a clickable key picture; re-sent at startup (1.5 s) and after resume (2.5 s, up to 4 tries) once the user has applied lighting from M-Helper (`RgbSteelSeriesReapply`). Mystic Light is still looked for first. Stealth A16 AI+ (BIOS E15FL / MS-15FL) gets its own key picture, others the generic one.
- Confirmed: Raider 18 HX A14VIG (#6) and Stealth A16 AI+ A3XWIG (#4): colours, per-key on the right key, back after sleep + restart. Mystic Light window rendered unchanged on the A18; A18 report still picks 0DB0:1605.
- Not in it: `1038:113A` (GE68HX, test 1.0.28.1 waiting), effects on KLC, lightbars (1161 / 114B). New strings English only (TRANSLATIONS_TODO).

# M-Helper changelog (handoff notes; newest on top)

## 2026-12-14 (Release v1.0.28: unticking a Ryzen limit removes it)
- `FansPowerForm.ApplyRyzenTuning`: a box on in the saved settings and off now sends the normal value: CO 0, temp `RyzenSmuController.StockTempC` (AMD Tjmax: 100 C mobile HX, 95 C desktop AM5; allowed past the 95 C slider bound), power limit via `MsiAcpi.CyclePerformanceMode` (other mode 1 s and back; firmware re-sends its own limits; same mode again does nothing). Also when all boxes are off.
- Mode watcher ignores the round trip (`MsiAcpi.ModeCycleQuietUntil`); per-mode switch undoes CO / temp the mode left on.
- Tested on the A18 (9955HX) with the new code: temp 75 -> 80 C under a 1-core load after the restore; 20 W -> ~35 W after the round trip, mode back on Extreme. Not tested: the UI click path on other Ryzen laptops; Intel has the same hole (not touched).

## 2026-12-14 (Release v1.0.27: a fixed fan speed no longer replaces the drawn curve; clearer generic-curve message)
- `AppSettings`: drawn curve in its own ini slot `CustomFanCurveCpu/Gpu` (`TryGetDrawnFanCurve`), kept through a fixed speed / Auto / Silent, in per-mode and Game profiles; an older ini's drawn `CustomFan*` is moved there before a fixed speed replaces it. Curve editor always shows it.
- "Restart the laptop to get its own fan curve back" -> `FansPowerForm.GenericAutoCurveNote` ("Generic fan curve in use ..."), main window after Auto / Silent only; 13 languages.
- Tested: settings harness 26/26, Fans + Power form (no EC) opens with the drawn curve, `--report` on the A18. NOT tested: fixed speed / Switch Back to Auto on a real EC.

## 2026-12-14 (Release v1.0.26: steps aside for GPU Curve Lab; clearer Intel undervolt message)
- GPU tuning window: amber 'GPU Curve Lab is controlling this GPU' box, offsets / clock limit / Apply on startup paused while a lab curve is applied or a lab scan runs (lab: github.com/Shadowjump/GpuCurveLab). README + USER_GUIDE explain it.
- Intel undervolt blocked: names ThrottleStop / Intel XTU when running, else which step failed.

## 2026-12-13 (Release v1.0.25: Alpha 15 B5EE support through MSI's WMI data blocks)
- Older MSI BIOS without `MSI_ACPI` (ABBC0F6E): `MsiWmiV1.cs` registers `MHelper_MsiV1Software/Cpu/Vga/System/Ap` for MSI's v1 data blocks (AA/AF/AG/AH/AI) and maps M-Helper's `Reg*` numbers to block indexes. Map `158L` decoded from the Alpha 15 DSDT by field offset (TDBE/TDBF sit at 0xBC/0xBD, names lie): mode = System[7] (0xF2), fan mode = System[9] (0xF4), CPU/GPU temp [1], duty [2], curve temps [5-10] (read only), speeds [11-17] (0x72-78 / 0x8A-90), RPM = AP[3]/[2] CPU (0xCC/CD, unconfirmed) and AP[5]/[4] GPU (0xCA/CB). Write methods checked: plain stores.
- `MsiAcpi.TryOpen` falls back to it only when `MSI_ACPI` doesn't bind and the EC firmware (Software[6..33] = 0xA0..0xBB) has a profile (`158LEMS1.`) + msi-ec layout G1_2. Writes: only mapped writable slots, mode values from `Layout.ShiftModes` (no Sport), fan mode 0D/1D/8D, speeds <= 100 (`FanSpeedCapPct`; fan window sliders follow it). Sanity gate `ValidateWriteSafetyV1`. Stock Auto table: read at start in Auto, else the dump's (38..85 / 0..85).
- Traps: MSI_AP is never enumerated (WQAI index 1 stores a constant into EC 0xCE); bind enumerates only System and checks the others by single-instance Get. Charge limit / Cooler Boost / Fn-Win / webcam / mic LED / MUX: `Has*` false, UI hides or greys them, `SetCoolerBoost(false)` = true so Advanced still works.
- Report: new `EC Channel` line. Tested: simulator harness (fake EC from the tester's dump, index map written independently from the DSDT decode) 51/51; A18 `--report` unchanged (v2, `EC Channel : MSI_ACPI`); v1 MOF registers on the A18, bind fails cleanly there (no such blocks), classes removed again. NOT tested: anything on a real Alpha 15 (only the mode switch was proven there, by script), single-instance Get / Put through `wmiacpi`, CPU fan RPM address, fan curve writes.
- Next: Alpha 15 tester: report (EC Channel line), modes, fan mode, one curve, Switch Back to Auto.

## 2026-12-13 (Release v1.0.24: OLED care pixel shift, GPU mode from the EC on older firmware)
- `OledCare.cs` + Extra Settings `OLED CARE` card: pixel shift after `Oled.PixelShiftIdleMin` idle minutes (1 px every 3 s, windows go home on input), experimental whole-screen mode (`MagSetFullscreenTransform`, +-2 px), Test now (20 s, 10/20 px), fullscreen hold-off, report section `[OLED care: pixel shift]`.
- Card only on OLED: panel ID in MSI's notebook list (MSI Center S `OLEDCareData.dat` 2026/07/16, 18 IDs) or EDID DisplayID 2.x Display Parameters (0x21) device technology = 2 ("Organic LED"); also shown if pixel shift is on, or hidden `Oled.ShowCardAlways=true`.
- Tested: Prestige 16 AI+ (SDC422C) reports from test builds: real idle shift ran and windows went back, whole screen read back by Windows. Detection checked on two Samsung OLED EDIDs + the A18's mini-LED (not OLED). NOT tested: detection on an OLED laptop, several monitors (whole screen uses the primary only). 19 new strings English only (TRANSLATIONS_TODO).

## 2026-12-12 (Release v1.0.23: follower ignores short spikes, curve tab keeps the saved curve after Auto; tomek #1)
- `FanFollowHotter`: a higher floor is written only after `RaiseAfterTicks` = 3 samples in a row (~4-6 s of heat); was one 2 s sample, so a 2 s spike ramped both fans as the temp fell and held them ~16 s. Each chip's own fan still follows its own curve in the EC at once. Lowering unchanged (8 samples + 6 C). Decision in `FloorChangeDue` (static, testable). Known limit: a hot sample at or above an already-raised floor still restarts the lowering countdown.
- `FansPowerForm`: the curve editor fills from the saved curve whenever a drawn one is saved (`HasSavedCurve`, manual slider speeds excluded); was only with Enabled + follow-hotter. After Auto / Silent it showed Auto's table (A18 fallback on 15M3) as the user's curve, and Apply saved it over theirs. Hint when saved but off.
- Tested: build; reflection harness on `FloorChangeDue` (1- and 2-sample spikes never raise, sustained raises on the 3rd, lowering after 8). NOT tested: Fans + Power window on screen, a separate-fan laptop. Not fixed: Auto on 15M3 still writes the A18 fallback + restart message (real 15M3 Auto table unknown).

## 2026-12-12 (msi-ec EC layouts loaded; shipped inside v1.0.22, no version bump)
- `EcLayouts.Data.cs` (generated by `tools/gen_ec_layouts.py` from msi-ec.c @ 593622c, GPL-2.0-or-later: register numbers + model names only): 21 layouts, 182 EC firmware prefixes, matched like msi-ec (prefix of the EC version). `EcLayout.cs` = the class + `EcLayouts.Find`. Regenerate: `python tools/gen_ec_layouts.py <msi-ec.c> <commit sha> EcLayouts.Data.cs`.
- `MsiAcpi.Layout` / `LayoutModels` set in `TryOpen`. `ValidateWriteSafety`: a listed firmware whose map differs from ours (`EcLayout.MatchesMHelperMap`: charge, mode, fan mode, Cooler Boost, Fn/Win, webcam) locks writes (`WriteLockKind.EcLayout`). All 8 G2 layouts match ours; all 13 G1 layouts (mode 0xF2, fan mode 0xF4, charge 0xEF) don't. Report: new `EC Layout` line.
- Deliberately NOT used yet: msi-ec's Fn/Win polarity (G2_3/4/5 have `invert = false`, opposite of the A18; no tester has one, and the saved swap is re-applied at start, so a guess could flip someone's keys) and its "no mic-mute LED" on G2_2 / G2_6. The data is in the table.
- What this does NOT do: support older (G1) laptops. On those the `MSI_ACPI` WMI class M-Helper reads the EC through is missing, so `TryOpen` fails before the table is consulted. Next for them: another EC channel (PawnIO direct or MSI's own WMI classes), then the G1 addresses from this table.
- Tested on the A18: report shows `G2_10`, writes OK, values same as before. Harness: lookup for 12 known EC versions, every G2 layout matches our map and every G1 doesn't. NOT tested: any laptop msi-ec lists with another layout.

## 2026-12-11 (The mouse wheel / touchpad scroll never changes a setting; README Testers section; released as v1.0.22)
- Tester report (Prestige 16 AI+): a touchpad scroll over a slider changes it. The v1.0.18 guard only knew `UiScroll` windows; Fans + Power and the main window scroll by themselves, so their sliders still moved. Fan speed and battery limit were applied at once; CPU limits only with Apply.
- `ModernSlider` no longer handles the wheel (the window scrolls instead). `UiScroll.KeepWheelOff(control)` does the same for the fan-curve number boxes and the Settings drop-downs (an open list still scrolls). New drop-downs / number boxes: call it too. `ScrollsAround` is gone. Click, drag and arrow keys work as before.
- README: "Testers" under Credits. Only people who posted on GitHub so far; ask the others before adding them.
- Tested (scratch build): real wheel messages to every slider / box / drop-down of Fans + Power and Settings, fitting and scrolling, plus a slider in a self-scrolling window like the main one: 1180 checks pass, the old code fails 425. NOT tested: a real touchpad, the Intel sliders (same class), the real main window.
- Next: tester confirmation.

## 2026-12-11 (GPU card says why the MUX buttons are locked; released as v1.0.21)
- Tester report (Alpha 17 C7VG): all three buttons greyed, text only "Active: MSHybrid". Their `MsiDCVarData[5]` is 0x00 (firmware flag off).
- `MainForm.RenderHardwareState`: flag off = "Firmware reports GPU MUX switch is not supported."; EC writes locked = "EC writes are disabled on this system." Both amber, both already translated. A pending switch still shows first. The label ends in "…" when too long.
- Tested: scratch build, the real method over simulated states (flag off, normal, EC locked, pending). Widths: fits at normal text (translations shrink to fit); cut off at 150% text except zh. NOT tested: the whole window on screen, hovering over the cut-off text.
- Next: tester confirmation.

## 2026-12-11 (Intel: "(power mode cap)" no longer cut off; released as v1.0.20)
- Fans + Power, Intel: the limits line and "Using N W" shared one row (294 px for a text that needs 302 to 416). "Using N W" now has its own row (`_lblIntelLive`, card and window 19 px taller, Intel only).
- Tested: rendered with simulated Intel values; the text fits in en / de / el / fr / it / ru. NOT tested: on a real Intel laptop, 150% text.
- Next: tester confirmation.

## 2026-12-11 (Intel: a BIOS-locked limit no longer turns Auto-apply off; released as v1.0.19)
- Why: Vector 16 HX AI A2XWHG (255HX) has the temp limit locked. Every preset also sets the temp limit, so Apply counted as failed and unticked Auto-apply, and the PL1/PL2 that did land were lost at reboot.
- `IntelApplyResult.PartlyApplied` / `TempBlocked` / `PowerLimitsBlocked` (`IntelMsr.cs`): some options applied and every failure was a BIOS refusal. `ApplyIntelTuning` then unticks the refused options and keeps Auto-apply for the rest. Other failures (read errors) and Ryzen: unchanged. `Ok` stays false, so the CLI still exits 1.
- Tested: real build; the real Fans + Power form over simulated MSRs, 8 cases, saved ini checked. NOT tested: on a real Intel laptop.
- Already-affected users must tick Auto-apply and Apply once after updating.
- Next: tester confirmation.

## 2026-12-11 (Windows scroll when taller than the screen; GPU reading hidden without a dGPU; released as v1.0.18)
- Tester report: at 150% text the windows ran off the screen. Settings was 1300 px tall (96 DPI units), Overlay 997; only the main window and Fans + Power could scroll.
- `UiScroll.SetHeight(form, bottom, footer)` (Lang.cs) replaces the final `ClientSize =` in Settings, Overlay, Hotkeys, Keyboard RGB, GPU Tuning, Extra, Updates. Too tall = content moves into a scroll panel under the header; Settings' buttons are a fixed footer. Windows that fit are untouched. New windows: use it too, and keep relayout positions relative to other controls.
- While a window scrolls, the mouse wheel does not change sliders / drop-downs (`UiScroll.ScrollsAround`). The Games window is fixed size and not covered.
- No dGPU: main line is `CPU 41 C (0 RPM  •  0 RPM)`. Hidden only when EC GPU temp has been 0 since start, no NVIDIA / AMD ID in registry `Enum\PCI`, and no firmware GPU switch. An AMD-iGPU laptop without a dGPU still shows GPU 0 C. Report unchanged.
- Tested on the A18 (scratch build, screen height faked to 640 px, off-screen windows): all 7 windows at 100 / 150 %, Settings toggles, Hotkeys rebuild, wheel over a drop-down, pictures looked at. Sizes at normal text unchanged. NOT tested: a laptop without a dGPU, a real small screen, other languages.
- Next: tester confirmation.

## 2026-12-11 (Fn/Win swap is remembered; released as v1.0.17)
- Why: a Prestige 16 AI+ C3MTG goes back to swapped at every boot; M-Helper wrote EC `0xE8` bit 4 once and never again.
- ini `Kbd.FnWinSwap` (absent until the user uses the switch in Extra). `MainForm.ScheduleReapplyFnWinSwap`: at startup (0.5 s) and resume (2.5 s), up to 4 tries with read-back. Off when the Hardware Switches category is unticked.
- Users must set the switch once after updating, with Run on Startup ticked.
- Tested on the A18 (scratch build, reflection, real EC): no key = nothing written; save / reload / re-apply in both directions; original value restored. NOT tested: a real reboot or sleep, the Prestige itself, clicking the checkbox in the window.
- Next: tester confirmation.

## 2026-12-10 (Fan reset goes back to each laptop's own curve: audit #18 fixed; released as v1.0.16)
- `AppSettings.SyncStockFanTable` (called in Program.cs before MainForm): saves the Auto fan table as ini `Fan.Stock_<EC firmware>=cpu;gpu`, first one seen wins, and hands it to `MsiAcpi.SetStockFanTable` on later starts. So Switch Back to Auto is right even when M-Helper starts with a custom curve active.
- Not saved: a table equal to the user's custom curve. Not taken as stock: the built-in A18 table on any EC other than `182L*` (it is our own old fallback).
- Nothing known yet (first start of this version with a custom curve on): still the A18 fallback, but both reset buttons now say to restart the laptop (`StockFanTableKnown`).
- 1 new UI string in `TRANSLATIONS_TODO.md`.
- Tested on the A18 (scratch build, reflection): save / reload / damaged ini line / rejected A18 table; one real EC restore with the Titan's numbers read back right, then the A18's own put back. NOT tested: another laptop, the two new messages on screen, whether every EC reloads its own table on restart, whether the stock table differs per performance mode.
- Released as v1.0.16 (tag push -> Actions); this is the only change in it.
- Next: tester confirmation on a non-A18 laptop.

## 2026-12-10 (Titan 18 HX AI A2XWJG: first report; analysis only, no code)
- MS-1824, 285HX, EC 1824EMS1.108, v1.0.13 without PawnIO: EC map standard, Write Safety OK, MUX reads. No Intel limit / lock / undervolt data. Fans were off, so RPM is unproven. Keyboard has `1038:1122` (KLC PID), layout unverified.
- Audit #18 matters here: this Titan's Auto table (presumed stock) tops out at 75 %, the built-in A18 fallback at 65 %. Starting M-Helper with a custom curve active and then Switch Back to Auto would leave weaker cooling. Fixed, see the entry above.
- Next: tester sends a v1.0.15 report with PawnIO, before tuning.

## 2026-12-09 (EC dump tool for laptops without MSI ACPI-WMI)
- Why: Reddit tester, Alpha 15 B5EEK (Ryzen 5800H, BIOS E158LAMS.108): M-Helper report says `MSI ACPI-WMI: NOT AVAILABLE (Not supported)`, so no EC dump. msi-ec already maps this EC firmware (`158LEMS1.1`, conf G1_2: shift 0xF2, fan mode 0xF4, charge 0xEF, cooler boost 0x98 bit 7) = different addresses from the WMI2 models M-Helper supports.
- New `tools/ec-dumper/` (own `build.ps1`, single exe `M-Helper-EC-Dump.exe`, admin manifest, LpcACPIEC.bin from PawnIO.Modules 0.2.12 embedded + SHA-256 pinned). Read-only: system block, PNP0C14/PNP0C09 devices, `_WDG` GUID blocks parsed from DSDT/SSDT, root\WMI bind tests + class definitions (no method called), EC RAM 0x00-0xFF over ports 0x62/0x66 (RD_EC 0x80 only, `Global\Access_EC` mutex, two passes), DSDT as gzip+base64. Writes `M-Helper-EC-dump.txt` to the Desktop (~37 KB on the A18), opens Notepad. `--quiet --out <path>` for tests.
- Tested on the A18: 256/256 bytes, identical to M-Helper's WMI dump except 6 live registers (temps/fans); DSDT blob decodes to the same SHA-256; no computer/user name in the output. NOT tested: PawnIO-missing path, a laptop without the WMI interface.
- v1.1 (same day): if the PawnIO device cannot be opened, the tool asks Yes/No/Cancel and installs the pinned PawnIO 2.2.0 itself (same URL + SHA-256 as M-Helper, file held open from hash check to installer exit, `-install -silent`). `--verify-installer` = download + hash check only. Tested: download/verify on the A18, the question dialog (throwaway build with a broken device path). NOT tested: the real install (PawnIO is already on the A18).
- Published as GitHub pre-release `ec-dump-1` (not a `v*` tag, so no workflow release; "latest" stays v1.0.15).
- Trap: `EnumSystemFirmwareTables('ACPI')` does not list the DSDT; ask `GetSystemFirmwareTable` for 'DSDT' by name.
- Next: tester's dump → decide whether to add a direct-EC backend for the older (WMI1 / no-WMI) generation; decode DSDT with `base64 -d | gunzip`, then iasl.

## 2026-12-09 (Stealth A16 AI+: report from 1.0.10.2 with PawnIO; test build 1.0.10.3 published as pre-release `test-stealth-a16-3`)
- Report (pasted by owner as "new user"; same model/EC fw as the tester): module code name StrixPoint, SMU fw 93.4.0, PM table version 0x005D0009 (RyzenAdj knows it: size 0xD54; STAPM/fast/slow limits at 0x0/0x8/0x10). PSMU mailbox `0x3B10A20/A80/A88` confirmed (arg0 held the fw version). Strix MP1 rsp `0x3B10978` = 1 (on the A18 it reads 0) = supportive only, no command went through it yet.
- `PM table: refresh failed (Win32 error 1359)` = SMU status 0xFD (CmdRejectedPrereq) to PSMU 0x65. PawnIO `RyzenSMU.p` maps 0xFD→STATUS_INTERNAL_ERROR, 0xFC→busy, 0xFE→invalid info class, 0xFF→unsuccessful; it sends 0x65 with arg0=3 on Strix and never retries. RyzenAdj sends arg0=0 and retries a 0xFD after 10 ms and 100 ms.
- Same 1359 seen once on the A18 (Fire Range) on the first report run, gone on the next run → transient. A retry is the likely fix but NOT proven: no retry has recovered inside one run yet (tester readme now asks for two reports a minute apart).
- `test/strix-point` (worktree `..\M-Helper-strix`, @ 8ca1378, pushed): `WriteDiagnostics` retries the module refresh 3× (10/100 ms), then on Strix only sends PSMU 0x65 arg0=0 up to 3× with the raw status printed; the table is printed even when not refreshed (labelled); new line `MP1 (Ryzen AI) test` = `SmuSelfTestLocked` (the gate the tuning path uses). Version 1.0.10.3, zip `..\M-Helper-strix\release\M-Helper-1.0.10.3-test-stealth-a16.zip`. Tested on the A18: report runs, table prints. Strix branches NOT tested (no Strix here).
- EC: standard map again (Balanced 0xC1, limit 0xD0 = 80 %, fans 0 RPM at 48 °C, Write Safety OK). Keyboard: GET_FEATURE on both 1038:1122 and 1038:2052 returns only zeros; colour test (1.0.10.2, user's words via owner): all colours work, White looks like a slightly lighter blue. So the KLC write (`0C 00 66 00` + {key,R,G,B}×102, feature report) WORKS on 1038:1122 and the R,G,B order is right; the cold white is LED balance (255,255,255 unscaled), so real support needs a white-balance scale (less blue, a bit less green), ideally user-adjustable.
- Strix gate (`StrixTuningEnabled`) still OFF. Before enabling: need the PM table (MSI's stock limits; the 54 W cap may be under stock) and `MP1 test: OK`.
- Pre-release created through the GitHub API with the git credential token (no `gh` on this PC). Readme asks for two reports on pastebin.
- Next: user runs 1.0.10.3, sends two pastebin links + what the colour buttons did.

## 2026-12-09 (v1.0.15 released: 0xD7=0x80 no longer locks the EC)
- Vector 16 HX AI user (v1.0.12, EC 15M3EMS1.113, same fw as tomek's) got `Write Safety: LOCKED (0xD7=0x80, 0xD2=0xC1)`. 0xC1 = Balanced; the only failure was 0xD7=0x80 = charge limit "never set" (msi-ec). Rest of the EC map standard.
- Ported the fix from `test/strix-point` to `MsiAcpi.cs`: sanity check accepts 0x80; snapshot shows it as 100 %. Builds clean. NOT tested on hardware (A18 has a set limit).
- Same report: ThrottleStop + Intel IPF running; MSR PL1/PL2 35/45 W vs MMIO 75/100 W; TCC 80 °C; MUX requested Discrete, still Hybrid (reboot pending). Reply drafted telling him to close ThrottleStop.
- Released as v1.0.15 (AssemblyInfo, README badge, `.github/release-notes/v1.0.15.md`; tag push → Actions).
- Next: Vector user updates, closes ThrottleStop, re-sends the report.

## 2026-12-09 (v1.0.14 released: all 48 audit findings fixed)
- Audit of v1.0.13: 6 read-only reviewers, every file read in full → 48 findings (2 high, 16 medium, 30 low) in `AUDIT_FINDINGS_2026-12-09.md` (status per finding at the top of that file).
- Fixed by 5 parallel fixers (one owner per file) on `fix/audit-2026-12-09`, merged to main; every diff reviewed in the main session; builds with /warnaserror. Released as v1.0.14 (tag push → Actions).
- High 1: `EcSnapshot.ShiftMode/FanMode` default to `Unknown`; `NoteShiftMode` only accepts the four real modes. High 2: crash guard is disarmed only when nothing reached the hardware (`RyzenApplyResult/IntelApplyResult.AnythingApplied`).
- New APIs to know: `MsiAcpi.WriteCustomFanTables` (tables only, Advanced mode only; used by the follower's Stop), `RestoreAutoFanMode(mode, cpu, gpu)`, `FanLink.IsManualSpeed`, `AppSettings.LoadReadOnly()`, `IntelApplyResult.EffectivePl2W`, `MainForm.ExitAppWhenFree` (restart paths), `GpuTuning.KeyLimitActive`, `OvlWindow.SystemScale()`, extras `Game.CrashHadUv/CrashHadCo`. ini numbers are invariant-culture (`TryParseIniInt`).
- Behaviour changes: Overlay category off = overlay off; new overlay hotkeys need Ctrl/Alt for non-F-keys; FPS window ~2 s with 200 ms ETW flush (shared session, GameMode gets it too); Intel TCC lock = bit 31 and no pre-check (read-back decides).
- Deliberately kept: #18 `RestoreAutoFanMode` still falls back to the built-in A18 table when the stock table was never captured (skipping the write would leave the custom table live under Auto). Real fix = save the captured stock table per EC firmware.
- Tested on the A18 (dev build, live ini, restored after): start, `--report` (ini hash unchanged), popup at 100% and 150% text, Fans + Power opens, End key on the fan slider → 150% applied, Switch Back to Auto, overlay over Blender steady 22-24 fps. NOT tested: Intel paths, separate-fan paths (A18 is linked), follow-hotter, the scrolling popup (fits on this screen), updater hand-over with a sub-window open, GPU clock limit, game mode, keyboard RGB failure path.
- 1 new UI string in `TRANSLATIONS_TODO.md` (overlay hotkey hint).
- Next: watch issues for regressions from 1.0.14; translate the 2 open strings.

## 2026-12-09 (v1.0.13 released: overlay ignores shell flyouts, tray "&&" typo)
- Released v1.0.13 (AssemblyInfo 1.0.13.0, README badge, `.github/release-notes/v1.0.13.md`; tag push → Actions publishes).

### Tray menu showed "BIOS && driver updates..."
- Tray items are drawn by `OnRenderItemText` with `TextFormatFlags.NoPrefix`, so `&&` is shown literally. Key changed to `BIOS & driver updates...` in MainForm.cs + all 13 `lang/*.json` (values too). Rule: tray menu text uses a single `&`.

### Overlay showed on the tray flyout
- Owner opened the tray overflow and the FPS overlay appeared on it (shell flyouts animate → foreground presenter ≥5 fps).
- `Telemetry.IsIgnored`: Windows shell processes (explorer, ShellExperienceHost, StartMenu, Search, TextInputHost, LockApp, Widgets, …) never count as the game. `OverlayService.GameArea`: window client < 400×300 → no overlay.
- Tested on the A18 (dev build, live ini): tray overflow (explorer 234×154), keyboard-layout flyout, Start (SearchHost 858×890 — caught by the name list, not the size check) → no overlay window; Blender viewport playback → overlay shown (Vulkan 24 fps). Not tested: a real game, Win+S search typed text, Widgets.
- Next: watch for reports from real games (size floor 400×300 could hide the overlay on a tiny windowed game).

## 2026-12-09 (Stealth A16 AI+ tester: first report, test build 1.0.10.1)
- Report received (pasted by owner). PawnIO NOT installed → `[AMD CPU power table]` skipped: no SMU fw / PM table / mailbox data yet. Strix gate stays OFF.
- EC map is the standard layout, all values match the decoded status: 0x68 CPU 30 °C, 0x80 GPU 25 °C, 0x71/0x81 fan 0, 0xD2=0xC4 Extreme, 0xD4=0x0D Auto, 0x98=0x5A CB off, 0xD7=0xD5 limit 85 %, 0x2E=0x0B webcam on, fw string 0xA0. Write Safety OK, MUX reads (MsiDCVarData[5]=0xB0). Fans/EC/battery/MUX features should already work on this model.
- Keyboard: SteelSeries KLC `1038:1122` MI_00 (UsagePage 0xFFC0, In/Out 65, Feature 525) + keyboard `1038:2052` MI_00 (same vendor page). Protocol unknown; still needs a USBPcap capture of SteelSeries GG.
- KLC protocol is public (Linux patch "HID: steelseries: Add MSI Raider A18 HX A9WJG RGB support" v7, lkml 2606.0/00943; also github.com/Askannz/msi-perkeyrgb): Feature SET_REPORT, ID 0, 524 B: `0C 00 66 00` then {key,R,G,B}×102 (HID usage codes); no init/commit; layout model-specific. ALC lightbar = 1038:1161 (`buf[2]=0x06`, zones 0-5).
- Test build 1.0.10.2 (worktree `..\M-Helper-strix`, branch `test/strix-point` @ 874f0c8, pushed; GitHub pre-release `test-stealth-a16-2` published 2026-12-09): report adds `[SteelSeries keyboard: report layout + GET_FEATURE (read-only)]` (value/button caps per report type + GET_FEATURE hex; vendor pages of 1038:1122 and 1038:2052 only); Keyboard RGB window shows a "STEELSERIES KEYBOARD TEST" card (Red/Green/Blue/White/Off → `KlcSetAll`, 525-B feature report, nothing saved) only when no Mystic Light keyboard and KLC MI_00 with 525-B feature + vendor page is found. Dump parser checked on the A18's Mystic Light (temporary build); KLC write NOT tested (no KLC here). Zip: `..\M-Helper-strix\release\M-Helper-1.0.10.2-test-stealth-a16.zip` (+ updated TEST-BUILD-README).
- Next: tester installs PawnIO, runs the colour test, resends the report.

## 2026-12-09 (v1.0.12: 14 languages + audit pass 11)
- Merged `feat/i18n` into main; `lang/*.json` replaced with the owner's revised set (13 files, 761 keys, 0 validator errors; wording not audited by request). `Lang.cs` + `lang/` are now part of main: wrap new UI text in `L.T(...)`.
- New UI strings without translations go in `TRANSLATIONS_TODO.md` (1 open: updater "not HTTPS" reason).
- Audit pass 11 (solo, NOT a line-by-line read of everything). Read in full: `Updater`, `Lang`, `FanLink`, `GameMode`, `MainForm.Game`, `MainForm.Power`, `Program`, `Hotkeys`, ETW session, `GpuTuning`, Intel apply path; every non-mechanical hunk of the i18n merge in all files (267 of 655); pattern scans over the rest. NOT re-read this pass: `MsiAcpi`, `RyzenSmu`, `SystemTuning`/`AppSettings`, `KeyboardRgb`, `FirmwareGpuSwitch` (covered by passes 1-10, only their i18n hunks checked), `Overlay` drawing, `Telemetry` samplers, `DisplayRefresh`, `HardwareReport`, most of `MainForm`/`FansPowerForm` and the other forms beyond their i18n hunks. Fixed (none reproduced on hardware; found by reading):
  - `FanFollowHotter.Stop` waits for an in-flight tick and the tick re-checks before writing (a tick could re-apply the raised tables after the plain curves were restored; same re-check keeps it out of `FanLink.Check`).
  - `GameWatcher`: no process handle (`OpenProcess(SYNCHRONIZE)` refused) no longer counts as "exited" (was a 3 s end / 10 s restart loop, each one a profile switch); pid→exe cache expires after 30 s (pid reuse).
  - `Updater`: final download URI must be https; `OFL-*.txt` in `AllowedFiles`; `build.ps1` local zip carries them too.
  - `UiFit` font cache key includes the unit.
  - Layout (harness `tools/AllForms.cs`, en de el ru ja tr zh-CN + large text: English pixel-identical): all 13 languages rendered (+ large text de ja ru el). Status labels in every window got `AutoEllipsis` (long translated messages were cut mid-line; hover shows all); Updates window hint grows to the lines it needs. Harness still lists those labels (it measures text, not the ellipsis). Layout checked with the harness (no hardware).
- Audit: reported, NOT changed (need a decision or real hardware): no global unhandled-exception handler (a throw on a pool thread ends the app; game crash recovery covers settings); update zip is trusted on TLS + version check only (no signature; code signing is the fix); `HotkeyService.Install` 3 s timeout path can leak the hook thread; `GpuTuning.SetClockLimit` reads nvidia-smi stdout before the timeout applies; `MsiUpdates.Fetch` reads the response without a size cap; `app.manifest` assemblyIdentity still says 1.0.5.0; game mode with `_acpi == null` marks a game active but applies nothing.
- README: Languages row with flag images (flagcdn.com; emoji flags don't render on Windows browsers), exe size ~1.4 MB (was ~490 KB; translations embedded).
- Backup before this work: `D:\AI Cloud Drive\Antigravity\Apps\M-Helper-backup-2026-12-09-pre-1.0.12`.
- Tested on the owner's A18 (2026-12-09), then tagged `v1.0.12`: real exe starts and reads EC / SMU / RGB / MUX (`--status` OK), main window correct in English and in Greek (`Ui.Language=el`, ini restored after), runs in the tray. Not exercised on hardware: follow-the-hotter stop (A18 fans are linked), game-mode handle fallback (needs such a game), in-app update to 1.0.12 from an older copy.
- Next: owner checks the UI in a few languages on the A18; tomek confirms #1; Strix report/EC bits (`test/strix-point` needs a rebase onto the i18n code).

## 2026-12-09 (v1.0.11 released: follow-hotter fan fix)
- Release = fan hysteresis fix (#1) + docs (antivirus note, MSI Center mic key). Translations (`feat/i18n`) and Strix test bits NOT in it.
- Replied to tomek on #1 asking him to update and test in Valorant.
- Next: tomek confirms; import redone translations; merge Strix report/EC bits when the tester reports.

## 2026-12-09 (i18n: owner wants a better translator)
- #1 FIXED (released in v1.0.11): tomek uses curve + follow-hotter; GPU fan cycled down/up in Valorant. Cause: floor used plain StepDuty, but the EC holds a step until temp falls a few °C under it, so the floor dropped while the CPU fan stayed up. `FanLink.StepIndexSticky` (6 °C hysteresis) + sanitized curves + lower floor only after ~16 s. Simulated OK; needs tomek on real hardware.
- (earlier) #1 tomek: fans even out, then GPU fan drops after ~a dozen s. Asked which mode (fixed+lock vs curve+follow-hotter) + screenshot. Suspects: fixed mode `MinSafeFanFloor` lifts only the hot chip's fan; follow-hotter tables overwritten (re-check only every 10 s).
- Owner will have another AI redo the translations. Export: `D:\AI Cloud Drive\Claude\Random\m-helper-i18n\m-helper-translations.md` (761 keys × 13 langs + code context) + `PROMPT.md` there (asks for `<code>.json` per language).
- Branch `feat/i18n` now also in this repo locally (from bundle); NOT merged into main. Next: drop the returned jsons into `lang/`, validate (`tools/validate.py`), merge, README languages + flags.

## 2026-12-08 (i18n: 14 UI languages — branch `feat/i18n`, LOCAL ONLY, not pushed, not in this folder)
- Clone in Claude scratch; backup bundle `D:\AI Cloud Drive\Claude\Random\m-helper-i18n\feat-i18n.bundle` (main..feat/i18n:
  17a2150, 1ec9d88, a46fc26, 8dab118, 996f048; needs main at 8eeb2c2). Test exe + per-language review logs + tools (validate.py, AllForms harness) in that folder.
- `Lang.cs`: `L.T` (English text is the key), `L.F`/`L.FI`, `L.N` (mark only; logic compares English), `L.English()` scope
  (hardware report always English); `lang/<code>.json` embedded by build.ps1. Settings → Language ("auto" = Windows UI
  language), restart via `--relaunch`. CLI stays English. Overlay drawing stays English (Orbitron/Tomorrow lack glyphs).
- Languages: es fr de it pt-BR pl tr ru el ja ko zh-CN zh-TW (761 keys each; translated + second-pass review; 0 validator errors).
- CJK use their Windows UI font (`L.UiFont`); `UiFit` shrinks text ≤25% when it doesn't fit (re-fits on TextChanged);
  `UiFit.HeaderSub` for window subtitles. English renders pixel-identical (harness) except Settings' new Language row.
- Adding UI text from now on: wrap it in `L.T(...)`, then add the key to every lang/*.json (missing keys fall back to English).
- Next: user tests the exe; merge into main (other agent must pause UI edits; `test/strix-point` will need a rebase); docs/Reddit
  replies quote English labels.

## 2026-12-08 (docs: antivirus note)
- README Quick Start step 2 + USER_GUIDE FAQ: antivirus / SmartScreen false positive (unsigned, admin, EC, PawnIO, updater) → VirusTotal, exception, "More info → Run anyway". Same text in this folder and GitHub main (8eeb2c2).
- Context: Reddit user's AV deletes M-Helper but not GhostDeck (github.com/wygodad/ghostdeck: Authenticode-signed via Azure Artifact Signing, WMI-only, no driver). Code signing is the real fix.

## 2026-12-08 (test build 1.0.10.1 for Stealth A16 AI+ — branch `test/strix-point`, NOT on main)
- Tester: Stealth A16 AI+ A3XWIG (MS-15FL, EC 15FLIMS1.103, Ryzen AI 9 HX 370 = Strix Point fam 26 mod 36, RTX 5080, SteelSeries 1038:1122 per-key).
- Branch commits 30dfc2b + 55eda41 (on v1.0.10): Strix detection (PawnIO installable); Strix tuning code in `RyzenSmu.ApplyStrixLocked` (RyzenAdj table: MP1 0x3B10928/978/998, STAPM 0x14 → PSMU 0x31 fallback, fast 0x15, slow 0x16, Tctl 0x19, CO 0x4C; self-test msg 0x1 first; cap 54 W) but gated OFF (`StrixTuningEnabled=false`); Strix card shows only PawnIO + "send report".
- Report adds `[AMD CPU power table]` (code name, SMU fw, read-only mailbox rsp/arg peek, PM table 4 KB as floats, ioctl errors printed) and `[HID interfaces: MSI, SteelSeries, ITE]` (zero-access open). EC: 0xD7=0x80 ("never set", per msi-ec) no longer locks EC; shows 100%. Worth merging into main regardless.
- Fake-SMU test: Fire Range / desktop command sequences unchanged. Zip includes TEST-BUILD-README.txt (steps + optional USBPcap keyboard capture).
- Published 2026-12-08 as GitHub pre-release `test-stealth-a16-1` (target 55eda41; "latest" still v1.0.10). Tester is on Reddit.
- Next: tester sends report → check PM table version, confirm mailbox, flip gate, real presets (15/25/35/54 W). Keyboard: needs pcap of SteelSeries GG.

## 2026-12-08 (issues)
- #3 closed: mic key stopped after boot on Crosshair 17 HX AI = MSI Center taking it over; uninstall fixed it. Note added to USER_GUIDE §5.
- #1: tester confirmed fans work (v1.0.9); replied pointing to "Both fans follow the hotter chip" (issue left open).

## 2026-12-08 (v1.0.10 released: Game mode + overlay fonts)
- Game mode (off by default, Settings → AUTOMATION): `GameMode.cs` (GameWatcher), `MainForm.Game.cs`, `GamesForm.cs`.
  Profile = PerModeKeys + UV/CO + `Game.Profile.Shift/.CoolerBoost`; everyday copy in `Game.Saved.*`; `Game.Active` persisted,
  crash recovery in `AppSettings.LoadFrom` (CPU apply pending at crash → profile CPU parts off, `Game.CpuCrash`).
  Detection: foreground presenter ≥10 fps for 10 s, not Never/NotGames (Always beats NotGames), Always / library path /
  fullscreen. Ends 3 s after exit, on unplug (`Game.OnlyAc`), when Never'd or disabled. Per-mode swap + battery/AC switching
  paused while a game holds settings. Switches serialized (`_switchGate`, `_switchPending`); no learn while start switch runs.
- ETW session shared (`OvlEtwFps.Shared` Acquire/Drain/Release) and now restarts itself if stopped from outside (a 2nd copy).
- Overlay font choice (owner picked): Default (Bahnschrift) / Orbitron (Black 900, fontsource static ttf; the Google
  variable ttf only gives the thin default weight in GDI+) / Tomorrow Bold. Bundled as exe resources (`fonts/`, OFL texts
  there), loaded with PrivateFontCollection.AddMemoryFont (`OvlFonts`), key `Ovl.Font`. Drawing moved into `OvlPainter`
  (shared by the in-game window and the new live preview in the Overlay window's LOOK card). Press Start 2P tried, dropped.
  build.ps1: Push-Location $dir + relative `/resource:fonts\x` (csc rejects a quoted path with spaces in /resource).
- Overlay outline: smooth black stroke (text shapes at 3x, 1 px outside, bicubic shrink) + crisp grid-fit letters on top;
  owner found stamped outline "photoshop-y" and the all-shape version soft (L blurry, 4 hole filled).
- Tested here: settings capture/restore/crash recovery (19 checks, temp ini); detection with GlTest via test hook
  `GameWatcher.ForegroundOverride` (windowed ignored, Always → start at 10 s, end 3 s after exit, Never blocks);
  real app end to end on owner's A18: Extreme→Balanced + CO -25→-10 during game, back to Extreme / -25 after. Owner ini restored.
  NOT tested: Intel undervolt path, real games, unplug during game, sleep during game.
- Owner is running the dev build (D:\...\M-Helper.exe), not the installed v1.0.9.
- Released v1.0.10 on request (tag push → Actions builds + publishes with .github/release-notes/v1.0.10.md). Zip now ships
  fonts/OFL-*.txt; THIRD_PARTY_NOTICES section 3 credits the fonts.
- Next: owner tries Game mode with a real game; watch issues for game detection misses.

## 2026-12-08 (v1.0.9 released)
- Fans: separate vs linked detection (tomek #1: CPU fan 2000 rpm above GPU fan). New `FanLink.cs`. Check = CPU flat 20 /
  GPU flat 100 for 15 s, ratio dCpu/dGpu rpm: <0.25 Separate, else Linked; dGpu<400 Unknown; then restores tables/mode.
  Owner's A18 (linked) measured 0.57 (+800/+1413 in 12 s; both fans follow the HIGHER setting). Can't be read from an EC dump
  (tomek's 15M3 has the same table layout). Asks first on first Fans+Power open (inline "Check now / Not now"; Not now sets LinkTried) (per EC fw: `Fan.Link`,
  `Fan.LinkFw`, `Fan.LinkTried`), "Check fans / Check again" button. Owner ini pre-set Linked (owner: don't test on his PC).
- Separate fans UI: two sliders + "Lock both fans to the same speed" (`Fan.Lock`, default on); curve tab "Same curve for both
  fans" (`Fan.CurveLock`) + "Both fans follow the hotter chip" (`Fan.FollowHotter`): MainForm `FanFollowHotter` every 2 s
  takes max(own-curve duty of each chip) as a floor for both tables, writes only on change (lowers after ~6 s), re-checks tables
  every 10 s (wake/mode re-apply), restores base curve when turned off. GPU live duty = EC 0x89.
- Tested here: classifier (real linked data → Linked; simulated → Separate/Unknown), StepDuty, both layouts screen-captured.
  NOT tested: Separate path on real hardware (needs tomek), follow-hotter writes.
- Overlay hotkey is now user-defined: Overlay window → button next to "Show / hide with a hotkey"; click, press combo
  (Ctrl/Alt/Shift + key, or F-key alone; Esc cancels). Keys `Ovl.HotkeyMods` (MOD_ bits Alt1 Ctrl2 Shift4) +
  `Ovl.HotkeyVk`; default Ctrl+Shift+Alt+O. Global hotkey is released while recording (OverlayService.SuspendHotkey).
- Tested: recorder via ProcessCmdKey probe (Ctrl+Alt+K, F10, Ctrl+Shift+5 saved; plain key refused; Esc cancels);
  installed app with Ctrl+Alt+K → RegisterHotKey from another process gets 1409 (taken), old combo free. Owner ini restored.
- Released v1.0.9 (hotkey recorder + fan detection). Replied to tomek on #1 asking him to run Check fans.
- Next: tomek's result on the separate-fan path (two sliders, follow hotter chip) — first real separate-fan hardware.

## 2026-12-07 (v1.0.8 released)
- Shipped: overlay, GPU tuning button, per-mode settings, battery/AC mode + Hz switching, BIOS/driver check. All opt-in.
- Overlay redone RivaTuner-style after owner feedback: drawn INSIDE the foreground game's client area (top-left/right),
  hidden when the game isn't in front; no panel by default (Ovl.Opacity default 0); label = row colour, values white
  (per-item colour overrides), small units; font Bahnschrift SemiBold (fallback Segoe UI Semibold); outline = text stamped
  in black at offsets r≤2 then grid-fit fill (GraphicsPath+pen outline looked blobby at small sizes); row 3 label = API.
- CPU watts on AMD: no MSR module needed — Windows PDH `\Energy Meter(RAPL_Package0_PKG)\Power` (mW) works on the 9955HX
  (~16-18 W idle). Used by the overlay when the Intel MSR path gives nothing.
- Tested on owner PC: battery/AC switch (Eco+60 / Extreme+240, popup), per-mode swap via EC D2 writes, GPU offsets
  +50/+100 + limit 2000 read back then reset, overlay on OpenGL test window (CPU %, temp, W, GPU temp/W/VRAM, FPS, API).
- Cost: idle WS 44→50 MB, private 33→27 MB, 0% CPU, threads 8→14; overlay on ≈ +30 MB WS, ~0.3% of one core. Exe 291→373 KB.
- Owner ini still has Ovl.Enabled=True (from testing) + his Auto.* choices.
- Next: user feedback; real DX12/Vulkan game check on a friend's machine; exclusive-fullscreen games may cover the overlay.

### Build notes (v1.0.8 work log)
- Owner asked (G-Helper gap list): 1-2 battery/plugged-in auto switching + refresh rate (opt-in, no clutter), 3 per-mode
  settings, 4 GPU tuning (own button), 5 overlay (3 rows, per-item toggles, font size, colour per item/row, top-left/right,
  GPU stats only while a game runs), 9 BIOS/driver check by exact model. Also: measure how much heavier the app gets.
- Done (compiles before overlay wiring): `AppSettings` extra store (`Area.Key=value` lines kept/round-tripped, GetExtra*/SetExtra;
  also fixes the "old version drops unknown keys" trap for new keys). ParseKey/AppendIniLines refactor (round-trip verified).
  Per-mode: `PerModeEnabled`, Capture/RestoreModeProfile (fan curve + Intel PL1/PL2/temp + Ryzen TDP/temp; UV/CO stay global),
  `MainForm.Power.cs` (partial): NoteShiftMode (from refresh + 3 s EC poll only when per-mode on), re-apply after 1.5 s,
  battery/AC via PowerModeChanged StatusChange, `Auto.*` keys. `DisplayRefresh.cs` (QueryDisplayConfig internal panel;
  this PC: \.\DISPLAY1 60/240 Hz). Settings: AUTOMATION card, GPU/Overlay button toggles (`Cat.GpuTuning`, `Cat.Overlay`).
  Main popup: 5-6 buttons → rows of 3. Tray: GPU Tuning…, Overlay…, BIOS && driver updates….
- Agents built: `GpuTuning.cs`/`GpuTuningForm.cs` (NVAPI Pstates20, keys `Gpu.*`, only Apply(0,0) tested), `MsiUpdates.cs`/
  `UpdatesForm.cs` (msi.com panel API; needs Sec-Fetch-* headers to pass Akamai; /r:System.Web.Extensions.dll).
  Overlay (`Telemetry.cs`, `Overlay.cs`, `OverlayForm.cs`, keys `Ovl.*`): ETW DxgKrnl id 184 FPS + API from loaded modules,
  PDH CPU%, NVML only while game + dGPU D0 (PowerData). Wired in MainForm.Features.cs. Tested vs OpenGL load only.
  Cost: overlay running ~0.5-1.6% of one core, WS 24→87 MB (private ~51 MB). Baseline v1.0.7 idle: WS 44 MB, private 33 MB, 0% CPU, 8 threads.
- Owner PC is AMD Ryzen 9 9955HX (not Intel): CPU power on overlay needs AMD energy MSR 0xC001029B — our PawnIO modules
  can't read it (would need PawnIO AMDFamily17 module = download, ask owner).
- Next: wire overlay, build, measure RAM/CPU before/after, test with owner (Hz switch, plug/unplug, per-mode swap — check
  PL/fan really reset when a mode's profile has them off, GPU offsets non-zero, overlay in a real game), docs, release v1.0.8.

## 2026-12-06 (v1.0.7)
- Keyboard RGB: own colours for Wave / Cycle (juniorventer #3 asked). `KeyboardRgbController.Apply(..., Color[] effectColors, ...)`
  overload: n colours spread evenly as keyframes 0..100, last = first (n ≤ 6 → ≤ 7 keyframes, same as rainbow; payload
  holds 10). One colour = colour→black→colour. Empty = old rainbow. ini `RgbEffectColors=FF0000,0000FF` (empty = rainbow).
  UI row "Wave / Cycle": Rainbow, colour slots (click = change, right-click = remove), +. Editing switches to Wave unless Cycle.
- Verified on owner's MS-1605: red/blue Wave, single cyan Wave, 3-colour Cycle all render right. Window render-checked.
- Mic key spam test on Vector A18: 55 presses in 8 s, every one toggled within ~20 ms → juniorventer's "stays off a while"
  not reproducible here; asked him what lags (popup / LED / taskbar icon) and whether another app also mutes.
- tomek (#1) confirmed Intel core/cache undervolt sliders work on real Intel.
- **Released v1.0.7** (zip verified: exe 1.0.7.0, 8 files). Replied on #3 (colours, mic questions) and #1 (hotkeys + colours, no roadmap: building what users ask).
- Next: answers from juniorventer (mic lag details; his kbd is MS-1603, colours untested there). Per-key (individual key colours): on hold until a per-key owner sends a hardware report + USB capture of MSI Center (owner's MS-1605 isn't per-key; its 24-zone mask could be mapped later without a dump).

## 2026-12-06 (v1.0.6)
- Hotkeys window (new `Hotkeys.cs`, `HotkeysForm.cs`): WH_KEYBOARD_LL hook, reacts only to vk 0xFF (MSI Fn keys),
  once per press, ignores injected, passes everything on. Skips actions while MSI_Center_Service / MSI Foundation
  Service / Micro Star SCM run. Map in ini `HotkeyMap=E071:MicMute,...` (absent = defaults), `HotkeysEnabled`,
  `HotkeyOsd`, `HotkeyMicLed` (absent = on only for EC fw `182L*`), category `CatHotkeys`. Click-through OSD popup.
- Vector A18 HX scan codes (MSI Center gone): Esc/FnLock E075, F5 mic E071, F6 BT E057, F7 MSI-head E011,
  Fn+Up fan key E03D (firmware already toggles Auto/Cooler Boost → default = show fan mode only), Fn+Down crosshair
  E073, Fn+Right screen-off E026 (default None, icon unconfirmed), Fn+Left = MediaPlayPause. Volume/touchpad/screen + kbd brightness (F8) never reach
  the hook. No MSI_Event WMI events fire. Default E011 (MSI key) = cycle performance mode (v1.0.6 re-published in place for this).
- Mic LED = EC 0x2C bit 1 (verified on 182LIMS1). Mute = Core Audio, all active capture endpoints.
- Eco (EC 0xD2=C2) turns the keyboard backlight off inside firmware; writing D3 (kbd level 80..83) or F5 doesn't
  relight it, only a real Fn+F8. Not fixable; documented.
- GPU TGP: `nvidia-smi -pl` refused ("not supported in current scope"); enforced limit follows mode: Extreme 140 W,
  Balanced 115 W, Eco 70 W (RTX 5070 Ti). Documented in FAQ.
- Intel undervolt split: Core + Cache sliders, "Cache same as core" (default on). ini `IntelUvCacheMv`, `IntelUvLinked`
  (old ini → linked). CLI `--uv-cache=`. Render-checked (scratch harness, forced Intel mode).
- Main popup action row becomes 2x2 when 4 buttons. Settings gets "Hotkeys Button" toggle (12 categories).
- Hook runs on its own thread + message loop (UI stalls can't get it dropped). `--uv-cache` requires `--uv`.
  README: Crosshair 17 HX AI (#3) added as community verified.
- Bluetooth on/off via WinRT needs SDK winmd at build time → key opens ms-settings:bluetooth instead.
- **Released v1.0.6** (zip verified: exe 1.0.6.0, 8 files). Replied on #1 (core/cache sliders, TGP numbers) and #3
  (Hotkeys + Add a key, LED opt-in, asked what lighting he misses).
- **Self-update verified for real:** v1.0.5 in Program Files → Check for updates → Update to v1.0.6 → restarted
  "Updated to v1.0.6", all files swapped, no .old left, admin-only ACL kept. Trap: an older version saving the ini
  drops keys it doesn't know (v1.0.5 dropped HotkeyMap) — restored by hand on the owner PC.
- Next: wait for tomek (undervolt on real Intel) and juniorventer (hotkeys on Crosshair, lighting wishes). Keyboard: MS-1605 zone mask (4 bytes,
  24 clusters) may allow per-zone colours — untested; ask juniorventer (MS-1603) what he misses.

## 2026-12-06 (v1.0.5)
- Self-update: footer link "Check for updates" → "Update to vX" → downloads release zip into memory, swaps files
  (*.new → current, old → *.old, rollback on failure), restarts with `--after-update` (waits 20 s for the mutex),
  new instance deletes *.old and refreshes the Program Files startup copy if it ran from elsewhere. Click-only
  (no auto-check). Tested: GitHub check + swap incl. the running exe (scratch v1.0.4 copy), restart handoff with a
  renamed mutex, footer render normal + large text. NOT tested: real elevated Program Files update (needs a v1.0.6).
  v1.0.5 release rebuilt again in place to include it.
- Intel CPU undervolt (experimental, untested on real MSI Intel hardware): Fans + Power slider -125..0 mV
  (default -50), core + cache via OC mailbox MSR 0x150, read-back ±2 mV, rollback on failure, "blocked" hint when
  BIOS Undervolt Protection is on. Saved as `IntelUvEnabled`/`IntelUvMv`, auto-applied with PL/temp. CLI `--uv=`.
  Hardware report shows current offsets. Applies instantly; 60 s guard only watches for a crash afterwards.
  Blocked undervolt (BIOS protection) does not fail PL/temp or untick auto-apply; it unticks itself + amber hint.
- Render check: Intel card forced on this AMD PC via a scratch harness → `release/ui-check_fans_intel_v1.0.5.png`.
- **Released v1.0.5** (workflow zip verified: exe 1.0.5.0 + 3 modules). Replied on #1 (startup guess, undervolt test steps).
- Undervolt slider now defaults to 0 mV (was -50). v1.0.5 release rebuilt in place (old release deleted, tag moved to 934adb1); zip verified.
- Release titles/notes: v1.0.4 + v1.0.5 were bare auto-notes; fixed on GitHub. Workflow now titles "M-Helper <tag>" and
  uses `.github/release-notes/<tag>.md` (write it BEFORE tagging), else auto-notes.
- Next: tomek98543 tests undervolt + Run on Startup on v1.0.5 (asked for exact error text and exe location).

## 2026-12-06 (later)
- tomek98543 (#1) confirmed HWiNFO-restart explanation; asked for Intel OC/undervolt; reported Run on Startup error in
  v1.0.4 ("unable to register the highest-privilege task"). Startup code unchanged since v1.0.0, so likely his setup.
  Guess: v1.0.4 unzipped by hand over `C:\Program Files\M-Helper` → exe owned by the user → elevated-task ACL check refuses.
- Committed locally as v1.0.5 (NOT pushed/released): when running from Program Files\M-Helper, re-secure folder + exe
  before registering; clearer refusal messages. README: Vector 16 HX AI → Community verified, Intel tuning ✅.
- OC/undervolt: pinned IntelMSR.bin 0.2.12 allows writes to 0x150 (OC mailbox = voltage offset/undervolt), 0x1AD/0x650
  (turbo ratios) and 0x620 (uncore). Works only if BIOS has Intel Undervolt Protection off. Not started.
- Next: get tomek's exact error text + where M-Helper.exe runs from; then release v1.0.5. Decide on undervolt feature.
- Synology Drive stalled on the locked, running `M-Helper.exe`. This PC's `blacklist.filter` now has
  `black_name = "M-Helper.exe"` under `[File]` (backup next to it). **Rule:** the exe never syncs; every
  `build.ps1` run also writes `release/M-Helper-build.zip` (exe + modules + docs), and that zip is what other PCs get.
  Other PCs that build or run M-Helper from the synced tree need the same filter line.
- Intel test on Lenovo IdeaPad 5 (i5-1035G1) passed: `release/INTEL-TEST-RESULTS.md` (raw files in `release/intel-test/`).
  PL1/PL2 + temp writes stick and are enforced under load; MMIO read matches HWiNFO "Dynamic"; 40 W shows the cap;
  Intel DTT did not rewrite anything. **Key finding:** HWiNFO reads PL1/PL2 "Static" only at startup, which
  explains "no change in HWiNFO". Fixed from the test: PL2 is raised to PL1 when PL1 > PL2; after Apply (GUI + CLI)
  a hint says to restart HWiNFO; USER_GUIDE has the same hint.
- **Released v1.0.4** (tag v1.0.4, workflow-built zip verified: exe 1.0.4.0 + all 3 modules). Replied on issue #1
  to tomek98543 (HWiNFO restart + ThrottleStop overwriting + power-mode cap + v1.0.4 notes).
- Replied on issue #3 (Crosshair 17 HX AI D2XWGKG, Ultra 9 275HX): Write Safety OK; 0 RPM was real (EC 0x71 duty
  and 0xC8-0xCB RPM all 0; factory curve 0% on low steps); MSI Center still running; TCC limit 80 °C.
- Next: wait for tomek98543's fresh report and #3's feedback; add Crosshair 17 HX AI to the README compatibility
  table once confirmed.

## 2026-12-05
- Intel feedback (Vector 16 HX AI, Ultra 9 275HX): "TDP change not seen in HWiNFO, PROCHOT doesn't work, wants 103 °C".
  Their report showed MSR 0x610 = 240/300 W and TCC = 103 °C, i.e. ThrottleStop's values, not M-Helper's.
- Done (committed locally, NOT pushed, NOT released):
  - Temp limit max 100 → 105 °C (still capped at the CPU's TjMax from MSR 0x1A2).
  - Read-only MMIO PL1/PL2 (MCHBAR 0x59A0) via signed `IntelMCHBAR.bin` (PawnIO.Modules 0.2.12, pinned SHA).
    The CPU obeys the lower of MSR and MMIO; MMIO is set by the power mode (HWiNFO "Dynamic"). PawnIO has
    no MMIO *write*, so M-Helper can't raise it — only show it ("power mode cap") and warn after Apply.
  - Fans + Power warns when something resets the applied limits (ThrottleStop / XTU / firmware).
  - Report: MMIO line, saved settings, other tuning software running (ThrottleStop, XTU, Intel DTT/IPF).
  - `--intel` CLI no longer needs MSI ACPI (works on any Intel laptop). `build.ps1 -Out <path>`.
- Test zip: `release/M-Helper-intel-test.zip` (untested on Intel; this PC is AMD).
- Next: owner tests on the 10th-gen i5 laptop (non-MSI) following `release/INTEL-TEST.md` (results go to
  `release/INTEL-TEST-RESULTS.md`); then bump version, push, release, and reply to the user. Ask that user whether
  ThrottleStop was running and for a fresh report with ThrottleStop closed right after Apply.
