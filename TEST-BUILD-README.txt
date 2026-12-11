M-Helper 1.0.22.3 - test build: OLED pixel shift (Prestige 16 AI+)
===================================================================

What is new since 1.0.22: one new card, "OLED CARE", in Extra Settings.

Pixel shift, the way MSI Center S does it: when you have not touched the
mouse or keyboard for 3 minutes, every open window moves by 1 pixel every
3 seconds (left, up, right, down, back). When you touch anything, every
window goes back to where it was.

It is OFF until you tick it. It uses normal Windows functions only: nothing
is written to the firmware, the EC or the panel. The wallpaper and the
taskbar do not move (same as MSI's). It waits while a fullscreen app or
video is in front.

Please don't let M-Helper update itself until you have sent the report.

Before you start
----------------
1. Exit any M-Helper that is running (tray icon -> Exit).
2. Unzip this folder anywhere and run the M-Helper.exe inside it.
   Your settings are kept.
3. If MSI Center S has its own Pixel Shift switched on, switch it off there
   first, so the two do not move the windows at the same time.

Test A - see it move (1 minute)
-------------------------------
One pixel is too small to see, so the test uses 10 pixels.

1. Open two or three windows: one maximized, one small.
2. Right-click the M-Helper tray icon -> "Extra Settings...".
3. In the OLED CARE card click "Test now (20 s, 10 pixels)".
4. Watch for 20 seconds. Every window should jump left, up, right, down
   and back, once a second. You can keep your hands on the mouse.
5. When it ends, the line at the bottom of the window says how many
   windows moved and whether all went back. The number is higher than the
   windows you see: Windows keeps some small hidden ones.

Tell us: did the windows move? Did all of them go back exactly? Did
anything look wrong (a window that stayed shifted, flicker, a window that
changed size)?

Test B - the real thing (about 6 minutes)
-----------------------------------------
1. Plug the laptop in. Check Windows Settings -> System -> Power: "Turn
   off my screen" and "Sleep" must be longer than 5 minutes, or the screen
   goes dark before the shift starts and sleep stops everything.
2. In the same card tick "Pixel shift after 3 minutes idle".
   Leave a few normal windows open (no fullscreen video or game).
3. Do not touch the laptop for 5 minutes. If you like, watch the edge of a
   window: after 3 minutes it moves by 1 pixel every 3 seconds.
4. Come back and move the mouse. Check that the windows sit where they did.
5. Do NOT exit M-Helper. Right-click the tray icon ->
   "Save Hardware Report..." and save it.

Send us the report (paste it on https://pastebin.com). The part we read is
"[OLED care: pixel shift]": it shows your screen's panel ID, how often the
shift kicked in, how many windows moved and whether all went back.

If you keep using it, tell us after a day or two whether it ever got in
the way (a window left 1 pixel off, something odd in a game or a video).

Going back
----------
Untick "Pixel shift after 3 minutes idle" and exit this M-Helper. Start
your normal M-Helper again and delete this folder. Nothing else to undo.
