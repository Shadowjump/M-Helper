M-Helper 1.0.25.3 - test build for MSI Alpha 15 B5EE / B5EEK
=============================================================

What is new since 1.0.25.2:

- F8 / keyboard effect key: a new hotkey action, "Next keyboard lighting
  effect". It steps Static -> Breathing -> Cycle -> Off -> Static, using
  your saved colour, brightness and speed, and shows a small popup.
- Safer direct controller reads (charge limit, Cooler Boost, Fn/Win). Windows
  uses the same connection to the laptop's controller, and M-Helper could
  sometimes read a byte meant for Windows (your last report showed a few).
  Now every value must read the same twice, and before changing Cooler Boost
  or Fn/Win it must read the same several times in a row. If it can't get a
  steady value, M-Helper says the change failed instead of guessing.

Everything else is as in 1.0.25.2. Please don't let M-Helper update itself
until you've told us how it went.

Before you start
----------------
1. Exit any M-Helper that is running (tray icon -> Exit) and close MSI Center.
2. Unzip this folder anywhere and run the M-Helper.exe inside it.

What to check (about 10 minutes)
--------------------------------
A. Hotkeys window: on the F8 key (add it with "Add a key" if it isn't
   listed), pick "Next keyboard lighting effect". Press F8 a few times.
   Does the keyboard step through the effects, with a popup each time?
B. Cooler Boost on and off a few times, and Fn/Win swap on and off. Any
   "failed" message? (Before, they all worked: this checks the safer reads
   didn't get in the way.)
C. Webcam, with M-Helper fully closed (tray icon -> Exit), F6 hotkey left
   on "Do nothing":
   1. Camera app open, press F6 (off), press F6 again, reopen the app.
      Does the camera come back?
   2. Camera app closed, press F6 twice, then open the app.
D. Start M-Helper again, tray icon -> "Save Hardware Report...", paste it
   on https://pastebin.com.

Tell us what worked and what didn't, and send the report link.

Going back
----------
Turn Cooler Boost off, set Fn/Win the way you like it, then delete this
folder, or let M-Helper update to the normal version.
