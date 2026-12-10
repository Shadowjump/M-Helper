# Translations to do

New UI strings added in English that are not yet in `lang/*.json`. Until a key is added, that string shows in
English in every language (missing keys fall back to English). The key is the English text, exactly as written.

To finish one: add `"<English>": "<translation>"` to each of the 13 files in `lang/`, then run
`tools/validate.py` (in `D:\AI Cloud Drive\Claude\Random\m-helper-i18n\tools`) and delete the row here.

## Open (added in v1.0.12)

| Key (English) | Where | Context |
|---|---|---|
| `The download link is not secure (not HTTPS).` | `Updater.cs`, `DownloadAndInstall` | Reason shown inside "Download failed ({0})" in the main window's status line, when the GitHub download redirects to a non-HTTPS address. Very rare. One sentence, ends with a full stop. Keep "HTTPS" as is. |

## Open (added in v1.0.14)

| Key (English) | Where | Context |
|---|---|---|
| `Add Ctrl or Alt (only F-keys work alone or with Shift).` | `OverlayForm.cs`, hotkey recorder | Status line in the Overlay window when the recorded hotkey has no Ctrl/Alt and is not an F-key. Replaces `Add Ctrl, Alt or Shift (only F-keys work alone).`, which is no longer used (its rows can be removed from `lang/*.json`). |

## Open (added 2026-12-10, fan reset fix, v1.0.16)

| Key (English) | Where | Context |
|---|---|---|
| `Fans are on automatic. Restart the laptop to get its own fan curve back.` | `FansPowerForm.cs` (Switch Back to Auto), `MainForm.cs` (`ApplyFanMode`) | Amber status line after switching the fans back to automatic, only when M-Helper does not know the laptop's original fan curve. |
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

## Open (added 2026-12-11, Strix Point CPU tuning, test build only)

| Key (English) | Where | Context |
|---|---|---|
| `Quiet 35W` / `Medium 55W` / `Only -10 CO` | `FansPowerForm.cs` | Three preset buttons (three separate keys). Short. "CO" stays. |
| `Another tool is using the CPU interface, so nothing was changed. Try again.` | `RyzenSmu.cs` | Status line after Apply. |
| `The CPU's tuning mailbox didn't pass the safety test, so nothing was changed.` | `RyzenSmu.cs` | Status line after Apply. |
