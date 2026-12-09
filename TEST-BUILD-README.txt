M-Helper 1.0.10.3 - test build for MSI Stealth A16 AI+ (Ryzen AI 9 HX 370)
=========================================================================

CPU tuning is switched OFF in this build: it does not change any CPU settings.
It reads your CPU and keyboard so we can add proper support for your laptop.

New for your model: fan control, battery charge limit and the power modes were
locked on your laptop because of how its battery setting was stored. That is
fixed here, so they should now work. Please tell us if they do.

Please don't let M-Helper update itself before you've sent the report: the next
normal version won't have these extra report sections.

What to do (about 5 minutes)
----------------------------
1. Close any other M-Helper that is running (tray icon -> Exit).
2. Unzip this folder anywhere and run M-Helper.exe.
3. Open Fans + Power. In the top card click "Install PawnIO".
   (PawnIO is a small signed driver. It is needed to read the CPU's power table.)
4. Keyboard test: open Keyboard RGB from the main M-Helper window. In the card
   "STEELSERIES KEYBOARD TEST" click Red, Green, Blue, White and Off, one at a
   time, and tell us what the keyboard does for each (whole keyboard changes /
   only some keys / nothing / something else).
   The test should not be saved to the keyboard. If SteelSeries GG is running
   it may switch the colours back; a restart should also restore them.
5. Right-click the M-Helper tray icon -> "Save Hardware Report...".
   Save the .txt file. Wait about a minute and save a second one under a
   different name. Paste each one on https://pastebin.com and send us the
   two links, together with what you saw in step 4.
   They should contain a section called [AMD CPU power table] full of numbers.

This build changes no CPU settings. Saving the report asks the CPU to refresh
its power table and sends it one test message (the same check tools like
RyzenAdj run at start). The only thing it sends to the keyboard is the colour
from the test buttons, and only when you click them.
