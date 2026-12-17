M-Helper - SteelSeries keyboard effect capture
==============================================

Why: M-Helper can already set colours on the SteelSeries per-key keyboard, but
not effects (breathing, wave ...). SteelSeries GG can. This kit records the
commands GG sends to the keyboard for each effect, so M-Helper can learn them.
It also records the front light bar and the touchpad light, which M-Helper
cannot control yet.

What it does: it only listens on USB. Nothing is sent to the keyboard or any
other device. It keeps only what the PC SENDS to USB devices, so keystrokes,
mouse and touchpad data are removed before anything is saved. You still see
everything that goes into the zip: up to 9 small .pcapng files and steps.txt (your
laptop model, BIOS version and your one-line notes). Nothing is uploaded.

You need (both free, about 5 minutes):
1. Wireshark: https://www.wireshark.org/download.html (Windows x64 installer).
   In the installer, tick "Install USBPcap" (it is a separate page/checkbox).
2. Restart Windows afterwards (USBPcap only works after a restart).
3. SteelSeries GG running, on the lighting page of the MSI keyboard.
   Close M-Helper (tray icon -> Exit) so only GG talks to the keyboard.

Run it:
1. Double-click RUN-CAPTURE.cmd and allow the administrator prompt.
2. Follow the steps in the window. For each one: press Enter, then within
   15 seconds change the effect in GG with the MOUSE, and wait for the
   countdown. Then type one line about what the keyboard did.
   Type S to skip an effect GG does not have.
3. At the end a zip appears on your Desktop:
   M-Helper-SteelSeries-capture-<date>.zip. Attach it to the GitHub issue.

If step 01 says "0 SET_REPORT packets", please tell us: the capture did not
see the keyboard, and the other steps will be empty too.

Afterwards you can uninstall Wireshark and USBPcap again (Apps in Settings).
