M-Helper 1.0.25.5 - test build for MSI Alpha 15 B5EE / B5EEK
=============================================================

Why this build: in 1.0.25.4 the direct connection to the laptop's controller
(charge limit, Cooler Boost, Fn/Win) still didn't start. The report showed
the controller's answer went missing on most tries. Builds 1.0.25.1 and
1.0.25.2 did start on your laptop, and they read each byte once instead of
twice in a row, so this build goes back to reading once.

What changed since 1.0.25.4:
- Each byte is read once again (with retries), like 1.0.25.1 / 1.0.25.2.
  It still steps aside when the controller has a message for Windows.
- Before changing Cooler Boost or Fn/Win it still checks the byte three
  times, so a wrong read is never written back.
- The "EC Channel" line in the report has more detail, plus a short
  read test made at start-up ("probe ..."). Nothing is written by it.

Everything else is as in 1.0.25.4. Please don't let M-Helper update itself
until you've told us how it went.

Before you start
----------------
1. Exit any M-Helper that is running (tray icon -> Exit) and close MSI Center.
   If HWiNFO, LibreHardwareMonitor, FanControl, or any other
   monitoring / RGB tool is running, tell us which (or "none").
2. Unzip this folder anywhere and run the M-Helper.exe inside it.

What to check (about 5 minutes)
-------------------------------
A. Tray icon -> "Save Hardware Report...", paste it on https://pastebin.com.
   Look at the "EC Channel" line: after "direct EC (charge limit, Cooler
   Boost, Fn/Win):" it says either "PawnIO OK (...)" or "off (...)".
B. If it says PawnIO OK: Cooler Boost on / off, charge limit 60 % then back
   to 100 %, Fn/Win swap on / off. Any "failed" message?
C. Webcam, this time with M-Helper running (F6 on "Do nothing"):
   Camera app open, press F6 (off), press F6 again, reopen the app.
   Does the camera come back? (This matters most if step A says PawnIO OK.)
D. One more report at the end (step A again).

Tell us what worked and what didn't, and send both report links.

Going back
----------
Turn Cooler Boost off, set the charge limit to 100 %, set Fn/Win the way
you like it, then delete this folder.
