M-Helper 1.0.40.4 - test build (performance mode comes back after a restart), not a normal release.

v1.0.40 plus:
- M-Helper remembers the last performance mode you picked (button or hotkey) and puts it back when it starts.
  Some laptops forget the mode at power off and start in one of their own.
- With "Switch automatically on battery / plugged in" on, that rule's mode comes first, as before.
- The mode is set before the power limits, undervolt and fan curve, because a mode switch can reset them.

Tested on one laptop (Vector A18 HX, AMD) by restarting M-Helper. NOT yet tested with a real Windows restart or on Intel.

How to test:
1. Exit M-Helper (tray icon -> Exit). Unzip this into its own folder and start M-Helper.exe from there.
2. Untick "Run on Startup (no UAC)" and tick it again. Windows starts its own copy of M-Helper; this updates that copy.
3. Settings -> Automation: "Switch automatically on battery / plugged in" must be off for this test.
4. Click the mode you want, e.g. Extreme. Once is enough.
5. Restart Windows. Wait a minute after login and open M-Helper: the mode button should be lit.
6. Save a hardware report then. It has a new line, "Mode at start".
7. Try it once more with a full shut down instead of a restart.

To go back: run your old M-Helper.exe and untick / tick "Run on Startup (no UAC)" again.
