M-Helper 1.0.22.1 - test build for MSI Alpha 17 C7VG (GPU switch)
=================================================================

What is new since 1.0.22: only the Hardware Report. It now also prints the
whole firmware setting that newer MSI laptops use for the GPU mode
(MSHybrid / Discrete), not just one byte of it. On your laptop that byte is
the same in both modes, so we need the rest to find where the mode is kept.

This build only reads. It changes nothing on your laptop, and the GPU
buttons in M-Helper stay locked, as before.
Please don't let M-Helper update itself until both reports are sent.

Before you start
----------------
1. Exit any M-Helper that is running (tray icon -> Exit).
2. Unzip this folder anywhere and run the M-Helper.exe inside it.
   The report must say "M-Helper : v1.0.22.1" on its second line. Your last
   one said v1.0.12, so an older copy may still be the one that starts.

What to do (two reports, about 10 minutes)
------------------------------------------
Use "Shut down" each time, not "Restart", and wait until the laptop is
fully off before you power it on again.

A. In MSI Center choose MSHybrid. Shut down. Power on.
   Run this M-Helper: tray icon -> "Save Hardware Report...".
   Save it as hybrid.txt.
B. In MSI Center choose Discrete. Shut down. Power on.
   Save a second report as discrete.txt.
C. While still in Discrete: Windows Settings -> System -> Display ->
   Advanced display. Which GPU does it show for the built-in screen
   (NVIDIA or AMD)?

Send us both reports (paste each on https://pastebin.com, and say which is
which) and the answer to C.

Going back
----------
Nothing to undo. Set the GPU mode you prefer in MSI Center and delete this
folder.
