# Audit findings, 2026-12-09 (audit of v1.0.13; fixed in v1.0.14)

**Status:** all 48 addressed in v1.0.14. Fully fixed except: #16 (popup scrolls when taller than the screen; scroll path not seen on a real small screen), #17 (FPS made robust, never reproduced), #18 (Check fans restores what it read; the built-in A18 fallback table is kept on purpose), #33 (NVAPI re-init after a driver update, untested). #44 was implemented as "Overlay category off = overlay off". See CHANGELOG 2026-12-09 for what was and was not tested.

Six read-only reviewers, one per code area, all files read in full. 48 findings after merging duplicates.
**[V]** = re-checked against the code in the main session. **[R]** = reviewer traced it, not re-checked. **[P]** = plausible, depends on timing or on Windows/firmware behaviour nobody ran.

## High

1. **[V] Per-mode profiles swap back and forth forever** — `MsiAcpi.cs:222`, `MainForm.cs:2395`, `MainForm.Power.cs:101`. `EcSnapshot.ShiftMode` defaults to `0`, not `Unknown` (-1); `ReadSnapshot` leaves it at 0 when the mode read is skipped or fails; `NoteShiftMode` only filters `Unknown`. Trigger: Settings → untick "Performance Mode", tick "Separate fan curve & CPU limits for each performance mode". Every refresh reports mode 0, every 3 s poll reports the real mode; each flip captures/restores profiles (`Mode.0.*`), re-applies fan curve + CPU limits, saves the ini, closes Fans + Power. Also fires once on any failed EC batch with the card shown. Found independently by two reviewers. `FanMode` has the same default.
2. **[V] A partly successful CPU apply turns the crash guard off** — `SystemTuning.cs:1083-1092` (Ryzen), `1135-1144` (Intel). On `!res.Ok` the pending flag is cleared and the 60 s timer stopped, but `Ok` is false whenever any part failed (`RyzenSmu.cs:645`, `IntelMsr.cs:833`) even though other parts were written. Trigger: Intel with BIOS-locked PL1/PL2 plus undervolt on auto-apply: undervolt is written, result is "failed", guard cleared; an unstable undervolt then crash-loops at every logon. Also stops the timer of an earlier good apply.

## Medium

