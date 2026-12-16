# Translations to do

New UI strings added in English that are not yet in `lang/*.json`. Until a key is added, that string shows in
English in every language (missing keys fall back to English). The key is the English text, exactly as written.

To finish one: add `"<English>": "<translation>"` to each of the 13 files in `lang/`, then run
`tools/validate.py` (in `D:\AI Cloud Drive\Claude\Random\m-helper-i18n\tools`) and delete the row here.

## Open (not released yet: keyboard RGB speed slider, lighting that follows load / temperature)

| Key (English) | Where | Context |
|---|---|---|
| `Effect follows:` | `KeyboardRgbForm.cs`, label | Left of the drop-down that picks what switches the effect. |
| `Busy effect:` | `KeyboardRgbForm.cs`, label | Effect used while the PC is busy or hot. |
| `Switch at:` | `KeyboardRgbForm.cs`, label | Slider: where the busy effect starts. |
| `Speed follows:` | `KeyboardRgbForm.cs`, label | Left of the drop-down that picks what the effect speed follows. |
| `Fastest:` | `KeyboardRgbForm.cs`, label | Slider: speed at full load. |
| `Brightness follows:` | `KeyboardRgbForm.cs`, label | Left of the drop-down that picks what the brightness follows. |
| `Brightest:` | `KeyboardRgbForm.cs`, label | Slider: brightness at full load. |
| `Colour follows:` | `KeyboardRgbForm.cs`, label | Left of the drop-down that picks what the colour follows. |
| `Colours:` | `KeyboardRgbForm.cs`, label | The 2-6 colours the colour moves along. |
| `Presets:` | `KeyboardRgbForm.cs`, label | Two buttons that set the colours. |
| `Temperature range:` | `KeyboardRgbForm.cs`, label | Two drop-downs (°C) with "to" between them. |
| `to` | `KeyboardRgbForm.cs`, label | Between the two temperatures: "40 °C to 90 °C". |
| `FOLLOW THE PC` | `KeyboardRgbForm.cs`, card heading | Upper case like the other card headings. |
| `Fixed` | `KeyboardRgbForm.cs`, drop-down item | Does not change on its own. |
| `CPU load` | `KeyboardRgbForm.cs`, drop-down item |  |
| `GPU load` | `KeyboardRgbForm.cs`, drop-down item |  |
| `CPU or GPU load (higher)` | `KeyboardRgbForm.cs`, drop-down item | Whichever of the two is busier. |
| `CPU temperature` | `KeyboardRgbForm.cs`, drop-down item |  |
| `GPU temperature` | `KeyboardRgbForm.cs`, drop-down item |  |
| `CPU or GPU temperature (hotter)` | `KeyboardRgbForm.cs`, drop-down item | Whichever of the two is hotter. |
| `Blue, orange, red` | `KeyboardRgbForm.cs`, button | Colour preset. |
| `Blue, green, red` | `KeyboardRgbForm.cs`, button | Colour preset. |
| `Breathing, Cycle and Wave speed. 0% is the slowest, 100% the fastest.` | `KeyboardRgbForm.cs`, tooltip | Speed slider. |
| `Switch to the busy effect when the PC gets busy or hot, and back when it calms down.` | `KeyboardRgbForm.cs`, tooltip |  |
| `Where the busy effect starts: a share of the load, or of the temperature range below.\nIt goes back a little lower, so it does not flicker at the edge.` | `KeyboardRgbForm.cs`, tooltip | \n = line break |
| `Breathing, Cycle and Wave go from the Speed slider (idle) to Fastest (full load or the top of the temperature range).\nM-Helper must be running; the keyboard keeps the slider speed after a restart.` | `KeyboardRgbForm.cs`, tooltip | \n = line break |
| `Speed at full load. Below the Speed slider, the effect slows down as the PC gets busy.` | `KeyboardRgbForm.cs`, tooltip |  |
| `The lighting goes from the Brightness slider (idle) to Brightest (full load or the top of the temperature range).\nM-Helper must be running; the keyboard keeps the slider brightness after a restart.` | `KeyboardRgbForm.cs`, tooltip | \n = line break |
| `Brightness at full load. Below the Brightness slider, the lighting dims as the PC gets busy.` | `KeyboardRgbForm.cs`, tooltip |  |
| `Static, Breathing, Wave and Cycle take a colour along the colours below, left at idle, right at full load or the top of the temperature range.\nWave and Cycle run in that one colour. M-Helper must be running.` | `KeyboardRgbForm.cs`, tooltip | \n = line break |
| `Click to change this colour, right-click to remove it. Left is idle, right is full.` | `KeyboardRgbForm.cs`, tooltip | A follow colour. |
| `Add a colour at the hot end (up to {0}).` | `KeyboardRgbForm.cs`, tooltip | {0} = 6 |
| `The colours the keyboard runs through; the mark shows where it is now.` | `KeyboardRgbForm.cs`, tooltip | The colour bar. |
| `At this temperature and below, anything following a temperature is at its idle end.` | `KeyboardRgbForm.cs`, tooltip | Low temperature drop-down. |
| `At this temperature and above, anything following a temperature is at its full end.` | `KeyboardRgbForm.cs`, tooltip | High temperature drop-down. |
| `Keep at least {0} colours.` | `KeyboardRgbForm.cs`, status | {0} = 2 |
| `Lighting is fixed.` | `KeyboardRgbForm.cs`, status | Every drop-down set back to Fixed. |
| `Lighting follows the PC once it is on.` | `KeyboardRgbForm.cs`, status | A sensor was picked while the lighting is off. |
| `The busy effect is the effect already on: pick another one to switch to.` | `KeyboardRgbForm.cs`, status |  |
| `Speed follows the PC in Breathing, Cycle and Wave.` | `KeyboardRgbForm.cs`, status | A speed sensor was picked while the effect is Static. |
| `Lighting follows the PC while M-Helper runs (not saved to the keyboard).` | `KeyboardRgbForm.cs`, status |  |
| `Now {0}: {1}` | `KeyboardRgbForm.cs`, status | Live readout. {0} = readings ("GPU 63°C, CPU load 41%"), {1} = what the keyboard shows ("Wave, speed 70%"). |
| `Now {0}` | `KeyboardRgbForm.cs`, status | Same, when only the colour follows. |
| `Following the PC: waiting for the first reading...` | `KeyboardRgbForm.cs`, status |  |
| `speed {0}%` | `KeyboardRgbForm.cs`, status | Lower case, inside "Now". |
| `brightness {0}%` | `KeyboardRgbForm.cs`, status | Same |
| `CPU load {0}%` | `KeyboardRgbLive.cs`, status | Reading, inside "Now". |
| `GPU load {0}%` | `KeyboardRgbForm.cs`, status | Same |
| `load {0}%` | `KeyboardRgbForm.cs`, status | Same: the higher of CPU and GPU load |
| `CPU {0} °C` | `KeyboardRgbForm.cs`, status | Same |
| `GPU {0} °C` | `KeyboardRgbForm.cs`, status | Same |
| `hottest {0} °C` | `KeyboardRgbForm.cs`, status | Same: the hotter of CPU and GPU |

