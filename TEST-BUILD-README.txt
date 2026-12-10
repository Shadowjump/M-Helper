M-Helper 1.0.16.1 - test build for MSI Stealth A16 AI+ (Ryzen AI 9 HX 370)
=========================================================================

What is new: CPU tuning is switched ON for Ryzen AI 300 (power limit in watts,
temperature limit, undervolt). The SteelSeries keyboard colours are in too.

Honest note: the tuning commands have not run on a real Ryzen AI 300 yet. You
are the test. Nothing is sent to the CPU until you click "Apply Ryzen Tuning",
and a restart puts everything back as long as Auto-apply stays UNTICKED.
Save your work first: an undervolt can freeze or restart a laptop.
If that happens, it's fine, just tell us at which step.

Please don't let M-Helper update itself until you've told us how it went.
The new texts are in English even if M-Helper runs in another language.

Before you start
----------------
1. Plug in the charger. Exit any M-Helper that is running (tray icon -> Exit).
2. Unzip this folder anywhere and run M-Helper.exe. Choose Extreme.
3. Open Fans + Power. The top card should say "PawnIO ... Ready".
   Leave "Auto-apply on startup" UNTICKED for the whole test.

What to test (about 15 minutes)
-------------------------------
Run Cinebench for steps A to C and keep M-Helper open the whole time.
After every Apply, tell us the line that appears under the button.

A. Click "Quiet 35W", then "Apply Ryzen Tuning". The CPU should get slower and
   cooler within seconds.
B. Tray icon -> "Save Hardware Report...". Save the .txt.
C. Click "0 CO / 75W", then "Apply Ryzen Tuning". Full speed should come back.
   This is your laptop's own Extreme limit, so no faster than normal is right.
D. Optional, undervolt: click "Only -10 CO", then "Apply Ryzen Tuning". Run
   Cinebench once. Did the score change? Any freeze or crash?
E. Switch to Balanced and back to Extreme, then save a second report.

Send us both reports (paste each on https://pastebin.com) and what you saw.

Going back
----------
Untick all the boxes in the top card, click "Apply Ryzen Tuning" once more,
then restart the laptop.
