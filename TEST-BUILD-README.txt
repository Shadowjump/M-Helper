M-Helper 1.0.30.1 - test build for MSI Stealth A16 AI+ (Ryzen AI 9 HX 370)
=========================================================================

What is new since 1.0.16.2: your last report showed the laptop putting its
own 75 W back very often, in the end every few seconds. 1.0.16.2 checked only
every 5 seconds, so the CPU could run at 75 W for up to 5 seconds each time.
This build checks 4 times a second (every 250 ms) and sets 35 W again right
away. The same change held 35 W about 95 % of the time on another MSI laptop
with the same problem.
It is also built on the current M-Helper (v1.0.30), so you get all the fixes
since 1.0.16, including the SteelSeries keyboard.

As before: it only ever lowers. If the laptop sets something lower (on
battery, in Eco), it is left alone. The undervolt (CO) is not sent again.
Nothing is sent to the CPU until you click "Apply Ryzen Tuning", and a
restart puts everything back as long as Auto-apply stays UNTICKED.
Please don't let M-Helper update itself until you've told us how it went.

Before you start
----------------
1. Plug in the charger. Exit any M-Helper that is running (tray icon -> Exit).
2. Unzip this folder anywhere and run M-Helper.exe. Choose Extreme.
3. Open Fans + Power. Leave "Auto-apply on startup" UNTICKED for the whole test.
4. Keep Cooler Boost off for every Cinebench run, so the scores compare.

What to test (about 15 minutes)
-------------------------------
Keep M-Helper open the whole time (closing it stops the checking).

A. Click "Quiet 35W", then "Apply Ryzen Tuning".
B. Run Cinebench R26 multi-core, the same test as before. Write down the score.
   If 35 W holds now, the score should be clearly lower than your 5106.
C. Right after the run (while Cinebench's result is still on screen):
   tray icon -> "Save Hardware Report...". Save the .txt.
   The "Limit watch held" line says how much of the time it was at 35 W.
D. Optional: if you have HWiNFO, log CPU package power during the run and
   send the CSV too.

Send us the report (paste it on https://pastebin.com), the score, and how
the laptop felt (fans, heat, anything odd or frozen).

Going back
----------
Untick all the boxes in the top card, click "Apply Ryzen Tuning" once more,
then restart the laptop. Or install the normal v1.0.30 from the Releases page.
