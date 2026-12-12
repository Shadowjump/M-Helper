M-Helper 1.0.22.5 - test build for MSI Alpha 17 C7VG (GPU mode display)
======================================================================

What is new since 1.0.22.1: the GPU card on the main window now shows which
GPU mode your laptop is in (MSHybrid or Discrete), read from the laptop's
controller. Before, it only said the switch is not supported.

This build only reads the mode. The GPU buttons stay locked: keep switching
in MSI Center. Nothing is written to your laptop for this.
Please don't let M-Helper update itself until you've told us how it went.

Before you start
----------------
1. Exit any M-Helper that is running (tray icon -> Exit).
2. Unzip this folder anywhere and run the M-Helper.exe inside it.

What to check (about 10 minutes)
--------------------------------
A. Look at the GPU card on the main window. It should say
   "Active: ... (switch it in MSI Center)" with the mode you are in now,
   and that mode's button should be highlighted.
B. Switch the mode in MSI Center (Shut down, power on, like last time).
   Run this M-Helper again. Does the card now show the other mode?
C. In either mode: tray icon -> "Save Hardware Report...". Paste it on
   https://pastebin.com. It has a new line "GPU MUX (EC)".

Tell us what the card said in each mode, and send the report link.

Going back
----------
Nothing to undo. Delete this folder, or let M-Helper update to the normal
version.
