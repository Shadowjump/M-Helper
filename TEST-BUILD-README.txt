M-Helper 1.0.25.4 - test build for MSI Alpha 15 B5EE / B5EEK
=============================================================

Why this build: in 1.0.25.3 the direct connection to the laptop's controller
(charge limit, Cooler Boost, Fn/Win) didn't start ("EC RAM not readable"),
so those three were greyed out.

What changed since 1.0.25.3:
- The direct connection gives the controller more time at start-up (about
  2 seconds of tries instead of 0.2).
- It steps aside whenever the controller has a message waiting for Windows
  (for example after a key press), instead of picking it up.
- The hardware report now counts what went wrong with the controller
  connection, so if it still fails we can see why.

Everything else (keyboard lighting, F8 action, webcam, mic light) is as in
1.0.25.3. Please don't let M-Helper update itself until you've told us how
it went.

Before you start
----------------
1. Exit any M-Helper that is running (tray icon -> Exit) and close MSI Center.
   If HWiNFO or another monitoring tool is open, note which.
2. Unzip this folder anywhere and run the M-Helper.exe inside it.

What to check (about 5 minutes)
-------------------------------
A. Tray icon -> "Save Hardware Report...", paste it on https://pastebin.com.
   The "EC Channel" line ends with "PawnIO OK (...)" or "off (...)".
B. If it says PawnIO OK: Cooler Boost on / off, charge limit 60 % then back
   to 100 %, Fn/Win swap on / off. Any "failed" message?
C. Webcam, this time with M-Helper running (F6 on "Do nothing"):
   Camera app open, press F6 (off), press F6 again, reopen the app.
   Does the camera come back?
D. One more report at the end (step A again).

Tell us what worked and what didn't, and send both report links.

Going back
----------
Turn Cooler Boost off, set the charge limit to 100 %, set Fn/Win the way
you like it, then delete this folder.
