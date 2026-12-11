M-Helper 1.0.16.2 - test build for MSI Stealth A16 AI+ (Ryzen AI 9 HX 370)
=========================================================================

What is new since 1.0.16.1: your laptop puts its own power limit (75 W in
Extreme) back a few minutes after M-Helper sets a lower one. That is why
35 W scored the same as 75 W. This build checks the limit every 5 seconds
after you click Apply, and sets it again when it has gone back up. It only
ever lowers: if the laptop sets something lower (on battery, in Eco), it is
left alone. The undervolt (CO) is not sent again.
It also reads the power table of your new BIOS (10C).

Nothing is sent to the CPU until you click "Apply Ryzen Tuning", and a
restart puts everything back as long as Auto-apply stays UNTICKED.
Please don't let M-Helper update itself until you've told us how it went.
The new texts are in English even if M-Helper runs in another language.

Before you start
----------------
1. Plug in the charger. Exit any M-Helper that is running (tray icon -> Exit).
2. Unzip this folder anywhere and run M-Helper.exe. Choose Extreme.
3. Open Fans + Power. Leave "Auto-apply on startup" UNTICKED for the whole test.
4. Keep Cooler Boost the same (off) for every Cinebench run, so the scores compare.

What to test (about 15 minutes)
-------------------------------
Keep M-Helper open the whole time (closing it stops the checking).

A. Click "Quiet 35W", then "Apply Ryzen Tuning".
B. Run Cinebench R26 multi-core, the same test as before. Write down the score.
   If 35 W holds now, the score should be clearly lower than your 5106.
C. Right after the run: tray icon -> "Save Hardware Report...". Save the .txt.
   The "Limit watch" lines in it show when the laptop changed the limit and
   when M-Helper set it again.
D. Optional: click "0 CO / 75W", then "Apply Ryzen Tuning" (back to full
   power). Then click "Only -10 CO", then "Apply Ryzen Tuning". Run Cinebench
   once more and write down the score. Any freeze?

Send us the report (paste it on https://pastebin.com) and both scores.

Going back
----------
Untick all the boxes in the top card, click "Apply Ryzen Tuning" once more,
then restart the laptop.
