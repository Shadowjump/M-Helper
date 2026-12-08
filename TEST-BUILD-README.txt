M-Helper 1.0.10.1 - test build for MSI Stealth A16 AI+ (Ryzen AI 9 HX 370)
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
4. Right-click the M-Helper tray icon -> "Save Hardware Report...".
   Save the .txt file and send it to us. It should contain a section called
   [AMD CPU power table] full of numbers.

Also handy: MSI Center is running on your laptop (4 of 4 services). It can
fight M-Helper over fans and power. Once things work, stop it via
Extra -> Stop & Disable MSI. You can turn it back on there later.

Optional: keyboard lighting capture (only if you want per-key RGB support)
-------------------------------------------------------------------------
We need to see what SteelSeries GG sends to your keyboard when you change a colour.
1. Install Wireshark (wireshark.org). During setup, tick "Install USBPcap".
   Restart the laptop.
2. Open Wireshark and start capturing on the USBPcap interface that has the
   keyboard (try USBPcap1 first; if you type and see lines appear, it is the right one).
3. In SteelSeries GG, set the whole keyboard to solid red, then solid green,
   then set one single key (for example ESC) to blue. Wait 2 seconds between steps.
4. Stop the capture, File -> Save As, and send us the .pcapng file.
   (Typing your password while capturing would record keystrokes, so don't type
   anything sensitive while it runs.)

Nothing in this build writes to the CPU or the keyboard.
