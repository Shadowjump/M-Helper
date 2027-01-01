# M-Helper User Manual

Welcome to **M-Helper** — a tiny, fast tray app that lets you control your MSI laptop's performance, fans, battery limit, graphics mode, keyboard lighting, and CPU tuning (AMD Ryzen or Intel) without keeping heavy MSI Center background services running.

> [!NOTE]
> **Tested hardware:** M-Helper is tested on the **MSI Vector A18 HX A9W (A9WHG)** and the **MSI GF63 Thin 11SC** on Windows 11; the README lists the laptops other people have tested. Other MSI laptops are welcome to test it — built-in safety checks automatically lock any setting that doesn't match your laptop cleanly, and bug reports or Pull Requests are always welcome!

---

## 1. Getting Started & Installing

1. Download **`M-Helper-win-x64.zip`** from **[Releases](https://github.com/Shadowjump/M-Helper/releases/latest)** and extract the files into any folder (keep **`M-Helper.exe`**, **`RyzenSMU.bin`**, **`IntelMSR.bin`** and **`IntelMCHBAR.bin`** together in the same folder).
2. Double-click **`M-Helper.exe`** and click **Yes** on the Windows Administrator prompt.
3. Look in the Windows taskbar corner (system tray, near the clock — click `^` if hidden):
   - **Left-click** the M-Helper icon to open the main popup window.
   - **Right-click** the M-Helper icon for a quick dark menu (open sub-windows, turn keyboard lights off, switch battery limits, or quit).

### Optional: Start Automatically Without UAC Prompts
1. Open the main M-Helper popup.
2. Check **Run on Startup (no UAC)** at the bottom-left.
3. M-Helper copies itself to a protected `C:\Program Files\M-Helper` folder and registers a Windows scheduled task so it launches silently in the background every time you sign in.

### Updating
Your version is next to the **M-Helper** name at the top of the window, and in the tooltip when you point at the tray icon.

Click **Check for updates** at the bottom of the main popup. If a newer version is out, it changes to **Update to vX.Y.Z**: click it, confirm, and M-Helper downloads the new version from GitHub, replaces its files and restarts. Your settings and Run on Startup are kept. M-Helper never goes online by itself: only when you click this, Install PawnIO, the GPU Curve Lab download, or the BIOS / driver check.

### Optional: Replacing MSI Center
If you want to stop or remove MSI Center completely:
1. Click **Extra** at the bottom of the main popup.
2. Click **Stop & Disable MSI** to shut down MSI Center's background services and processes (M-Helper remembers their original startup types so **Restore MSI** brings everything back if you ever change your mind).
3. Once everything works the way you like, you can uninstall MSI Center normally in **Windows Settings → Apps**. M-Helper registers its own lightweight ACPI connection with Windows, so it keeps working even after MSI Center is removed.

---

## 2. The Main Tray Popup

At the top of the popup you'll see:
- **Live Temps & Fan Speeds:** CPU & GPU temperatures and real-time RPMs (reads directly from hardware sensors without waking the discrete NVIDIA GPU when idle).
- **Battery Readout:** Current charge %, plugged-in (`AC`) or battery (`DC`) wattage, and battery health %.
- **`aA` Button (100% / 150% Text Size):** Turns blue when active to switch the entire app between **100%** and **150%** text & window size (saved automatically).
- **`⚙ Settings`:** Lets you hide any cards or buttons you don't care about.
- **Circled `ⓘ` Icons:** Hover over (or click) any **`ⓘ`** badge in the top-right corner of a section to read a quick summary of what those buttons do.

### Performance Mode
- **Eco:** Low power limits and quietest fans to maximize battery life. *(On some models, e.g. the Vector A18 HX, MSI's firmware also turns the keyboard light off in Eco. Press `Fn + F8` (keyboard brightness) to turn it back on; apps can't do this for you.)*
- **Balanced:** Everyday mix of speed and acoustics. *(Note: MSI firmware may cap maximum manual fan speeds slightly in Balanced mode.)*
- **Extreme:** Full power limits and highest fan headroom for gaming or heavy workloads.
- **After a restart:** the laptop itself forgets the mode. M-Helper puts back the last one you picked (button or hotkey) when it starts, so keep **Run on startup** on. A mode set by **Switch automatically on battery / plugged in** comes first, a mode picked during a Game mode game is not remembered, and M-Helper leaves the mode alone while MSI Center is running. The last pick also comes back on battery: if you don't want to start in Extreme there, use **Switch automatically on battery / plugged in**.

### Fans & Cooling
- **Auto:** Laptop firmware manages fan speeds automatically based on temperature.
- **Silent:** Quieter, lower-RPM automatic fan profile.
- **Cooler Boost:** Instant full-blast max speed (**~5,400 RPM** on the Vector A18 HX). Also toggles directly with the **`Fn + ↑` (Up Arrow)** keyboard shortcut. Clicking **Auto** or **Silent**, or moving the manual slider, turns Cooler Boost off.

### GPU Mode (MUX Switch)
Changes how your display connects to graphics hardware:
- **MSHybrid (Best for everyday use):** Uses efficient integrated graphics on the desktop and switches to the RTX GPU automatically for games.
- **Discrete (Best for pure gaming FPS):** Routes the laptop screen directly through the RTX GPU, bypassing integrated graphics.
- **Integrated (Longest battery life):** Powers down the discrete RTX GPU completely.

> [!IMPORTANT]
> Changing GPU mode updates your laptop's BIOS/UEFI setting and **requires a full Shut Down (`Start → Power → Shut down`), followed by pressing the power button** to take effect. Windows Restart is skipped by Windows Fast Startup if enabled — M-Helper warns you if Windows Fast Startup is turned on.

### Battery Charge Limit
- Caps maximum battery charging at **`60%`**, **`80%`**, **`100%`**, or anywhere from **`50%–100%`** with the slider.
- Stored in the laptop's hardware controller so it keeps working even when M-Helper is closed or your PC is shut down.
- **Rule of thumb:** Pick **`60%`** if plugged in at a desk most days, **`80%`** for mixed daily use, or **`100%`** before a long trip.

---

## 3. Fans + Power Window

Click **Fans + Power** on the main popup to fine-tune fan behavior, Windows power modes, and CPU limits (AMD Ryzen or Intel — M-Helper shows the right one for your laptop).

### Fan Control (Manual Slider & Custom Curves)
- **Manual Speed tab (`0% – 150%`):**
  - Drag the slider and **release** — the speed applies automatically as soon as you let go (no separate Apply button needed).
  - **Why does the slider go to `150%`?** MSI maps **`0–100%`** to the normal quiet-to-medium range (`~2,700 RPM` at `100%`) and **`101–150%`** to the boost range (`~4,000 RPM` at `150%`). For true **`~5,400 RPM`** max, use **Cooler Boost** (`Fn + ↑`).
  - **One slider or two?** The first time you open Fans + Power, M-Helper asks whether to check (about 15 s, up to 35 s when the CPU fan is stopped; the GPU fan gets louder for a moment) if your laptop can run the fans at different speeds. Click **Check now** or **Not now**:
    - **Linked fans** (shared heatpipes, e.g. Vector A18 HX): the firmware makes both fans follow the higher setting, so you get **one slider** for both.
    - **Only one fan reports a speed** (e.g. Cyborg 15): most likely one shared fan, so you get **one slider**.
    - **Separate fans** (e.g. Vector 16 HX): you get **two sliders** (CPU fan, GPU fan) and **Lock both fans to the same speed** (e.g. 70% for both).
    - **Check again** re-runs the check at any time.
  - **Overheat protection stays active:** If you set a low manual speed (like `20%`) and launch a game, M-Helper keeps a safety floor (`40% / 50% / 60%`) on high temperature steps so the laptop still cools itself if temps rise.
  - **Smooth ramp:** MSI's controller ramps fan speed smoothly over ~6–12 seconds after a change.
- **Custom Curve tab:**
  - Switch to **Custom Curve** to set individual fan speeds (`0–150%`) across each of the 7 CPU and GPU temperature steps, then click **Apply Custom Curves**.
  - Separate fans only:
    - **Same curve for both fans** copies the CPU speeds to the GPU fan.
    - **Both fans follow the hotter chip** speeds both fans up together when either the CPU or the GPU gets hot, so the two fans don't drift thousands of RPM apart.
  - **Saved curves ▾** keeps up to 8 curves under your own names (for example *Quiet*, *Gaming*):
    - **Save current curve as...** saves what is in the editor (it doesn't have to be applied). Saving under a name that already exists replaces that curve.
    - Pick a name to load that curve and apply it right away. The fans keep it after a restart. The curve that matches the editor has a ✓.
    - **Delete** removes a saved curve. The fans keep running whatever curve they have now.
    - The list is the same in every performance mode. If you want the curve to change with the mode, use **Separate settings per performance mode** (below).
    - To switch from a desktop shortcut or a script, use `M-Helper.exe --fancurve "Quiet"` (see section 10).
- **Switch Back to Auto:** Restores standard automatic fan control at any time.

### Windows Power Mode & CPU Turbo Boost
- Quickly switch **CPU Turbo Boost** (`Disabled` / `Efficient` / `Aggressive`) and Windows Power Mode (`Best Efficiency` / `Balanced` / `Best Performance`) without digging through Control Panel or Windows Settings.
- **Max CPU clock:** the highest clock the CPU may boost to, with one slider for **Plugged in** and one for **On battery** (1000 to 5900 MHz; all the way right = **No limit**). The last few hundred MHz need the most voltage, so a limit a little below the maximum (say `5000 MHz` on a 5.3 GHz CPU) runs cooler for a small loss of speed. On Intel CPUs the limit covers both P-cores and E-cores.
  - Windows stores this limit in its active power plan: it stays after a restart and also without M-Helper, and another power plan has its own. Click **No limit** before you uninstall.

### Ryzen CPU Tuning (Optional — Supported AMD HX Processors)
Uses the signed, HVCI-safe **PawnIO** driver (`RyzenSMU.bin`) — works safely with Windows 11 Memory Integrity enabled.

1. Click **Install PawnIO** if prompted (one-time pinned download & signature check).
2. Adjust any of the three sliders (or click a preset like **`Quiet 35W (-25)`** or **`Game 75C (-25)`**):
   - **All-Core Undervolt (CO):** Negative values (`0` to `-30`, typically `-20` to `-25`; the Stealth A16 AI+ goes to `-40`, so step down slowly past `-30`) lower core voltage for cooler temps and better boost clocks.
   - **TDP Watt Limit:** Caps sustained CPU package power (`15 W` to `115 W`, in 1 W steps; the arrow keys move it 1 W at a time). Great for silent browsing or cooler gaming. It ends when you switch the performance mode, so click Apply again, or turn on per-mode settings.
   - **CPU Temp Limit:** Caps maximum CPU temperature (`65 °C` to `95 °C`).
3. Click **Apply Ryzen Tuning**.
4. **Keeping it after a reboot:** **Auto-apply on startup / wake (60s guard)** is ticked by default, so your Ryzen tuning is re-applied automatically after a reboot or sleep. This needs **Run on Startup** turned on in the main window (M-Helper tells you if it is off). If an aggressive undervolt ever causes a crash or reboot within **60 seconds**, M-Helper automatically disables startup auto-apply on next boot so you can't get stuck in a boot loop. CPU tuning saved per performance mode is held back too, until you press **Apply** in Fans + Power again. A normal restart or shutdown never counts as a crash, even right after startup.
5. **Resetting CPU tuning:** untick **Auto-apply** and reboot. The laptop then starts with the BIOS factory CPU voltage & power defaults.

**Stealth A16 AI+ (Ryzen AI 9 HX 370):** the same card, with its own presets (**`Quiet 35W`**, **`Medium 55W`**, **`Only -10 CO`**, **`0 CO / 75W`**). The power limit goes up to `75 W`, MSI's own maximum in Extreme. The laptop keeps putting its own limit back, so M-Helper checks four times a second and sends yours again while it runs. **Auto-apply** starts unticked here: tick it once your settings run stable. Other laptops with a Ryzen AI 300 stay locked, because it hasn't been tested on them.

### Intel CPU Tuning (Optional — Intel Laptops)
On Intel laptops the same card shows **Intel CPU Tuning** instead. It uses the same signed PawnIO driver with `IntelMSR.bin`.

1. Click **Install PawnIO** if prompted.
2. Adjust the sliders (or click a preset: **Quiet**, **Cool**, **Perf**, **Max**):
   - **Sustained Watt Limit (PL1):** the power the CPU can use for long periods (`15 W` to `175 W`, in 1 W steps). Lower = cooler and quieter.
   - **Turbo Burst Limit (PL2):** the power allowed for short bursts (`15 W` to `200 W`, in 1 W steps).
   - **CPU Temp Limit:** the temperature where the CPU starts slowing down to cool off (`65 °C` up to your CPU's maximum, usually `100–105 °C`).
   - **CPU Undervolt (experimental):** runs the CPU at slightly lower voltage (`0` to `-125 mV`), so it runs cooler at the same speed. There are two sliders, **Core** and **Cache**; they move together while **Cache same as core** is ticked (best for most Intel CPUs). It starts at `0 mV` (no change); try `-30` to `-50 mV` first and go lower in small steps. Too much can freeze or crash the PC. A restart resets it, and the 60-second safety guard stops auto-apply after a crash. To remove it, set `0 mV` and Apply. The line **Active in the CPU now** under the sliders shows the offset the CPU is using at this moment: an undervolt set in the BIOS shows there while the sliders still say `0 mV`. Many laptops block undervolting in the BIOS (**Intel Undervolt Protection**); M-Helper then tells you it is blocked.
3. Click **Apply Intel Tuning**. Changes apply right away. Unticking a limit and clicking Apply puts the laptop's own value back.
4. **Keeping it after a reboot:** same as on Ryzen. Auto-apply is ticked by default and needs **Run on Startup**.
5. **Is it working?** The blue line near the top of the card shows the watts your CPU is using right now, and what is holding it back:
   - **power limit:** your PL1 / PL2 limits are doing their job.
   - **temp limit:** the CPU is slowing down to stay under your temp limit.
   - **laptop limit:** the laptop's own power delivery is the limit, not M-Helper.
   Lowering limits (Quiet / Cool) always works. Raising them may not: the laptop's power mode keeps its own copy of PL1 / PL2 (HWiNFO calls it **Dynamic**) and the CPU obeys the lower one. M-Helper shows that cap as **(power mode cap)** and after Apply. For more power, set **Performance Mode** to **Extreme** first.
   - **HWiNFO looks unchanged?** HWiNFO reads PL1 / PL2 only when it starts. Restart HWiNFO to see the new values, or watch **CPU Package Power** under load.
   - Other tuning apps (ThrottleStop, Intel XTU) also write these limits. Run only one of them; M-Helper warns you if something changes your limits after you apply.
6. **"Locked by the BIOS"?** Some MSI laptops lock these limits. You can usually unlock them in the MSI Advanced BIOS (press **Left Alt + Right Ctrl + Right Shift + F2** in the BIOS). To go back to factory limits, untick them and click **Apply**, or untick **Auto-apply** and reboot.

---

## 4. Keyboard RGB Window

**Single-colour backlight (e.g. Katana GF66):** laptops with no USB RGB keyboard, whose EC firmware the Linux msi-ec driver lists with a backlight register, get a **Keyboard light** button instead: `Off`, `Low`, `Medium`, `High`. The laptop keeps the level itself and its own backlight key still works.
- **Brightness follows the CPU temperature** (off by default): dimmest while the CPU is cool, brightest when it is hot, in steps between the two temperatures you set (45 and 85 °C to start with). **Off instead of Low while the CPU is cool** turns the light off below the first one. It works while M-Helper runs; a level you set with the laptop's key stays until the temperature reaches the next step, and the level from before comes back when you switch it off or quit.

Click **Keyboard RGB** on the main popup to configure MSI Mystic Light USB keyboards on demand (uses zero background memory when closed):
- **Modes:** `Off`, `Static`, `Breath`, `Cycle`, or `Wave`.
- **Colors & Sliders:** Pick from 8 quick presets or open **Custom Color...**, adjust brightness (`0%–100%`), and set the Breath / Cycle / Wave speed (`0%` slowest – `100%` fastest).
- **Follow the PC:** The **FOLLOW THE PC** card lets the lighting react while M-Helper runs. Each line picks what it follows: **Fixed** (the default), CPU load, GPU load, the higher of the two, CPU temperature, GPU temperature, or the hotter of the two. Its own settings appear once you pick something other than Fixed.
  - **Effect follows** – switches to the **Busy effect** (Static, Breath, Cycle or Wave) once the load or temperature passes **Switch at**, and back to your effect when it drops a little below that again.
  - **Speed follows** – Breath, Cycle and Wave run at the Speed slider's value when idle and at **Fastest** at full load. Set Fastest below the Speed slider to slow down under load instead.
  - **Brightness follows** – the lighting runs at the Brightness slider's value when idle and at **Brightest** at full load. Set Brightest lower to dim under load instead.
  - **Colour follows** – the colour moves along **Colours**, left at idle, right at full load. The default is blue, orange, red. Click a colour to change it, right-click to remove it, **+** to add one (2 to 6), or pick a preset: **Blue, orange, red** or **Blue, green, red**. The bar shows the blend, with a mark at the current colour. Wave and Cycle then run in that one colour.
  - **Temperature range** – shown when something follows a temperature: at the low end and below, everything is at its idle end; at the high end and above, at its full end. Default `40 °C` to `90 °C`.
  - The status line shows the readings being followed and what the keyboard shows, e.g. `Now GPU 63°C: Wave, speed 70%`.
  - Temperatures come from the laptop's EC, like the fan curves; GPU load from Windows' GPU counters (does not wake a sleeping NVIDIA GPU). The keyboard is updated at most every 4 seconds, and only when something actually changes. These live changes are **not saved to the keyboard's flash**: after a restart, or if M-Helper is closed, the keyboard shows the effect, colour and sliders set above.
  - On SteelSeries keyboards only brightness and colour can follow, and only with **Static**. One-zone keyboards (Alpha 15 / Delta 15) have no Wave and three speed steps. A front lightbar or touchpad light set to **Match Keyboard** follows along.
- **Wave / Cycle colours:** By default Wave and Cycle run through the rainbow. Click **+** to use your own colours instead (up to 6). Click a colour to change it, right-click it to remove it, or click **Rainbow** to go back. With one colour, Wave runs a single-colour band across the keyboard.
- **Per-key keyboards:** The effect covers the whole keyboard. Different colours for individual keys aren't supported yet.
- **Quick Off:** Right-click the M-Helper tray icon and click **Keyboard RGB: Off** at any time.
- **One-zone keyboards (`1462:1562` / `1563` / `1564`, e.g. Alpha 15, Delta 15):** `Off`, `Static`, `Breath` and `Cycle` (no `Wave`), one colour for the whole keyboard. They store nothing, so once you applied lighting from M-Helper it sends it again at startup and after sleep (M-Helper must be running).
- **SteelSeries per-key keyboards (`1038:1122`, e.g. Stealth A16 AI+; `1038:113A`, Raider GE68HX):** `Off` and `Static`, with brightness. The Stealth A16 AI+ also has `Breath`, `Cycle` and `Wave` (both a rainbow) with the Speed slider; the keyboard remembers the effect by itself, and painted keys keep their colour while it runs. Pick one colour for the whole keyboard, then under **Per-key colours** choose a paint colour and click or drag over the keyboard picture to colour single keys (right-click a key to reset it, **Reset all keys** to clear them). Under **Saved layouts** you can save the keyboard colour and painted keys under a name (up to 8) and load them again. The picture is a general layout, not your laptop's exact one. Static colours are not stored, so M-Helper sends your colour again at startup and after sleep — it must be running. Close SteelSeries GG, or it will override the colour. If white looks bluish, lower **Blue** (and a little **Green**) under **White balance**. To hand the keyboard back to SteelSeries GG, untick **Keyboard RGB Button** in Settings: M-Helper then stops sending the colour.
- **SteelSeries front lightbar (`1038:114B` Matrix Lightbar on the Raider GE68HX):** Shown in the **Front Lightbar** card when detected. Set a solid colour (**Static**), a left-to-right two-colour **Gradient**, a full-strip **Rainbow**, turn it **Off**, or click **Match Keyboard** so it automatically follows your keyboard colour and brightness (re-applied at startup and after sleep once configured).
- **SteelSeries touchpad light (`1038:1169` on the Titan 18 HX Dragon Edition):** Shown in the **Touchpad Light** card when detected, with the same controls as the front lightbar. The same device drives the logo on the lid, which gets the same colour.

---

## 5. Hotkeys Window

Without MSI Center, some MSI `Fn` keys do nothing. Click **Hotkeys** on the main popup to let M-Helper handle them:
- **Defaults** (measured on a Vector A18 HX; your keys may differ):
  - **Mic key:** mutes / unmutes all microphones, shows a small popup and lights the key's LED while muted (LED on by default only where it's confirmed; tick **Light the mute keys while muted** to try it on other models).
  - **Speaker mute key (F1):** Windows does the muting; M-Helper lights the key while the speakers are muted, also when you mute with the mouse or in another program. Same tick as the mic light, on Gen-2 laptops where msi-ec lists that light.
  - **MSI Center key:** switches performance mode (Eco → Balanced → Extreme) and shows the new mode in the popup. On the GF63 Thin 11SC that's the G key (`Fn + F7`). **Bluetooth key:** opens Bluetooth settings. **Screen key (`Fn + →`)** and **crosshair key (`Fn + ↓`):** listed but set to **Do nothing**; pick an action if you want one (e.g. **Turn display off**).
  - **Fan key (`Fn + ↑`):** the laptop switches the fans itself; M-Helper only shows the new fan mode.
- **Change what a key does:** click the action next to it and pick another one, e.g. **Switch performance mode** (Eco → Balanced → Extreme), **Toggle Cooler Boost**, **Turn webcam on / off**, **Next keyboard lighting effect**, **Turn display off**, **Open M-Helper** or **Do nothing**.
- **Add a key:** click **Add a key...**, press the key within 10 seconds, then pick its action. The bottom line always shows the last MSI key you pressed.
- Keys that Windows already handles (volume, screen brightness, touchpad, …) keep working as before and can't be added.
- **MSI Center running?** Then it handles these keys and M-Helper stays out of the way (the window tells you). Stop it in **Extra** to use M-Helper's hotkeys.
- **Mic key works for a few seconds after boot, then stops?** Even when stopped, part of MSI Center can still take the mic key over. Uninstalling MSI Center (**Windows Settings → Apps**) fixed it for a user on a Crosshair 17 HX AI.
- M-Helper only looks at keys Windows doesn't recognise, passes every key on unchanged (except the Windows keys, if you tick **Extra → Disable Windows Key**), and never records anything you type.

---

## 6. Extra Window

Click **Extra** on the main popup:
- **Webcam Hardware Power:** Disconnects or reconnects the built-in webcam at the hardware level.
- **Swap Fn ↔ Windows Key:** Swaps the left `Fn` and `Windows` keys to match desktop keyboards. M-Helper remembers your choice and re-applies it when it starts and after sleep, so tick **Run on Startup** if your laptop resets it at every reboot.
- **Disable Windows Key:** The Windows keys do nothing, so a stray press can't throw you out of a game. Shortcuts such as `Win + D`, `Win + L` and `Win + P` stop too. It lasts until you untick it and only works while M-Helper runs. It is remembered: tick **Run on Startup** to have it after a restart. Keys sent by other programs still work. Tick **Switch it with a hotkey** to turn it on and off from inside a game, and click the button next to it to record your own combination (default `Ctrl + Shift + Alt + W`). You can also put **Windows key on / off** on an MSI `Fn` key in the **Hotkeys** window.
- **Stop & Disable MSI / Restore MSI:** Safely pauses or restores MSI Center background services.

---

## 7. Customizing with `⚙ Settings`

Click **`⚙ Settings`** (top-right of the main popup) to toggle any of the **12 categories** on or off:
- Cards and buttons collapse cleanly with zero empty gaps.
- Turning off sections you don't use also turns off their background polling.
- Click **Enable All** or **Disable All** anytime, then **Save & Apply**.

### Language

M-Helper follows your Windows display language. To pick another one, open **`⚙ Settings`**, choose it under **Language** at the bottom, then **Save & Apply**; the app offers to restart so the change takes effect.
- Available: English, Español, Français, Deutsch, Italiano, Português (Brasil), Polski, Türkçe, Русский, Ελληνικά, 日本語, 한국어, 简体中文, 繁體中文.
- **Save Hardware Report** always writes the report in English, so anyone can read it when you share it for support.
- Button names in this guide are the English ones.

### Portable mode

Tick **Portable mode (settings next to M-Helper.exe)** in **`⚙ Settings`** and click **Save & Apply**: your settings move to an `m-helper.ini` in the folder M-Helper.exe runs from (another drive, a USB stick), so they survive a Windows reinstall. Untick it to move them back to `C:\Program Files\M-Helper`. An `m-helper.ini` you copy next to M-Helper.exe by hand turns portable mode on too.
- **Run on Startup (no UAC)** is not available in portable mode: it starts a protected copy in Program Files, which can't use settings from a folder that other programs can change. Turning portable mode on switches it off (M-Helper asks first).
- Not available when M-Helper itself runs from `C:\Program Files\M-Helper`: its settings already sit next to it there.

---

## 8. Overlay, GPU Tuning, Automation & Updates (v1.0.8)

### In-game overlay
Click **Overlay** on the main popup and pick the **In game** tab. Like RivaTuner, it draws outlined text inside the game window (top left or top right), only while the game is in front:
- Row 1: CPU temp, CPU watts, CPU usage, CPU clock. Row 2: GPU temp, GPU watts, GPU usage, VRAM, GPU clock, and GPU voltage in mV (NVIDIA). GPU usage, the clocks and the voltage are off until you tick them. Row 3: RAM used (GB) and RAM load (%), off until you tick them. Row 4: FPS, labelled with the graphics API (DX12, DX11, DX9, Vulkan, OpenGL...), or just "FPS" when it can't tell. The number is averaged over the last second, like RTSS.
- **CPU clock** is the fastest core right now, not an average over all cores.
- **Average FPS** (off until you tick it) counts from the start of the game, or from when you turned the overlay on. Only the time with the game in front counts: alt-tab and loading screens without frames are left out. Turn the overlay off and on (the hotkey does it) to start a new average, e.g. for a benchmark run.
- Each item can be turned on or off, and dragged to another place in its row (by its name or the dots in front of it; Esc while dragging puts it back). **Reset order** brings back the original order. You can set the text size, a colour per row (the label) or per item (the value), and an optional background.
- **CPU fan** and **GPU fan** (off until you tick them) show the fan speeds in RPM.
- Pick a font (Default, Orbitron or Tomorrow). The Overlay window shows a live preview of how it will look.
- A hotkey you pick (default **Ctrl+Shift+Alt+O**) shows or hides it: click the hotkey button, then press your combo.
- The NVIDIA GPU is only read while a game is running and the GPU is already awake, so the overlay never wakes it up.
- Exclusive-fullscreen games may draw over it. Use borderless / windowed fullscreen.

### Desktop overlay (floating)
The **Desktop (floating)** tab of the same window turns on a small stats panel for outside games: CPU, GPU and RAM rows, no FPS (only games have one).
- Drag it anywhere with the left mouse button; it remembers the spot. **Reset position** puts it back in the top-right corner.
- The pin in its corner (or **Keep on top of other windows**) keeps it above other windows. Unpinned, it sits among normal windows and comes forward when you click it.
- It has its own hotkey (default **Ctrl+Shift+Alt+D**), separate from the in-game one. Right-click it for pin, settings, hide and turn off.
- It has its own items, item order and background; font, text size and colours are shared with the in-game overlay.
- While the in-game overlay is drawing in a game, the desktop one steps aside.
- The NVIDIA GPU is read only after it has been awake for a few seconds (something else is using it); a sleeping GPU shows as *asleep* and is not woken.

### GPU tuning (NVIDIA)
Click **GPU** on the main popup (shown only on laptops with an NVIDIA GPU): core and memory clock offsets, plus an optional maximum core clock. Settings are re-applied after a restart and a mode change; while the NVIDIA GPU sleeps M-Helper waits and applies them once something (a game) has kept it awake for a few seconds. **Reset** goes back to stock.

**GPU Curve Lab card (bottom of the window):** GPU Curve Lab is a separate free app by the same author that finds the lowest stable voltage for each GPU clock and applies it (less heat and fan noise at the same speed). It comes in the release zip, in the `GpuCurveLab` folder. **Open GPU Curve Lab** starts it, or brings its window to the front. If it isn't found, the button says **Download GPU Curve Lab**: after you confirm, M-Helper downloads the latest release from GitHub, checks it against the release's SHA-256, saves it in a `GpuCurveLab` folder next to M-Helper and starts it. The card also shows the curve the lab saved, for example *Lab curve: 2722 MHz at 885 mV · reapplied at startup*. That line comes from the lab's saved settings, not a live reading. M-Helper's own updates never touch the lab; the lab updates itself.

**Using GPU Curve Lab (separate undervolt app)?** Only one tool may set the GPU clock: M-Helper's offsets would wipe the lab's curve and memory clock. M-Helper notices the lab on its own. While a lab curve or memory clock is applied or a lab scan runs, this window shows an amber **GPU Curve Lab is controlling this GPU** box, and its offsets, clock limit and *Apply on startup* are paused (nothing is written, your values are kept). To use M-Helper's GPU tuning again, press **Reset to stock** in the lab. Everything else in M-Helper (fans, modes, CPU tuning, overlay) works as usual next to the lab.

### Automation (⚙ Settings → AUTOMATION)
Both are off by default:
- **Separate settings per performance mode:** fan curve and CPU limits are saved per mode (Eco / Balanced / Extreme) and swap in when the mode changes.
- **Switch automatically on battery / plugged in:** pick a performance mode and a screen refresh rate for each. If the charger was connected or removed during sleep, the rate changes when the screen comes back on. A rate you set by hand stays until the charger changes. The rate M-Helper sets is a fixed one, so don't combine it with Windows' own **Dynamic refresh rate** (Settings → System → Display → Advanced display), which picks the rate by itself.

### Game mode (⚙ Settings → AUTOMATION)
Off by default. When it's on, M-Helper switches to your **game settings** while a game runs and puts your everyday settings back when you close it.
- **What it switches:** performance mode, Cooler Boost, fan curve, CPU limits and undervolt / Curve Optimizer.
- **Setting it up:** set things the way you like to play, then click **Use my current settings**. If you never do this, the first game uses your current settings with Extreme mode.
- **Changes during a game are kept:** if you change something while playing, the game settings remember it for next time.
- **What counts as a game:** a program in front that draws at least 10 frames a second for 10 seconds, and is either fullscreen, installed in a game library (Steam, Epic, GOG, Xbox, Riot, Ubisoft, EA) or added by you. Browsers, video players and chat apps are ignored.
- **Games…** lists the games M-Helper has seen. Untick one that isn't a game, or **Add a game…** to pick a game's .exe yourself (useful for windowed games). Click a name to select it, click its box to tick it.
  - **Selected program: turn on as soon as it starts:** game mode doesn't wait for a game or a fullscreen window, e.g. for Steam. It stays on until that program closes, so not for one that always runs. Changes you make meanwhile go into the game settings.
  - **Also detect fullscreen programs that are not on this list** (on by default): untick it and only games from the library folders above and the programs ticked in the list count.
- **Only plugged in** (on by default): game mode stays off on battery, and ends if you unplug.
- If the PC crashes or M-Helper is closed during a game, your everyday settings come back on the next start. A crash right after CPU tuning was applied turns off the game settings' CPU tuning.

### BIOS & driver updates
Right-click the tray icon → **BIOS & driver updates...** M-Helper asks MSI's support site about your exact laptop model and shows whether a newer BIOS or driver exists. It only links to MSI's page and never installs anything itself.

---

## 9. Frequently Asked Questions

**Q: Why didn't GPU Mode change after clicking Restart?**  
Windows Fast Startup turns normal restarts/shutdowns in some configurations into a partial hibernation. Click **Start → Power → Shut down** completely, wait a few seconds, and press the power button.

**Q: Why does 100% on the fan slider only reach ~2,700 RPM instead of ~5,400 RPM?**  
MSI's fan controller uses **`0–100%`** as the normal operating curve (~2,700 RPM max), **`101–150%`** as the high-speed boost range (~4,000 RPM), and **Cooler Boost** (`Fn + ↑`) as the full **`~5,400 RPM`** maximum. Also switch **Performance Mode** from **Balanced** to **Extreme** if Balanced limits peak fan RPM.

**Q: Why do CPU Fan and GPU Fan change together when I move the slider?**  
Shared-heatpipe MSI gaming laptops automatically link Fan 2 (GPU) to Fan 1 (CPU) in hardware firmware whenever Fan 1 is running. M-Helper shows both live RPM sensors so you can still verify both fans are spinning properly.

**Q: Why are controls greyed out / read-only on my non-Vector MSI laptop?**  
M-Helper runs hardware signature checks at startup and automatically locks writes if your WMI version or EC registers differ from verified `v2.x` layouts. Right-click the M-Helper tray icon → **Save Hardware Report...** and choose where to save the `.txt` (it is also copied to your clipboard). Then send it so we can check compatibility:
- **Easiest, no account needed:** go to **[pastebin.com](https://pastebin.com/)**, paste the report (`Ctrl+V`), click **Create New Paste**, and send the link to **u/Shadowjump** on Reddit (a comment or a chat message).
- **Or** drag the `.txt` into a **[new Hardware Support issue](https://github.com/Shadowjump/M-Helper/issues/new?template=hardware_support.md)** on GitHub.

The report only reads your hardware (it changes nothing) and leaves out serial numbers, your computer name and your user name.

**Q: M-Helper disappeared from the tray. What happened?**  
Since v1.0.38 M-Helper writes the reason to **`M-Helper-crash.log`**, in the same folder as your settings (`C:\Program Files\M-Helper`, or next to `M-Helper.exe` in portable mode). If it was closed from outside (Task Manager, power loss, a Windows crash), the log says so at the next start. Save a hardware report (tray icon → **Save Hardware Report...**): it shows the last entry, so you can send that instead of the log. The log leaves out your user name and computer name.

**Q: Can M-Helper unlock the full GPU power (TGP) in Balanced or Eco?**  
No. On laptops NVIDIA only lets the laptop's firmware set the GPU power limit; apps (including `nvidia-smi`) are refused. MSI's firmware ties it to the performance mode; on a Vector A18 HX with an RTX 5070 Ti it measured **Extreme 140 W, Balanced 115 W, Eco 70 W**. Use **Extreme** for full GPU power.

**Q: My antivirus deletes or flags M-Helper. Is it a virus?**  
No, it's a false positive. Antivirus apps judge unknown programs by what they do, and M-Helper does several things that look "suspicious" on their own:
- it isn't code-signed yet (signing costs money every year),
- it runs as Administrator and reads / writes the laptop's controller (EC) for fans and power,
- it can install the PawnIO driver for CPU tuning, and it downloads its own updates when you click Update.

All the code is public on GitHub, and every normal release is built from that code by GitHub Actions (not on someone's PC). To check, upload the zip to **[VirusTotal](https://www.virustotal.com)**. Then restore the file and add an exception for the M-Helper folder in your antivirus. If Windows SmartScreen shows "Windows protected your PC", click **More info → Run anyway**.

**Q: How do I completely uninstall M-Helper?**  
1. Uncheck **Run on Startup (no UAC)** on the main popup (if enabled).
2. Open **Extra** → click **Restore MSI** if you previously disabled MSI services and want them back.
3. Click **Quit**, then delete your M-Helper folder (and `C:\Program Files\M-Helper` / `%ProgramData%\M-Helper` if present).

---

## 10. Command-Line Shortcuts (Optional)

You can also automate M-Helper from scripts, shortcuts, or PowerShell:

```powershell
.\M-Helper.exe --status
.\M-Helper.exe --report
.\M-Helper.exe --battery 80
.\M-Helper.exe --mode extreme
.\M-Helper.exe --coolerboost on
.\M-Helper.exe --fancurve              # list your saved fan curves
.\M-Helper.exe --fancurve "Quiet"      # switch to a saved fan curve
.\M-Helper.exe --rgb static --color=#3B82F6 --brightness=80
.\M-Helper.exe --kbdlight             # one-colour keyboards: show the backlight level
.\M-Helper.exe --kbdlight medium      # off, low, medium or high
.\M-Helper.exe --ryzen --co=-25 --tdp=45 --temp=80
.\M-Helper.exe --maxclock 4500       # highest CPU clock in MHz, or off; --ac= / --dc= set plugged in / battery
.\M-Helper.exe --intel --pl1=45 --pl2=65 --temp=85 --uv=-50   # add --uv-cache=-30 for a different cache offset
```

`--fancurve` uses the curves you saved under **Fans + Power → Saved curves** (the name is not case-sensitive; quote names with spaces). If M-Helper is running in the tray, it gets the request and switches the curve itself, the same as picking it from the list (an open Fans + Power window closes). If it isn't running, the command applies the curve on its own. Either way the curve stays in use after a restart. Like every M-Helper command it needs administrator rights, so run it from an elevated prompt or a shortcut set to **Run as administrator**.

`--mode` is remembered like a click on the mode button: M-Helper sets that mode again at its next start.