3. **[V] Curve editor shows and saves the "follow the hotter chip" raised tables** — `FansPowerForm.cs:611`, `764-765`, `1640-1656`. Boxes are filled from the live EC tables, which the follower has raised; Apply saves them as the user's curve, so fans never go below that again.
4. **[V] Manual speed below 60% is saved non-flat, so the follower runs on manual speeds** — `FansPowerForm.cs:1577-1592`, `FanLink.cs:186`. 30% is saved as [30,30,30,30,40,50,60] (safety floor); follower only skips flat curves. CPU 30% / GPU 80% → CPU fan raised to 80% while the label says "Manual 30%".
5. **[R] Mouse wheel / arrow / Home / End on a fan slider apply the wrong value** — `FansPowerForm.cs:671-680`, `1415-1441`, `1701-1704`, `1798-1813`. No "dragging" flag on those inputs, so the change handler snaps the slider back to the live speed (or 150 in Cooler Boost) before the apply reads it. End in Auto at 45% writes 45%; one wheel notch in Cooler Boost writes 150% manual and turns Cooler Boost off.
6. **[R] "Switch Back to Auto" works during "Check fans"** — `FansPowerForm.cs:785-791`, `1877-1879`. The 15 s test then measures in Auto, can save a wrong Linked/Separate answer, and restores the earlier mode afterwards although the UI said Auto.
7. **[V] Quitting within 60 s of a CPU apply is treated as a crash** — `SystemTuning.cs:1194-1206`; `MarkCleanShutdown` is only called on Windows shutdown and self-update (`MainForm.cs:1126`, `1135`, `1583`), not on tray Quit or the language restart. Next start turns startup auto-apply off and shows "PC crashed after CPU tuning".
8. **[V] A finished update does not restart the app if a sub-window is open** — `MainForm.cs:1583-1596`, `2906-2918`, `Program.cs:111-122`. New exe is started and the guard cleared before `ExitApp`, which returns early while `_modalOpen` or a GPU switch is in progress. New instance waits 20 s and quits; old version keeps running with "Updating…". Found by two reviewers.
9. **[V] A failed update swap can delete a support file** — `Updater.cs:213-246`, `261-276`. A file is added to `swapped` only after both renames; if cur→`.old` works and `.new`→cur fails, rollback skips it (only the exe is special-cased) and `CleanupLeftovers` later deletes the `.old`, e.g. `RyzenSMU.bin` is gone. Narrow window.
10. **[V] nvidia-smi timeout never fires and the GPU lock is held meanwhile** — `GpuTuning.cs:305-308`. `ReadToEnd()` runs before `WaitForExit(20000)`. If nvidia-smi hangs, the worker holds `Gate` forever; the UI thread takes `Gate` in `GpuTuningForm.cs:110`/`304` and freezes.
11. **[V] A GPU clock limit can stay active after the user removes it** — `GpuTuning.cs:345-346`, `GpuTuningForm.cs:272-274`. `ApplySaved` never sends `-rgc`; the form only sets/clears the limit when the offset apply succeeded. Settings say "No limit", the driver keeps the cap until reboot. Found by two reviewers.
12. **[V] Stopping "follow the hotter chip" (or quitting) turns Cooler Boost off** — `FanLink.cs:213-219`, `MsiAcpi.cs:886-893`. `Stop(true)` re-applies the plain curve without checking the EC state; that clears Cooler Boost and forces Advanced mode.
13. **[V] Game end forces the battery/plugged-in mode over a manual choice** — `MainForm.Game.cs:181`, `257`, `MainForm.Power.cs:174-207`. `CheckPowerSource(true)` runs even when the power source never changed. Plugged in, AC mode = Extreme, user chose Balanced: "back to Balanced", then Extreme 5 s later.
14. **[V] Overlay stays hidden although it is switched on** — `Overlay.cs:599-600`. `_visible = false` (hidden by hotkey) is only reset when the overlay is disabled. Hide with the hotkey, then turn the hotkey off or record one another app owns → never drawn until untick/re-tick or restart.
15. **[R] Overlay process-name cache never expires (PID reuse)** — `Telemetry.cs:539-548`, `557`, `441-449`. GameWatcher got a 30 s expiry in pass 11, the overlay copy did not. A reused PID makes the shell look like a game again (Start/Search is larger than 400×300, so the size check does not help), or makes a game look like shell for the session; the API label (DX12/Vulkan) can also be the previous game's.
16. **[P] Popup can be taller than the screen at 150% text** — `MainForm.cs:1850`, `2328-2334`. About 1183 px needed at 125% DPI × 1.5 text vs about 1032 px work area on 1080p; no scrolling, so status line, Run on Startup, update link and Quit are unreachable.
17. **[P] FPS window equals the ETW delivery interval** — `Telemetry.cs:90-100`, `564-570`. Flush timer left at 0 (1 s batches), frames counted on arrival, window about 1.0 s. Drift gives a doubled FPS for a tick, or 0 (overlay blinks off, GPU reader shut down).
18. **[P] Back to Auto/Silent can write the A18's hard-coded fan table on other models** — `MsiAcpi.cs:423`, `988-991`, `FanLink.cs:101-102`. The stock table is captured only while in Auto; if M-Helper started in Silent/Advanced, `RestoreAutoFanMode` writes the built-in A18 defaults.

## Low

