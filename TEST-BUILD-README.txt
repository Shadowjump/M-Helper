M-Helper 1.0.22.2 - test build for MSI Raider 18 HX A14VIG (SteelSeries keyboard)
==================================================================================

What is new since 1.0.22: M-Helper can set the keyboard colours on laptops with
the SteelSeries per-key keyboard (USB ID 1038:1122), without SteelSeries GG:
one colour for the whole keyboard, a colour per key, brightness, and a white
balance. Effects (breathing, wave ...) are not possible on this keyboard yet.
The front light bar (1038:1161) is NOT controlled by this build.

Honest note: this code has set colours correctly on a Stealth A16 AI+ with the
same keyboard controller. It has never run on a Raider 18, so the key
positions may be off, and nobody has checked sleep and restart yet.
It only sends colours to the keyboard, and only after you click something.
The new texts are in English even if M-Helper runs in another language.
The other button names below are the English ones; yours may be translated.

Please don't let M-Helper update itself until you have told us how it went.

Before you start
----------------
1. Exit any M-Helper that is running (tray icon -> Exit).
2. Exit SteelSeries GG completely (tray icon -> Exit). It overrides the colours.
3. Unzip this folder anywhere and run the M-Helper.exe inside it.
4. If you use "Run on Startup (no UAC)": switch it off and on again in this
   build. Otherwise your old copy starts after a restart and step E fails.

What to test (about 10 minutes)
-------------------------------
Open "Keyboard RGB" from the main M-Helper window.
If there is no such button, or it says the keyboard is not detected, skip to
step G and tell us: the report then shows why.

A. One colour. Click a few colours in the top row. Does the whole keyboard
   change? Is any key left dark or in the old colour? Move the Brightness
   slider. Click Off, then Static.

B. White. Click the white colour. If it looks bluish, lower "Blue" (and a
   little "Green") under WHITE BALANCE until it looks white. Tell us the three
   numbers that look best.

C. Single keys. Under PER-KEY COLOURS pick a colour next to "Paint with:" and
   click keys in the picture. The picture is a general US layout, not your
   keyboard: a key lights by its POSITION, not its letter.
   Please try: Esc, W A S D, the four arrow keys, a few number-pad keys, and
   the keys named Fn, Pwr and <> in the picture.
   Tell us: which keys lit the wrong key, which lit nothing, and whether your
   keyboard has keys that are not in the picture.
   Right-click a key in the picture to reset it. "Reset all keys" clears all.

D. Sleep. Put the laptop to sleep and wake it. Are your colours back after a
   few seconds?

E. Restart Windows with M-Helper set to run on startup. Are your colours back?

F. Optional: start SteelSeries GG again. What happens to the colours and to
   the light bar?

G. Hardware report. If you are willing, first install the PawnIO driver
   (Fans + Power -> the PawnIO install button) and change no CPU setting:
   the report then also shows the stock CPU power limits and whether your
   BIOS locks them. Then right-click the M-Helper tray icon ->
   "Save Hardware Report..." and attach the .txt to the GitHub issue with
   your answers. Its second line must say "M-Helper : v1.0.22.2".

Going back
----------
To hand the keyboard back to SteelSeries GG: M-Helper -> Settings -> untick
"Keyboard RGB Button". M-Helper then stops sending colours.
To go back to the normal release, delete this folder and run your old copy.