## Open (not released yet: desktop overlay, RAM row)

| Key (English) | Where | Context |
|---|---|---|
| `Stats overlay` | `OverlayForm.cs`, window title | Title of the overlay settings window (both tabs). |
| `In game` | `OverlayForm.cs`, tab | Tab button: settings of the overlay drawn inside games. |
| `Desktop (floating)` | `OverlayForm.cs`, tab | Tab button: settings of the small movable stats panel for the desktop. |
| `Show the desktop overlay` | `OverlayForm.cs`, checkbox | Turns the desktop panel on. |
| `Keep on top of other windows` | `OverlayForm.cs`, checkbox | Same as the pin on the panel. |
| `Kept on top.` | `OverlayForm.cs`, status | After ticking the box above. |
| `Not kept on top.` | `OverlayForm.cs`, status | After unticking it. |
| `Reset position` | `OverlayForm.cs`, button | Moves the panel back to the top-right corner. Button is sized to fit the text. |
| `Moved back to the top-right corner.` | `OverlayForm.cs`, status | After Reset position. |
| `The in-game overlay already uses that key. Pick another one.` | `OverlayForm.cs`, status | Hotkey recorder, desktop tab. |
| `The desktop overlay already uses that key. Pick another one.` | `OverlayForm.cs`, status | Hotkey recorder, in-game tab. |
| `RAM used` | `Overlay.cs`, item | Checkbox: memory in use, in GB. |
| `RAM load` | `Overlay.cs`, item | Checkbox: memory in use, in %. |
| `asleep` | `Overlay.cs`, panel text | Shown after "GPU" on the panel while the NVIDIA GPU sleeps. Short, lower case. |
| `Hotkey {0} is already used by the in-game overlay.` | `Overlay.cs`, status | {0} = key combo like Ctrl+Shift+Alt+D. |
| `Unpin (stop keeping on top)` | `Overlay.cs`, right-click menu | Panel menu item. |
| `Pin (keep on top of other windows)` | `Overlay.cs`, right-click menu | Panel menu item. |
| `Overlay settings...` | `Overlay.cs`, right-click menu | Opens the overlay window on the desktop tab. |
| `Hide ({0} shows it again)` | `Overlay.cs`, right-click menu | {0} = key combo. |
| `Turn off the desktop overlay` | `Overlay.cs`, right-click menu | Unticks Show the desktop overlay. |