19. **[V] Intel: PL2 can be raised to an unclamped firmware PL1** — `IntelMsr.cs:670-692`. Only PL2 ticked → `targetPl1 = curPl1` unclamped; firmware PL1 = 0x7FFF makes PL2 4095 W, bypassing `MaxPl2W`.
20. **[R] Intel: PL2 below PL1 triggers "Something changed your limits again"** — `FansPowerForm.cs:1267-1268`, `1283`. Hardware raises PL2 to PL1 by design, the form remembers the slider value and then reports a mismatch.
21. **[R] "Same curve for both fans" can be bypassed** — `FansPowerForm.cs:775`, `803-804`, `1587-1591`, `1636-1642`. Copy only runs while the curve panel is visible; Apply never re-checks the lock.
22. **[P] A fan reading started before an apply can overwrite the new state** — `FansPowerForm.cs:1492-1501`, `1596-1600`. Confirmed variant: after "Check fans" switches one↔two sliders, the new sliders keep stale values.
23. **[P] "Switch Back to Auto" does not stop the follower first** — `FansPowerForm.cs:791`. An in-flight follower tick can write raised tables after Auto is restored.
24. **[R] Two-slider label says "Manual 40%" during Cooler Boost** — `FansPowerForm.cs:1790` vs `1798` (checks in the opposite order to the one-slider code).
25. **[P] Extra window: a second toggle during a refresh shows stale state** — `ExtraForm.cs:146`, `163`, `260`, `288-289`.
26. **[R] Keyboard RGB: new state shown and saved before the write is checked** — `KeyboardRgbForm.cs:442`, `451-460`.
27. **[R] Fan-link check ignores restore failures** — `FanLink.cs:97-103`. "Put everything back" is shown even if the restore write failed (fans left at CPU 20% / GPU 100%).
28. **[R] The "read-only" hardware report can rewrite the live ini** — `HardwareReport.cs:251`. `AppSettings.Load()` runs crash-guard/game recovery and saves from a second instance; report can show Auto-apply OFF wrongly. Instance never disposed.
29. **[P] `HidD_*` return types declared as 4-byte bool** — `KeyboardRgb.cs:113-132`. BOOLEAN is 1 byte; a failed `HidD_SetFeature` can read as success.
30. **[P] MUX rollback does not check the 0xD1 clear** — `FirmwareGpuSwitch.cs:175`, `185`. "Restored" message while the EC may still hold the request.
31. **[P] Fast Startup detection reads only `HibernateEnabled`** — `FirmwareGpuSwitch.cs:200-212`. Missing value → warning omitted though Fast Startup may be on.
32. **[P] Intel TCC-offset lock checked on bit 30; Linux uses bit 31** — `IntelMsr.cs:466`, `749`, `764`. Wrong "locked/unlocked" text; read-back still catches a failed write.
33. **[P] NVAPI setup runs once even if it failed** — `GpuTuning.cs:70-71`. A driver update while the tray runs breaks GPU tuning until restart.
34. **[R] One shared CPU-power baseline for all callers** — `IntelMsr.cs:525-535`. Overlay tick just before the report → report prints "unavailable (MSR 0x611 read failed)".
35. **[P] ini integers use the current regional format** — `SystemTuning.cs:936-955`, `991`, `828-866`. A changed negative sign makes `RyzenCoAllCore=-10` fall back to the default -25.
36. **[R] `--report` without a file always exits 0** — `Program.cs:210-214`.
37. **[R] Two holes in the modal guard** — `MainForm.cs:1604` (language-restart box does not set `_modalOpen`: tray Settings/Quit still work under it), `2871-2873` (sub-window opened during a GPU handshake).
38. **[V] Fans + Power button label flips every refresh** — `MainForm.cs:2432` vs `1786`. Two different "compact row" rules; with 5 buttons the long label is put into a narrow button.
39. **[R] A user action's refresh is dropped while one is running** — `MainForm.cs:2348`, `2713-2718`. Battery slider released at 70 snaps back to 60 until the next tick.
40. **[P] Game crash recovery skips the undervolt reset** — `MainForm.Game.cs:253`, `SystemTuning.cs:456-463`. App killed within 60 s of a game UV/CO: offset stays applied, UI shows it off.
41. **[V] Games list: untick then re-tick loses a manually added game** — `GamesForm.cs:120-121`. Re-tick removes it from Never but does not put it back in Always.
42. **[V] A saved refresh rate is erased on Save** — `SettingsForm.cs:418-422`, `477-478`. If the rate is not in the list (lid closed, second screen only), it shows "don't change" and Save writes 0.
43. **[P] NVIDIA GPU is read while no game is in front** — `Telemetry.cs:588-613`. A background presenter (video, wallpaper) counts as the game for sensor reads; contradicts USER_GUIDE "only read while a game is running".
44. **[R] Unticking "Overlay Button" in Settings does not stop the overlay** — `MainForm.Features.cs:35-51`, `SettingsForm.cs:472`. May be intended (CHANGELOG calls it a button toggle).
45. **[V] Overlay hotkey recorder accepts Shift + letter** — `OverlayForm.cs:302`. Shift+O is then swallowed in every app.
46. **[P] A slow hook-thread start can crash the app** — `Hotkeys.cs:188`, `199-200`. After the 3 s wait, `ready.Close()`; the thread's later `ready.Set()` throws on a background thread. Without the crash: two hooks, Fn keys fire twice.
47. **[R] Overlay preview is 1.5× larger than the real overlay with "aA 150%"** — `OverlayForm.cs:59`, `196` vs `Overlay.cs:225`.
48. **[P] Esc on an open dropdown closes the Settings window** — `SettingsForm.cs:87`.

## Came out clean
RyzenSmu (ranges, CO encoding, units, mailbox), Intel undervolt and PL math, DisplayRefresh, NVAPI and other x64 struct layouts, Lang.cs and all 13 translation files (placeholders match), updater version/HTTPS checks, MsiUpdates, UpdatesForm, CLI argument checks, GDI disposal in the main window and overlay, PawnIO install flow.
