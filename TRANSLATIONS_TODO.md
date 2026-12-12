# Translations to do

New UI strings added in English that are not yet in `lang/*.json`. Until a key is added, that string shows in
English in every language (missing keys fall back to English). The key is the English text, exactly as written.

To finish one: add `"<English>": "<translation>"` to each of the 13 files in `lang/`, then run
`tools/validate.py` (in `D:\AI Cloud Drive\Claude\Random\m-helper-i18n\tools`) and delete the row here.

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

## Open (added 2026-12-10, fan reset fix, v1.0.16)

| Key (English) | Where | Context |
|---|---|---|
| `Fans are on automatic. Restart the laptop to get its own fan curve back.` | `FansPowerForm.cs` (Switch Back to Auto), `MainForm.cs` (`ApplyFanMode`) | Amber status line after switching the fans back to automatic, only when M-Helper does not know the laptop's original fan curve. |