## Open (added in v1.0.31, GPU Curve Lab card)

| Key (English) | Where | Context |
|---|---|---|
| `GPU CURVE LAB` | GpuTuningForm card heading | All caps like the other card headings |
| `GPU Curve Lab` | download question title | App name; keep in English |
| `Open GPU Curve Lab` | card button |  |
| `Download GPU Curve Lab` | card button when not found |  |
| `Looking for GPU Curve Lab...` | card, while searching |  |
| `Not found. GPU Curve Lab finds the lowest stable voltage for each GPU clock and applies it (less heat and fan noise).` | card text when not found |  |
| `Automatic undervolting for NVIDIA RTX GPUs, a separate free app by the same author.\nM-Helper only starts it and shows what it applied.` | button tooltip | \n = line break |
| `Download GPU Curve Lab from its GitHub page ({0})?\n\nIt is saved in a GpuCurveLab folder next to M-Helper and checked against the release's SHA-256 before it runs. It updates itself after that.` | download question | {0} = GitHub link; keep "GpuCurveLab" as is (folder name) |
| `Checking the latest release...` | card |  |
| `Downloading GPU Curve Lab... {0} %` | card | {0} = percent |
| `Downloaded and verified. Starting GPU Curve Lab...` | card |  |
| `Download failed: {0}` | card | {0} = one of the lower-case reasons below |
| `Could not start GPU Curve Lab: {0}` | card | {0} = Windows error text |
| `No lab curve applied. The GPU runs its stock curve.` | card, `CurveLabLink.StateText` |  |
| `Lab memory clock: {0}{1} MHz` | card, `CurveLabLink.StateText` | Only a memory clock applied, no curve. {0} = "+" or nothing, {1} = offset. |
| `Lab curve: {0} MHz at {1} mV` | card | {0} = clock, {1} = voltage |
| `memory {0}{1} MHz` | card, after a · | {0} = + or empty, {1} = offset |
| `reapplied at startup` | card, after a · |  |
| `not reapplied at startup` | card, after a · |  |
| `no release with a verifiable download was found` | download error | lower case, no full stop |
| `the GpuCurveLab folder is a link` | download error | same |
| `the download was redirected away from GitHub` | download error | same |
| `the download is far larger than the app` | download error | same |
| `the download is incomplete` | download error | same |
| `the download does not match the release's SHA-256` | download error | same |
| `the downloaded file is not GPU Curve Lab` | download error | same |

