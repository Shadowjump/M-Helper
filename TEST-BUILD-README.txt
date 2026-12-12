M-Helper 1.0.22.4 - test build: OLED pixel shift, round 2 (Prestige 16 AI+)
============================================================================

New since 1.0.22.3, in the OLED CARE card of Extra Settings:
- The idle time is a drop-down now: 1, 2, 3, 5, 10, 15, 30 or 60 minutes.
- "Move the whole screen, taskbar too (experimental)": instead of moving
  the windows, the whole picture slides by 2 pixels each way, so the
  wallpaper, desktop icons and taskbar move as well. It uses the Windows
  magnifier zoomed in by about 0.2 %, so while it is shifted the picture
  can look a little softer. It stops the moment you touch the mouse or
  keyboard. If M-Helper is closed or crashes, Windows drops the zoom by
  itself.

Everything else works as in 1.0.22.3: it is OFF until you tick it, it uses
normal Windows functions only (nothing is written to the firmware, the EC
or the panel), and it waits while a fullscreen app or video is in front.

Please don't let M-Helper update itself until you have sent the report.

Before you start
----------------
1. Exit any M-Helper that is running (tray icon -> Exit).
2. Unzip this folder anywhere and run the M-Helper.exe inside it.
   Your settings are kept.
3. If MSI Center S has its own Pixel Shift switched on, switch it off there
   first, so the two do not move things at the same time.

Test A - whole screen, see it move (1 minute)
---------------------------------------------
Two pixels are too small to see, so the test uses 20.

1. Right-click the M-Helper tray icon -> "Extra Settings...".
2. In the OLED CARE card tick "Move the whole screen, taskbar too".
3. Click "Test now (20 seconds)" and keep your hands off the mouse.
4. For 20 seconds the whole screen should slide left, up, right, down and
   back, once a second: wallpaper, icons and taskbar too. It looks zoomed
   in a little while this runs.
5. At the end the screen should snap back to normal and the line at the
   bottom of the window says how many steps Windows accepted.

Tell us: did the whole screen move, taskbar included? Is it back to
normal and sharp afterwards? Anything odd (flicker, the screen staying
zoomed, the refresh rate changing)?

Test B - the real thing (about 5 minutes)
-----------------------------------------
1. Plug the laptop in. Check Windows Settings -> System -> Power: "Turn
   off my screen" and "Sleep" must be longer than 5 minutes, or the screen
   goes dark before the shift starts and sleep stops everything.
2. In the card: tick "Pixel shift after", pick 2 minutes in the drop-down,
   and leave "Move the whole screen" ticked.
3. Do not touch the laptop for 4 minutes. If you look closely at the
   taskbar, after 2 minutes it moves by 2 pixels every 3 seconds.
4. Come back and move the mouse: the screen should be normal again within
   a second. Click something to check the mouse lands where it should.
5. Do NOT exit M-Helper. Right-click the tray icon ->
   "Save Hardware Report..." and save it.

Send us the report (paste it on https://pastebin.com). The part we read is
"[OLED care: pixel shift]".

If you'd rather keep the windows-only way, untick "Move the whole screen":
then only the windows move, as in 1.0.22.3. Please also tell us whether
the windows went back exactly where they were in that mode.

Going back
----------
Untick "Pixel shift after" and exit this M-Helper. Start your normal
M-Helper again and delete this folder. Nothing else to undo.
