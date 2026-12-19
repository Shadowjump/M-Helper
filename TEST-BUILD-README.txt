M-Helper 1.0.41.1 - test build for GitHub issue #4, not a normal release
========================================================================

Built on the coming v1.0.41. Two separate tests are in here:
  A. Touchpad light       - Titan 18 HX Dragon Edition (device 1038:1169)
  B. Keyboard effects     - Stealth A16 AI+ only (BIOS E15FL...)
Each part only shows up on its own laptop.

Before you start (both)
-----------------------
1. Exit SteelSeries GG completely (tray icon -> Exit). It keeps sending its own
   colours and would override M-Helper.
2. Exit any M-Helper that is running (tray icon -> Exit).
3. Unzip this into its own folder, run M-Helper.exe, open Keyboard RGB.
Please don't let M-Helper update itself until you've told us how it went.


A. Touchpad light (Titan 18 HX Dragon Edition)
----------------------------------------------
There is a new "Touchpad Light" card at the bottom of the Keyboard RGB window.
It sends the same kind of command as SteelSeries GG in your recording (same
layout and size), only with your colour in it. Nothing is saved in the laptop.
This has not been run on a real touchpad light yet: you'd be the first.

1. Click red, then green, then blue, then white. Does the touchpad show each one?
2. The same device has a second light. This build gives it the same colour.
   Which other light changes: the logo, the front bar, something else?
3. Move the brightness slider, then try Off, Static and Match Keyboard.
4. Sleep and wake, then a full restart. Does the colour come back once M-Helper runs?
To go back: open SteelSeries GG and pick any lighting there.


B. Keyboard effects (Stealth A16 AI+)
-------------------------------------
New since the last test build:
- Breathing should now fade to black at every speed.
- Wave / Cycle only do the rainbow, so the colour buttons for them are gone.
Not in this build: the speed slider.

Please read this first (small risk): in 2019 another tool sent a broken effect
command (an effect with no steps) and two MSI laptops with this kind of keyboard
lost their backlight for good. M-Helper checks every effect before sending it and
refuses anything with no steps. Wave and Cycle send exactly what you already
tested. The new breathing has the same layout and the same number of steps as
GG's own rainbow, but this way of fading is ours, GG doesn't do it. If you'd
rather not take that risk, skip it. That's fine.

1. Breathing with white at Slow, Medium and Fast. Does it go fully dark each time?
   Any flicker, or a colour tint just before it goes dark?
2. Breathing with one or two other colours.
3. Paint a few keys while an effect runs. Do they keep their colour?
4. Leave an effect on, restart, then try sleep. Does it come back by itself?
   (M-Helper does not send effects again on its own in this build.)
If the keyboard goes dark and stays dark: stop clicking, open SteelSeries GG, pick
any lighting there, and tell us right away.
To go back: click Static, or pick any lighting in SteelSeries GG.