## Open (not released yet: undervolt message detail)

| Key (English) | Where | Context |
|---|---|---|
| `Undervolt not applied: {0} is running and uses the same CPU setting. Exit it completely (in ThrottleStop also choose "Do not save voltages"), restart Windows, then try again.` | `IntelMsr.cs`, `UvOtherToolHint` | Fans + Power status line after Apply. {0} = "ThrottleStop" or "Intel XTU" (names, not translated). Keep "Do not save voltages" in English: it is ThrottleStop's own option text. |
| `the core offset did not stick` | `IntelMsr.cs` | In brackets after the "Undervolting is blocked..." sentence. Lower case, no full stop. |
| `the core offset stuck, the cache offset did not (core put back)` | `IntelMsr.cs` | Same place. |
| `the CPU did not answer the voltage query` | `IntelMsr.cs` | Same place. |

## Open (added in v1.0.36, Alpha 15 keyboard + hotkey)

| Key (English) | Where | Context |
|---|---|---|
| `Next keyboard lighting effect` | `Hotkeys.cs`, action list | Hotkey action: steps the keyboard lighting to its next effect (e.g. the Alpha 15's F8 key). |
| `Keyboard RGB error` | `MainForm.cs`, status | Prefix when that hotkey could not change the lighting. |

## Open (added in v1.0.25, Alpha 15 support)

| Key (English) | Where | Context |
|---|---|---|
| `EC sanity check failed (mode 0x{0:X2}, fan mode 0x{1:X2}); writes locked to protect hardware.` | `MsiAcpi.cs`, `WriteDisabledReason` | Status line on older MSI laptops (WMI data blocks) when the performance mode or fan mode byte reads an unexpected value. `{0}` / `{1}` are hex bytes, keep `0x{0:X2}` as is. |

## Open (added in v1.0.24, OLED care)

| Key (English) | Where | Context |
|---|---|---|
| `OLED CARE` | `ExtraForm.cs`, card title | Extra Settings card title, capitals like the other card titles. "OLED" stays as is. |
| `Pixel shift after` | `ExtraForm.cs`, OLED card | Checkbox text, followed by a minutes drop-down and "minutes idle": the three read as one sentence ("Pixel shift after [3] minutes idle"). |
| `minutes idle` | `ExtraForm.cs`, OLED card | Label after the minutes drop-down (see "Pixel shift after"). |
| `While you are away, every window moves by 1 pixel every few seconds and goes back when you return.` | `ExtraForm.cs`, OLED card | Small grey note under the checkbox. Two lines at most. |
| `Move the whole screen, taskbar too (experimental)` | `ExtraForm.cs`, OLED card | Checkbox. One line. |
| `Uses the Windows magnifier at about 0.2 % zoom, so the picture can look slightly softer while it is shifted.` | `ExtraForm.cs`, OLED card | Small grey note under the whole-screen checkbox. Two lines at most. |
| `Test now (20 seconds)` | `ExtraForm.cs`, OLED card | Button. |
| `Pixel shift ON.` | `ExtraForm.cs` | Status line after the checkbox is ticked. |
| `Pixel shift OFF.` | `ExtraForm.cs` | Status line after the checkbox is cleared. |
| `Pixel shift starts after {0} minutes idle.` | `ExtraForm.cs` | Status line after the minutes change. {0} = number. |
| `Pixel shift moves the whole screen.` | `ExtraForm.cs` | Status line after the whole-screen checkbox is ticked. |
| `Pixel shift moves the windows.` | `ExtraForm.cs` | Status line after the whole-screen checkbox is cleared. |
| `Could not save the setting.` | `ExtraForm.cs` | Status line when the settings file could not be written. |
| `Testing: watch the windows move for 20 seconds...` | `ExtraForm.cs` | Status line while the test runs. |
| `Testing: watch the whole screen move for 20 seconds...` | `ExtraForm.cs` | Status line while the test runs (whole-screen mode). |
| `Test done: {0} windows moved and all are back in place.` | `OledCare.cs` | Status line after the test. {0} = number. |
| `Test done: {0} windows moved, {1} did not go back.` | `OledCare.cs` | Status line after the test. {0}, {1} = numbers. |
| `Test done. Did the whole screen move, taskbar too?` | `OledCare.cs` | Status line after the whole-screen test: a question to the user. |
| `Test done: Windows refused to move the screen.` | `OledCare.cs` | Status line when Windows did not accept the whole-screen shift. |

## Open (added in v1.0.23)

| Key (English) | Where | Context |
|---|---|---|
| `Your saved curve, not in use now. Click Apply Custom Curves to use it.` | `FansPowerForm.cs`, `SetFanTab` | Hint under the fan curve editor (Fans + Power, curve tab) when a curve is saved but fans are on Auto / Silent. "Apply Custom Curves" is the button's text: use the same translation as that button. Keep it about this length (one line). |

## Open (added 2026-12-12, msi-ec layouts, v1.0.22 update)

| Key (English) | Where | Context |
|---|---|---|
| `This EC keeps its settings at other addresses (msi-ec layout {0}); writes locked until M-Helper supports it.` | `MsiAcpi.cs`, `WriteDisabledReason` | Why EC writes are locked, shown where the other lock reasons show. {0} = a layout name such as `G1_2`: keep as is. "msi-ec" is a Linux driver's name: do not translate. |

## Open (added in v1.0.12)

| Key (English) | Where | Context |
|---|---|---|
| `The download link is not secure (not HTTPS).` | `Updater.cs`, `DownloadAndInstall` | Reason shown inside "Download failed ({0})" in the main window's status line, when the GitHub download redirects to a non-HTTPS address. Very rare. One sentence, ends with a full stop. Keep "HTTPS" as is. |

## Open (added in v1.0.14)

| Key (English) | Where | Context |
|---|---|---|
| `Add Ctrl or Alt (only F-keys work alone or with Shift).` | `OverlayForm.cs`, hotkey recorder | Status line in the Overlay window when the recorded hotkey has no Ctrl/Alt and is not an F-key. Replaces `Add Ctrl, Alt or Shift (only F-keys work alone).`, which is no longer used (its rows can be removed from `lang/*.json`). |

## Open (added 2026-12-10, GPU Curve Lab check, not released)

| Key (English) | Where | Context |
|---|---|---|
| `GPU Curve Lab is running a scan.` | `GpuTuning.cs`, `CurveLabInUse` | Second sentence of the notice in the GPU tuning window. "GPU Curve Lab" is a separate app's name: do not translate it. |
| `GPU Curve Lab has a curve applied ({0} MHz at {1} mV). Press "Reset to stock" there to use M-Helper's GPU tuning again.` | `GpuTuning.cs`, `CurveLabInUse` | Same place. {0} = clock, {1} = voltage. "Reset to stock" is a button in GPU Curve Lab (English-only app): keep it in English, in quotes. |
| `GPU Curve Lab has a memory clock applied ({0}{1} MHz). Press "Reset to stock" there to use M-Helper's GPU tuning again.` | `GpuTuning.cs`, `CurveLabDetail` | Same place. {0} = "+" or nothing, {1} = memory offset. |
| `M-Helper's GPU tuning is off while GPU Curve Lab controls the GPU.` | `GpuTuning.cs`, `CurveLabNotice` | First sentence of that notice; also the error returned by Apply / clock limit. |
| `GPU Curve Lab is controlling this GPU` | `GpuTuningForm.cs`, `LabBanner` | Amber title of the box at the top of the GPU tuning window. Short. |
| `M-Helper's GPU offsets, clock limit and "Apply on startup" are paused here, so they can't wipe the lab's settings. Your saved values are kept.` | `GpuTuningForm.cs`, `LabBanner` | Body of that box. "Apply on startup" = the checkbox below it: use the same words as that checkbox's translation. |
| `Locked while GPU Curve Lab controls the GPU (see above).` | `GpuTuningForm.cs` | Status line under the buttons while the box is shown. |

## Open (added 2026-12-12, MUX mode from the EC)

| Key (English) | Where | Context |
|---|---|---|
| `Active: {0} (switch it in MSI Center)` | `MainForm.cs`, GPU card status line | Older MSI laptops (Alpha 17) where M-Helper can read the GPU mode but not switch it. `{0}` = "MSHybrid" or "Discrete" (already translated). Keep "MSI Center" as is. |

## Open (SteelSeries keyboard support, not released yet)

All in the Keyboard RGB window unless noted; shown only on laptops with a SteelSeries per-key keyboard (`1038:1122`).

| Key (English) | Where | Context |
|---|---|---|
| `WHITE BALANCE` | `KeyboardRgbForm.cs` | Card heading (capitals like the other card headings). |
| `If white looks blue, lower Blue and a little Green. This scales every colour sent to the keyboard.` | `KeyboardRgbForm.cs` | Hint under the three sliders (wraps). "Blue" / "Green" are the slider names. |
| `PER-KEY COLOURS` | `KeyboardRgbForm.cs` | Card heading over the keyboard picture. |
| `Paint with:` | `KeyboardRgbForm.cs` | Label before the colour used to paint keys. |
| `The colour you paint keys with. Click to choose any colour.` | `KeyboardRgbForm.cs` | Tooltip of the paint-colour button. |
| `Reset all keys` | `KeyboardRgbForm.cs` | Button: removes every per-key colour. Short (130 px button). |
| `Every key goes back to the colour chosen above.` | `KeyboardRgbForm.cs` | Tooltip of that button. |
| `Click or drag to paint keys, right-click to reset a key. The picture is a guide, not this laptop's exact layout.` | `KeyboardRgbForm.cs` | Hint under the keyboard picture. One line. Key labels in the picture stay English. |
| `Red` / `Green` / `Blue` | `KeyboardRgbForm.cs` | Three slider labels in that card (colour channels). Three separate keys. |
| `Close SteelSeries GG first (it overrides this). Re-applied at startup and after sleep.` | `KeyboardRgbForm.cs` | Hint line at the bottom of the window. Keep "SteelSeries GG" as is. Must fit one line. |
| `Keyboard lighting turned OFF.` | `KeyboardRgbForm.cs` | Status line. Same as the existing `Keyboard lighting turned OFF (saved to flash).` without the bracket. |
| `Applied {0} at {1}% brightness.` | `KeyboardRgbForm.cs` | Status line. {0} = mode name, {1} = number. Same as the existing "... (saved to flash)." key without the bracket. |
| `White balance saved.` | `KeyboardRgbForm.cs` | Status line after moving a white-balance slider while the lighting is off. |
| `Settings save failed: {0}` | `KeyboardRgbForm.cs` | Status line. {0} = Windows error text. |
| `This keyboard supports only Off and Static.` | `KeyboardRgb.cs` | Error text shown inside `RGB error: {0}`. "Off" and "Static" are the button names. |
| `This keyboard does not store lighting.` | `KeyboardRgb.cs` | Error text (not reachable from the UI today). |
| `Keyboard RGB turned OFF.` | `MainForm.cs`, tray "Keyboard RGB: Off" | Main window status line. Same as the existing `Keyboard RGB turned OFF (saved to keyboard flash).` without the bracket. |
